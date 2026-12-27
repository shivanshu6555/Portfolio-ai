using PortfolioAi.AiPipeline.Abstractions;

namespace PortfolioAi.AiPipeline.Rag;

/// <summary>
/// Curated sample portfolio blueprint chunks (NOT raw HTML dumps).
/// Compact 30–80 token records give high design/tone signal while minimizing prompt token cost.
/// </summary>
public static class SampleBlueprintSeed
{
    public static readonly IReadOnlyList<RagBlueprintChunk> Chunks =
    [
        new("bp-tech-layout-1", "tech-loaded", "layout", "Full-Stack / AI Engineer",
            "Section order: hero, about, skills, projects, experience, certifications, contact. Lead with 3 quantified projects above experience timeline. Use crisp monospace stack tags."),
        new("bp-tech-tone-1", "tech-loaded", "copy_tone", "Full-Stack / AI Engineer",
            "Headline pattern: '<Seniority> <Core Stack> Engineer building <AI/Product Outcome>'. Bio: 2–3 sentences linking reliability engineering, cloud scale, and practical LLM/RAG systems."),
        new("bp-tech-token-1", "tech-loaded", "design_token", "Backend / FDE",
            "High-contrast dark surface (#0B1120) with cyan (#38BDF8) accent. Highlight latency, throughput, or cost savings concisely inside project impact pills."),

        new("bp-min-layout-1", "minimal", "layout", "Senior Engineer / Architect",
            "Section order: hero, about, experience, projects, skills, education, contact. Emphasize calm readability, 1 focused CTA, and short 1–2 line bullets per role."),
        new("bp-min-tone-1", "minimal", "copy_tone", "Senior Engineer / Architect",
            "Avoid buzzword stuffing. Lead with verbs: Architected, Shipped, Reduced, Led. Keep tagline under 120 chars and bio under 3 sentences."),
        new("bp-min-token-1", "minimal", "design_token", "Consultant / Lead",
            "Light editorial canvas (#FAFAFA), crisp charcoal text (#111827), subtle borders, slate or emerald accent."),

        new("bp-col-layout-1", "colorful", "layout", "Frontend / Designer",
            "Section order: hero, about, projects, skills, experience, education, contact. Place visually scannable bento project cards immediately below a short bold intro."),
        new("bp-col-tone-1", "colorful", "copy_tone", "Frontend / Designer",
            "Warm, confident, energetic voice. Focus on user delight, craft, accessibility, and interactive product thinking."),

        new("bp-ed-layout-1", "editorial", "layout", "Engineering Leader / FDE Lead",
            "Section order: hero, about, experience, projects, education, certifications, contact. Frame top projects as concise problem -> approach -> measurable result case studies."),
        new("bp-ed-tone-1", "editorial", "copy_tone", "Engineering Leader / FDE Lead",
            "Measured, strategic narrative tone explaining trade-offs, stakeholder alignment, and long-term business value."),

        new("bp-mg-layout-1", "midnight-glass", "layout", "Product / AI Engineer",
            "Section order: hero, about, projects, skills, experience, certifications, education, contact. Present highlights and project cards inside airy frosted glass panels over deep obsidian aurora tones."),
        new("bp-mg-tone-1", "midnight-glass", "copy_tone", "Product / AI Engineer",
            "Calm, confident, future-forward phrasing balancing visual polish with crisp engineering metrics."),

        new("bp-on-layout-1", "obsidian-neon", "layout", "Creative / Systems Engineer",
            "Section order: hero, about, projects, skills, experience, certifications, education, contact. Lead with bold headline and numbered high-contrast project showcase cards."),
        new("bp-on-tone-1", "obsidian-neon", "copy_tone", "Creative / Systems Engineer",
            "Punchy, direct, high-energy builder voice. Short sentences, strong verbs, clear measurable impact.")
    ];
}
