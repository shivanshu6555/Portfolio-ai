namespace PortfolioAi.Contracts.Models;

public sealed record InputGuardrailResult
{
    public required bool Allowed { get; init; }
    public string? BlockReason { get; init; }
    public required string SanitizedText { get; init; }
    public double PromptInjectionRiskScore { get; init; }
    public bool IsLikelyResume { get; init; } = true;
    public double ResumeConfidenceScore { get; init; } = 1.0;
    public string DetectedDocumentType { get; init; } = "resume"; // "resume" | "invoice" | "contract" | "recipe" | "non_resume" | "empty"
    public string? WarningMessage { get; init; }
    public string? Suggestion { get; init; }
    public List<string> Flags { get; init; } = [];
    public int MaskedPiiCount { get; init; }
}

public sealed record GroundingReport
{
    public required bool IsGrounded { get; init; }
    public List<string> VerifiedEntities { get; init; } = [];
    public List<string> UnsupportedClaims { get; init; } = [];
    public List<string> SanitizedWarnings { get; init; } = [];
}

public sealed record OutputGuardrailResult
{
    public required bool Approved { get; init; }
    public required PortfolioSpec SanitizedSpec { get; init; }
    public required GroundingReport Grounding { get; init; }
    public List<string> Violations { get; init; } = [];
}

public sealed record PipelineSessionState
{
    public required Guid PortfolioId { get; init; }
    public required string UserId { get; init; }
    public required string Status { get; init; } // "needs_info" | "ready" | "generated" | "blocked"
    public string? SelectedThemeId { get; init; }
    public string SanitizedResumeText { get; init; } = string.Empty;
    public ExtractedProfile Profile { get; init; } = new();
    public ChecklistEvaluation Checklist { get; init; } = new(false, [], []);
    public InputGuardrailResult? InputGuardrail { get; init; }
    public PortfolioSpec? ActiveSpec { get; init; }
    public GroundingReport? GroundingReport { get; init; }
    public int VersionNo { get; init; }
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record LlmUsageRecord(
    Guid Id,
    string UserId,
    Guid PortfolioId,
    string Operation,
    string ModelName,
    int PromptTokens,
    int CompletionTokens,
    decimal EstimatedCostUsd,
    long LatencyMs,
    DateTimeOffset CreatedAt);
