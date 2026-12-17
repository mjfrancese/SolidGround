# Terrain accuracy hill climb (started 2026-12-16)

Baseline before this climb: commit 10385fb. Two measures on the 515 survey windows
(65 x 65 cells, 1 m): introduced error = simplified TIN minus full grid over every cell;
field error = TIN at survey coordinate minus surveyed height. Project-id mod 5 == 0
is the held-out comparison split (same as nationalReport).

## Avenues

| # | Avenue | Status | Result |
|---|---|---|---|
| 1 | Greedy insertion prototype | done | loses alone on max, wins RMS; portfolio wins all |
| 2 | Tune greedy batch size / seed set | done | 1% batches, corner seeds; seed share trades max vs RMS |
| 3 | Make the winner the default if it wins on both measures and on the held-out split | queued | |
| 4 | Budget-vs-error curve: is the 15,000 default / 1,600 trial on the knee? | queued | |
| 5 | Source smoothing | rejected | no held-out gain; VVA +5 cm bias documented |
| 6 | Systematic vertical bias by cover / project (report only unless evidence-backed) | queued | |
| 7 | Edge handling: window edge triangles vs interior error | queued | |

## Trial notes

### Trial 1: greedy insertion, coarse batches (method-scores-r1.json)
Batch greedy with whole-round insertion is far worse than the current curvature-aware
method (median max 30.6 vs 3.7 cm at 1600). Smaller batches help a lot (0.25: 6.7 cm);
seeding corners beats seeding the whole rim. Field error is ~4.5-5 cm median for every
method: the source dominates, so introduced error is the product lever.

### Trial 2: Gaussian smoothing of the source (smoothTrial.mjs) -- rejected
sigma 0.5-3 m: no consistent field-error gain on tuning or held split; p95 worsens.
Finding kept: vegetated (VVA) windows read +4.5 cm (tuning) / +5.3 cm (held) above
survey at the median; open ground (NVA) about -0.5 cm. Not corrected: a fitted shift
from sampled checkpoints would be a speculative height change. Document only.

### Trials 3-5: finer greedy, curvature-seeded hybrids (method-scores-r2..r4.json)
At 1% of per-triangle candidates per round, greedy beats curvature-aware on RMS and p95
at both budgets but loses the median max at 1600 (4.36 vs 3.70 cm). Seeding greedy with
the sharpest interior cells (|cxx|+|cyy|) trades RMS for max: c10 ~ pure greedy,
c70 best max (held 3.20 cm at 1600) but worst RMS. Per-window results are noisy
(hybrid c50 wins max on 265 windows, loses on 249), so a per-window best-of is strong:
best of {current, c50, c25, pure greedy} by (max, then RMS): held 1600 max 3.68 -> 2.92,
maxP95 7.40 -> 5.54, RMS 0.69 -> 0.55. Every split and budget improves on every measure.
Next: build it into Core Refine as extra alternatives (rim + coverage + c25/c50/c75 seeds).

### Core integration (method-scores-core1..core4.json, compare with methodCompare.mjs vs r2)
- core1: Refine also tries rim+coverage-seeded greedy (25/50/75%). Max improves 12-17%, RMS flat.
- core2: add lean alternatives (only NODATA rim + grid corners fixed). Held 1600: max 3.68 -> 2.66,
  maxP95 7.40 -> 5.87, RMS 0.69 -> 0.61; held 800: max 7.14 -> 4.64, maxP95 16.26 -> 9.80.
  No window's max rose; zero gaps. Winners: original never; lean 62-77%, batched 24% (1600).
  Cost: 300x300 @15000 15-18 s vs 5.7 s before (parallel contention on allocations).
- Flat-grid test exposed a 4e-16 "improvement": selection now uses a 1 nm tolerance.
- core3: exact incremental greedy (NTS IncrementalDelaunayTriangulator, offers heap) is fast
  (8.2 s) but WORSE (held 1600 max 3.01, maxP95 7.35): grid points are cocircular, so the
  incremental triangulation resolves ties differently from the builder the scorer uses. Rejected.
- core4: builder-based batches at 3% of offers per round: 10.1 s at 300x300. Quality pending.
- core4 adopted and committed as bdcc789 (3% batches). Field study (509 real parcels, 1,600 cap):
  median max 5.42 -> 4.56 cm, p95 max 25.60 -> 19.00, RMS 1.09 -> 1.05, worse max 0, gaps unchanged,
  median run 477 -> 817 ms. The 511 dashboard stays on old points: its live Revit evidence is
  hash-bound to them (field.mjs refuses stale evidence). New outputs: artifacts/field/site-after-bdcc789.

### Trial: does the offline score predict Revit? (AmbiguityStudy, artifacts/field/ambiguity.json)
Old points vs live Revit heights on 509 parcels: Revit median max 7.52 cm vs offline 5.42.
RMS agrees (Revit/offline median ratio 1.04). Cause: ~10% of interior edges are cocircular ties
on the grid, and Revit may pick the other diagonal. Taking the worse diagonal at every tie
("tie-aware") gives median 7.98 cm and explains Revit's worst cell at 398/509 parcels
(114 of the 175 with Revit > offline + 1 cm). Next: optimize the tie-aware score in Core.

### Either-diagonal (tie-aware) scoring in Core (method-scores-tie0..tie2.json)
Refine scores every alternative by the worse diagonal at each cocircular convex quad, and greedy
offers use the same error. Held 1600 tie max 5.39 (pre-climb) -> 4.34 (bdcc789) -> 2.30; p95
13.22 -> 11.00 -> 4.85. Held 800 9.96 -> 7.99 -> 4.61. Ordinary max held 1600 2.66 -> 2.28.
RMS held 1600 0.59 -> 0.64 (trade-off). 300x300 @15000: 11.9 s. Regression test added
(EitherDiagonalOfACocircularQuadStaysWithinTheErrorBound). Next: field rerun + ambiguity on new points.
