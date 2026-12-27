using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.AiPipeline.Guardrails;
using PortfolioAi.AiPipeline.Middleware;
using PortfolioAi.AiPipeline.Rag;
using PortfolioAi.AiPipeline.Services;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Tests;

public sealed class PipelineEndToEndTests
{
    [Fact]
    public async Task FullPipeline_IngestGapFillGenerateZeroTokenSwitchAndPatch_Works()
    {
        var ledger = new InMemoryLlmUsageLedger();
        var ctx = new LlmCallContext();
        var chatClient = new MeteringChatClient(new OfflineDemoChatClient(), ledger, ctx, "offline-test");
        var themes = new InProcessThemeCatalogClient();
        var pipeline = new PortfolioPipelineService(
            chatClient,
            ctx,
            new InputGuardrailService(),
            new OutputGuardrailService(themes),
            new InMemoryRagStore(),
            themes,
            new DefaultEntitlementService(ledger),
            new InMemoryPipelineSessionStore(),
            NullLogger<PortfolioPipelineService>.Instance);

        // 1. Sparse resume triggers mandatory gap detection (missing summary/contact/experience)
        var sparseResume = """
            Riya Verma
            .NET and Angular Developer
            Skills: .NET, C#, Angular, Azure
            """;

        var ingested = await pipeline.IngestResumeAsync("demo-user", sparseResume, themeId: "tech-loaded");
        Assert.Equal("needs_info", ingested.Status);
        Assert.NotEmpty(ingested.Checklist.MissingMandatoryFields);

        // 2. Confirm missing mandatory fields
        var confirmed = await pipeline.ConfirmGapsAsync(ingested.PortfolioId, new ProfileGapAnswers
        {
            Summary = "6 years of experience building scalable .NET APIs, Angular SPAs, and reliable LLM/RAG platforms.",
            UseContactForm = true,
            AdditionalExperience = [new ExperienceItem { Company = "Northwind Systems", Role = "Senior Full-Stack Engineer" }]
        });
        Assert.Equal("ready", confirmed.Status);
        Assert.True(confirmed.Checklist.IsReadyToBuild);

        // 3. Generate compact PortfolioSpec JSON
        var (generated, guardrail, ragChunks) = await pipeline.GenerateSpecAsync(ingested.PortfolioId);
        Assert.Equal("generated", generated.Status);
        Assert.True(guardrail.Approved, $"Violations: {string.Join("; ", guardrail.Violations)} | Unsupported: {string.Join("; ", guardrail.Grounding.UnsupportedClaims)}");
        Assert.NotEmpty(ragChunks);
        Assert.NotNull(generated.ActiveSpec);

        var callsBeforeSwitch = (await ledger.GetByUserAsync("demo-user")).Count;

        // 4. Switch theme: ZERO LLM calls, ZERO tokens!
        var switched = await pipeline.SwitchThemeZeroTokensAsync(ingested.PortfolioId, "minimal");
        Assert.Equal("minimal", switched.SelectedThemeId);
        Assert.Equal(callsBeforeSwitch, (await ledger.GetByUserAsync("demo-user")).Count);

        // 5. Micro-edit via Patch (logs 1 small call)
        var (patched, ops, _, _) = await pipeline.PatchSpecAsync(ingested.PortfolioId, "Senior .NET & AI Architect");
        Assert.Single(ops);
        Assert.Equal("Senior .NET & AI Architect", patched.ActiveSpec!.Hero.Headline);
        Assert.Equal(callsBeforeSwitch + 1, (await ledger.GetByUserAsync("demo-user")).Count);
    }

    [Fact]
    public async Task ProTheme_BlockedForFreeUser_AllowedForProUser()
    {
        var ledger = new InMemoryLlmUsageLedger();
        var entitlements = new DefaultEntitlementService(ledger);
        var themes = new InProcessThemeCatalogClient();
        var colorful = await themes.GetThemeAsync("colorful");

        Assert.NotNull(colorful);
        Assert.False((await entitlements.CheckThemeAccessAsync("free-user", colorful)).Allowed);
        Assert.True((await entitlements.CheckThemeAccessAsync("pro-user", colorful)).Allowed);
    }

