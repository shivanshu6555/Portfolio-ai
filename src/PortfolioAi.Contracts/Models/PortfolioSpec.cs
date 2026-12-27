namespace PortfolioAi.Contracts.Models;

/// <summary>
/// Minimal-token structured specification emitted by the LLM.
/// Consumed directly by pre-built Astro + Tailwind CSS theme components (zero HTML/CSS codegen).
/// Switching themes only changes ThemeId/ThemeTokens — zero LLM tokens spent.
/// </summary>
public sealed record PortfolioSpec
{
    private List<string> _sectionOrder = ["hero", "about", "skills", "experience", "projects", "contact"];
    private List<SkillGroup> _skillGroups = [];
    private List<ExperienceItem> _experience = [];
    private List<ProjectItem> _projects = [];
    private List<EducationItem> _education = [];
    private List<string> _certifications = [];

    public string SchemaVersion { get; init; } = "1.0";
    public required string ThemeId { get; init; }
    public string AccentToken { get; init; } = "default";
    public List<string> SectionOrder { get => _sectionOrder; init => _sectionOrder = value is { Count: > 0 } ? value : ["hero", "about", "skills", "experience", "projects", "contact"]; }

    public required HeroSection Hero { get; init; }
    public required AboutSection About { get; init; }
    public List<SkillGroup> SkillGroups { get => _skillGroups; init => _skillGroups = value ?? []; }
    public List<ExperienceItem> Experience { get => _experience; init => _experience = value ?? []; }
    public List<ProjectItem> Projects { get => _projects; init => _projects = value ?? []; }
    public List<EducationItem> Education { get => _education; init => _education = value ?? []; }
    public List<string> Certifications { get => _certifications; init => _certifications = value ?? []; }
    public required ContactSection Contact { get; init; }
    public required SeoMeta Seo { get; init; }
    public DesignOverrides? Design { get; init; }
}

/// <summary>
/// Safe, allowlisted minor design overrides controllable via natural-language quick edits.
/// Keeps LLM output strictly structured (zero raw CSS injection, ~20–50 tokens).
/// </summary>
public sealed record DesignOverrides
{
    public string Density { get; init; } = "default";      // "compact" | "default" | "spacious"
    public string Radius { get; init; } = "default";       // "sharp" | "default" | "rounded" | "pill"
    public string HeadingScale { get; init; } = "default"; // "compact" | "default" | "bold"
    public string FontStyle { get; init; } = "default";    // "default" | "sans" | "mono" | "serif"
    public string MaxWidth { get; init; } = "default";     // "narrow" | "default" | "wide"
}

public sealed record HeroSection
{
    public required string DisplayName { get; init; }
    public required string Headline { get; init; }
    public required string Tagline { get; init; }
    public string PrimaryCtaLabel { get; init; } = "View Projects";
    public string PrimaryCtaTarget { get; init; } = "#projects";
    public string? SecondaryCtaLabel { get; init; }
    public string? SecondaryCtaTarget { get; init; }
}

public sealed record AboutSection
{
    private List<string> _highlights = [];

    public required string Bio { get; init; }
    public string? Location { get; init; }
    public string? Availability { get; init; }
    public List<string> Highlights { get => _highlights; init => _highlights = value ?? []; }
}

public sealed record SkillGroup
{
    private List<string> _items = [];

    public required string Category { get; init; }
    public List<string> Items { get => _items; init => _items = value ?? []; }
}

public sealed record ContactSection
{
    public bool UseContactForm { get; init; } = true;
    public string? PublicEmail { get; init; }
    public string? LinkedInUrl { get; init; }
    public string? GitHubUrl { get; init; }
    public string? WebsiteUrl { get; init; }
}

public sealed record SeoMeta
{
    public required string Title { get; init; }
    public required string Description { get; init; }
}

/// <summary>
/// RFC 6902-inspired lightweight patch instruction for micro-edits (~120–300 tokens vs full regeneration).
/// </summary>
public sealed record SpecPatchOperation
{
    public required string Op { get; init; } // "replace" | "add" | "remove"
    public required string Path { get; init; } // e.g. "/hero/headline", "/sectionOrder"
    public object? Value { get; init; }
}
