// An OG image for a page: its section, title and description, plain black on
// white, drawn as SVG by Satori and rasterised by resvg at 2400 × 1260 (twice
// the 1200 × 630 the sites that show them ask for, so it's sharp on any screen).

import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { Resvg } from '@resvg/resvg-js';
import satori from 'satori';

const require = createRequire(import.meta.url);
const font = (weight) => readFileSync(require.resolve(`@fontsource/inter/files/inter-latin-${weight}-normal.woff`));
const fonts = [
  { name: 'Inter', data: font(400), weight: 400, style: 'normal' },
  { name: 'Inter', data: font(700), weight: 700, style: 'normal' },
];

export const OG_WIDTH = 2400;
export const OG_HEIGHT = 1260;

// Satori takes React-like elements; written out as plain objects, no JSX needed.
const h = (type, style, ...children) => ({ type, props: { style, children: children.length === 1 ? children[0] : children } });

/** The text's width (Satori's px, half the image's): the page less its padding, so long lines wrap inside it. */
const TEXT = OG_WIDTH / 2 - 160;

const clip = (s, n) => (s.length > n ? `${s.slice(0, n - 1).trimEnd()}…` : s);

/** The page's image, as PNG bytes. */
export async function ogImage({ eyebrow, title, description, site }) {
  const big = title.length > 48 ? 64 : 80;
  const tree = h(
    'div',
    { width: '100%', height: '100%', boxSizing: 'border-box', display: 'flex', flexDirection: 'column', justifyContent: 'space-between', padding: '72px 80px', backgroundColor: '#ffffff', color: '#111111', fontFamily: 'Inter', borderTop: '16px solid #111111' },
    h(
      'div',
      { display: 'flex', flexDirection: 'column' },
      h('div', { fontSize: 30, color: '#555555', marginBottom: 28 }, eyebrow),
      h('div', { width: TEXT, fontSize: big, fontWeight: 700, lineHeight: 1.1, letterSpacing: '-0.02em' }, clip(title, 90)),
      description ? h('div', { width: TEXT, fontSize: 34, lineHeight: 1.4, color: '#333333', marginTop: 32 }, clip(description, 180)) : h('div', {}, ''),
    ),
    h(
      'div',
      { display: 'flex', justifyContent: 'space-between', alignItems: 'center', fontSize: 28, color: '#555555', borderTop: '2px solid #dddddd', paddingTop: 28 },
      h('div', { fontWeight: 700, color: '#111111' }, site),
      h('div', {}, 'Building a UI on the town simulation'),
    ),
  );
  const svg = await satori(tree, { width: OG_WIDTH / 2, height: OG_HEIGHT / 2, fonts });
  return new Resvg(svg, { fitTo: { mode: 'width', value: OG_WIDTH }, font: { loadSystemFonts: false } }).render().asPng();
}
