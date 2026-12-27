using PortfolioAi.AiPipeline.Abstractions;

namespace PortfolioAi.AiPipeline.Rag;

/// <summary>
/// Lightweight in-memory RAG blueprint store using metadata pre-filtering + lexical overlap scoring.
/// Ideal for zero-dependency unit tests and offline mode.
/// Production uses PgVectorRagStore (PostgreSQL + pgvector cosine distance with Ollama nomic-embed-text).
/// </summary>
public sealed class InMemoryRagStore(IReadOnlyList<RagBlueprintChunk>? seedChunks = null) : IRagBlueprintStore
{
    private readonly IReadOnlyList<RagBlueprintChunk> _chunks = seedChunks ?? SampleBlueprintSeed.Chunks;

    public Task<IReadOnlyList<RagBlueprintChunk>> SearchAsync(
        string query,
        string themeId,
        string? roleHint,
        int topK = 3,
        CancellationToken ct = default)
    {
        var queryTokens = Tokenize($"{query} {roleHint}");

        // Metadata filter first (exact theme match prioritized, then global fallback)
        var candidates = _chunks
            .Where(c => string.Equals(c.ThemeId, themeId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0)
        {
            candidates = _chunks.ToList();
        }

        var ranked = candidates
            .Select(chunk =>
            {
                var chunkTokens = Tokenize($"{chunk.RoleCategory} {chunk.ChunkType} {chunk.Content}");
                var overlap = queryTokens.Count == 0 ? 0 : queryTokens.Count(t => chunkTokens.Contains(t));
                var typeBonus = chunk.ChunkType == "layout" ? 0.5 : 0.25;
                return (Chunk: chunk, Score: overlap + typeBonus);
            })
            .OrderByDescending(x => x.Score)
            .Take(topK)
            .Select(x => x.Chunk)
            .ToList();

        return Task.FromResult<IReadOnlyList<RagBlueprintChunk>>(ranked);
    }

    private static HashSet<string> Tokenize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        return text
            .ToLowerInvariant()
            .Split([' ', ',', '.', '/', '-', '_', ':', ';', '\n', '\r', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 3)
            .ToHashSet(StringComparer.Ordinal);
    }
}
