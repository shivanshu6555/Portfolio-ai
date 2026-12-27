using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Mcp.ThemeRegistry.Data;

/// <summary>
/// Single source of truth for Astro + Tailwind theme definitions, design tokens, and section constraints.
/// Exposed via MCP so both the internal .NET AI orchestrator and external MCP clients stay grounded.
/// </summary>
public static class ThemeCatalog
{
    public static readonly IReadOnlyList<ThemeDefinition> Themes =
    [
        new ThemeDefinition
        {
            Id = "minimal",
            Name = "Minimal",
            Description = "Clean Swiss-inspired layout with generous whitespace, crisp typography, and zero clutter.",
            RequiredTier = "free",
            AllowedSections = ["hero", "about", "experience", "projects", "skills", "education", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 90,
                ["tagline"] = 140,
                ["bio"] = 480,
                ["projectDescription"] = 220
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#FAFAFA",
                ["surface"] = "#FFFFFF",
                ["text"] = "#111827",
                ["accent"] = "#0F172A",
                ["fontHeading"] = "Inter",
                ["fontBody"] = "Inter",
                ["radius"] = "0.5rem"
            },
            BestForRoles = ["Senior Engineer", "Architect", "Product Manager", "Consultant"],
            AccentOptions = ["slate", "emerald", "indigo", "amber"]
        },
        new ThemeDefinition
        {
            Id = "tech-loaded",
            Name = "Tech-Loaded",
            Description = "Dark developer-first layout with monospace accents, terminal badges, metrics bar, and architecture cards.",
            RequiredTier = "free",
            AllowedSections = ["hero", "about", "skills", "projects", "experience", "certifications", "education", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 100,
                ["tagline"] = 160,
                ["bio"] = 560,
                ["projectDescription"] = 280
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#0B1120",
                ["surface"] = "#111827",
                ["text"] = "#E2E8F0",
                ["accent"] = "#38BDF8",
                ["fontHeading"] = "JetBrains Mono",
                ["fontBody"] = "Inter",
                ["radius"] = "0.75rem"
            },
            BestForRoles = ["Full-Stack Developer", "AI / FDE Engineer", "DevOps", "Backend Engineer"],
            AccentOptions = ["cyan", "violet", "lime", "rose"]
        },
        new ThemeDefinition
        {
            Id = "colorful",
            Name = "Colorful",
            Description = "Vibrant modern bento-grid aesthetic with bold gradients, playful pills, and high-contrast cards.",
            RequiredTier = "pro",
            AllowedSections = ["hero", "about", "projects", "skills", "experience", "education", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 85,
                ["tagline"] = 130,
                ["bio"] = 450,
                ["projectDescription"] = 200
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#FFFBEB",
                ["surface"] = "#FFFFFF",
                ["text"] = "#1E1B4B",
                ["accent"] = "#EC4899",
                ["fontHeading"] = "Plus Jakarta Sans",
                ["fontBody"] = "Inter",
                ["radius"] = "1.25rem"
            },
            BestForRoles = ["Frontend Engineer", "Designer", "Indie Hacker", "Developer Advocate"],
            AccentOptions = ["sunset", "ocean", "berry", "mango"]
        },
        new ThemeDefinition
        {
            Id = "editorial",
            Name = "Editorial",
            Description = "Magazine-style storytelling theme with serif headlines and structured case-study rhythm.",
            RequiredTier = "pro",
            AllowedSections = ["hero", "about", "experience", "projects", "education", "certifications", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 95,
                ["tagline"] = 150,
                ["bio"] = 600,
                ["projectDescription"] = 320
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#F7F4EF",
                ["surface"] = "#FFFFFF",
                ["text"] = "#1F2937",
                ["accent"] = "#B45309",
                ["fontHeading"] = "Playfair Display",
                ["fontBody"] = "Source Sans 3",
                ["radius"] = "0.25rem"
            },
            BestForRoles = ["Engineering Leader", "Tech Writer", "Researcher", "FDE Lead"],
            AccentOptions = ["terracotta", "forest", "navy", "charcoal"]
        },
        new ThemeDefinition
        {
            Id = "midnight-glass",
            Name = "Midnight Glass",
            Description = "Deep obsidian dark canvas with frosted glass cards, soft aurora glows, and refined modern typography.",
            RequiredTier = "free",
            AllowedSections = ["hero", "about", "skills", "projects", "experience", "certifications", "education", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 95,
                ["tagline"] = 150,
                ["bio"] = 520,
                ["projectDescription"] = 260
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#050816",
                ["surface"] = "rgba(15, 23, 42, 0.65)",
                ["text"] = "#F1F5F9",
                ["accent"] = "#818CF8",
                ["fontHeading"] = "Inter",
                ["fontBody"] = "Inter",
                ["radius"] = "1rem"
            },
            BestForRoles = ["Product Engineer", "Full-Stack Developer", "AI Engineer", "Designer"],
            AccentOptions = ["aurora", "emerald", "amber", "fuchsia"]
        },
        new ThemeDefinition
        {
            Id = "obsidian-neon",
            Name = "Obsidian Neon",
            Description = "High-contrast pitch-black showcase with crisp geometric grid, sharp neon highlights, and oversized numbered cards.",
            RequiredTier = "pro",
            AllowedSections = ["hero", "about", "projects", "skills", "experience", "certifications", "education", "contact"],
            MaxCharLimits = new()
            {
                ["headline"] = 90,
                ["tagline"] = 145,
                ["bio"] = 500,
                ["projectDescription"] = 240
            },
            DefaultDesignTokens = new()
            {
                ["bg"] = "#030305",
                ["surface"] = "#0A0A0F",
                ["text"] = "#F8FAFC",
                ["accent"] = "#00F5D4",
                ["fontHeading"] = "Space Grotesk",
                ["fontBody"] = "Inter",
                ["radius"] = "0.5rem"
            },
            BestForRoles = ["Creative Developer", "AI Architect", "Startup Founder", "Systems Engineer"],
            AccentOptions = ["electric", "pulse", "acid", "cobalt"]
        }
    ];

