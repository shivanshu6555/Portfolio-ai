using System.Text.Json;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.AiPipeline.Services;

/// <summary>
/// Safe RFC 6902-style patch engine for PortfolioSpec.
/// Supports editing ANY text field, list/array item, section order, and strictly allowlisted
/// minor design overrides (density, radius, headingScale, fontStyle, maxWidth, accentToken, themeId).
/// </summary>
public static class SpecPatchApplier
{
    private static readonly HashSet<string> AllowedDensities = new(StringComparer.OrdinalIgnoreCase) { "compact", "default", "spacious" };
    private static readonly HashSet<string> AllowedRadii = new(StringComparer.OrdinalIgnoreCase) { "sharp", "default", "rounded", "pill" };
    private static readonly HashSet<string> AllowedHeadingScales = new(StringComparer.OrdinalIgnoreCase) { "compact", "default", "bold" };
    private static readonly HashSet<string> AllowedFontStyles = new(StringComparer.OrdinalIgnoreCase) { "default", "sans", "mono", "serif" };
    private static readonly HashSet<string> AllowedMaxWidths = new(StringComparer.OrdinalIgnoreCase) { "narrow", "default", "wide" };

    public sealed record ApplyResult(
        PortfolioSpec UpdatedSpec,
        List<SpecPatchOperation> AppliedOperations,
        List<string> RejectedOperations,
        string? RequestedThemeId);

    public static ApplyResult Apply(PortfolioSpec spec, IEnumerable<SpecPatchOperation> patches)
    {
        var current = spec;
        var applied = new List<SpecPatchOperation>();
        var rejected = new List<string>();
        string? requestedThemeId = null;

        foreach (var patch in patches)
        {
            if (string.IsNullOrWhiteSpace(patch.Path))
            {
                rejected.Add("Skipped patch with empty path.");
                continue;
            }

            var op = patch.Op?.Trim().ToLowerInvariant() ?? "replace";
            var segments = patch.Path.Trim().TrimStart('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                rejected.Add($"Skipped invalid path '{patch.Path}'.");
                continue;
            }

            var handled = TryApplySingle(ref current, op, segments, patch.Value, ref requestedThemeId, out var rejectReason);
            if (handled)
            {
                applied.Add(patch);
            }
            else if (!string.IsNullOrEmpty(rejectReason))
            {
                rejected.Add(rejectReason);
            }
        }

        return new ApplyResult(current, applied, rejected, requestedThemeId);
    }

    private static bool TryApplySingle(
        ref PortfolioSpec spec,
        string op,
        string[] seg,
        object? rawValue,
        ref string? requestedThemeId,
        out string? rejectReason)
    {
        rejectReason = null;
        var root = seg[0].ToLowerInvariant();
        var design = spec.Design ?? new DesignOverrides();

        switch (root)
        {
            case "themeid":
                requestedThemeId = AsString(rawValue)?.ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(requestedThemeId))
                {
                    rejectReason = "Invalid themeId value.";
                    return false;
                }
                // Actual theme swap + entitlement check is performed by PortfolioPipelineService
                return true;

            case "accenttoken":
                var accent = AsString(rawValue)?.ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(accent)) { rejectReason = "Empty accentToken."; return false; }
                spec = spec with { AccentToken = accent };
                return true;

            case "sectionorder":
                var order = AsStringList(rawValue);
                if (order.Count == 0) { rejectReason = "sectionOrder must be a non-empty string array."; return false; }
                spec = spec with { SectionOrder = order.Select(s => s.ToLowerInvariant()).Distinct().ToList() };
                return true;

            case "design" when seg.Length >= 2:
                return ApplyDesignOverride(ref spec, design, seg[1].ToLowerInvariant(), AsString(rawValue)?.ToLowerInvariant(), out rejectReason);

            case "hero" when seg.Length >= 2:
                return ApplyHero(ref spec, seg[1].ToLowerInvariant(), AsString(rawValue), out rejectReason);

            case "about" when seg.Length >= 2:
                return ApplyAbout(ref spec, op, seg, rawValue, out rejectReason);

