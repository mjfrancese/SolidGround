import assert from 'node:assert/strict';
import fs from 'node:fs';

const root = 'artifacts/ground/';
const read = (f) => JSON.parse(fs.readFileSync(root + f));
const html = fs.readFileSync('artifacts/field/national.html', 'utf8');
const { rows } = JSON.parse(html.match(/const \{rows,summaries,declines,tests,choices\}=(.*);/)[1]);
const report = {};
for (const r of rows) {
  const p = r.present,
    raw = read('present/' + r.id + '.json'),
    source = read('national/' + r.id + '.json');
  const values = (i) => (raw.items[i].url === source.url ? source.values : raw.items[i].values);
  const complete = raw.items
    .map((item, i) => ({ item, i }))
    .filter(
      ({ item, i }) =>
        item.listed &&
        !item.reason &&
        item.meta.vertical === 'NAVD88 meters' &&
        item.meta.begin <= item.meta.end &&
        item.meta.end <= raw.asOf.replaceAll('-', '') &&
        values(i).length === 4225 &&
        values(i).every(Number.isFinite),
    );
  const winners = complete.filter((a) =>
    complete.every((b) => a.i === b.i || a.item.meta.begin > b.item.meta.end),
  );
  const expected =
    r.choice.latest === 'Review' || raw.error || raw.items.some((c) => c.failed)
      ? null
      : (winners[0]?.i ?? null);
  assert.equal(p.selected, expected, 'Selection ' + r.id);
  if (p.comparison) {
    const { from, to, stats, peak } = p.comparison;
    const a = values(from),
      b = values(to);
    const delta = a.map((v, i) => Math.abs(b[i] - v) / 0.0254);
    assert.equal(delta[peak], Math.max(...delta));
    assert.equal(stats.p95, delta.sort((a, b) => a - b)[Math.ceil(0.95 * delta.length) - 1]);
  }
  if (p.evaluation) {
    for (const [key, i] of [
      ['before', p.prior],
      ['after', p.selected],
    ]) {
      const { x, y } = raw.items[i];
      const z = values(i).reduce(
        (sum, v, j) =>
          sum +
          v *
            Math.max(0, 1 - Math.abs((j % 65) + 0.5 - x)) *
            Math.max(0, 1 - Math.abs(Math.floor(j / 65) + 0.5 - y)),
        0,
      );
      assert.ok(Math.abs((z - source.z) / 0.0254 - p.evaluation[key]) < 1e-7);
    }
  }
  report[p.status] = (report[p.status] || 0) + 1;
}
assert.equal(
  rows.length,
  fs.readdirSync(root + 'national').filter((f) => read('national/' + f).values).length,
);
console.log(report);
