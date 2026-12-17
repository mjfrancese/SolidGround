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
| 3 | Make the winner the default if it wins on both measures and on the held-out split | done | bdcc789, 3cbc28f, 763b9f2 |
| 4 | Budget-vs-error curve: is the 15,000 default / 1,600 trial on the knee? | not applicable | parcels under 15,000 cells keep every cell; the default sits just under Revit's own ~20,000 threshold, so more points always help and the default is set by AGENTS.md |
| 5 | Source smoothing | rejected | no held-out gain; VVA +5 cm bias documented |
| 6 | Systematic vertical bias by cover / project (report only unless evidence-backed) | done | documented in comparison-benchmark.md; no correction |
| 7 | Edge handling: window edge triangles vs interior error | done, then narrowed | every grid-edge and missing-data rim cell stays (live Revit, 2026-12-17) |
| 8 | Either-diagonal (Revit tie) scoring | done | 3cbc28f |
| 9 | Exchange + thin rim | exchange kept; thin rim withdrawn | 763b9f2; live Revit rim fix |
| 10 | Batched refine on a plain triangle raster (speed) | done | 300x300 14.7 -> 11.8 s; field 1,430 -> 1,262 ms; accuracy unchanged |
| 11 | Live Revit 2027 check of the new points | done | found and fixed the rim regression; see below |
| 12 | Outline vertices Revit extrapolates (pre-existing) | open, needs a product decision | 5 of 509 parcels over 0.5 m in Revit (11 before the climb) |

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
Field rerun (artifacts/field/site-after-tie; site/ restored to old points for the Revit-bound dashboard):
max med 5.42 (pre) / 4.56 (bdcc789) -> 3.74, p95 25.60 / 19.00 -> 16.14, RMS 1.09 -> 1.07, gaps same,
925 ms median. Worse-diagonal (Revit bound) 7.98 -> 3.90, p95 31.36 -> 16.41 (ambiguity-after-tie.json).

### Trial: exchange pass (SG_EXCHANGE=1, method-scores-ex1.json)
After selection, swap the k interior points best predicted by a neighbor plane for the k worst offers;
accept only if neither max nor RMS rises. Up to 12 rounds, k halves on rejection.
- ex1 (exchange on the winner, 12 rounds, full analyzer per round): held 1600 tie 2.30 -> 2.19, held 800
  4.61 -> 4.45, all splits better; but 300x300 19.4 s vs 11.3 s.
- ex2: exchange measures its own triangulation (one per round) + one analyzer guard at the end: same
  quality (30 rounds = 12 rounds), 12.3 s. Field (509): max med 3.74 -> 3.63, p95 16.14 -> 15.97, gaps same.
  The field run crashed once with a native access violation (0xC0000005, no managed stack, no WHEA
  event); parcel 188 reran cleanly twice, so it was treated as transient and 188-511 were rerun.

### Trial: thin rim on parcels
Parcel rims take a median 23% of the 1,600 budget (p90 39%), and lean alternatives cannot free any of it
(every rim cell touches excluded cells). Thin rim = rim cells with >= 4 of 8 neighbors missing (convex
corners), freed cells next to any new gap reinstated (radius 1, up to 10 times). On a 25-degree rotated
synthetic parcel it converges back to the full rim: the analyzer requires triangles inside the jagged
cell-footprint union, so a staircase needs every cell. Real parcels (often axis-aligned) free 2-50%.
Exchange-on-winner made thin non-monotone (014 worse); exchanging every alternative fixed that (40-parcel
sum of tie max 185.9 -> 180.0 without thin -> 174.8 with thin, none worse) but cost 20.7 s at 300x300.
ex3: exchange only the best 3 alternatives (+ thin): 14.7 s at 300x300; national pending.
- ex3 national vs ex2: held 800 tie 4.45 -> 4.02, held 1600 2.19 -> 2.13, RMS lower on every split.
  Field (509): max med 3.63 -> 3.56, p95 15.97 -> 15.75, RMS 1.06 -> 1.04, gaps same; 1,430 ms median.
  Worse-diagonal bound = offline max (ambiguity-after-ex3.json). Adopted.

### Speed: batched refine without the analyzer (method-scores-ex4.json, site-after-ex4)
Batched ran the full analyzer ~8 times in sequence only to read residuals and was the critical path.
A plain triangle raster gives identical national results, 4 of 509 parcels changed trivially.
Remaining time is the analyzer in each Score (about 1.4 s at 300x300); an exact grid-space
replacement is possible but would duplicate a shared accuracy component for speed only. Not done.

### Live Revit 2027 check (2026-12-17, artifacts/fieldlive)
The probe add-in from the field study built each of the 509 parcels at 1,600 and 15,000 points in a
disposable Revit 27.4.0.31 project, rolled back each one, and wrote Revit's own mesh heights. The first
pilot (parcels 1-5, code b59b47d) found parcel 002 at 11.25 m and 004 at 6.60 m, against 0.52 m and
0.12 m before the climb; Revit added 23 and 180 vertices of its own. Revit triangulates the parcel
outline's vertices with the points and extrapolates their heights. Where a rim run had no points, an
outline vertex pulled interior cells far off. The simplifier's grid is cropped to the parcel, so the
outline runs along the grid edge, and the lean alternatives (bdcc789) had freed grid-edge cells there.
The thin rim (763b9f2) freed rim runs the same way. Fix: every grid-edge and missing-data rim cell stays,
and the thin rim is gone. The offline coverage check cannot see this: the cells were covered.
Revit-measured result for all 509 parcels, old points vs fixed new points, max over every valid cell (cm):
see comparison-benchmark.md. Parcel 115 is the one new outlier (8.8 cm -> 5.63 m): an outline
vertex at a one-cell strip of rim lost the interior point that happened to shield it. That vertex
hazard existed before the climb (131: 2.07 m, 491: 2.64 m, 344: 1.24 m, 505: 1.18 m). Supplying each
outline vertex to Revit as a point with a grid height would remove it; that changes the Revit pipeline
and is left for a product decision.