            case "seo" when seg.Length >= 2:
                var seoVal = AsString(rawValue) ?? string.Empty;
                spec = seg[1].ToLowerInvariant() switch
                {
                    "title" => spec with { Seo = spec.Seo with { Title = seoVal } },
                    "description" => spec with { Seo = spec.Seo with { Description = seoVal } },
                    _ => spec
                };
                return seg[1].ToLowerInvariant() is "title" or "description";

            case "contact" when seg.Length >= 2:
                return ApplyContact(ref spec, seg[1].ToLowerInvariant(), rawValue, out rejectReason);

            case "certifications":
                var updatedCerts = ApplyStringArrayOp(spec.Certifications, op, seg.Skip(1).ToArray(), rawValue, out rejectReason);
                if (updatedCerts is null) return false;
                spec = spec with { Certifications = updatedCerts };
                return true;

            case "skillgroups" when seg.Length >= 2 && int.TryParse(seg[1], out var sgIdx):
                return ApplySkillGroup(ref spec, op, sgIdx, seg.Skip(2).ToArray(), rawValue, out rejectReason);

            case "experience" when seg.Length >= 2 && int.TryParse(seg[1], out var expIdx):
                return ApplyExperience(ref spec, op, expIdx, seg.Skip(2).ToArray(), rawValue, out rejectReason);

            case "projects" when seg.Length >= 2 && int.TryParse(seg[1], out var projIdx):
                return ApplyProject(ref spec, op, projIdx, seg.Skip(2).ToArray(), rawValue, out rejectReason);

            case "education" when seg.Length >= 2 && int.TryParse(seg[1], out var eduIdx):
                return ApplyEducation(ref spec, eduIdx, seg.Skip(2).ToArray(), rawValue, out rejectReason);

