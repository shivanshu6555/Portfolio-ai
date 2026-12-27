# PortfolioAi — Astro + Tailwind Static Portfolio Renderer

Zero-JS static site generator that consumes the compact `PortfolioSpec` JSON produced by `PortfolioAi.Api` (~1.2k–2.8k tokens) and compiles it into fast, SEO-ready HTML/CSS portfolios.

## Included Themes (Zero-Token Switching!)
- **`minimal`** — Light Swiss-inspired layout with hairline borders, monogram header, and clean reading rhythm. Accents: `slate`, `emerald`, `indigo`, `amber`.
- **`tech-loaded`** — Dark developer-first layout with subtle grid/glow, JetBrains Mono headers, terminal profile card, architecture project cards, and timeline. Accents: `cyan`, `violet`, `lime`, `rose`.

## Commands
```powershell
npm install
npm run dev       # Local preview: /, /preview/minimal, /preview/tech-loaded
npm run build     # Builds dist/ from data/sample-spec.json
```

### Build Any Generated `PortfolioSpec` JSON (CLI / .NET Worker)
```powershell
# Use the theme inside the JSON file
node scripts/build-from-spec.mjs --spec ./data/sample-spec.json --out ./dist

# Zero-token override to Minimal theme with emerald accent
node scripts/build-from-spec.mjs --spec ./data/sample-spec.json --theme minimal --accent emerald --out ./dist-minimal
```

You can also pass environment variables directly to `astro build`:
- `PORTFOLIO_SPEC_PATH` — path to generated `portfolio.spec.json`
- `PORTFOLIO_THEME_OVERRIDE` — `minimal` or `tech-loaded`
- `PORTFOLIO_ACCENT_OVERRIDE` — e.g. `emerald`, `indigo`, `cyan`, `violet`, `lime`, `rose`
