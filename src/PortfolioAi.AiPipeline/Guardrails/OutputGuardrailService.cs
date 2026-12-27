using System.Text.RegularExpressions;
using PortfolioAi.Contracts.Models;
using PortfolioAi.AiPipeline.Abstractions;

namespace PortfolioAi.AiPipeline.Guardrails;

/// <summary>
/// Post-generation output guardrail pipeline:
/// 1. Strips HTML/script markup from every string field (XSS defense)
/// 2. Enforces safe URL schemes (https/http only)
/// 3. Validates PortfolioSpec against MCP ThemeRegistry constraints
/// 4. Grounding verifier: ensures companies, projects, and degrees exist in trusted source data
/// </summary>
public sealed partial class OutputGuardrailService(IThemeCatalogClient themeCatalog)
{
    public async Task<OutputGuardrailResult> ValidateAndSanitizeAsync(
        PortfolioSpec spec,
        ExtractedProfile trustedProfile,
        string sanitizedResumeText,
        bool exposeEmailPublicly,
        CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var violations = new List<string>();

        // 1. Sanitize text fields (strip HTML/JS) & safe URLs
        var cleanSpec = spec with
        {
            Hero = spec.Hero with
            {
                DisplayName = StripHtml(spec.Hero.DisplayName),
                Headline = StripHtml(spec.Hero.Headline),
                Tagline = StripHtml(spec.Hero.Tagline),
                PrimaryCtaLabel = StripHtml(spec.Hero.PrimaryCtaLabel),
                PrimaryCtaTarget = SanitizeLinkOrAnchor(spec.Hero.PrimaryCtaTarget, "#projects", warnings),
                SecondaryCtaLabel = spec.Hero.SecondaryCtaLabel is null ? null : StripHtml(spec.Hero.SecondaryCtaLabel),
                SecondaryCtaTarget = spec.Hero.SecondaryCtaTarget is null ? null : SanitizeLinkOrAnchor(spec.Hero.SecondaryCtaTarget, "#contact", warnings)
            },
            About = spec.About with
            {
                Bio = StripHtml(spec.About.Bio),
                Location = spec.About.Location is null ? null : StripHtml(spec.About.Location),
                Availability = spec.About.Availability is null ? null : StripHtml(spec.About.Availability),
                Highlights = spec.About.Highlights.Select(StripHtml).Where(s => s.Length > 0).ToList()
            },
            Experience = spec.Experience.Select(e => e with
            {
                Company = StripHtml(e.Company),
                Role = StripHtml(e.Role),
                Highlights = e.Highlights.Select(StripHtml).Where(s => s.Length > 0).ToList()
            }).ToList(),
            Projects = spec.Projects.Select(p => p with
            {
                Name = StripHtml(p.Name),
                Description = p.Description is null ? null : StripHtml(p.Description),
                Impact = p.Impact is null ? null : StripHtml(p.Impact),
                Url = SanitizeOptionalUrl(p.Url, warnings)
            }).ToList(),
            Contact = spec.Contact with
            {
                PublicEmail = exposeEmailPublicly && MandatoryChecklistEvaluator.IsValidEmail(spec.Contact.PublicEmail)
                    ? spec.Contact.PublicEmail!.Trim()
                    : null,
                LinkedInUrl = SanitizeOptionalUrl(spec.Contact.LinkedInUrl, warnings),
                GitHubUrl = SanitizeOptionalUrl(spec.Contact.GitHubUrl, warnings),
                WebsiteUrl = SanitizeOptionalUrl(spec.Contact.WebsiteUrl, warnings)
            },
            Seo = spec.Seo with
            {
                Title = StripHtml(spec.Seo.Title),
                Description = StripHtml(spec.Seo.Description)
            }
        };

        // 2. Validate against MCP ThemeRegistry constraints
        var themeValidation = await themeCatalog.ValidateSpecAsync(cleanSpec, ct);
        if (!themeValidation.IsValid)
        {
            violations.AddRange(themeValidation.Violations);
        }

        // 3. Grounding / anti-hallucination check against source resume + confirmed profile
        var groundingCorpus = BuildGroundingCorpus(trustedProfile, sanitizedResumeText);
        var verified = new List<string>();
        var unsupported = new List<string>();

        foreach (var exp in cleanSpec.Experience)
        {
            if (IsGrounded(exp.Company, groundingCorpus))
                verified.Add($"company:{exp.Company}");
            else
                unsupported.Add($"Unverified company name: '{exp.Company}'");
        }

        foreach (var project in cleanSpec.Projects)
        {
            if (IsGrounded(project.Name, groundingCorpus))
                verified.Add($"project:{project.Name}");
            else
                unsupported.Add($"Unverified project name: '{project.Name}'");
        }

        foreach (var skill in cleanSpec.SkillGroups.SelectMany(g => g.Items))
        {
            if (IsGrounded(skill, groundingCorpus))
                verified.Add($"skill:{skill}");
            else
                unsupported.Add($"Unverified skill: '{skill}'");
        }

        var grounding = new GroundingReport
        {
            IsGrounded = unsupported.Count == 0,
            VerifiedEntities = verified.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            UnsupportedClaims = unsupported.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            SanitizedWarnings = warnings
        };

        return new OutputGuardrailResult
        {
            Approved = violations.Count == 0 && grounding.IsGrounded,
            SanitizedSpec = cleanSpec,
            Grounding = grounding,
            Violations = violations
        };
    }

