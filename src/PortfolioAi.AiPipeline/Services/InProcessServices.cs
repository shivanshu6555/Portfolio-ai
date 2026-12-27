using System.Collections.Concurrent;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.Contracts.Models;
using PortfolioAi.Mcp.ThemeRegistry.Data;

namespace PortfolioAi.AiPipeline.Services;

public sealed class InMemoryLlmUsageLedger : ILlmUsageLedger
{
    private readonly ConcurrentBag<LlmUsageRecord> _entries = [];

    public Task RecordAsync(LlmUsageRecord entry, CancellationToken ct = default)
    {
        _entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LlmUsageRecord>> GetByUserAsync(string userId, CancellationToken ct = default)
    {
        var list = _entries
            .Where(e => string.Equals(e.UserId, userId, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.CreatedAt)
            .ToList();
        return Task.FromResult<IReadOnlyList<LlmUsageRecord>>(list);
    }

    public Task<int> GetMonthlyBuildCountAsync(string userId, CancellationToken ct = default)
    {
        var monthStart = new DateTimeOffset(DateTimeOffset.UtcNow.Year, DateTimeOffset.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var count = _entries
            .Where(e =>
                string.Equals(e.UserId, userId, StringComparison.OrdinalIgnoreCase) &&
                e.Operation == "generate_spec" &&
                e.CreatedAt >= monthStart)
            .Count();
        return Task.FromResult(count);
    }
}

public sealed class InMemoryPipelineSessionStore : IPipelineSessionStore
{
    private readonly ConcurrentDictionary<Guid, PipelineSessionState> _sessions = new();

    public Task<PipelineSessionState?> GetAsync(Guid portfolioId, CancellationToken ct = default) =>
        Task.FromResult(_sessions.GetValueOrDefault(portfolioId));

    public Task SaveAsync(PipelineSessionState state, CancellationToken ct = default)
    {
        _sessions[state.PortfolioId] = state with { UpdatedAt = DateTimeOffset.UtcNow };
        return Task.CompletedTask;
    }
}

/// <summary>
/// Day-1 entitlement policy. Free tier allows 3 builds/month and free themes.
/// Swap backing store to Stripe/Razorpay Subscriptions table in Phase 4.
/// </summary>
public sealed class DefaultEntitlementService(ILlmUsageLedger ledger) : IEntitlementService
{
    public const int FreeMonthlyBuildLimit = 3;

    public Task<EntitlementCheck> CheckFeatureAsync(string userId, FeatureFlag feature, CancellationToken ct = default)
    {
        var plan = ResolvePlan(userId);
        var allowed = plan == "pro" || feature == FeatureFlag.Analytics;
        var reason = allowed
            ? "Included in current plan."
            : $"Feature '{feature}' requires the Pro plan.";
        return Task.FromResult(new EntitlementCheck(allowed, reason, plan));
    }

    public Task<EntitlementCheck> CheckThemeAccessAsync(string userId, ThemeDefinition theme, CancellationToken ct = default)
    {
        var plan = ResolvePlan(userId);
        if (theme.RequiredTier == "free" || plan == "pro")
        {
            return Task.FromResult(new EntitlementCheck(true, "Theme allowed.", plan));
        }

        return Task.FromResult(new EntitlementCheck(
            false,
            $"Theme '{theme.Name}' requires a Pro plan. Free themes: minimal, tech-loaded.",
            plan));
    }

    public async Task<EntitlementCheck> CheckMonthlyBuildQuotaAsync(string userId, CancellationToken ct = default)
    {
        var plan = ResolvePlan(userId);
        if (plan == "pro")
        {
            return new EntitlementCheck(true, "Unlimited builds on Pro plan.", plan);
        }

        var used = await ledger.GetMonthlyBuildCountAsync(userId, ct);
        return used < FreeMonthlyBuildLimit
            ? new EntitlementCheck(true, $"{FreeMonthlyBuildLimit - used} free build(s) remaining this month.", plan)
            : new EntitlementCheck(false, $"Monthly free build limit ({FreeMonthlyBuildLimit}) reached. Upgrade to Pro for unlimited builds.", plan);
    }

    // Simple convention for local dev/testing: userId starting with "pro-" unlocks Pro entitlements.
    private static string ResolvePlan(string userId) =>
        userId.StartsWith("pro-", StringComparison.OrdinalIgnoreCase) ? "pro" : "free";
}

/// <summary>
/// In-process adapter backed by ThemeCatalog (same single source of truth as PortfolioAi.Mcp.ThemeRegistry).
/// Can be swapped to an MCP stdio/HTTP client calling the exact same tool names without changing pipeline code.
/// </summary>
public sealed class InProcessThemeCatalogClient : IThemeCatalogClient
{
    public Task<IReadOnlyList<ThemeDefinition>> ListThemesAsync(CancellationToken ct = default) =>
        Task.FromResult(ThemeCatalog.Themes);

    public Task<ThemeDefinition?> GetThemeAsync(string themeId, CancellationToken ct = default) =>
        Task.FromResult(ThemeCatalog.GetById(themeId));

    public Task<ThemeValidationResult> ValidateSpecAsync(PortfolioSpec spec, CancellationToken ct = default) =>
        Task.FromResult(ThemeCatalog.ValidateSpec(spec));
}
