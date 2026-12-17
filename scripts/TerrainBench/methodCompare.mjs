import fs from 'node:fs';

// Before/after on the same windows: node methodCompare.mjs before.json after.json [variant]
// Paths are relative to artifacts/ground. Centimeters. "held" = project id mod 5 == 0.
const root = 'artifacts/ground/';
const [beforeFile, afterFile, variant = 'curvature'] = process.argv.slice(2);
const read = f => JSON.parse(fs.readFileSync(root + f, 'utf8'));
const before = read(beforeFile), after = new Map(read(afterFile).map(r => [r.id, r]));
const site = new Map(fs.readdirSync(root + 'national').map(f => {
  const p = JSON.parse(fs.readFileSync(root + 'national/' + f, 'utf8')); return [p.id, p];
}));
const q = (x, f) => { const s = [...x].sort((u, v) => u - v); return s[Math.min(s.length - 1, Math.floor(f * s.length))]; };
const stats = s => (s[0].tie ? `tie max ${(q(s.map(x => x.tie.max), .5) * 100).toFixed(2)}/${(q(s.map(x => x.tie.max), .95) * 100).toFixed(2)} rms ${(q(s.map(x => x.tie.rms), .5) * 100).toFixed(2)} | ` : '') + [q(s.map(x => x.max), .5), q(s.map(x => x.max), .95), q(s.map(x => x.rms), .5), q(s.map(x => x.rms), .95), q(s.map(x => x.p95), .5)]
  .map(v => (v * 100).toFixed(2).padStart(6)).join(' ') + ` gaps ${s.reduce((t, x) => t + x.gap, 0)}`;
console.log('budget split   n    | maxMed maxP95 rmsMed rmsP95 p95Med | field med/p95 | worse max/rms');
for (const budget of [800, 1600]) {
  for (const [name, keep] of [['all', () => true], ['tuning', p => p.project % 5 !== 0], ['held', p => p.project % 5 === 0]]) {
    const rows = before.filter(r => keep(site.get(r.id)) && after.has(r.id));
    const b = rows.map(r => r[`${variant}@${budget}`]), a = rows.map(r => after.get(r.id)[`${variant}@${budget}`]);
    const field = s => { const e = s.map((x, i) => Math.abs(x.at - site.get(rows[i].id).z) * 100); return `${q(e, .5).toFixed(2)}/${q(e, .95).toFixed(2)}`; };
    const worse = (k, eps) => rows.filter((_, i) => a[i][k] > b[i][k] + eps).length;
    console.log(`${budget} ${name.padEnd(6)} ${String(rows.length).padStart(4)}`);
    console.log(`   before ${stats(b)} | ${field(b)}`);
    console.log(`   after  ${stats(a)} | ${field(a)} | ${worse('max', 1e-9)}/${worse('rms', 1e-9)}`);
  }
}
