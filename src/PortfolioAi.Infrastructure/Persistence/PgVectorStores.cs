using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.AiPipeline.Rag;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Infrastructure.Persistence;

/// <summary>
/// Production PostgreSQL + pgvector RAG store using cosine distance and theme metadata pre-filtering.
/// Uses Ollama nomic-embed-text (768-dim) via Microsoft.Extensions.AI IEmbeddingGenerator.
/// </summary>
public sealed class PgVectorRagStore(
    PortfolioDbContext db,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator) : IRagBlueprintStore
{
    public async Task SeedIfEmptyAsync(CancellationToken ct = default)
    {
        var existingIds = await db.RagChunks
            .AsNoTracking()
            .Select(c => c.Id)
            .ToHashSetAsync(ct);

        var missing = SampleBlueprintSeed.Chunks.Where(c => !existingIds.Contains(c.Id)).ToList();
        if (missing.Count == 0) return;

        foreach (var chunk in missing)
        {
            var emb = await embeddingGenerator.GenerateVectorAsync(
                $"{chunk.ThemeId} {chunk.RoleCategory} {chunk.ChunkType}: {chunk.Content}",
                cancellationToken: ct);

            db.RagChunks.Add(new RagChunkEntity
            {
                Id = chunk.Id,
                ThemeId = chunk.ThemeId,
                ChunkType = chunk.ChunkType,
                RoleCategory = chunk.RoleCategory,
                Content = chunk.Content,
                Embedding = new Vector(emb)
            });
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RagBlueprintChunk>> SearchAsync(
        string query,
        string themeId,
        string? roleHint,
        int topK = 3,
        CancellationToken ct = default)
    {
        var queryVec = await embeddingGenerator.GenerateVectorAsync($"{themeId} {roleHint} {query}", cancellationToken: ct);
        var pgVec = new Vector(queryVec);

        var matches = await db.RagChunks
            .AsNoTracking()
            .Where(c => c.ThemeId == themeId && c.Embedding != null)
            .OrderBy(c => c.Embedding!.CosineDistance(pgVec))
            .Take(topK)
            .Select(c => new RagBlueprintChunk(c.Id, c.ThemeId, c.ChunkType, c.RoleCategory, c.Content, Array.Empty<float>()))
            .ToListAsync(ct);

        return matches;
    }
}

public sealed class PostgresLlmUsageLedger(PortfolioDbContext db) : ILlmUsageLedger
{
    public async Task RecordAsync(LlmUsageRecord entry, CancellationToken ct = default)
    {
        db.LlmUsageLedger.Add(new LlmUsageEntity
        {
            Id = entry.Id,
            UserId = entry.UserId,
            PortfolioId = entry.PortfolioId,
            Operation = entry.Operation,
            ModelName = entry.ModelName,
            PromptTokens = entry.PromptTokens,
            CompletionTokens = entry.CompletionTokens,
            EstimatedCostUsd = entry.EstimatedCostUsd,
            LatencyMs = entry.LatencyMs,
            CreatedAt = entry.CreatedAt
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<LlmUsageRecord>> GetByUserAsync(string userId, CancellationToken ct = default) =>
        await db.LlmUsageLedger
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new LlmUsageRecord(
                x.Id, x.UserId, x.PortfolioId, x.Operation, x.ModelName,
                x.PromptTokens, x.CompletionTokens, x.EstimatedCostUsd, x.LatencyMs, x.CreatedAt))
            .ToListAsync(ct);

    public async Task<int> GetMonthlyBuildCountAsync(string userId, CancellationToken ct = default)
    {
        var monthStart = new DateTimeOffset(DateTimeOffset.UtcNow.Year, DateTimeOffset.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return await db.LlmUsageLedger
            .AsNoTracking()
            .CountAsync(x => x.UserId == userId && x.Operation == "generate_spec" && x.CreatedAt >= monthStart, ct);
    }
}

public sealed class PostgresPipelineSessionStore(PortfolioDbContext db) : IPipelineSessionStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<PipelineSessionState?> GetAsync(Guid portfolioId, CancellationToken ct = default)
    {
        var entity = await db.PortfolioSessions.AsNoTracking().FirstOrDefaultAsync(x => x.PortfolioId == portfolioId, ct);
        return entity is null ? null : JsonSerializer.Deserialize<PipelineSessionState>(entity.StateJson, JsonOpts);
    }

    public async Task SaveAsync(PipelineSessionState state, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(state, JsonOpts);
        var existing = await db.PortfolioSessions.FirstOrDefaultAsync(x => x.PortfolioId == state.PortfolioId, ct);

        if (existing is null)
        {
            db.PortfolioSessions.Add(new PortfolioSessionEntity
            {
                PortfolioId = state.PortfolioId,
                UserId = state.UserId,
                Status = state.Status,
                StateJson = json,
                UpdatedAt = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.Status = state.Status;
            existing.StateJson = json;
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}
