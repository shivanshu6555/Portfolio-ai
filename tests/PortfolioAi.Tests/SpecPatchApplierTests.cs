using System.Text.Json;
using PortfolioAi.AiPipeline.Services;
using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Tests;

public sealed class SpecPatchApplierTests
{
    private static PortfolioSpec CreateBaseSpec() => new()
    {
        ThemeId = "midnight-glass",
        AccentToken = "aurora",
        SectionOrder = ["hero", "about", "experience", "projects", "skills", "contact"],
        Hero = new HeroSection
        {
            DisplayName = "Riya Verma",
            Headline = "Full-Stack Engineer",
            Tagline = "Building web apps"
        },
        About = new AboutSection
        {
            Bio = "Engineer with 6 years experience.",
            Highlights = ["Fast APIs"]
        },
        SkillGroups = [new SkillGroup { Category = "Core", Items = [".NET", "Angular"] }],
        Experience = [new ExperienceItem { Company = "Northwind", Role = "Developer", Highlights = ["Built API"] }],
        Projects = [new ProjectItem { Name = "PortfolioAi", Description = "Builder", TechStack = [".NET"] }],
        Contact = new ContactSection { UseContactForm = true },
        Seo = new SeoMeta { Title = "Riya", Description = "Bio" }
    };

    [Fact]
    public void Apply_EditsNestedTextListsSectionOrderAndDesignOverrides()
    {
        var spec = CreateBaseSpec();
        var orderJson = JsonSerializer.Deserialize<JsonElement>("[\"hero\",\"projects\",\"experience\",\"contact\"]");

        var result = SpecPatchApplier.Apply(spec,
        [
            new() { Op = "replace", Path = "/hero/headline", Value = "Senior .NET & AI Architect" },
            new() { Op = "replace", Path = "/about/bio", Value = "Leading cloud and AI platform engineering." },
            new() { Op = "replace", Path = "/projects/0/impact", Value = "Reduced tokens by 90%" },
            new() { Op = "add", Path = "/skillGroups/0/items/-", Value = "Kubernetes" },
            new() { Op = "replace", Path = "/experience/0/highlights/0", Value = "Scaled APIs to 1M req/day" },
            new() { Op = "replace", Path = "/sectionOrder", Value = orderJson },
            new() { Op = "replace", Path = "/design/density", Value = "compact" },
            new() { Op = "replace", Path = "/design/radius", Value = "sharp" },
            new() { Op = "replace", Path = "/design/fontStyle", Value = "serif" },
            new() { Op = "replace", Path = "/design/maxWidth", Value = "wide" }
        ]);

        Assert.Empty(result.RejectedOperations);
        Assert.Equal("Senior .NET & AI Architect", result.UpdatedSpec.Hero.Headline);
        Assert.Equal("Leading cloud and AI platform engineering.", result.UpdatedSpec.About.Bio);
        Assert.Equal("Reduced tokens by 90%", result.UpdatedSpec.Projects[0].Impact);
        Assert.Contains("Kubernetes", result.UpdatedSpec.SkillGroups[0].Items);
        Assert.Equal("Scaled APIs to 1M req/day", result.UpdatedSpec.Experience[0].Highlights[0]);
        Assert.Equal(["hero", "projects", "experience", "contact"], result.UpdatedSpec.SectionOrder);
        Assert.Equal("compact", result.UpdatedSpec.Design!.Density);
        Assert.Equal("sharp", result.UpdatedSpec.Design.Radius);
        Assert.Equal("serif", result.UpdatedSpec.Design.FontStyle);
        Assert.Equal("wide", result.UpdatedSpec.Design.MaxWidth);
    }

    [Fact]
    public void Apply_RejectsInvalidDesignValuesAndUnknownPaths()
    {
        var spec = CreateBaseSpec();

        var result = SpecPatchApplier.Apply(spec,
        [
            new() { Op = "replace", Path = "/design/radius", Value = "999px;background:red" },
            new() { Op = "replace", Path = "/contact/publicEmail", Value = "leak@secret.com" },
            new() { Op = "replace", Path = "/rawCss/body", Value = "color:red" }
        ]);

        Assert.Empty(result.AppliedOperations);
        Assert.Equal(3, result.RejectedOperations.Count);
        Assert.Null(result.UpdatedSpec.Contact.PublicEmail);
    }
}
