using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.AiPipeline.Services;
using PortfolioAi.Api.Services;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Api.Endpoints;

public static class PortfolioAiEndpoints
{
    public static IEndpointRouteBuilder MapPortfolioAiEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").RequireRateLimiting("ai-pipeline");

        // 1. Theme registry (backed by same catalog as PortfolioAi.Mcp.ThemeRegistry)
        group.MapGet("/themes", async (IThemeCatalogClient themes, CancellationToken ct) =>
            Results.Ok(await themes.ListThemesAsync(ct)))
            .WithSummary("List available portfolio themes and their free/pro tier requirements.");

        group.MapGet("/themes/{themeId}", async (string themeId, IThemeCatalogClient themes, CancellationToken ct) =>
        {
            var theme = await themes.GetThemeAsync(themeId, ct);
            return theme is null ? Results.NotFound(new { error = $"Theme '{themeId}' not found." }) : Results.Ok(theme);
        });

        // 2. Ingest resume text (JSON) — ideal for quick API/Swagger tests
        group.MapPost("/portfolios/ingest-text", async (
            IngestTextRequest request,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            var userId = string.IsNullOrWhiteSpace(request.UserId) ? "demo-user" : request.UserId.Trim();
            var session = await pipeline.IngestResumeAsync(userId, request.ResumeText, request.ThemeId, request.UseContactForm, ct);

            return session.Status is "blocked" or "not_resume"
                ? Results.UnprocessableEntity(new
                {
                    session.PortfolioId,
                    session.Status,
                    session.InputGuardrail,
                    warning = session.InputGuardrail?.WarningMessage ?? session.InputGuardrail?.BlockReason,
                    suggestion = session.InputGuardrail?.Suggestion
                })
                : Results.Ok(session);
        }).WithSummary("Sanitize resume text, extract structured profile, and run deterministic mandatory-field gap detection.");

