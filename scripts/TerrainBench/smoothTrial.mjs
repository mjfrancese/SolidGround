import fs from 'node:fs';

// Does light Gaussian smoothing of the 1 m source reduce error against surveyed ground?
// Bilinear at the survey coordinate (pixel coordinates from the window's top-left corner).
// Reports |source - survey| in centimeters, by cover group and project split.
const root = 'artifacts/ground/national/';
const sites = fs.readdirSync(root).map(f => JSON.parse(fs.readFileSync(root + f, 'utf8'))).filter(p => p.values);
const N = 65;
const blur = (v, s) => {
  if (!s) return v;
  const r = Math.ceil(3 * s), k = Array.from({ length: 2 * r + 1 }, (_, i) => Math.exp(-((i - r) ** 2) / (2 * s * s)));
  const pass = (src, dx, dy) => src.map((_, i) => {
    const x = i % N, y = Math.floor(i / N); let a = 0, w = 0;
    for (let j = -r; j <= r; j++) { const xx = x + j * dx, yy = y + j * dy; if (xx < 0 || yy < 0 || xx >= N || yy >= N) continue; a += src[yy * N + xx] * k[j + r]; w += k[j + r]; }
    return a / w;
  });
  return pass(pass(v, 1, 0), 0, 1);
};
const at = (v, x, y) => {
  const c = x - .5, r = y - .5, c0 = Math.floor(c), r0 = Math.floor(r), fc = c - c0, fr = r - r0;
  const g = (rr, cc) => v[rr * N + cc];
  return g(r0, c0) * (1 - fc) * (1 - fr) + g(r0, c0 + 1) * fc * (1 - fr) + g(r0 + 1, c0) * (1 - fc) * fr + g(r0 + 1, c0 + 1) * fc * fr;
};
const q = (a, f) => { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(f * s.length))]; };
const groups = { tuning: p => p.project % 5 !== 0, held: p => p.project % 5 === 0 };
for (const [g, keep] of Object.entries(groups)) {
  for (const cover of ['all', 'NVA', 'VVA']) {
    const rows = sites.filter(p => keep(p) && (cover === 'all' || p.cover === cover));
    const line = [0, .5, 1, 1.5, 2, 3].map(s => {
      const e = rows.map(p => (at(blur(p.values, s), p.x, p.y) - p.z) * 100);
      return `s${s}: med ${q(e.map(Math.abs), .5).toFixed(2)} p95 ${q(e.map(Math.abs), .95).toFixed(2)} bias ${q(e, .5).toFixed(2)}`;
    });
    console.log(g, cover, rows.length, '\n  ' + line.join('\n  '));
  }
}
