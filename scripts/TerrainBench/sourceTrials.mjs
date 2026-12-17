import fs from 'node:fs';
import { groundStats } from './ground.mjs';

export function interpolateGround(points) {
  const nearest = points
    .map(([x, y, z]) => ({ x, y, z, d: Math.hypot(x, y) }))
    .sort((a, b) => a.d - b.d)
    .slice(0, 12);
  if (nearest.length < 3) return null;
  const w = nearest.map((p) => 1 / Math.max(0.01, p.d) ** 2);
  const sum = (f) => nearest.reduce((s, p, i) => s + w[i] * f(p), 0);
  const mean = (k) => sum((p) => p[k]) / sum(() => 1);
  const x = mean('x'),
    y = mean('y'),
    z = mean('z');
  const xx = sum((p) => (p.x - x) ** 2),
    yy = sum((p) => (p.y - y) ** 2),
    xy = sum((p) => (p.x - x) * (p.y - y));
  const xz = sum((p) => (p.x - x) * (p.z - z)),
    yz = sum((p) => (p.y - y) * (p.z - z));
  const det = xx * yy - xy * xy;
  if (det <= 0) return null;
  return {
    nearest: nearest[0].z,
    weighted: z,
    plane: z - ((yy * xz - xy * yz) * x + (xx * yz - xy * xz) * y) / det,
  };
}

export function sourceTrials(rows, root) {
  const read = (f) => JSON.parse(fs.readFileSync(root + f));
  if (!fs.existsSync(root + 'alternates.json') || !fs.existsSync(root + 'returns')) return null;
  const alternate = new Map(read('alternates.json').map((p) => [p.id, p]));
  const audit = fs.existsSync(root + 'reference-audit.json') ? read('reference-audit.json') : {};
  for (const r of rows) {
    r.audit = audit[r.id];
    const alt = alternate.get(r.id);
    if (alt) {
      const {
        u,
        v,
        z: [a, b, c, d],
      } = alt;
      r.alternate = (((1 - u) * a + u * b) * (1 - v) + ((1 - u) * c + u * d) * v - r.survey) / 0.0254;
    }
    const f = 'returns/' + r.id + '.json';
    if (!fs.existsSync(root + f)) continue;
    const cloud = read(f),
      fit = interpolateGround(cloud.points);
    if (!fit) continue;
    r.cloud = cloud.name;
    for (const [k, h] of Object.entries(fit)) r[k] = (h - r.survey) / 0.0254;
  }
  const tests = [];
  for (const key of ['alternate', 'nearest', 'weighted', 'plane']) {
    const pairs = rows.filter((r) => Number.isFinite(r[key]));
    for (const [group, subset] of [
      ['All', pairs],
      ['Separate projects', pairs.filter((r) => r.hold)],
      ['Open', pairs.filter((r) => r.cover === 'NVA')],
      ['Vegetated', pairs.filter((r) => r.cover === 'VVA')],
    ]) {
      if (!subset.length) continue;
      tests.push({
        key,
        group,
        baseline: groundStats(subset.map((r) => r.source)),
        trial: groundStats(subset.map((r) => r[key])),
        better: subset.filter((r) => Math.abs(r[key]) < Math.abs(r.source)).length,
      });
    }
  }
  return tests;
}
