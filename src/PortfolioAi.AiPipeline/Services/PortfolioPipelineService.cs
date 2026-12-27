using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.AiPipeline.Guardrails;
using PortfolioAi.AiPipeline.Prompts;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Services;

/// <summary>
/// Orchestrates the complete minimal-token AI portfolio pipeline:
/// 1. Input guardrails (injection firewall + PII redaction)
/// 2. Structured profile extraction (small LLM)
/// 3. Deterministic Mandatory Checklist gap detection (0 LLM tokens)
/// 4. User gap confirmation (human-in-the-loop)
/// 5. Entitlement / quota check (day-1 billing hook)
/// 6. RAG blueprint lookup (compact design/tone chunks, NOT raw HTML)
/// 7. Minimal-token PortfolioSpec JSON generation + Output guardrails/grounding check
/// 8. Zero-token theme switching & low-token RFC 6902 patch micro-edits
/// </summary>
public sealed class PortfolioPipelineService(
    IChatClient chatClient,
    LlmCallContext callContext,
    InputGuardrailService inputGuardrails,
    OutputGuardrailService outputGuardrails,
    IRagBlueprintStore ragStore,
    IThemeCatalogClient themeCatalog,
    IEntitlementService entitlements,
    IPipelineSessionStore sessionStore,
    ILogger<PortfolioPipelineService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task<PipelineSessionState> IngestResumeAsync(
        string userId,
        string rawResumeText,
        string? themeId,
        bool useContactForm = false,
        CancellationToken ct = default)
    {
        var portfolioId = Guid.NewGuid();
        var inputCheck = inputGuardrails.InspectAndSanitize(rawResumeText);

        if (!inputCheck.Allowed)
        {
            var status = !inputCheck.IsLikelyResume ? "not_resume" : "blocked";
            var rejected = new PipelineSessionState
            {
                PortfolioId = portfolioId,
                UserId = userId,
                Status = status,
                SelectedThemeId = themeId,
                InputGuardrail = inputCheck
            };
            await sessionStore.SaveAsync(rejected, ct);
            logger.LogWarning("Portfolio {PortfolioId} rejected ({Status}) by input guardrail: {Reason}", portfolioId, status, inputCheck.BlockReason);
            return rejected;
        }

        // Structured extraction via configured IChatClient (automatically metered!)
        callContext.UserId = userId;
        callContext.PortfolioId = portfolioId;
        callContext.Operation = "extract_profile";

        var jsonOptions = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
        var extractResponse = await chatClient.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, PromptTemplates.ExtractProfileSystemPrompt),
            new ChatMessage(ChatRole.User, PromptTemplates.BuildExtractProfileUserPrompt(inputCheck.SanitizedText))
        ], jsonOptions, cancellationToken: ct);

        var (profile, extractErr) = TryParseOrNormalizeProfile(extractResponse.Text);
        if (profile is null)
        {
            logger.LogWarning("Profile extraction JSON parse failed ({Error}). Running 1 auto-repair retry. Raw preview: {Preview}",
                extractErr, TruncateForLog(extractResponse.Text));

            callContext.Operation = "repair_extract_json";
            var repairResponse = await chatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, PromptTemplates.ExtractProfileSystemPrompt),
                new ChatMessage(ChatRole.User, PromptTemplates.BuildExtractProfileUserPrompt(inputCheck.SanitizedText))
            ], jsonOptions, cancellationToken: ct);

            (profile, extractErr) = TryParseOrNormalizeProfile(repairResponse.Text);
            if (profile is null)
            {
                logger.LogError("Profile extraction retry failed ({Error}). Raw preview: {Preview}",
                    extractErr, TruncateForLog(repairResponse.Text));
                profile = new ExtractedProfile();
            }
        }

        // Deterministic Tier-1 & Tier-2 gap check (ZERO LLM tokens!)
        var checklist = MandatoryChecklistEvaluator.Evaluate(profile, themeId, useContactForm);

        var session = new PipelineSessionState
        {
            PortfolioId = portfolioId,
            UserId = userId,
            Status = checklist.IsReadyToBuild ? "ready" : "needs_info",
            SelectedThemeId = themeId,
            SanitizedResumeText = inputCheck.SanitizedText,
            Profile = profile,
            Checklist = checklist,
            InputGuardrail = inputCheck
        };

        await sessionStore.SaveAsync(session, ct);
        return session;
    }

    public async Task<PipelineSessionState> ConfirmGapsAsync(
        Guid portfolioId,
        ProfileGapAnswers answers,
        CancellationToken ct = default)
    {
        var session = await sessionStore.GetAsync(portfolioId, ct)
            ?? throw new KeyNotFoundException($"Portfolio session '{portfolioId}' not found.");

        var mergedProfile = MandatoryChecklistEvaluator.MergeAnswers(session.Profile, answers);
        var chosenTheme = string.IsNullOrWhiteSpace(answers.ThemeId) ? session.SelectedThemeId : answers.ThemeId.Trim();
        var checklist = MandatoryChecklistEvaluator.Evaluate(mergedProfile, chosenTheme, answers.UseContactForm);

        var updated = session with
        {
            Profile = mergedProfile,
            SelectedThemeId = chosenTheme,
            Checklist = checklist,
            Status = checklist.IsReadyToBuild ? "ready" : "needs_info"
        };

        await sessionStore.SaveAsync(updated, ct);
        return updated;
    }

    public async Task<(PipelineSessionState Session, OutputGuardrailResult Guardrail, IReadOnlyList<RagBlueprintChunk> RagChunks)> GenerateSpecAsync(
        Guid portfolioId,
        bool useContactForm = true,
        bool exposeEmailPublicly = false,
        CancellationToken ct = default,
        string? overrideUserId = null)
    {
        var session = await sessionStore.GetAsync(portfolioId, ct)
            ?? throw new KeyNotFoundException($"Portfolio session '{portfolioId}' not found.");

        if (!string.IsNullOrWhiteSpace(overrideUserId))
        {
            session = session with { UserId = overrideUserId.Trim() };
        }

        if (session.Status == "blocked")
        {
            throw new InvalidOperationException("Cannot generate portfolio from a session blocked by input guardrails.");
        }

        // 1. Re-verify mandatory checklist (never trust client blindly)
        var checklist = MandatoryChecklistEvaluator.Evaluate(session.Profile, session.SelectedThemeId, useContactForm);
        if (!checklist.IsReadyToBuild)
        {
            throw new InvalidOperationException($"Missing mandatory fields: {string.Join(", ", checklist.MissingMandatoryFields.Select(m => m.Field))}");
        }

        // 2. Lookup theme via MCP ThemeRegistry contract
        var theme = await themeCatalog.GetThemeAsync(session.SelectedThemeId!, ct)
            ?? throw new InvalidOperationException($"Unknown theme '{session.SelectedThemeId}'.");

        // 3. Enforce Day-1 Entitlements & monthly quota
        var themeAccess = await entitlements.CheckThemeAccessAsync(session.UserId, theme, ct);
        if (!themeAccess.Allowed)
        {
            throw new InvalidOperationException(themeAccess.Reason);
        }

        var quota = await entitlements.CheckMonthlyBuildQuotaAsync(session.UserId, ct);
        if (!quota.Allowed)
        {
            throw new InvalidOperationException(quota.Reason);
        }

        // 4. RAG Blueprint Lookup (compact design/tone chunks)
        var ragQuery = $"{session.Profile.Headline} {string.Join(" ", session.Profile.Skills.Take(6))}";
        var ragChunks = await ragStore.SearchAsync(ragQuery, theme.Id, session.Profile.Headline, topK: 3, ct);

        // 5. Generate compact PortfolioSpec JSON (minimum LLM tokens!)
        callContext.UserId = session.UserId;
        callContext.PortfolioId = session.PortfolioId;
        callContext.Operation = "generate_spec";

        var userPrompt = PromptTemplates.BuildGenerateSpecUserPrompt(
            session.Profile,
            theme,
            ragChunks.Select(c => c.Content).ToList(),
            useContactForm,
            exposeEmailPublicly);

        var genOptions = new ChatOptions { ResponseFormat = ChatResponseFormat.Json };
        var genResponse = await chatClient.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, PromptTemplates.GenerateSpecSystemPrompt),
            new ChatMessage(ChatRole.User, userPrompt)
        ], genOptions, cancellationToken: ct);

        var (spec, parseErr) = TryParseOrNormalizeSpec(
            genResponse.Text,
            session.Profile,
            theme,
            useContactForm,
            exposeEmailPublicly);

        // One bounded auto-repair retry when smaller local models emit slightly malformed JSON
        if (spec is null)
        {
            logger.LogWarning(
                "Initial PortfolioSpec JSON parse failed for {PortfolioId} ({Error}). Running 1 auto-repair retry. Raw preview: {Preview}",
                portfolioId, parseErr, TruncateForLog(genResponse.Text));

            callContext.Operation = "repair_spec_json";
            var repairResponse = await chatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, PromptTemplates.GenerateSpecSystemPrompt),
                new ChatMessage(ChatRole.User, PromptTemplates.BuildRepairSpecJsonPrompt(genResponse.Text ?? string.Empty, parseErr ?? "Invalid JSON"))
            ], genOptions, cancellationToken: ct);

            (spec, parseErr) = TryParseOrNormalizeSpec(
                repairResponse.Text,
                session.Profile,
                theme,
                useContactForm,
                exposeEmailPublicly);

            if (spec is null)
            {
                logger.LogError(
                    "Auto-repair PortfolioSpec JSON parse failed for {PortfolioId} ({Error}). Raw preview: {Preview}",
                    portfolioId, parseErr, TruncateForLog(repairResponse.Text));
                throw new InvalidOperationException(
                    $"LLM did not return a valid PortfolioSpec JSON object ({parseErr ?? "empty or malformed response"}).");
            }
        }

        // 6. Output Guardrails + Theme Validation + Grounding Verifier
        var guardrail = await outputGuardrails.ValidateAndSanitizeAsync(
            spec,
            session.Profile,
            session.SanitizedResumeText,
            exposeEmailPublicly,
            ct);

        var updated = session with
        {
            Status = "generated",
            ActiveSpec = guardrail.SanitizedSpec,
            GroundingReport = guardrail.Grounding,
            VersionNo = session.VersionNo + 1,
            Checklist = checklist
        };

        await sessionStore.SaveAsync(updated, ct);
        return (updated, guardrail, ragChunks);
    }

    /// <summary>
    /// Zero-token theme switch! Changes ThemeId & verifies theme constraints without invoking the LLM.
    /// </summary>
    public async Task<PipelineSessionState> SwitchThemeZeroTokensAsync(
        Guid portfolioId,
        string newThemeId,
        string? accentToken = null,
        CancellationToken ct = default,
        string? overrideUserId = null)
    {
        var session = await sessionStore.GetAsync(portfolioId, ct)
            ?? throw new KeyNotFoundException($"Portfolio session '{portfolioId}' not found.");

        if (!string.IsNullOrWhiteSpace(overrideUserId))
        {
            session = session with { UserId = overrideUserId.Trim() };
        }

        if (session.ActiveSpec is null)
            throw new InvalidOperationException("Generate a portfolio first before switching themes.");

        var theme = await themeCatalog.GetThemeAsync(newThemeId, ct)
            ?? throw new InvalidOperationException($"Unknown theme '{newThemeId}'.");

        var access = await entitlements.CheckThemeAccessAsync(session.UserId, theme, ct);
        if (!access.Allowed)
            throw new InvalidOperationException(access.Reason);

        var filteredOrder = session.ActiveSpec.SectionOrder
            .Where(s => theme.AllowedSections.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var resolvedAccent = !string.IsNullOrWhiteSpace(accentToken) &&
                             theme.AccentOptions.Contains(accentToken.Trim(), StringComparer.OrdinalIgnoreCase)
            ? accentToken.Trim().ToLowerInvariant()
            : "default";

        var switchedSpec = session.ActiveSpec with
        {
            ThemeId = theme.Id,
            AccentToken = resolvedAccent,
            SectionOrder = filteredOrder.Count > 0 ? filteredOrder : theme.AllowedSections.Take(6).ToList()
        };

        var updated = session with
        {
            SelectedThemeId = theme.Id,
            ActiveSpec = switchedSpec,
            VersionNo = session.VersionNo + 1
        };

        await sessionStore.SaveAsync(updated, ct);
        return updated;
    }

    /// <summary>
    /// Low-token micro-edit using RFC 6902-style patch operations (~120–300 tokens vs full regeneration).
    /// </summary>
    public async Task<(PipelineSessionState Session, List<SpecPatchOperation> AppliedPatches, OutputGuardrailResult Guardrail, List<string> RejectedPatches)> PatchSpecAsync(
        Guid portfolioId,
        string userInstruction,
        bool exposeEmailPublicly = false,
        CancellationToken ct = default,
        string? overrideUserId = null)
    {
        var session = await sessionStore.GetAsync(portfolioId, ct)
            ?? throw new KeyNotFoundException($"Portfolio session '{portfolioId}' not found.");

        if (!string.IsNullOrWhiteSpace(overrideUserId))
        {
            session = session with { UserId = overrideUserId.Trim() };
        }

        if (session.ActiveSpec is null)
            throw new InvalidOperationException("Generate a portfolio first before applying edits.");

        callContext.UserId = session.UserId;
        callContext.PortfolioId = session.PortfolioId;
        callContext.Operation = "patch_spec";

        var patchResponse = await chatClient.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, PromptTemplates.PatchSpecSystemPrompt),
            new ChatMessage(ChatRole.User, PromptTemplates.BuildPatchUserPrompt(session.ActiveSpec, userInstruction))
        ], new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, cancellationToken: ct);

        var (patches, patchErr) = TryDeserializeCleanJson<List<SpecPatchOperation>>(patchResponse.Text);
        if (patches is null)
        {
            // Small local models occasionally wrap the array in { "operations": [...] } or { "op": ... }
            var (single, _) = TryDeserializeCleanJson<SpecPatchOperation>(patchResponse.Text);
            if (single is not null && !string.IsNullOrWhiteSpace(single.Path))
            {
                patches = [single];
            }
            else
            {
                logger.LogWarning("Patch JSON parse failed ({Error}). Raw preview: {Preview}", patchErr, TruncateForLog(patchResponse.Text));
                patches = [];
            }
        }

        var applyResult = SpecPatchApplier.Apply(session.ActiveSpec, patches);
        var patchedSpec = applyResult.UpdatedSpec;
        var rejected = applyResult.RejectedOperations;
        var selectedThemeId = session.SelectedThemeId;

        // Enforce theme entitlement & validity if the patch requests a theme change (prevents prompt bypass!)
        if (!string.IsNullOrWhiteSpace(applyResult.RequestedThemeId))
        {
            var requestedTheme = await themeCatalog.GetThemeAsync(applyResult.RequestedThemeId, ct);
            if (requestedTheme is null)
            {
                rejected.Add($"Unknown theme '{applyResult.RequestedThemeId}'.");
            }
            else
            {
                var access = await entitlements.CheckThemeAccessAsync(session.UserId, requestedTheme, ct);
                if (!access.Allowed)
                {
                    rejected.Add(access.Reason);
                }
                else
                {
                    selectedThemeId = requestedTheme.Id;
                    patchedSpec = patchedSpec with
                    {
                        ThemeId = requestedTheme.Id,
                        AccentToken = requestedTheme.AccentOptions.Contains(patchedSpec.AccentToken, StringComparer.OrdinalIgnoreCase)
                            ? patchedSpec.AccentToken
                            : "default"
                    };
                }
            }
        }

        // Validate accent token against active theme
        var activeTheme = await themeCatalog.GetThemeAsync(patchedSpec.ThemeId, ct);
        if (activeTheme is not null &&
            patchedSpec.AccentToken != "default" &&
            !activeTheme.AccentOptions.Contains(patchedSpec.AccentToken, StringComparer.OrdinalIgnoreCase))
        {
            rejected.Add($"Accent '{patchedSpec.AccentToken}' is not supported by theme '{activeTheme.Id}'. Kept previous accent.");
            patchedSpec = patchedSpec with { AccentToken = session.ActiveSpec.AccentToken };
        }

        var guardrail = await outputGuardrails.ValidateAndSanitizeAsync(
            patchedSpec,
            session.Profile,
            session.SanitizedResumeText,
            exposeEmailPublicly,
            ct);

        var updated = session with
        {
            SelectedThemeId = selectedThemeId,
            ActiveSpec = guardrail.SanitizedSpec,
            GroundingReport = guardrail.Grounding,
            VersionNo = session.VersionNo + 1
        };

        await sessionStore.SaveAsync(updated, ct);
        return (updated, applyResult.AppliedOperations, guardrail, rejected);
    }

    private static (PortfolioSpec? Spec, string? Error) TryParseOrNormalizeSpec(
        string? raw,
        ExtractedProfile profile,
        ThemeDefinition theme,
        bool useContactForm,
        bool exposeEmailPublicly)
    {
        var (direct, directErr) = TryDeserializeCleanJson<PortfolioSpec>(raw);
        if (direct is not null)
        {
            return (direct, null);
        }

        // Attempt resilient normalization for smaller local models that omit required keys or use synonyms
        var cleaned = ExtractJsonSlice(raw);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return (null, directErr ?? "LLM response did not contain JSON.");
        }

        try
        {
            var root = JsonNode.Parse(cleaned) as JsonObject;
            if (root is null) return (null, directErr ?? "Top-level JSON must be an object.");

            // Unwrap accidental envelope like { "portfolioSpec": { ... } }
            if (root["hero"] is null && root["portfolioSpec"] is JsonObject wrapped)
            {
                root = wrapped;
            }

            var displayName = profile.FullName ?? "Portfolio Owner";
            var headline = profile.Headline ?? "Software Engineer";
            var summary = profile.Summary ?? "Software engineer focused on reliable, scalable systems.";

            var normalized = new PortfolioSpec
            {
                SchemaVersion = GetStr(root, "schemaVersion") ?? "1.0",
                ThemeId = theme.Id,
                AccentToken = GetStr(root, "accentToken") ?? "default",
                SectionOrder = ReadStringList(root["sectionOrder"]) is { Count: > 0 } order
                    ? order
                    : theme.AllowedSections.Take(6).ToList(),
                Hero = new HeroSection
                {
                    DisplayName = GetNestedStr(root, "hero", "displayName") ?? GetNestedStr(root, "hero", "name") ?? displayName,
                    Headline = GetNestedStr(root, "hero", "headline") ?? GetNestedStr(root, "hero", "title") ?? headline,
                    Tagline = GetNestedStr(root, "hero", "tagline") ?? GetNestedStr(root, "hero", "subtitle") ?? TruncateSafe(summary, 125),
                    PrimaryCtaLabel = GetNestedStr(root, "hero", "primaryCtaLabel") ?? "View Projects",
                    PrimaryCtaTarget = GetNestedStr(root, "hero", "primaryCtaTarget") ?? "#projects",
                    SecondaryCtaLabel = GetNestedStr(root, "hero", "secondaryCtaLabel") ?? "Get in Touch",
                    SecondaryCtaTarget = GetNestedStr(root, "hero", "secondaryCtaTarget") ?? "#contact"
                },
                About = new AboutSection
                {
                    Bio = GetNestedStr(root, "about", "bio") ?? GetNestedStr(root, "about", "summary") ?? summary,
                    Location = GetNestedStr(root, "about", "location") ?? profile.Location,
                    Availability = GetNestedStr(root, "about", "availability"),
                    Highlights = ReadStringList(root["about"]?["highlights"])
                },
                SkillGroups = ReadSkillGroups(root["skillGroups"], profile.Skills),
                Experience = ReadListOrFallback(root["experience"], profile.Experience),
                Projects = ReadListOrFallback(root["projects"], profile.Projects),
                Education = ReadListOrFallback(root["education"], profile.Education),
                Certifications = ReadStringList(root["certifications"]) is { Count: > 0 } certs
                    ? certs
                    : profile.Certifications,
                Contact = new ContactSection
                {
                    UseContactForm = useContactForm,
                    PublicEmail = exposeEmailPublicly ? (GetNestedStr(root, "contact", "publicEmail") ?? profile.Email) : null,
                    LinkedInUrl = GetNestedStr(root, "contact", "linkedInUrl") ?? profile.LinkedInUrl,
                    GitHubUrl = GetNestedStr(root, "contact", "gitHubUrl") ?? profile.GitHubUrl,
                    WebsiteUrl = GetNestedStr(root, "contact", "websiteUrl") ?? profile.WebsiteUrl
                },
                Seo = new SeoMeta
                {
                    Title = GetNestedStr(root, "seo", "title") ?? $"{displayName} — {TruncateSafe(headline, 50)}",
                    Description = GetNestedStr(root, "seo", "description") ?? TruncateSafe(summary, 155)
                }
            };

            return (normalized, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (null, directErr ?? ex.Message);
        }
    }

    private static string? GetStr(JsonObject obj, string key) =>
        GetPropertyCaseInsensitive(obj, key) is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s)
            ? s.Trim()
            : null;

    private static string? GetNestedStr(JsonObject root, string section, string key) =>
        GetPropertyCaseInsensitive(root, section) is JsonObject child ? GetStr(child, key) : null;

    private static JsonNode? GetPropertyCaseInsensitive(JsonObject obj, string key)
    {
        foreach (var kv in obj)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }
        return null;
    }

    private static List<string> ReadStringList(JsonNode? node)
    {
        if (node is not JsonArray arr) return [];
        var list = new List<string>();
        foreach (var item in arr)
        {
            if (item is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                list.Add(s.Trim());
        }
        return list;
    }

    private static List<SkillGroup> ReadSkillGroups(JsonNode? node, List<string> fallbackSkills)
    {
        if (node is JsonArray arr && arr.Count > 0)
        {
            var groups = new List<SkillGroup>();
            var flatStrings = new List<string>();

            foreach (var item in arr)
            {
                if (item is JsonObject obj)
                {
                    var cat = GetStr(obj, "category") ?? GetStr(obj, "name") ?? "Skills";
                    var items = ReadStringList(GetPropertyCaseInsensitive(obj, "items") ?? GetPropertyCaseInsensitive(obj, "skills"));
                    if (items.Count > 0) groups.Add(new SkillGroup { Category = cat, Items = items });
                }
                else if (item is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                {
                    flatStrings.Add(s.Trim());
                }
            }

            if (groups.Count > 0) return groups;
            if (flatStrings.Count > 0) return [new SkillGroup { Category = "Core Technologies", Items = flatStrings }];
        }

        return fallbackSkills.Count > 0
            ? [new SkillGroup { Category = "Core Technologies", Items = fallbackSkills.Take(12).ToList() }]
            : [];
    }

    private static List<T> ReadListOrFallback<T>(JsonNode? node, List<T> fallback)
    {
        if (node is not JsonArray arr || arr.Count == 0) return fallback;
        try
        {
            var parsed = arr.Deserialize<List<T>>(JsonOpts);
            return parsed is { Count: > 0 } ? parsed : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string TruncateSafe(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)].TrimEnd() + "…";

    private static string TruncateForLog(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "<empty>";
        return raw.Length <= 500 ? raw : raw[..500] + "...";
    }

    private static (ExtractedProfile? Profile, string? Error) TryParseOrNormalizeProfile(string? raw)
    {
        var (direct, directErr) = TryDeserializeCleanJson<ExtractedProfile>(raw);
        if (direct is not null &&
            (!string.IsNullOrWhiteSpace(direct.FullName) ||
             !string.IsNullOrWhiteSpace(direct.Headline) ||
             direct.Skills.Count > 0 ||
             direct.Experience.Count > 0))
        {
            return (direct, null);
        }

        var cleaned = ExtractJsonSlice(raw);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return (direct, directErr ?? "Empty profile JSON response.");
        }

        try
        {
            var root = JsonNode.Parse(cleaned) as JsonObject;
            if (root is null) return (direct, directErr ?? "Top-level profile JSON must be an object.");

            // Unwrap accidental envelope like { "profile": { ... } } or { "data": { ... } }
            if (GetPropertyCaseInsensitive(root, "fullName") is null &&
                (GetPropertyCaseInsensitive(root, "profile") as JsonObject
                 ?? GetPropertyCaseInsensitive(root, "data") as JsonObject) is { } wrapped)
            {
                root = wrapped;
            }

            var skillsNode = GetPropertyCaseInsensitive(root, "skills");
            var skills = skillsNode is JsonArray
                ? ReadStringList(skillsNode)
                : skillsNode is JsonValue sv && sv.TryGetValue<string>(out var csv)
                    ? csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
                    : [];

            var fullName = GetStr(root, "fullName") ?? GetStr(root, "name");
            var headline = GetStr(root, "headline") ?? GetStr(root, "title") ?? GetStr(root, "role");
            var summary = GetStr(root, "summary") ?? GetStr(root, "about") ?? GetStr(root, "bio");

            var normalized = new ExtractedProfile
            {
                FullName = fullName,
                FullNameConfidence = ParseConfidence(GetPropertyCaseInsensitive(root, "fullNameConfidence"), fullName),
                Headline = headline,
                HeadlineConfidence = ParseConfidence(GetPropertyCaseInsensitive(root, "headlineConfidence"), headline),
                Summary = summary,
                SummaryConfidence = ParseConfidence(GetPropertyCaseInsensitive(root, "summaryConfidence"), summary),
                Email = GetStr(root, "email"),
                Phone = GetStr(root, "phone"),
                Location = GetStr(root, "location"),
                LinkedInUrl = GetStr(root, "linkedInUrl") ?? GetStr(root, "linkedin"),
                GitHubUrl = GetStr(root, "gitHubUrl") ?? GetStr(root, "github"),
                WebsiteUrl = GetStr(root, "websiteUrl") ?? GetStr(root, "website"),
                Skills = skills,
                Experience = ReadListOrFallback<ExperienceItem>(GetPropertyCaseInsensitive(root, "experience"), []),
                Projects = ReadListOrFallback<ProjectItem>(GetPropertyCaseInsensitive(root, "projects"), []),
                Education = ReadListOrFallback<EducationItem>(GetPropertyCaseInsensitive(root, "education"), []),
                Certifications = ReadStringList(GetPropertyCaseInsensitive(root, "certifications"))
            };

            return (normalized, null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return (direct, directErr ?? ex.Message);
        }
    }

    private static double ParseConfidence(JsonNode? node, string? presentValue)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<string>(out var s))
            {
                if (double.TryParse(s, out var parsed)) return parsed;
                return s.ToLowerInvariant() switch
                {
                    "high" => 0.9,
                    "medium" => 0.75,
                    "low" => 0.4,
                    _ => !string.IsNullOrWhiteSpace(presentValue) ? 0.8 : 0.0
                };
            }
        }
        return !string.IsNullOrWhiteSpace(presentValue) ? 0.8 : 0.0;
    }

    private static string ExtractJsonSlice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var cleaned = raw.Trim();

        // Strip <think>...</think> reasoning blocks emitted by reasoning models (e.g. gpt-oss / Qwen / DeepSeek)
        while (cleaned.Contains("<think>", StringComparison.OrdinalIgnoreCase))
        {
            var tStart = cleaned.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            var tEnd = cleaned.IndexOf("</think>", tStart, StringComparison.OrdinalIgnoreCase);
            if (tEnd < 0) break;
            cleaned = cleaned.Remove(tStart, (tEnd + "</think>".Length) - tStart).Trim();
        }

        // Strip accidental ```json fences from smaller local models
        if (cleaned.StartsWith("```"))
        {
            var firstNewLine = cleaned.IndexOf('\n');
            if (firstNewLine >= 0) cleaned = cleaned[(firstNewLine + 1)..];
            if (cleaned.EndsWith("```")) cleaned = cleaned[..^3];
            cleaned = cleaned.Trim();
        }

        // Handle leading/trailing prose by slicing outermost JSON braces/brackets
        var firstObj = cleaned.IndexOf('{');
        var firstArr = cleaned.IndexOf('[');
        var start = (firstObj, firstArr) switch
        {
            ( >= 0, >= 0) => Math.Min(firstObj, firstArr),
            ( >= 0, < 0) => firstObj,
            ( < 0, >= 0) => firstArr,
            _ => -1
        };

        if (start >= 0)
        {
            var endChar = cleaned[start] == '[' ? ']' : '}';
            var end = cleaned.LastIndexOf(endChar);
            if (end > start) cleaned = cleaned[start..(end + 1)];
        }

        return cleaned;
    }

    private static (T? Value, string? Error) TryDeserializeCleanJson<T>(string? raw)
    {
        var cleaned = ExtractJsonSlice(raw);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return (default, "Empty response from LLM.");
        }

        try
        {
            return (JsonSerializer.Deserialize<T>(cleaned, JsonOpts), null);
        }
        catch (JsonException ex)
        {
            return (default, ex.Message);
        }
    }
}
