namespace PortfolioAi.Contracts.Models;

public sealed record ThemeDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string RequiredTier { get; init; } // "free" | "pro"
    public List<string> AllowedSections { get; init; } = [];
    public Dictionary<string, int> MaxCharLimits { get; init; } = new();
    public Dictionary<string, string> DefaultDesignTokens { get; init; } = new();
    public List<string> BestForRoles { get; init; } = [];
    public List<string> AccentOptions { get; init; } = [];
}

public sealed record ThemeValidationResult(
    bool IsValid,
    List<string> Violations);
