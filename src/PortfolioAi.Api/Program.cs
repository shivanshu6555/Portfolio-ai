using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.FileProviders;
using OllamaSharp;
using PortfolioAi.AiPipeline.Abstractions;
using PortfolioAi.AiPipeline.Guardrails;
using PortfolioAi.AiPipeline.Middleware;
using PortfolioAi.AiPipeline.Parsing;
using PortfolioAi.AiPipeline.Rag;
using PortfolioAi.AiPipeline.Services;
using PortfolioAi.Api.Endpoints;
using PortfolioAi.Api.Services;
using PortfolioAi.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var aiProvider = builder.Configuration["Ai:Provider"] ?? "OfflineDemo"; // "OfflineDemo" | "Ollama" | "OpenAI" | "Groq"
var storageProvider = builder.Configuration["Storage:Provider"] ?? "InMemory"; // "InMemory" | "Postgres"
var ollamaEndpoint = builder.Configuration["Ai:Ollama:Endpoint"] ?? "http://localhost:11434";
var chatModel = builder.Configuration["Ai:Ollama:ChatModel"] ?? "llama3.2:3b";
var embeddingModel = builder.Configuration["Ai:Ollama:EmbeddingModel"] ?? "nomic-embed-text";

var openAiBaseUrl = builder.Configuration["Ai:OpenAi:BaseUrl"] ?? "https://api.groq.com/openai/v1";
var openAiApiKey = builder.Configuration["Ai:OpenAi:ApiKey"]
    ?? Environment.GetEnvironmentVariable("GROQ_API_KEY")
    ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
    ?? string.Empty;
var openAiModel = builder.Configuration["Ai:OpenAi:Model"] ?? "llama-3.3-70b-versatile";

var useOllamaEmbeddings = string.Equals(aiProvider, "Ollama", StringComparison.OrdinalIgnoreCase);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

var allowedOriginsConfig = builder.Configuration["Cors:AllowedOrigins"] ?? "http://localhost:4200";
var allowedOrigins = allowedOriginsConfig
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .ToArray();

builder.Services.AddCors(options =>
{
    options.AddPolicy("AngularDev", policy =>
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod());
});

// Operational guardrail: sliding-window rate limiter on AI endpoints
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("ai-pipeline", limiter =>
    {
        limiter.PermitLimit = 30;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 2;
        limiter.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
    });
});

// Core pipeline services
builder.Services.AddScoped<LlmCallContext>();
builder.Services.AddSingleton<InputGuardrailService>();
builder.Services.AddSingleton<IResumeTextExtractor, ResumeTextExtractor>();
builder.Services.AddSingleton<IThemeCatalogClient, InProcessThemeCatalogClient>();
builder.Services.AddSingleton<AstroPreviewBuilderService>();
builder.Services.AddScoped<OutputGuardrailService>();
builder.Services.AddScoped<IEntitlementService, DefaultEntitlementService>();
builder.Services.AddScoped<PortfolioPipelineService>();

// Persistence & RAG store (switchable between InMemory and PostgreSQL + pgvector)
if (string.Equals(storageProvider, "Postgres", StringComparison.OrdinalIgnoreCase))
{
    var connStr = builder.Configuration.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required when Storage:Provider is Postgres.");

    builder.Services.AddDbContext<PortfolioDbContext>(opts =>
        opts.UseNpgsql(connStr, npgsql => npgsql.UseVector()));

    if (useOllamaEmbeddings)
    {
        builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(_ =>
            new OllamaApiClient(new HttpClient
            {
                BaseAddress = new Uri(ollamaEndpoint),
                Timeout = TimeSpan.FromMinutes(3)
            }, embeddingModel));

        builder.Services.AddScoped<IRagBlueprintStore, PgVectorRagStore>();
    }
    else
    {
        // Cloud free-tier mode (e.g. Render + Neon + Groq): keeps Postgres for sessions/usage ledger
        // and uses zero-cost InMemoryRagStore for the compact curated blueprint chunks.
        builder.Services.AddSingleton<IRagBlueprintStore, InMemoryRagStore>();
    }

    builder.Services.AddScoped<ILlmUsageLedger, PostgresLlmUsageLedger>();
    builder.Services.AddScoped<IPipelineSessionStore, PostgresPipelineSessionStore>();
}
else
{
    builder.Services.AddSingleton<IRagBlueprintStore, InMemoryRagStore>();
    builder.Services.AddSingleton<ILlmUsageLedger, InMemoryLlmUsageLedger>();
    builder.Services.AddSingleton<IPipelineSessionStore, InMemoryPipelineSessionStore>();
}

// Chat client wrapped with MeteringChatClient middleware (logs every call's tokens & latency)
builder.Services.AddScoped<IChatClient>(sp =>
{
    var ledger = sp.GetRequiredService<ILlmUsageLedger>();
    var ctx = sp.GetRequiredService<LlmCallContext>();

    IChatClient inner;
    string activeModel;

    if (string.Equals(aiProvider, "Ollama", StringComparison.OrdinalIgnoreCase))
    {
        inner = new OllamaApiClient(new HttpClient
        {
            BaseAddress = new Uri(ollamaEndpoint),
            Timeout = TimeSpan.FromMinutes(5)
        }, chatModel);
        activeModel = chatModel;
    }
    else if (string.Equals(aiProvider, "OpenAI", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(aiProvider, "Groq", StringComparison.OrdinalIgnoreCase))
    {
        inner = new OpenAiCompatibleChatClient(openAiBaseUrl, openAiApiKey, openAiModel);
        activeModel = openAiModel;
    }
    else
    {
        inner = new OfflineDemoChatClient();
        activeModel = "offline-deterministic-v1";
    }

    return new MeteringChatClient(
        inner,
        ledger,
        ctx,
        modelName: activeModel,
        inputCostPerMillionTokens: 0m,
        outputCostPerMillionTokens: 0m);
});

var app = builder.Build();

// Ensure DB schema + seed pgvector RAG blueprints when running against Postgres
if (string.Equals(storageProvider, "Postgres", StringComparison.OrdinalIgnoreCase))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<PortfolioDbContext>();
    await db.Database.EnsureCreatedAsync();

    var rag = scope.ServiceProvider.GetRequiredService<IRagBlueprintStore>();
    if (rag is PgVectorRagStore pgRag)
    {
        await pgRag.SeedIfEmptyAsync();
    }
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Structured JSON error handler so the Angular UI always shows the real exception reason instead of blank 500
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
        var ex = feature?.Error;
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalExceptionHandler");
        if (ex is not null)
        {
            logger.LogError(ex, "Unhandled API exception on {Path}", context.Request.Path);
        }

        context.Response.StatusCode = ex is TimeoutException or TaskCanceledException
            ? StatusCodes.Status504GatewayTimeout
            : StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json";

        await context.Response.WriteAsJsonAsync(new
        {
            error = ex?.Message ?? "An unexpected server error occurred.",
            exceptionType = ex?.GetType().Name,
            path = context.Request.Path.Value
        });
    });
});

app.UseCors("AngularDev");
app.UseRateLimiter();

// Serve compiled Astro static previews from .previews/{portfolioId}/site
var previewBuilder = app.Services.GetRequiredService<AstroPreviewBuilderService>();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(previewBuilder.PreviewsRootPath),
    RequestPath = "/previews"
});

app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Ok(new
{
    service = "PortfolioAi.Api",
    aiProvider,
    storageProvider,
    rendererReady = Directory.Exists(previewBuilder.RendererProjectPath),
    docs = "/openapi/v1.json"
}));

app.MapPortfolioAiEndpoints();

app.Run();
