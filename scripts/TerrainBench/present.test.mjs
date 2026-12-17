import test from 'node:test';
import assert from 'node:assert/strict';
import { choosePresent, assessWindow } from './present.mjs';
const asOf = '2026-12-16';
function tile(url, begin, end) {
  return { url, listed: true, meta: { begin, end, vertical: 'NAVD88 meters' } };
}
const old = tile('old', '20110101', '20111231');
const recent = tile('recent', '20220101', '20220228');
test('collection date outranks publication and catalog order', () => {
  const r = choosePresent(
    [{ ...old, published: '2026-01-01' }, recent, tile('mid', '20140501', '20160101')],
    asOf,
  );
  assert.equal(r.selected, 1);
  assert.equal(choosePresent([recent, old], asOf).selected, 0);
});
test('overlap leaves the ordering unresolved even when both beat the original', () => {
  const result = choosePresent([old, recent, tile('third', '20220228', '20230101')], asOf);
  assert.equal(result.selected, null);
  assert.deepEqual(result.contenders, [1, 2]);
});
test('an unavailable reference, invalid date or unlisted item cannot drive a switch', () => {
  for (const bad of [
    { ...recent, listed: false },
    tile('future', '20270101', '20270102'),
    tile('invalid', '20220229', '20220301'),
    { ...recent, meta: { ...recent.meta, vertical: 'unconfirmed' } },
    { ...recent, reason: 'Grid offset' },
  ])
    assert.equal(choosePresent([old, bad], asOf).selected, 0);
  assert.equal(choosePresent([old, recent], asOf, 'Reference conflict').selected, null);
});
test('a missing corner outside the center disqualifies a newer surface', () => {
  const p = { id: 1, url: 'old', values: Array(4225).fill(42) },
    values = p.values.slice();
  values[0] = null;
  const capture = { id: 1, asOf, items: [old, { ...recent, values }] };
  const result = assessWindow(p, capture, 'recent');
  assert.equal(result.selected, 0);
  assert.equal(result.candidates[1].missing, 1);
  assert.equal(result.comparison, null);
  values[0] = 42.254;
  const full = assessWindow(p, capture, 'old');
  assert.equal(full.selected, 1);
  assert.equal(full.comparison.peak, 0);
  assert.ok(Math.abs(full.comparison.stats.worst - 10) < 1e-9);
  assert.equal(full.comparison.stats.count, 4225);
  assert.equal(full.comparison.pixels.split(',')[0], '1000');
  assert.ok(full.gain > 0);
  assert.equal(assessWindow(p, { ...capture, error: 'Incomplete catalog' }, 'old').selected, null);
});