            default:
                rejectReason = $"Unsupported patch path '/{string.Join('/', seg)}'.";
                return false;
        }
    }

    private static bool ApplyDesignOverride(
        ref PortfolioSpec spec,
        DesignOverrides design,
        string prop,
        string? value,
        out string? rejectReason)
    {
        rejectReason = null;
        if (string.IsNullOrWhiteSpace(value)) { rejectReason = $"Empty value for design.{prop}."; return false; }

        switch (prop)
        {
            case "density" when AllowedDensities.Contains(value):
                spec = spec with { Design = design with { Density = value } };
                return true;
            case "radius" when AllowedRadii.Contains(value):
                spec = spec with { Design = design with { Radius = value } };
                return true;
            case "headingscale" when AllowedHeadingScales.Contains(value):
                spec = spec with { Design = design with { HeadingScale = value } };
                return true;
            case "fontstyle" when AllowedFontStyles.Contains(value):
                spec = spec with { Design = design with { FontStyle = value } };
                return true;
            case "maxwidth" when AllowedMaxWidths.Contains(value):
                spec = spec with { Design = design with { MaxWidth = value } };
                return true;
            default:
                rejectReason = $"Value '{value}' is not allowed for /design/{prop}.";
                return false;
        }
    }

    private static bool ApplyHero(ref PortfolioSpec spec, string prop, string? value, out string? rejectReason)
    {
        rejectReason = null;
        var val = value ?? string.Empty;
        switch (prop)
        {
            case "displayname": spec = spec with { Hero = spec.Hero with { DisplayName = val } }; return true;
            case "headline": spec = spec with { Hero = spec.Hero with { Headline = val } }; return true;
            case "tagline": spec = spec with { Hero = spec.Hero with { Tagline = val } }; return true;
            case "primaryctalabel": spec = spec with { Hero = spec.Hero with { PrimaryCtaLabel = val } }; return true;
            case "primaryctatarget": spec = spec with { Hero = spec.Hero with { PrimaryCtaTarget = val } }; return true;
            case "secondaryctalabel": spec = spec with { Hero = spec.Hero with { SecondaryCtaLabel = value } }; return true;
            case "secondaryctatarget": spec = spec with { Hero = spec.Hero with { SecondaryCtaTarget = value } }; return true;
            default: rejectReason = $"Unsupported hero field '{prop}'."; return false;
        }
    }

    private static bool ApplyAbout(ref PortfolioSpec spec, string op, string[] seg, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        var prop = seg[1].ToLowerInvariant();
        switch (prop)
        {
            case "bio": spec = spec with { About = spec.About with { Bio = AsString(rawValue) ?? string.Empty } }; return true;
            case "location": spec = spec with { About = spec.About with { Location = AsString(rawValue) } }; return true;
            case "availability": spec = spec with { About = spec.About with { Availability = AsString(rawValue) } }; return true;
            case "highlights":
                var list = ApplyStringArrayOp(spec.About.Highlights, op, seg.Skip(2).ToArray(), rawValue, out rejectReason);
                if (list is null) return false;
                spec = spec with { About = spec.About with { Highlights = list } };
                return true;
            default: rejectReason = $"Unsupported about field '{prop}'."; return false;
        }
    }

    private static bool ApplyContact(ref PortfolioSpec spec, string prop, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        switch (prop)
        {
            case "usecontactform":
                if (rawValue is JsonElement je && (je.ValueKind == JsonValueKind.True || je.ValueKind == JsonValueKind.False))
                    spec = spec with { Contact = spec.Contact with { UseContactForm = je.GetBoolean() } };
                else if (bool.TryParse(AsString(rawValue), out var b))
                    spec = spec with { Contact = spec.Contact with { UseContactForm = b } };
                else { rejectReason = "Invalid boolean for contact.useContactForm."; return false; }
                return true;
            case "linkedinurl": spec = spec with { Contact = spec.Contact with { LinkedInUrl = AsString(rawValue) } }; return true;
            case "githuburl": spec = spec with { Contact = spec.Contact with { GitHubUrl = AsString(rawValue) } }; return true;
            case "websiteurl": spec = spec with { Contact = spec.Contact with { WebsiteUrl = AsString(rawValue) } }; return true;
            default: rejectReason = $"Unsupported or protected contact field '{prop}'."; return false;
        }
    }

    private static bool ApplySkillGroup(ref PortfolioSpec spec, string op, int idx, string[] rest, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        if (idx < 0 || idx >= spec.SkillGroups.Count || rest.Length == 0)
        {
            rejectReason = $"SkillGroup index {idx} out of range.";
            return false;
        }

        var list = spec.SkillGroups.ToList();
        var group = list[idx];
        var prop = rest[0].ToLowerInvariant();

        if (prop == "category")
        {
            list[idx] = group with { Category = AsString(rawValue) ?? group.Category };
        }
        else if (prop == "items")
        {
            var items = ApplyStringArrayOp(group.Items, op, rest.Skip(1).ToArray(), rawValue, out rejectReason);
            if (items is null) return false;
            list[idx] = group with { Items = items };
        }
        else
        {
            rejectReason = $"Unsupported skillGroup field '{prop}'.";
            return false;
        }

        spec = spec with { SkillGroups = list };
        return true;
    }

    private static bool ApplyExperience(ref PortfolioSpec spec, string op, int idx, string[] rest, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        if (idx < 0 || idx >= spec.Experience.Count || rest.Length == 0)
        {
            rejectReason = $"Experience index {idx} out of range.";
            return false;
        }

        var list = spec.Experience.ToList();
        var exp = list[idx];
        var prop = rest[0].ToLowerInvariant();

        switch (prop)
        {
            case "company": list[idx] = exp with { Company = AsString(rawValue) ?? exp.Company }; break;
            case "role": list[idx] = exp with { Role = AsString(rawValue) ?? exp.Role }; break;
            case "startdate": list[idx] = exp with { StartDate = AsString(rawValue) }; break;
            case "enddate": list[idx] = exp with { EndDate = AsString(rawValue) }; break;
            case "highlights":
                var hl = ApplyStringArrayOp(exp.Highlights, op, rest.Skip(1).ToArray(), rawValue, out rejectReason);
                if (hl is null) return false;
                list[idx] = exp with { Highlights = hl };
                break;
            default:
                rejectReason = $"Unsupported experience field '{prop}'.";
                return false;
        }

        spec = spec with { Experience = list };
        return true;
    }

    private static bool ApplyProject(ref PortfolioSpec spec, string op, int idx, string[] rest, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        if (idx < 0 || idx >= spec.Projects.Count || rest.Length == 0)
        {
            rejectReason = $"Project index {idx} out of range.";
            return false;
        }

        var list = spec.Projects.ToList();
        var proj = list[idx];
        var prop = rest[0].ToLowerInvariant();

        switch (prop)
        {
            case "name": list[idx] = proj with { Name = AsString(rawValue) ?? proj.Name }; break;
            case "description": list[idx] = proj with { Description = AsString(rawValue) }; break;
            case "impact": list[idx] = proj with { Impact = AsString(rawValue) }; break;
            case "url": list[idx] = proj with { Url = AsString(rawValue) }; break;
            case "techstack":
                var ts = ApplyStringArrayOp(proj.TechStack, op, rest.Skip(1).ToArray(), rawValue, out rejectReason);
                if (ts is null) return false;
                list[idx] = proj with { TechStack = ts };
                break;
            default:
                rejectReason = $"Unsupported project field '{prop}'.";
                return false;
        }

        spec = spec with { Projects = list };
        return true;
    }

    private static bool ApplyEducation(ref PortfolioSpec spec, int idx, string[] rest, object? rawValue, out string? rejectReason)
    {
        rejectReason = null;
        if (idx < 0 || idx >= spec.Education.Count || rest.Length == 0)
        {
            rejectReason = $"Education index {idx} out of range.";
            return false;
        }

        var list = spec.Education.ToList();
        var edu = list[idx];
        var prop = rest[0].ToLowerInvariant();

        switch (prop)
        {
            case "institution": list[idx] = edu with { Institution = AsString(rawValue) ?? edu.Institution }; break;
            case "degree": list[idx] = edu with { Degree = AsString(rawValue) }; break;
            case "graduationyear": list[idx] = edu with { GraduationYear = AsString(rawValue) }; break;
            default:
                rejectReason = $"Unsupported education field '{prop}'.";
                return false;
        }

        spec = spec with { Education = list };
        return true;
    }

    private static List<string>? ApplyStringArrayOp(
        List<string> source,
        string op,
        string[] rest,
        object? rawValue,
        out string? rejectReason)
    {
        rejectReason = null;
        var list = source.ToList();

        // Whole array replacement (e.g. /about/highlights = ["a", "b"])
        if (rest.Length == 0)
        {
            if (op == "remove") return [];
            var items = AsStringList(rawValue);
            if (items.Count > 0) return items;
            var single = AsString(rawValue);
            if (op == "add" && !string.IsNullOrWhiteSpace(single))
            {
                list.Add(single);
                return list;
            }
            rejectReason = "Expected a string array value.";
            return null;
        }

        var idxToken = rest[0];
        if (idxToken == "-" && op is "add" or "replace")
        {
            var val = AsString(rawValue);
            if (string.IsNullOrWhiteSpace(val)) { rejectReason = "Empty value for array append."; return null; }
            list.Add(val);
            return list;
        }

        if (!int.TryParse(idxToken, out var idx))
        {
            rejectReason = $"Invalid array index '{idxToken}'.";
            return null;
        }

        if (op == "remove")
        {
            if (idx >= 0 && idx < list.Count) list.RemoveAt(idx);
            return list;
        }

        var strVal = AsString(rawValue);
        if (string.IsNullOrWhiteSpace(strVal)) { rejectReason = "Empty value for array edit."; return null; }

        if (op == "add")
        {
            idx = Math.Clamp(idx, 0, list.Count);
            list.Insert(idx, strVal);
            return list;
        }

        if (idx < 0 || idx >= list.Count)
        {
            rejectReason = $"Array index {idx} out of range.";
            return null;
        }

        list[idx] = strVal;
        return list;
    }

    private static string? AsString(object? value) => value switch
    {
        null => null,
        string s => s.Trim(),
        JsonElement je when je.ValueKind == JsonValueKind.String => je.GetString()?.Trim(),
        JsonElement je when je.ValueKind == JsonValueKind.Null => null,
        JsonElement je => je.ToString().Trim(),
        _ => value.ToString()?.Trim()
    };

    private static List<string> AsStringList(object? value)
    {
        if (value is JsonElement je && je.ValueKind == JsonValueKind.Array)
        {
            return je.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()?.Trim() ?? string.Empty)
                .Where(s => s.Length > 0)
                .ToList();
        }

        if (value is IEnumerable<string> seq)
        {
            return seq.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList();
        }

        return [];
    }
}
