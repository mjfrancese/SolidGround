import assert from 'node:assert/strict';
import fs from 'node:fs';

const root = 'artifacts/ground/';
const read = (f) => JSON.parse(fs.readFileSync(root + f));
const html = fs.readFileSync('artifacts/field/national.html', 'utf8');
const { rows } = JSON.parse(
  html.match(/const \{rows,summaries,declines,tests,choices,coverStudy\}=(.*);/)[1],
);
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
  if (p.cover?.compared) {
    const g = read('cover/' + r.id + '.json');
    const first = Math.max(2017, 1 + Number(raw.items[expected].meta.end.substring(0, 4)));
    const usable = (v) => [1, 2, 4, 5, 7, 8, 11].includes(v);
    const start = g.years[first],
      end = g.years[2025];
    assert.equal(first, p.cover.first);
    assert.deepEqual(start, p.cover.initial);
    assert.deepEqual(end, p.cover.final);
    assert.equal(start.filter((v, i) => usable(v) && usable(end[i])).length, p.cover.compared);
    const hits = end.flatMap((v, i) =>
      usable(start[i]) && v !== start[i] && (v === 7 || v === 8) ? [i] : [],
    );
    assert.deepEqual(
      p.cover.changes.map((c) => c.i),
      hits,
    );
    const repeat = (i) => first < 2024 && g.years[2024]?.[i] === end[i];
    for (const c of p.cover.changes) {
      const i = c.i;
      assert.equal(c.repeated, repeat(i));
      assert.equal(
        c.neighbors,
        hits.filter(
          (j) =>
            repeat(j) &&
            end[i] === end[j] &&
            Math.abs((i % g.w) - (j % g.w)) + Math.abs(Math.floor(i / g.w) - Math.floor(j / g.w)) === 1,
        ).length,
      );
    }
  }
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
