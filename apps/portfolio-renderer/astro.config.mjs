import { defineConfig } from 'astro/config';
import tailwindcss from '@tailwindcss/vite';

// Pure zero-JS static output by default for maximum speed & SEO (95-100 Lighthouse).
// inlineStylesheets: 'always' produces a completely self-contained index.html that renders
// with full Tailwind styles inside subpath preview iframes (/previews/{id}/site/index.html)
// AND when double-clicked locally from a downloaded ZIP (file://).
export default defineConfig({
  output: 'static',
  build: {
    inlineStylesheets: 'always'
  },
  vite: {
    plugins: [tailwindcss()]
  }
});
