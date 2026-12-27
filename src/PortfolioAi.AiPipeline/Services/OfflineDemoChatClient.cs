using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Services;

/// <summary>
/// Deterministic local demo IChatClient used ONLY when Ai:Provider = "OfflineDemo".
/// Lets developers smoke-test the entire Guardrails -> Extract -> GapCheck -> RAG -> Generate -> Patch
/// pipeline immediately without needing Ollama running yet.
/// </summary>
public sealed partial class OfflineDemoChatClient : IChatClient
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public ChatClientMetadata Metadata { get; } = new("offline-demo", null, "offline-deterministic-v1");

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var allMessages = messages.ToList();
        var systemText = string.Join("\n", allMessages.Where(m => m.Role == ChatRole.System).Select(m => m.Text));
        var userText = string.Join("\n", allMessages.Where(m => m.Role == ChatRole.User).Select(m => m.Text));

        string json;
        if (systemText.Contains("strict resume parser", StringComparison.OrdinalIgnoreCase))
        {
            json = ExtractProfileHeuristically(userText);
        }
        else if (systemText.Contains("RFC 6902-style patch", StringComparison.OrdinalIgnoreCase))
        {
            json = BuildSamplePatch(userText);
        }
        else
        {
            json = BuildSamplePortfolioSpec(userText);
        }

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
        {
            ModelId = "offline-deterministic-v1",
            Usage = new UsageDetails
            {
                InputTokenCount = Math.Max(10, (systemText.Length + userText.Length) / 4),
                OutputTokenCount = Math.Max(10, json.Length / 4)
            }
        };

        return Task.FromResult(response);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming is not implemented in OfflineDemoChatClient.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }

    private static string ExtractProfileHeuristically(string prompt)
    {
        var resume = ExtractTag(prompt, "resume_data");
        var lines = resume.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var name = lines.FirstOrDefault(l => l.Length is >= 3 and <= 50 && !l.Contains('@') && !l.Contains("http"));
        var emailMatch = EmailRegex().Match(resume);
        var githubMatch = GitHubRegex().Match(resume);
        var linkedInMatch = LinkedInRegex().Match(resume);

        var knownSkills = new[] { ".NET", "C#", "Angular", "TypeScript", "Azure", "PostgreSQL", "Docker", "SQL", "RAG", "MCP", "LLM", "Semantic Kernel", "Redis", "Kubernetes", "Tailwind", "Astro" };
        var skills = knownSkills.Where(s => resume.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();

        var hasHeadline = lines.Length > 1 && lines[1].Length is >= 6 and <= 90 && !lines[1].Contains('@');
        var headline = hasHeadline ? lines[1] : null;

        var summaryLine = lines.FirstOrDefault(l => l.Length >= 55 && l.Contains('.'));

        var experience = new List<ExperienceItem>();
        var expMatch = Regex.Match(resume, @"(?i)(?:experience|work)[:\s]+([^\n]+)");
        if (expMatch.Success && expMatch.Groups[1].Value.Contains("at ", StringComparison.OrdinalIgnoreCase))
        {
            var parts = expMatch.Groups[1].Value.Split(" at ", 2, StringSplitOptions.TrimEntries);
            experience.Add(new ExperienceItem
            {
                Role = parts[0],
                Company = parts[1].Split('|', ',')[0].Trim(),
                Highlights = [expMatch.Groups[1].Value]
            });
        }

        var profile = new ExtractedProfile
        {
            FullName = name,
            FullNameConfidence = name is not null ? 0.90 : 0.0,
            Headline = headline,
            HeadlineConfidence = headline is not null ? 0.85 : 0.0,
            Summary = summaryLine,
            SummaryConfidence = summaryLine is not null ? 0.82 : 0.0,
            Email = emailMatch.Success ? emailMatch.Value : null,
            GitHubUrl = githubMatch.Success ? githubMatch.Value : null,
            LinkedInUrl = linkedInMatch.Success ? linkedInMatch.Value : null,
            Skills = skills,
            Experience = experience
        };

        return JsonSerializer.Serialize(profile, JsonOpts);
    }

    private static string BuildSamplePortfolioSpec(string prompt)
    {
        var profileJson = ExtractTag(prompt, "verified_profile");
        var constraintsJson = ExtractTag(prompt, "theme_constraints");

        var profile = JsonSerializer.Deserialize<ExtractedProfile>(profileJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new ExtractedProfile();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(constraintsJson) ? "{\"themeId\":\"tech-loaded\"}" : constraintsJson);
        var themeId = doc.RootElement.TryGetProperty("themeId", out var t) ? t.GetString() ?? "tech-loaded" : "tech-loaded";
        var exposeEmail = prompt.Contains("Include publicEmail", StringComparison.OrdinalIgnoreCase);

        var name = profile.FullName ?? "Portfolio Owner";
        var headline = profile.Headline ?? "Software Engineer";
        var bio = profile.Summary ?? "Software engineer focused on reliable, scalable systems.";

        var spec = new PortfolioSpec
        {
            ThemeId = themeId,
            AccentToken = "default",
            SectionOrder = themeId == "minimal"
                ? ["hero", "about", "experience", "projects", "skills", "contact"]
                : ["hero", "about", "skills", "projects", "experience", "contact"],
            Hero = new HeroSection
            {
                DisplayName = name,
                Headline = Truncate(headline, 85),
                Tagline = Truncate(bio, 125),
                PrimaryCtaLabel = "Explore Work",
                PrimaryCtaTarget = "#projects",
                SecondaryCtaLabel = "Get in Touch",
                SecondaryCtaTarget = "#contact"
            },
            About = new AboutSection
            {
                Bio = Truncate(bio, 440),
                Location = profile.Location,
                Availability = "Open to interesting engineering challenges",
                Highlights = profile.Skills.Take(3).Select(s => $"Production experience with {s}").ToList()
            },
            SkillGroups =
            [
                new SkillGroup { Category = "Core Technologies", Items = profile.Skills.Take(12).ToList() }
            ],
            Experience = profile.Experience,
            Projects = profile.Projects,
            Education = profile.Education,
            Certifications = profile.Certifications,
            Contact = new ContactSection
            {
                UseContactForm = prompt.Contains("useContactForm=True", StringComparison.OrdinalIgnoreCase),
                PublicEmail = exposeEmail ? profile.Email : null,
                LinkedInUrl = profile.LinkedInUrl,
                GitHubUrl = profile.GitHubUrl,
                WebsiteUrl = profile.WebsiteUrl
            },
            Seo = new SeoMeta
            {
                Title = $"{name} — {Truncate(headline, 50)}",
                Description = Truncate(bio, 155)
            }
        };

        return JsonSerializer.Serialize(spec, JsonOpts);
    }

    private static string BuildSamplePatch(string prompt)
    {
        var req = ExtractTag(prompt, "user_edit_request").Trim();
        var lower = req.ToLowerInvariant();
        var ops = new List<SpecPatchOperation>();

        if (lower.Contains("compact") || lower.Contains("tighter"))
            ops.Add(new() { Op = "replace", Path = "/design/density", Value = "compact" });
        else if (lower.Contains("spacious") || lower.Contains("airy") || lower.Contains("more space"))
            ops.Add(new() { Op = "replace", Path = "/design/density", Value = "spacious" });

        if (lower.Contains("sharp"))
            ops.Add(new() { Op = "replace", Path = "/design/radius", Value = "sharp" });
        else if (lower.Contains("pill"))
            ops.Add(new() { Op = "replace", Path = "/design/radius", Value = "pill" });
        else if (lower.Contains("round"))
            ops.Add(new() { Op = "replace", Path = "/design/radius", Value = "rounded" });

        if (lower.Contains("mono"))
            ops.Add(new() { Op = "replace", Path = "/design/fontStyle", Value = "mono" });
        else if (lower.Contains("serif"))
            ops.Add(new() { Op = "replace", Path = "/design/fontStyle", Value = "serif" });
        else if (lower.Contains("sans"))
            ops.Add(new() { Op = "replace", Path = "/design/fontStyle", Value = "sans" });

        if (lower.Contains("bold heading") || lower.Contains("bigger heading") || lower.Contains("larger heading"))
            ops.Add(new() { Op = "replace", Path = "/design/headingScale", Value = "bold" });
        else if (lower.Contains("smaller heading"))
            ops.Add(new() { Op = "replace", Path = "/design/headingScale", Value = "compact" });

        if (lower.Contains("wider") || lower.Contains("wide layout"))
            ops.Add(new() { Op = "replace", Path = "/design/maxWidth", Value = "wide" });
        else if (lower.Contains("narrow"))
            ops.Add(new() { Op = "replace", Path = "/design/maxWidth", Value = "narrow" });

        if (ops.Count == 0)
        {
            if (lower.StartsWith("bio:") || lower.Contains("about"))
                ops.Add(new() { Op = "replace", Path = "/about/bio", Value = Truncate(req, 440) });
            else
                ops.Add(new() { Op = "replace", Path = "/hero/headline", Value = Truncate(req, 85) });
        }

        return JsonSerializer.Serialize(ops, JsonOpts);
    }

    private static string ExtractTag(string input, string tag)
    {
        var startToken = $"<{tag}>";
        var endToken = $"</{tag}>";
        var start = input.IndexOf(startToken, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return input;
        start += startToken.Length;
        var end = input.IndexOf(endToken, start, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? input[start..].Trim() : input[start..end].Trim();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";

    [GeneratedRegex(@"[\w\.-]+@[\w\.-]+\.\w+")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"https?://(?:www\.)?github\.com/[\w-]+", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubRegex();

    [GeneratedRegex(@"https?://(?:www\.)?linkedin\.com/in/[\w-]+", RegexOptions.IgnoreCase)]
    private static partial Regex LinkedInRegex();
}