    [Fact]
    public async Task GenerateSpec_ImperfectSmallLlmJson_NormalizesCleanly()
    {
        var imperfectResponse = """
            Sure! Here is your JSON:
            ```json
            {
              "hero": { "name": "Riya Verma", "title": "Senior .NET Engineer" },
              "about": { "summary": "6 years building scalable .NET APIs, Angular SPAs, and reliable LLM/RAG platforms." },
              "skillGroups": [".NET", "C#", "Angular", "Azure"]
            }
            ```
            """;

        var fakeClient = new ScriptedChatClient(imperfectResponse);
        var ledger = new InMemoryLlmUsageLedger();
        var ctx = new LlmCallContext();
        var themes = new InProcessThemeCatalogClient();
        var sessions = new InMemoryPipelineSessionStore();
        var portfolioId = Guid.NewGuid();

        await sessions.SaveAsync(new PipelineSessionState
        {
            PortfolioId = portfolioId,
            UserId = "demo-user",
            Status = "ready",
            SelectedThemeId = "tech-loaded",
            SanitizedResumeText = "Riya Verma Senior .NET Engineer .NET C# Angular Azure Northwind Systems",
            Profile = new ExtractedProfile
            {
                FullName = "Riya Verma",
                FullNameConfidence = 0.95,
                Headline = "Senior .NET Engineer",
                HeadlineConfidence = 0.9,
                Summary = "6 years building scalable .NET APIs, Angular SPAs, and reliable LLM/RAG platforms.",
                SummaryConfidence = 0.9,
                Skills = [".NET", "C#", "Angular", "Azure"],
                Experience = [new ExperienceItem { Company = "Northwind Systems", Role = "Senior Engineer" }]
            },
            Checklist = new ChecklistEvaluation(true, [], [])
        });

        var pipeline = new PortfolioPipelineService(
            new MeteringChatClient(fakeClient, ledger, ctx, "scripted"),
            ctx,
            new InputGuardrailService(),
            new OutputGuardrailService(themes),
            new InMemoryRagStore(),
            themes,
            new DefaultEntitlementService(ledger),
            sessions,
            NullLogger<PortfolioPipelineService>.Instance);

        var (session, guardrail, _) = await pipeline.GenerateSpecAsync(portfolioId, useContactForm: true);

        Assert.Equal("generated", session.Status);
        Assert.Equal("Riya Verma", session.ActiveSpec!.Hero.DisplayName);
        Assert.Equal("Senior .NET Engineer", session.ActiveSpec.Hero.Headline);
        Assert.NotEmpty(session.ActiveSpec.Seo.Title);
        Assert.Single(session.ActiveSpec.SkillGroups);
        Assert.True(guardrail.Approved);
    }

    [Fact]
    public async Task GenerateSpec_MalformedFirstAttempt_UsesAutoRepairRetry()
    {
        var validJson = """
            {
              "schemaVersion": "1.0",
              "themeId": "minimal",
              "accentToken": "default",
              "sectionOrder": ["hero", "about", "skills", "experience", "contact"],
              "hero": { "displayName": "Aarav", "headline": "Backend Engineer", "tagline": "Building reliable APIs." },
              "about": { "bio": "6 years building reliable .NET APIs, Angular apps, and cloud services." },
              "skillGroups": [{ "category": "Core", "items": [".NET", "C#", "Angular", "SQL"] }],
              "experience": [{ "company": "Acme", "role": "Engineer", "highlights": [] }],
              "projects": [],
              "education": [],
              "certifications": [],
              "contact": { "useContactForm": true },
              "seo": { "title": "Aarav", "description": "Backend Engineer" }
            }
            """;

        var fakeClient = new ScriptedChatClient("sorry I cannot comply", validJson);
        var ledger = new InMemoryLlmUsageLedger();
        var ctx = new LlmCallContext();
        var themes = new InProcessThemeCatalogClient();
        var sessions = new InMemoryPipelineSessionStore();
        var portfolioId = Guid.NewGuid();

        await sessions.SaveAsync(new PipelineSessionState
        {
            PortfolioId = portfolioId,
            UserId = "demo-user",
            Status = "ready",
            SelectedThemeId = "minimal",
            SanitizedResumeText = "Aarav Acme .NET C# Angular SQL",
            Profile = new ExtractedProfile
            {
                FullName = "Aarav",
                FullNameConfidence = 0.9,
                Headline = "Backend Engineer",
                HeadlineConfidence = 0.9,
                Summary = "6 years building reliable .NET APIs, Angular apps, and cloud services.",
                SummaryConfidence = 0.9,
                Skills = [".NET", "C#", "Angular", "SQL"],
                Experience = [new ExperienceItem { Company = "Acme", Role = "Engineer" }]
            },
            Checklist = new ChecklistEvaluation(true, [], [])
        });

        var pipeline = new PortfolioPipelineService(
            new MeteringChatClient(fakeClient, ledger, ctx, "scripted"),
            ctx,
            new InputGuardrailService(),
            new OutputGuardrailService(themes),
            new InMemoryRagStore(),
            themes,
            new DefaultEntitlementService(ledger),
            sessions,
            NullLogger<PortfolioPipelineService>.Instance);

        var (session, guardrail, _) = await pipeline.GenerateSpecAsync(portfolioId, useContactForm: true);

        Assert.Equal("generated", session.Status);
        Assert.True(guardrail.Approved);
        var logs = await ledger.GetByUserAsync("demo-user");
        Assert.Equal(2, logs.Count);
        Assert.Contains(logs, l => l.Operation == "repair_spec_json");
    }

    private sealed class ScriptedChatClient(params string[] responses) : IChatClient
    {
        private int _index;
        public ChatClientMetadata Metadata { get; } = new("scripted");

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var text = responses[Math.Min(_index++, responses.Length - 1)];
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
