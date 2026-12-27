using PortfolioAi.Contracts.Models;

namespace PortfolioAi.Tests;

public sealed class MandatoryChecklistTests
{
    [Fact]
    public void Evaluate_EmptyProfile_FlagsAllMandatoryFields()
    {
        var result = MandatoryChecklistEvaluator.Evaluate(new ExtractedProfile(), selectedThemeId: null);

        Assert.False(result.IsReadyToBuild);
        var fields = result.MissingMandatoryFields.Select(m => m.Field).ToHashSet();
        Assert.Contains("fullName", fields);
        Assert.Contains("headline", fields);
        Assert.Contains("summary", fields);
        Assert.Contains("contact", fields);
        Assert.Contains("skills", fields);
        Assert.Contains("proofOfWork", fields);
        Assert.Contains("themeId", fields);
    }

    [Fact]
    public void Evaluate_CompleteProfileWithContactForm_IsReadyToBuild()
    {
        var profile = new ExtractedProfile
        {
            FullName = "Aarav Sharma",
            FullNameConfidence = 0.95,
            Headline = "Senior .NET & Angular Full-Stack Engineer",
            HeadlineConfidence = 0.90,
            Summary = "Full-stack engineer with 6 years building scalable .NET APIs, Angular apps, and RAG-powered AI systems.",
            SummaryConfidence = 0.92,
            Skills = [".NET", "C#", "Angular", "PostgreSQL", "Docker"],
            Experience = [new ExperienceItem { Company = "Contoso Tech", Role = "Senior Engineer" }]
        };

        var result = MandatoryChecklistEvaluator.Evaluate(profile, "tech-loaded", useContactForm: true);

        Assert.True(result.IsReadyToBuild);
        Assert.Empty(result.MissingMandatoryFields);
    }
}
