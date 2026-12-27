using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Api.Services;

public sealed record PreviewBuildResult(
    Guid PortfolioId,
    string PreviewUrl,
    string ThemeId,
    string AccentToken,
    long BuildMs,
    long TotalHtmlBytes,
    int JsFileCount);

/// <summary>
/// Deterministic zero-token build bridge: writes PortfolioSpec JSON to disk and runs
/// apps/portfolio-renderer/scripts/build-from-spec.mjs to compile a real Astro static site.
/// </summary>
public sealed class AstroPreviewBuilderService(
    IConfiguration configuration,
    IWebHostEnvironment env,
    ILogger<AstroPreviewBuilderService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly SemaphoreSlim BuildLock = new(2, 2);

    public string PreviewsRootPath
    {
        get
        {
            var configured = configuration["Renderer:PreviewsDir"];
            var root = string.IsNullOrWhiteSpace(configured)
                ? Path.GetFullPath(Path.Combine(env.ContentRootPath, ".previews"))
                : Path.GetFullPath(configured);
            Directory.CreateDirectory(root);
            return root;
        }
    }

    public string RendererProjectPath
    {
        get
        {
            var configured = configuration["Renderer:ProjectPath"];
            if (!string.IsNullOrWhiteSpace(configured))
            {
                return Path.GetFullPath(configured);
            }
            // Default relative to src/PortfolioAi.Api -> ../../apps/portfolio-renderer
            return Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "..", "apps", "portfolio-renderer"));
        }
    }

    public async Task<PreviewBuildResult> BuildPreviewAsync(
        Guid portfolioId,
        PortfolioSpec spec,
        string? themeOverride = null,
        string? accentOverride = null,
        CancellationToken ct = default)
    {
        var rendererDir = RendererProjectPath;
        var scriptPath = Path.Combine(rendererDir, "scripts", "build-from-spec.mjs");
        if (!File.Exists(scriptPath))
        {
            throw new InvalidOperationException($"Astro renderer script not found at '{scriptPath}'.");
        }

        var effectiveTheme = string.IsNullOrWhiteSpace(themeOverride) ? spec.ThemeId : themeOverride.Trim();
        var astroTheme = effectiveTheme.ToLowerInvariant() switch
        {
            "minimal" => "minimal",
            "colorful" => "colorful",
            "editorial" => "editorial",
            "midnight-glass" => "midnight-glass",
            "obsidian-neon" => "obsidian-neon",
            _ => "tech-loaded"
        };
        var effectiveAccent = string.IsNullOrWhiteSpace(accentOverride) ? spec.AccentToken : accentOverride.Trim();

        var portfolioDir = Path.Combine(PreviewsRootPath, portfolioId.ToString("N"));
        var specPath = Path.Combine(portfolioDir, "portfolio.spec.json");
        var outDir = Path.Combine(portfolioDir, "site");
        Directory.CreateDirectory(portfolioDir);

        var specToWrite = spec with { ThemeId = astroTheme, AccentToken = effectiveAccent };
        await File.WriteAllTextAsync(specPath, JsonSerializer.Serialize(specToWrite, JsonOpts), ct);

        await BuildLock.WaitAsync(ct);
        var sw = Stopwatch.StartNew();
        try
        {
            // Clean old output so removed routes never linger
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, recursive: true);
            }

            var psi = new ProcessStartInfo
            {
                FileName = "node",
                WorkingDirectory = rendererDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add(scriptPath);
            psi.ArgumentList.Add("--spec");
            psi.ArgumentList.Add(specPath);
            psi.ArgumentList.Add("--theme");
            psi.ArgumentList.Add(astroTheme);
            psi.ArgumentList.Add("--accent");
            psi.ArgumentList.Add(effectiveAccent);
            psi.ArgumentList.Add("--out");
            psi.ArgumentList.Add(outDir);
            psi.Environment["ASTRO_TELEMETRY_DISABLED"] = "1";

            using var process = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to start Node.js Astro build process.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));
            await process.WaitForExitAsync(timeoutCts.Token);

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            sw.Stop();

            if (process.ExitCode != 0)
            {
                logger.LogError("Astro build failed for {PortfolioId}: {Stderr}\n{Stdout}", portfolioId, stderr, stdout);
                throw new InvalidOperationException($"Static site build failed (exit {process.ExitCode}): {stderr.Trim()}");
            }

            var indexHtml = Path.Combine(outDir, "index.html");
            var htmlBytes = File.Exists(indexHtml) ? new FileInfo(indexHtml).Length : 0;
            var jsCount = Directory.Exists(outDir) ? Directory.GetFiles(outDir, "*.js", SearchOption.AllDirectories).Length : 0;

            return new PreviewBuildResult(
                PortfolioId: portfolioId,
                PreviewUrl: $"/previews/{portfolioId:N}/site/index.html?v={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                ThemeId: astroTheme,
                AccentToken: effectiveAccent,
                BuildMs: sw.ElapsedMilliseconds,
                TotalHtmlBytes: htmlBytes,
                JsFileCount: jsCount);
        }
        finally
        {
            BuildLock.Release();
        }
    }

    public byte[] CreateZipArchive(Guid portfolioId)
    {
        var outDir = Path.Combine(PreviewsRootPath, portfolioId.ToString("N"), "site");
        if (!Directory.Exists(outDir))
        {
            throw new FileNotFoundException("Built static site not found. Build a preview first.");
        }

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
            {
                var relPath = Path.GetRelativePath(outDir, file).Replace('\\', '/');
                // Exclude internal preview helper pages from exported user bundle
                if (relPath.StartsWith("preview/", StringComparison.OrdinalIgnoreCase)) continue;
                archive.CreateEntryFromFile(file, relPath, CompressionLevel.Optimal);
            }
        }
        return ms.ToArray();
    }
}
