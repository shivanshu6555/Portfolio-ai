using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Abstractions;

public interface IResumeTextExtractor
{
    Task<string> ExtractTextAsync(Stream fileStream, string fileName, CancellationToken ct = default);
}

public sealed record RagBlueprintChunk(
    string Id,
    string ThemeId,
    string ChunkType,   // "layout" | "copy_tone" | "design_token"
    string RoleCategory,
    string Content,
    float[] Embedding = null!);

public interface IRagBlueprintStore
{
    Task<IReadOnlyList<RagBlueprintChunk>> SearchAsync(
        string query,
        string themeId,
        string? roleHint,
        int topK = 3,
        CancellationToken ct = default);
}

public interface ILlmUsageLedger
{
    Task RecordAsync(LlmUsageRecord entry, CancellationToken ct = default);
    Task<IReadOnlyList<LlmUsageRecord>> GetByUserAsync(string userId, CancellationToken ct = default);
    Task<int> GetMonthlyBuildCountAsync(string userId, CancellationToken ct = default);
}

public enum FeatureFlag
{
    ProTheme,
    CustomDomain,
    EmbeddedAiChatbot,
    RemoveBranding,
    Analytics
}

public sealed record EntitlementCheck(bool Allowed, string Reason, string PlanTier);

/// <summary>
/// Day-1 monetization seam. Backed by plan defaults now; later driven by Stripe/Razorpay webhooks.
/// </summary>
public interface IEntitlementService
{
    Task<EntitlementCheck> CheckFeatureAsync(string userId, FeatureFlag feature, CancellationToken ct = default);
    Task<EntitlementCheck> CheckThemeAccessAsync(string userId, ThemeDefinition theme, CancellationToken ct = default);
    Task<EntitlementCheck> CheckMonthlyBuildQuotaAsync(string userId, CancellationToken ct = default);
}

public interface IThemeCatalogClient
{
    Task<IReadOnlyList<ThemeDefinition>> ListThemesAsync(CancellationToken ct = default);
    Task<ThemeDefinition?> GetThemeAsync(string themeId, CancellationToken ct = default);
    Task<ThemeValidationResult> ValidateSpecAsync(PortfolioSpec spec, CancellationToken ct = default);
}

public interface IPipelineSessionStore
{
    Task<PipelineSessionState?> GetAsync(Guid portfolioId, CancellationToken ct = default);
    Task SaveAsync(PipelineSessionState state, CancellationToken ct = default);
}

/// <summary>
/// Per-request ambient context so DelegatingChatClient middleware can log token usage automatically.
/// </summary>
public sealed class LlmCallContext
{
    public string UserId { get; set; } = "demo-user";
    public Guid PortfolioId { get; set; } = Guid.Empty;
    public string Operation { get; set; } = "general";
}