    public static ThemeDefinition? GetById(string themeId) =>
        Themes.FirstOrDefault(t => string.Equals(t.Id, themeId.Trim(), StringComparison.OrdinalIgnoreCase));

    public static ThemeValidationResult ValidateSpec(PortfolioSpec spec)
    {
        var theme = GetById(spec.ThemeId);
        if (theme is null)
        {
            return new ThemeValidationResult(false, [$"Unknown themeId '{spec.ThemeId}'. Valid: {string.Join(", ", Themes.Select(t => t.Id))}."]);
        }

        var violations = new List<string>();

        foreach (var section in spec.SectionOrder)
        {
            if (!theme.AllowedSections.Contains(section, StringComparer.OrdinalIgnoreCase))
            {
                violations.Add($"Section '{section}' is not allowed in theme '{theme.Id}'.");
            }
        }

        CheckMaxLen("headline", spec.Hero.Headline, theme.MaxCharLimits, violations);
        CheckMaxLen("tagline", spec.Hero.Tagline, theme.MaxCharLimits, violations);
        CheckMaxLen("bio", spec.About.Bio, theme.MaxCharLimits, violations);

        foreach (var project in spec.Projects)
        {
            if (project.Description is not null)
            {
                CheckMaxLen("projectDescription", project.Description, theme.MaxCharLimits, violations, project.Name);
            }
        }

        if (spec.AccentToken != "default" && !theme.AccentOptions.Contains(spec.AccentToken, StringComparer.OrdinalIgnoreCase))
        {
            violations.Add($"Accent '{spec.AccentToken}' is not supported by theme '{theme.Id}'. Allowed: {string.Join(", ", theme.AccentOptions)}.");
        }

        return new ThemeValidationResult(violations.Count == 0, violations);
    }

    private static void CheckMaxLen(
        string key,
        string value,
        Dictionary<string, int> limits,
        List<string> violations,
        string? context = null)
    {
        if (limits.TryGetValue(key, out var max) && value.Length > max)
        {
            var label = context is null ? key : $"{key} ({context})";
            violations.Add($"{label} length {value.Length} exceeds theme limit {max}.");
        }
    }
}
