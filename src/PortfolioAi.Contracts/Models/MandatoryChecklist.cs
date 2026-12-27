namespace PortfolioAi.Contracts.Models;

/// <summary>
/// Deterministic Tier-1 & Tier-2 gap detector.
/// Costs ZERO LLM tokens and guarantees mandatory portfolio fields exist before generation.
/// </summary>
public static class MandatoryChecklistEvaluator
{
    public const double MinimumConfidenceThreshold = 0.70;
    public const int MinimumSkillsRequired = 4;
    public const int MinimumSummaryLength = 50;

    public static ChecklistEvaluation Evaluate(
        ExtractedProfile profile,
        string? selectedThemeId,
        bool useContactForm = false)
    {
        var missing = new List<MissingFieldPrompt>();
        var recommended = new List<MissingFieldPrompt>();

        // --- Tier 1: Mandatory (Block Build) ---
        if (string.IsNullOrWhiteSpace(profile.FullName) || profile.FullNameConfidence < MinimumConfidenceThreshold)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "fullName",
                Label: "Display Name",
                Question: "What full name should appear at the top of your portfolio?",
                Tier: FieldTier.Mandatory,
                InputType: "text",
                CurrentValue: profile.FullName));
        }

        if (string.IsNullOrWhiteSpace(profile.Headline) ||
            profile.Headline.Length < 3 ||
            profile.HeadlineConfidence < MinimumConfidenceThreshold)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "headline",
                Label: "Role / Professional Headline",
                Question: "In one line, what role are you targeting? (e.g., Senior .NET & AI Engineer)",
                Tier: FieldTier.Mandatory,
                InputType: "text",
                CurrentValue: profile.Headline));
        }

        if (string.IsNullOrWhiteSpace(profile.Summary) ||
            profile.Summary.Trim().Length < MinimumSummaryLength ||
            profile.SummaryConfidence < MinimumConfidenceThreshold)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "summary",
                Label: "About / Bio Summary",
                Question: "Share 2–3 concise sentences about what you build and the impact you drive.",
                Tier: FieldTier.Mandatory,
                InputType: "textarea",
                CurrentValue: profile.Summary));
        }

        var hasContactMethod =
            useContactForm ||
            IsValidEmail(profile.Email) ||
            IsSafeHttpsUrl(profile.LinkedInUrl) ||
            IsSafeHttpsUrl(profile.WebsiteUrl);

        if (!hasContactMethod)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "contact",
                Label: "Contact Method",
                Question: "How should recruiters or clients reach you? Provide an email, LinkedIn URL, or enable the built-in contact form.",
                Tier: FieldTier.Mandatory,
                InputType: "contact",
                CurrentValue: null));
        }

        var distinctSkills = profile.Skills
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (distinctSkills.Count < MinimumSkillsRequired)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "skills",
                Label: "Core Skills (minimum 4)",
                Question: $"We found {distinctSkills.Count} skill(s). Add at least {MinimumSkillsRequired - distinctSkills.Count} more core technologies or strengths.",
                Tier: FieldTier.Mandatory,
                InputType: "tags",
                CurrentValue: string.Join(", ", distinctSkills)));
        }

        if (profile.Experience.Count == 0 && profile.Projects.Count == 0)
        {
            missing.Add(new MissingFieldPrompt(
                Field: "proofOfWork",
                Label: "Experience or Project",
                Question: "We couldn't find any work experience or projects. Add at least 1 role or project with your impact.",
                Tier: FieldTier.Mandatory,
                InputType: "project_or_experience",
                CurrentValue: null));
        }

        if (string.IsNullOrWhiteSpace(selectedThemeId))
        {
            missing.Add(new MissingFieldPrompt(
                Field: "themeId",
                Label: "Portfolio Theme",
                Question: "Choose a visual theme for your portfolio (e.g., minimal, tech-loaded, colorful, editorial).",
                Tier: FieldTier.Mandatory,
                InputType: "theme_picker",
                CurrentValue: null));
        }

        // --- Tier 2: Recommended (Non-blocking) ---
        if (!IsSafeHttpsUrl(profile.GitHubUrl))
        {
            recommended.Add(new MissingFieldPrompt(
                Field: "githubUrl",
                Label: "GitHub Profile",
                Question: "Add your GitHub URL so our MCP enrichment tool can ground your featured projects in real repositories.",
                Tier: FieldTier.Recommended,
                InputType: "url",
                CurrentValue: profile.GitHubUrl));
        }

        if (string.IsNullOrWhiteSpace(profile.Location))
        {
            recommended.Add(new MissingFieldPrompt(
                Field: "location",
                Label: "Location / Availability",
                Question: "Where are you based, and are you open to remote/hybrid opportunities?",
                Tier: FieldTier.Recommended,
                InputType: "text",
                CurrentValue: null));
        }

        if (profile.Projects.Count == 0)
        {
            recommended.Add(new MissingFieldPrompt(
                Field: "projects",
                Label: "Featured Projects",
                Question: "Adding 2–3 featured projects with live or repo links greatly strengthens engineering portfolios.",
                Tier: FieldTier.Recommended,
                InputType: "projects",
                CurrentValue: null));
        }

        return new ChecklistEvaluation(
            IsReadyToBuild: missing.Count == 0,
            MissingMandatoryFields: missing,
            RecommendedFields: recommended);
    }

    public static ExtractedProfile MergeAnswers(ExtractedProfile baseProfile, ProfileGapAnswers answers)
    {
        var mergedSkills = baseProfile.Skills
            .Concat(answers.Skills ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return baseProfile with
        {
            FullName = Coalesce(answers.FullName, baseProfile.FullName),
            FullNameConfidence = !string.IsNullOrWhiteSpace(answers.FullName) ? 1.0 : baseProfile.FullNameConfidence,
            Headline = Coalesce(answers.Headline, baseProfile.Headline),
            HeadlineConfidence = !string.IsNullOrWhiteSpace(answers.Headline) ? 1.0 : baseProfile.HeadlineConfidence,
            Summary = Coalesce(answers.Summary, baseProfile.Summary),
            SummaryConfidence = !string.IsNullOrWhiteSpace(answers.Summary) ? 1.0 : baseProfile.SummaryConfidence,
            Email = Coalesce(answers.Email, baseProfile.Email),
            LinkedInUrl = Coalesce(answers.LinkedInUrl, baseProfile.LinkedInUrl),
            GitHubUrl = Coalesce(answers.GitHubUrl, baseProfile.GitHubUrl),
            Location = Coalesce(answers.Location, baseProfile.Location),
            Skills = mergedSkills,
            Projects = baseProfile.Projects.Concat(answers.AdditionalProjects ?? []).ToList(),
            Experience = baseProfile.Experience.Concat(answers.AdditionalExperience ?? []).ToList()
        };
    }

    private static string? Coalesce(string? preferred, string? fallback) =>
        string.IsNullOrWhiteSpace(preferred) ? fallback : preferred.Trim();

    public static bool IsValidEmail(string? email) =>
        !string.IsNullOrWhiteSpace(email) &&
        System.Net.Mail.MailAddress.TryCreate(email.Trim(), out var parsed) &&
        parsed.Address == email.Trim();

    public static bool IsSafeHttpsUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

public enum FieldTier
{
    Mandatory,
    Recommended
}

public sealed record MissingFieldPrompt(
    string Field,
    string Label,
    string Question,
    FieldTier Tier,
    string InputType,
    string? CurrentValue);

public sealed record ChecklistEvaluation(
    bool IsReadyToBuild,
    List<MissingFieldPrompt> MissingMandatoryFields,
    List<MissingFieldPrompt> RecommendedFields);
