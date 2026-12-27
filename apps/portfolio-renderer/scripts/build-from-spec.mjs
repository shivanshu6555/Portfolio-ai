import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

/**
 * CLI wrapper invoked by the .NET static build worker (or manually):
 *   node scripts/build-from-spec.mjs --spec ./data/sample-spec.json --theme minimal --accent emerald --out ./dist-minimal
 */
const args = process.argv.slice(2);
const readArg = (flag) => {
  const idx = args.indexOf(flag);
  return idx >= 0 && idx + 1 < args.length ? args[idx + 1] : undefined;
};

const specPath = readArg('--spec') ?? path.resolve(process.cwd(), 'data', 'sample-spec.json');
const themeOverride = readArg('--theme');
const accentOverride = readArg('--accent');
const outDir = readArg('--out');

const astroBin = path.resolve(process.cwd(), 'node_modules', 'astro', 'astro.js');
if (!fs.existsSync(astroBin)) {
  console.error(`Astro CLI not found at ${astroBin}. Run 'npm install' in apps/portfolio-renderer first.`);
  process.exit(1);
}

const astroArgs = [astroBin, 'build'];
if (outDir) {
  astroArgs.push('--outDir', path.resolve(outDir));
}

const env = {
  ...process.env,
  ASTRO_TELEMETRY_DISABLED: '1',
  PORTFOLIO_SPEC_PATH: path.resolve(specPath),
  ...(themeOverride ? { PORTFOLIO_THEME_OVERRIDE: themeOverride } : {}),
  ...(accentOverride ? { PORTFOLIO_ACCENT_OVERRIDE: accentOverride } : {})
};

console.log(`Building portfolio from ${env.PORTFOLIO_SPEC_PATH}` + (themeOverride ? ` (theme=${themeOverride})` : ''));

// Invoke node directly (shell: false) so paths with spaces (e.g. C:\Users\HITECH COMPUTERS)
// never split and zero shell-injection surface exists.
const result = spawnSync(process.execPath, astroArgs, {
  stdio: 'inherit',
  env,
  shell: false
});

process.exit(result.status ?? 1);
