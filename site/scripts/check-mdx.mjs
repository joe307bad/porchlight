// Compiles MDX files (all under src/content by default) without building the site: a quick check that each parses.
//   node scripts/check-mdx.mjs [file ...]

import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import { compile } from '@mdx-js/mdx';
import remarkFrontmatter from 'remark-frontmatter';
import remarkGfm from 'remark-gfm';
import remarkMdxFrontmatter from 'remark-mdx-frontmatter';

const walk = (dir) => readdirSync(dir).flatMap((f) => (statSync(join(dir, f)).isDirectory() ? walk(join(dir, f)) : f.endsWith('.mdx') ? [join(dir, f)] : []));
const files = process.argv.length > 2 ? process.argv.slice(2) : walk(new URL('../src/content', import.meta.url).pathname);
let bad = 0;
for (const f of files) {
  try {
    await compile(readFileSync(f, 'utf8'), { remarkPlugins: [remarkGfm, remarkFrontmatter, [remarkMdxFrontmatter, { name: 'frontmatter' }]] });
  } catch (err) {
    bad++;
    console.error(`${f}: ${err.message}`);
  }
}
console.log(`${files.length - bad} of ${files.length} compiled`);
process.exit(bad ? 1 : 0);
