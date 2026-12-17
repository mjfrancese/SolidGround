import fs from 'node:fs';

// Summarize artifacts/ground/method-scores.json. Run from the repository root.
// Introduced error is in centimeters over every window cell; field error is TIN minus
// surveyed height at the observation, in centimeters. "held" = project id mod 5 == 0.
const root = 'artifacts/ground/';
const scores = JSON.parse(fs.readFileSync(root + 'method-scores.json', 'utf8'));
const survey = new Map(fs.readdirSync(root + 'national').map(f => {
  const p = JSON.parse(fs.readFileSync(root + 'national/' + f, 'utf8'));
  return [p.id, p];
}));
const q = (a, f) => { const s = [...a].sort((x, y) => x - y); return s[Math.min(s.length - 1, Math.floor(f * s.length))]; };
const mean = a => a.reduce((s, v) => s + v, 0) / a.length;
const keys = Object.keys(scores[0]).filter(k => k !== 'id');
const groups = { all: () => true, held: p => p.project % 5 === 0, tuning: p => p.project % 5 !== 0 };
for (const [name, keep] of Object.entries(groups)) {
  const rows = scores.filter(r => keep(survey.get(r.id)));
  console.log(`\n${name} (${rows.length} windows)  cm`);
  console.log('variant'.padEnd(22), 'maxMed', 'maxP95', 'rmsMed', 'p95Med', 'gaps', 'fieldMed', 'fieldP95', 'vsFullP95');
  for (const k of keys) {
    const m = rows.map(r => r[k]);
    const field = rows.map(r => Math.abs(r[k].at - survey.get(r.id).z) * 100);
    const full = keys.find(x => x.startsWith('full')) ;
    const vs = full ? rows.map(r => Math.abs(r[k].at - r[full].at) * 100) : [];
    console.log(k.padEnd(22), ...[q(m.map(x => x.max), .5), q(m.map(x => x.max), .95), q(m.map(x => x.rms), .5),
      q(m.map(x => x.p95), .5)].map(v => (v * 100).toFixed(2).padStart(6)),
      String(m.reduce((s, x) => s + x.gap, 0)).padStart(5),
      q(field, .5).toFixed(2).padStart(8), q(field, .95).toFixed(2).padStart(8),
      vs.length ? q(vs, .95).toFixed(2).padStart(8) : '');
  }
}
