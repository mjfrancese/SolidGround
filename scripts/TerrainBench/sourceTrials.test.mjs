import test from 'node:test';
import assert from 'node:assert/strict';
import { interpolateGround } from './sourceTrials.mjs';

test('a local plane recovers sloping ground at the survey point', () => {
  const points = [
    [1, 1],
    [-1, 1],
    [0, -2],
    [2, 0],
  ].map(([x, y]) => [x, y, 100 + 3 * x + 2 * y]);
  const fit = interpolateGround(points);
  assert.ok(Math.abs(fit.plane - 100) < 1e-10);
  assert.equal(fit.nearest, 105);
  assert.ok(fit.weighted > 100);
});
test('missing or collinear returns leave the fitting comparison unavailable', () => {
  assert.equal(interpolateGround([]), null);
  assert.equal(
    interpolateGround([
      [1, 0, 2],
      [2, 0, 3],
      [3, 0, 4],
    ]),
    null,
  );
});
