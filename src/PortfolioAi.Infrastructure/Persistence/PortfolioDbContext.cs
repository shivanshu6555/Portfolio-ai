using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace PortfolioAi.Infrastructure.Persistence;

public sealed class PortfolioDbContext(DbContextOptions<PortfolioDbContext> options) : DbContext(options)
{
    public DbSet<RagChunkEntity> RagChunks => Set<RagChunkEntity>();
    public DbSet<LlmUsageEntity> LlmUsageLedger => Set<LlmUsageEntity>();
    public DbSet<PortfolioSessionEntity> PortfolioSessions => Set<PortfolioSessionEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<RagChunkEntity>(entity =>
        {
            entity.ToTable("rag_chunks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ThemeId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ChunkType).HasMaxLength(64).IsRequired();
            entity.Property(x => x.RoleCategory).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Embedding).HasColumnType("vector(768)"); // nomic-embed-text dimension
            entity.HasIndex(x => x.ThemeId);
        });

        modelBuilder.Entity<LlmUsageEntity>(entity =>
        {
            entity.ToTable("llm_usage_ledger");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.UserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Operation).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ModelName).HasMaxLength(128).IsRequired();
            entity.Property(x => x.EstimatedCostUsd).HasPrecision(12, 6);
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        modelBuilder.Entity<PortfolioSessionEntity>(entity =>
        {
            entity.ToTable("portfolio_sessions");
            entity.HasKey(x => x.PortfolioId);
            entity.Property(x => x.UserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Status).HasMaxLength(32).IsRequired();
            entity.Property(x => x.StateJson).HasColumnType("jsonb").IsRequired();
        });
    }
}

public sealed class RagChunkEntity
{
    public required string Id { get; set; }
    public required string ThemeId { get; set; }
    public required string ChunkType { get; set; }
    public required string RoleCategory { get; set; }
    public required string Content { get; set; }
    public Vector? Embedding { get; set; }
}

public sealed class LlmUsageEntity
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public Guid PortfolioId { get; set; }
    public required string Operation { get; set; }
    public required string ModelName { get; set; }
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public long LatencyMs { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PortfolioSessionEntity
{
    public Guid PortfolioId { get; set; }
    public required string UserId { get; set; }
    public required string Status { get; set; }
    public required string StateJson { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