    private static string BuildGroundingCorpus(ExtractedProfile profile, string sanitizedResumeText)
    {
        var parts = new List<string>
        {
            sanitizedResumeText,
            profile.FullName ?? string.Empty,
            profile.Headline ?? string.Empty,
            profile.Summary ?? string.Empty,
            string.Join(" ", profile.Skills),
            string.Join(" ", profile.Experience.Select(e => $"{e.Company} {e.Role} {string.Join(" ", e.Highlights)}")),
            string.Join(" ", profile.Projects.Select(p => $"{p.Name} {p.Description} {string.Join(" ", p.TechStack)}")),
            string.Join(" ", profile.Education.Select(e => $"{e.Institution} {e.Degree}")),
            string.Join(" ", profile.Certifications)
        };
        return string.Join(" \n ", parts).ToLowerInvariant();
    }

    private static bool IsGrounded(string entity, string lowercaseCorpus)
    {
        var normalized = entity.Trim().ToLowerInvariant();
        if (normalized.Length < 2) return true;
        if (lowercaseCorpus.Contains(normalized, StringComparison.Ordinal)) return true;

        // Allow partial token match for multi-word names like "Azure AI Search" when key terms appear
        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length >= 3)
            .ToList();
        return tokens.Count >= 2 && tokens.All(t => lowercaseCorpus.Contains(t, StringComparison.Ordinal));
    }

    private static string StripHtml(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var withoutTags = HtmlTagRegex().Replace(input, string.Empty);
        return withoutTags.Replace("javascript:", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
    }

    private static string SanitizeLinkOrAnchor(string target, string fallback, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(target)) return fallback;
        var trimmed = target.Trim();
        if (trimmed.StartsWith('#') && !trimmed.Contains('<')) return trimmed;
        if (MandatoryChecklistEvaluator.IsSafeHttpsUrl(trimmed)) return trimmed;

        warnings.Add($"Replaced unsafe CTA target '{trimmed}' with '{fallback}'.");
        return fallback;
    }

    private static string? SanitizeOptionalUrl(string? url, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var trimmed = url.Trim();
        if (MandatoryChecklistEvaluator.IsSafeHttpsUrl(trimmed)) return trimmed;

        warnings.Add($"Stripped unsafe URL '{trimmed}'.");
        return null;
    }

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}