        // 3. Ingest resume file (PDF / DOCX / TXT / MD)
        group.MapPost("/portfolios/ingest-file", async (
            IFormFile file,
            string? themeId,
            string? userId,
            bool useContactForm,
            IResumeTextExtractor extractor,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            const string suggestion = "Please upload a valid resume file (.pdf, .docx, .txt, .md) or paste your resume data directly in the text box.";
            if (file.Length == 0)
            {
                return Results.UnprocessableEntity(new
                {
                    status = "not_resume",
                    warning = "The uploaded file is empty.",
                    suggestion
                });
            }

            string text;
            try
            {
                await using var stream = file.OpenReadStream();
                text = await extractor.ExtractTextAsync(stream, file.FileName, ct);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
            {
                return Results.UnprocessableEntity(new
                {
                    status = "not_resume",
                    warning = ex.Message,
                    suggestion
                });
            }

            var resolvedUser = string.IsNullOrWhiteSpace(userId) ? "demo-user" : userId.Trim();
            var session = await pipeline.IngestResumeAsync(resolvedUser, text, themeId, useContactForm, ct);
            return session.Status is "blocked" or "not_resume"
                ? Results.UnprocessableEntity(new
                {
                    session.PortfolioId,
                    session.Status,
                    session.InputGuardrail,
                    warning = session.InputGuardrail?.WarningMessage ?? session.InputGuardrail?.BlockReason,
                    suggestion = session.InputGuardrail?.Suggestion ?? suggestion
                })
                : Results.Ok(session);
        })
        .DisableAntiforgery()
        .WithSummary("Upload PDF/DOCX/TXT/MD resume, run guardrails, extract profile, and return missing mandatory fields.");

        // 4. Get current session state
        group.MapGet("/portfolios/{portfolioId:guid}", async (Guid portfolioId, IPipelineSessionStore store, CancellationToken ct) =>
        {
            var session = await store.GetAsync(portfolioId, ct);
            return session is null ? Results.NotFound() : Results.Ok(session);
        });

        // 5. Submit user answers for missing mandatory fields
        group.MapPost("/portfolios/{portfolioId:guid}/confirm", async (
            Guid portfolioId,
            ProfileGapAnswers answers,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            try
            {
                var updated = await pipeline.ConfirmGapsAsync(portfolioId, answers, ct);
                return Results.Ok(updated);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        }).WithSummary("Merge user answers from gap-filling form and re-evaluate the mandatory checklist.");

        // 6. Generate minimal-token PortfolioSpec JSON (with RAG + Output Guardrails + Grounding Check)
        group.MapPost("/portfolios/{portfolioId:guid}/generate", async (
            Guid portfolioId,
            GenerateSpecRequest? request,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            try
            {
                var (session, guardrail, ragChunks) = await pipeline.GenerateSpecAsync(
                    portfolioId,
                    request?.UseContactForm ?? true,
                    request?.ExposeEmailPublicly ?? false,
                    ct,
                    request?.UserId);

                return Results.Ok(new
                {
                    session.PortfolioId,
                    session.Status,
                    session.VersionNo,
                    session.SelectedThemeId,
                    portfolioSpec = guardrail.SanitizedSpec,
                    guardrailApproved = guardrail.Approved,
                    grounding = guardrail.Grounding,
                    themeViolations = guardrail.Violations,
                    ragBlueprintsUsed = ragChunks.Select(c => new { c.Id, c.ChunkType, c.RoleCategory })
                });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).WithSummary("Retrieve RAG blueprints, generate compact PortfolioSpec JSON, and run grounding + safety guardrails.");

        // 7. Zero-token theme switch (with optional accent token)
        group.MapPost("/portfolios/{portfolioId:guid}/switch-theme", async (
            Guid portfolioId,
            SwitchThemeRequest request,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            try
            {
                var updated = await pipeline.SwitchThemeZeroTokensAsync(portfolioId, request.ThemeId, request.AccentToken, ct, request.UserId);
                return Results.Ok(new
                {
                    updated.PortfolioId,
                    updated.SelectedThemeId,
                    updated.VersionNo,
                    llmTokensUsed = 0,
                    portfolioSpec = updated.ActiveSpec
                });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).WithSummary("Switch portfolio theme with ZERO LLM tokens spent.");

        // 8. Build real zero-JS Astro static preview from current PortfolioSpec JSON
        group.MapPost("/portfolios/{portfolioId:guid}/build-preview", async (
            Guid portfolioId,
            BuildPreviewRequest? request,
            IPipelineSessionStore store,
            AstroPreviewBuilderService builder,
            CancellationToken ct) =>
        {
            var session = await store.GetAsync(portfolioId, ct);
            if (session is null) return Results.NotFound(new { error = $"Portfolio session '{portfolioId}' not found." });
            if (session.ActiveSpec is null) return Results.BadRequest(new { error = "Generate PortfolioSpec first before building preview." });

            try
            {
                var result = await builder.BuildPreviewAsync(
                    portfolioId,
                    session.ActiveSpec,
                    request?.ThemeOverride,
                    request?.AccentOverride,
                    ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).WithSummary("Compile the generated PortfolioSpec JSON into a zero-JS Astro static site and return preview URL.");

        // 9. Export compiled static HTML/CSS bundle as a ZIP download
        group.MapGet("/portfolios/{portfolioId:guid}/download", (
            Guid portfolioId,
            AstroPreviewBuilderService builder) =>
        {
            try
            {
                var zipBytes = builder.CreateZipArchive(portfolioId);
                return Results.File(zipBytes, "application/zip", $"portfolio-{portfolioId.ToString("N")[..8]}.zip");
            }
            catch (FileNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        }).WithSummary("Download the compiled zero-JS Astro static portfolio site as a ZIP archive.");

        // 10. Low-token micro-edit (RFC 6902 patch)
        group.MapPost("/portfolios/{portfolioId:guid}/patch", async (
            Guid portfolioId,
            PatchSpecRequest request,
            PortfolioPipelineService pipeline,
            CancellationToken ct) =>
        {
            try
            {
                var (session, patches, guardrail, rejected) = await pipeline.PatchSpecAsync(
                    portfolioId, request.Instruction, request.ExposeEmailPublicly, ct, request.UserId);

                return Results.Ok(new
                {
                    session.PortfolioId,
                    session.SelectedThemeId,
                    session.VersionNo,
                    appliedPatches = patches,
                    rejectedPatches = rejected,
                    portfolioSpec = guardrail.SanitizedSpec,
                    grounding = guardrail.Grounding
                });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).WithSummary("Apply targeted copy edits using low-token JSON Patch operations.");

        // 9. Usage ledger & cost tracking (future billing source of truth)
        group.MapGet("/usage/{userId}", async (string userId, ILlmUsageLedger ledger, CancellationToken ct) =>
        {
            var entries = await ledger.GetByUserAsync(userId, ct);
            return Results.Ok(new
            {
                userId,
                totalCalls = entries.Count,
                totalPromptTokens = entries.Sum(e => e.PromptTokens),
                totalCompletionTokens = entries.Sum(e => e.CompletionTokens),
                totalEstimatedCostUsd = entries.Sum(e => e.EstimatedCostUsd),
                entries
            });
        }).WithSummary("Inspect per-user LLM token consumption and estimated cost ledger.");

        return app;
    }
}

public sealed record IngestTextRequest(
    string ResumeText,
    string? ThemeId = "tech-loaded",
    string? UserId = "demo-user",
    bool UseContactForm = false);

public sealed record GenerateSpecRequest(
    bool UseContactForm = true,
    bool ExposeEmailPublicly = false,
    string? UserId = null);

public sealed record SwitchThemeRequest(string ThemeId, string? AccentToken = null, string? UserId = null);

public sealed record BuildPreviewRequest(string? ThemeOverride = null, string? AccentOverride = null);

public sealed record PatchSpecRequest(
    string Instruction,
    bool ExposeEmailPublicly = false,
    string? UserId = null);
