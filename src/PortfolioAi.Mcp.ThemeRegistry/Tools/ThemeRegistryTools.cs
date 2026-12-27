using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PortfolioAi.Contracts.Models;
using PortfolioAi.Mcp.ThemeRegistry.Data;

namespace PortfolioAi.Mcp.ThemeRegistry.Tools;

[McpServerToolType]
public static class ThemeRegistryTools
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool(Name = "list_themes")]
    [Description("Lists all available portfolio themes, including tier (free/pro), target roles, and accent options.")]
    public static string ListThemes(
        [Description("Optional tier filter: 'free' or 'pro'. Leave empty for all.")] string? tier = null)
    {
        var items = ThemeCatalog.Themes
            .Where(t => string.IsNullOrWhiteSpace(tier) || string.Equals(t.RequiredTier, tier.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Description,
                t.RequiredTier,
                t.BestForRoles,
                t.AccentOptions
            });

        return JsonSerializer.Serialize(items, JsonOpts);
    }

    [McpServerTool(Name = "get_theme_schema")]
    [Description("Returns full constraints, allowed sections, character limits, and default Astro/Tailwind CSS design tokens for a theme.")]
    public static string GetThemeSchema(
        [Description("Theme ID such as 'minimal', 'tech-loaded', 'colorful', or 'editorial'.")] string themeId)
    {
        var theme = ThemeCatalog.GetById(themeId);
        if (theme is null)
        {
            return JsonSerializer.Serialize(new
            {
                error = $"Theme '{themeId}' not found.",
                availableThemes = ThemeCatalog.Themes.Select(t => t.Id)
            }, JsonOpts);
        }

        return JsonSerializer.Serialize(theme, JsonOpts);
    }

    [McpServerTool(Name = "get_section_constraints")]
    [Description("Returns the ordered list of allowed section IDs and max character limits for a given theme.")]
    public static string GetSectionConstraints(
        [Description("Theme ID such as 'minimal' or 'tech-loaded'.")] string themeId)
    {
        var theme = ThemeCatalog.GetById(themeId);
        if (theme is null)
        {
            return JsonSerializer.Serialize(new { error = $"Theme '{themeId}' not found." }, JsonOpts);
        }

        return JsonSerializer.Serialize(new
        {
            themeId = theme.Id,
            theme.AllowedSections,
            theme.MaxCharLimits
        }, JsonOpts);
    }

    [McpServerTool(Name = "validate_spec_against_theme")]
    [Description("Validates a generated PortfolioSpec JSON payload against the chosen theme's allowed sections, accent options, and character limits.")]
    public static string ValidateSpecAgainstTheme(
        [Description("Serialized PortfolioSpec JSON string.")] string portfolioSpecJson)
    {
        try
        {
            var spec = JsonSerializer.Deserialize<PortfolioSpec>(portfolioSpecJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (spec is null)
            {
                return JsonSerializer.Serialize(new ThemeValidationResult(false, ["PortfolioSpec JSON deserialized to null."]), JsonOpts);
            }

            var result = ThemeCatalog.ValidateSpec(spec);
            return JsonSerializer.Serialize(result, JsonOpts);
        }
        catch (JsonException ex)
        {
            return JsonSerializer.Serialize(new ThemeValidationResult(false, [$"Invalid JSON: {ex.Message}"]), JsonOpts);
        }
    }
}
