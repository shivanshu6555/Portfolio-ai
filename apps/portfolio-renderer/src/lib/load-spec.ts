import fs from 'node:fs';
import path from 'node:path';
import type { PortfolioSpec } from '../types/portfolio-spec';

const DEFAULT_SPEC_PATH = path.resolve(process.cwd(), 'data', 'sample-spec.json');

/**
 * Loads the active PortfolioSpec JSON from PORTFOLIO_SPEC_PATH (used by the .NET build worker)
 * or falls back to data/sample-spec.json for local preview/development.
 */
export function loadActivePortfolioSpec(): PortfolioSpec {
  const specPath = process.env.PORTFOLIO_SPEC_PATH
    ? path.resolve(process.env.PORTFOLIO_SPEC_PATH)
    : DEFAULT_SPEC_PATH;

  if (!fs.existsSync(specPath)) {
    throw new Error(`PortfolioSpec JSON not found at: ${specPath}`);
  }

  const raw = fs.readFileSync(specPath, 'utf-8');
  const parsed = JSON.parse(raw) as PortfolioSpec;

  const themeOverride = process.env.PORTFOLIO_THEME_OVERRIDE?.trim();
  if (themeOverride) {
    parsed.themeId = themeOverride;
  }

  const accentOverride = process.env.PORTFOLIO_ACCENT_OVERRIDE?.trim();
  if (accentOverride) {
    parsed.accentToken = accentOverride;
  }

  return parsed;
}
