import fs from 'node:fs';

// Compare two field-study result folders on the same properties:
// node fieldCompare.mjs artifacts/field/site-before-X artifacts/field/site
// Introduced error over every valid clipped cell, centimeters; run time in milliseconds.
const [beforeDir, afterDir] = process.argv.slice(2);
const load = dir => new Map(fs.readdirSync(dir).filter(f => /^\d{3}\.json$/.test(f))
  .map(f => [f.slice(0, 3), JSON.parse(fs.readFileSync(`${dir}/${f}`, 'utf8'))]));
const before = load(beforeDir), after = load(afterDir);
const q = (x, f) => { const s = [...x].sort((u, v) => u - v); return s.length ? s[Math.min(s.length - 1, Math.floor(f * s.length))] : NaN; };
const both = [...before.keys()].filter(k => after.has(k) && !before.get(k).error && !after.get(k).error);
console.log('declined before/after', [...before.values()].filter(r => r.error).length, [...after.values()].filter(r => r.error).length);
for (const level of ['reduced', 'standard']) {
  const rows = both.filter(k => before.get(k)[level]?.max != null && after.get(k)[level]?.max != null);
  const b = rows.map(k => before.get(k)[level]), a = rows.map(k => after.get(k)[level]);
  const f = s => ['max', 'rms', 'p95'].map(m => `${m} med ${(q(s.map(x => x[m]), .5) * 100).toFixed(2)} p95 ${(q(s.map(x => x[m]), .95) * 100).toFixed(2)}`).join(' | ')
    + ` | gaps ${s.reduce((t, x) => t + x.gaps, 0)}`;
  const changed = rows.filter((_, i) => Math.abs(a[i].max - b[i].max) > 1e-9 || Math.abs(a[i].rms - b[i].rms) > 1e-12).length;
  console.log(`\n${level} (${rows.length} properties, ${changed} changed)`);
  console.log(' before', f(b));
  console.log(' after ', f(a));
  console.log(' worse max', rows.filter((_, i) => a[i].max > b[i].max + 1e-9).length,
    'worse rms', rows.filter((_, i) => a[i].rms > b[i].rms + 1e-12).length,
    'more gaps', rows.filter((_, i) => a[i].gaps > b[i].gaps).length);
}
const ms = d => both.map(k => d.get(k).ms);
console.log('\n1,600-point run ms: median before', q(ms(before), .5).toFixed(0), 'after', q(ms(after), .5).toFixed(0),
  '| p95 before', q(ms(before), .95).toFixed(0), 'after', q(ms(after), .95).toFixed(0));
