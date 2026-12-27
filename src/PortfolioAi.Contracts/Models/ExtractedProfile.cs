using System.Text.Json.Serialization;

namespace PortfolioAi.Contracts.Models;

/// <summary>
/// Draft structured profile extracted from a user's resume (before human gap-filling).
/// Nullable fields paired with Confidence scores enable deterministic missing-field detection.
/// Collection setters coalesce JSON null -> [] because smaller local LLMs often emit "projects": null.
/// </summary>
public sealed record ExtractedProfile
{
    private List<string> _skills = [];
    private List<ExperienceItem> _experience = [];
    private List<ProjectItem> _projects = [];
    private List<EducationItem> _education = [];
    private List<string> _certifications = [];

    public string? FullName { get; init; }
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double FullNameConfidence { get; init; }

    public string? Headline { get; init; }
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double HeadlineConfidence { get; init; }

    public string? Summary { get; init; }
    [JsonConverter(typeof(LenientDoubleConverter))]
    public double SummaryConfidence { get; init; }

    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Location { get; init; }
    public string? LinkedInUrl { get; init; }
    public string? GitHubUrl { get; init; }
    public string? WebsiteUrl { get; init; }

    public List<string> Skills { get => _skills; init => _skills = value ?? []; }
    public List<ExperienceItem> Experience { get => _experience; init => _experience = value ?? []; }
    public List<ProjectItem> Projects { get => _projects; init => _projects = value ?? []; }
    public List<EducationItem> Education { get => _education; init => _education = value ?? []; }
    public List<string> Certifications { get => _certifications; init => _certifications = value ?? []; }
}

public sealed record ExperienceItem
{
    private List<string> _highlights = [];

    public required string Company { get; init; }
    public required string Role { get; init; }
    public string? StartDate { get; init; }
    public string? EndDate { get; init; }
    public List<string> Highlights { get => _highlights; init => _highlights = value ?? []; }
}

public sealed record ProjectItem
{
    private List<string> _techStack = [];

    public required string Name { get; init; }
    public string? Description { get; init; }
    public List<string> TechStack { get => _techStack; init => _techStack = value ?? []; }
    public string? Url { get; init; }
    public string? Impact { get; init; }
}

public sealed record EducationItem
{
    public required string Institution { get; init; }
    public string? Degree { get; init; }
    public string? GraduationYear { get; init; }
}

/// <summary>
/// User-provided answers submitted via the Angular gap-filling form before build.
/// </summary>
public sealed record ProfileGapAnswers
{
    public string? FullName { get; init; }
    public string? Headline { get; init; }
    public string? Summary { get; init; }
    public string? Email { get; init; }
    public string? LinkedInUrl { get; init; }
    public string? GitHubUrl { get; init; }
    public string? Location { get; init; }
    public bool UseContactForm { get; init; }
    public bool ExposeEmailPublicly { get; init; }
    public List<string>? Skills { get; init; }
    public List<ProjectItem>? AdditionalProjects { get; init; }
    public List<ExperienceItem>? AdditionalExperience { get; init; }
    public string? ThemeId { get; init; }
}
