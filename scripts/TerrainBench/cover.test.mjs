import test from 'node:test';
import assert from 'node:assert/strict';
import { screen, persistence, repeatTerrain } from './cover.mjs';

const grid = (years, w = 3) => ({
  id: 'synthetic',
  years,
  w,
  h: Object.values(years)[0].length / w,
  x: 5,
  y: 5,
});
test('only full calendar years after acquisition can be compared', () => {
  const g = grid({ 2022: [2, 2, 2], 2023: [7, 2, 2], 2024: [7, 7, 7], 2025: [7, 7, 7] });
  assert.equal(screen(g, null).status, 'Unresolved terrain');
  assert.equal(screen(g, '20240101').status, 'Too few later years');
  assert.equal(screen(g, '20200101').status, 'Missing annual coverage');
  assert.deepEqual(
    screen(g, '20221231').changes.map((c) => c.i),
    [1, 2],
  );
  assert.equal(screen(g, '20230101').status, 'No mapped signal');
});
test('clouds, snow, gaps and masked cells cannot establish change or continuity', () => {
  const g = grid({ 2017: [9, 10, 2, 2, 0, 2], 2025: [7, 7, 7, 0, 8, 8] });
  const r = screen(g, '20100101');
  assert.equal(r.compared, 2);
  assert.equal(r.status, 'Recent signal');
  assert.equal(
    screen(grid({ 2017: [2, 2, 2], 2025: [9, 10, 0] }), '20100101').status,
    'Missing annual coverage',
  );
});
test('clusters require matching repeated edge neighbors without row wrap', () => {
  const check = (a) => screen(grid({ 2017: Array(6).fill(2), 2024: a, 2025: a }), '20160101');
  assert.equal(check([2, 2, 7, 7, 2, 2]).status, 'Persistent cell');
  assert.equal(check([2, 7, 8, 2, 2, 2]).status, 'Persistent cell');
  assert.equal(check([2, 7, 2, 2, 7, 2]).status, 'Persistent cluster');
  assert.equal(check([7, 7, 2, 7, 2, 2]).status, 'Persistent patch');
});
test('a later reversal counts against the prediction without changing eligibility', () => {
  const g = grid({ 2017: [2, 2, 2], 2023: [7, 7, 7], 2024: [7, 7, 7], 2025: [2, 7, 9] });
  const rows = persistence([g], 2017, 2024, 2024);
  assert.deepEqual(rows[2], { name: 'Adjacent repeat', n: 2, retained: 1, sites: 1 });
  assert.equal(rows[5].n, 1);
  assert.equal(rows[5].retained, 1);
});
test('paired elevation footprints use the matching pixel centers and only intervening years', () => {
  const g = grid({ 2018: [2, 2, 2], 2019: [7, 7, 2], 2020: [7, 7, 2] });
  const p = {
    selected: 1,
    candidates: [{ meta: { end: '20171231' } }, { meta: { begin: '20210101' } }],
    comparison: {
      from: 0,
      to: 1,
      pixels: Array.from({ length: 4225 }, (_, i) => (i % 65 < 10 ? -100 : i % 65 < 20 ? 300 : 500)).join(
        ',',
      ),
    },
  };
  assert.deepEqual(repeatTerrain(g, p), {
    first: 2018,
    last: 2020,
    signal: [1, 3],
    other: [5],
    cluster: [1, 3],
  });
  g.samples = [[20], [10], [0]];
  assert.deepEqual(repeatTerrain(g, p).signal, [5, 3]);
  p.candidates[1].meta.begin = '20191231';
  assert.equal(repeatTerrain(g, p), null);
});
