# Terrain-aware decimation

Issue #7 implements `SolidGround.Core.Simplification.GridTerrainSimplifier`,
`SolidGround.Core.Simplification.SimplificationDiagnostics`, and
`SolidGround.Core.Simplification.TerrainSimplificationException`, and extends
`SolidGround.Core.Simplification.SimplificationResult` with an optional `Diagnostics` property. It adds no
package reference; every pass is plain, single-threaded BCL arithmetic and `System.Linq` ordering over an
already-parsed `SolidGround.Core.Terrain.ElevationGrid`. AGENTS.md binds this issue: it asks for "a
terrain-aware simplifier, such as curvature-aware selection or TIN error simplification" (an either/or), so
this issue implements exactly one terrain-aware method (`SimplificationMethod.CurvatureAware`) plus one
explicitly-labeled, non-default comparison baseline (`SimplificationMethod.UniformSampler`) — the smallest
design that satisfies that either/or and the acceptance criteria below — and rejects the TIN candidate at run
time rather than building a Garland–Heckbert-style greedy-insertion triangulation over NetTopologySuite.
`SimplificationMethod`, `SimplificationRequest`, and `ITerrainSimplifier` (Issue #2) are unchanged.

## Structural classification: one rule for grid edges, NODATA holes, and parcel boundaries

For a valid (non-null) candidate cell at `(row, column)`, `GridTerrainSimplifier` examines all 8 Moore-neighborhood
offsets. A neighbor is **missing** when it is outside `[0, RowCount) x [0, ColumnCount)` or `ElevationGrid.GetElevation`
returns `null` there; `ElevationGrid.GetElevation` performs no bounds check of its own, so every neighbor access is
explicitly bounds-checked first (`GridTerrainSimplifier.SafeElevation`). A cell with one or more missing neighbors is
**structural**; otherwise it is **interior**. This single rule derives three cases the algorithm never needs to tell
apart:

- **Grid edges**: any cell on the array perimeter always has an out-of-bounds neighbor.
- **NODATA hole rims**: an interior cell 8-adjacent to a `null` cell.
- **Parcel-boundary rims**: `src/SolidGround.Core/Clipping/GridClipper.cs` represents both `GridCellStatus.SourceNoData`
  and `GridCellStatus.RegionExcluded` as `null` in its output `ElevationGrid` — a genuine source gap and a
  post-clip exclusion are indistinguishable once they reach an `ElevationGrid`, and the simplifier does not need
  to distinguish them: both mean "the known surface stops here."

8-connectivity (not 4) is deliberate: a cell that only diagonally touches a hole or boundary would otherwise be
misclassified as interior, leaving a corner-bridging gap unprotected. `GridTerrainSimplifierTests.DiagonallyAdjacentCellsNextToAHoleAreAlsoClassifiedStructural`
proves this directly by comparing the actual `StructuralCandidateCount` against an independently reimplemented
8-neighbor count for a single-cell hole.

## Curvature and elevation-residual scoring

For candidate `(row, column, elevation)`, with `west`/`east`/`north`/`south` the (possibly missing) axis neighbors:

```text
Cxx = (west and east both present) ? (west + east - 2*elevation) / (CellSizeX * CellSizeX) : 0.0
Cyy = (north and south both present) ? (north + south - 2*elevation) / (CellSizeY * CellSizeY) : 0.0
CurvatureMagnitude = |Cxx| + |Cyy|                         // elevation unit per squared horizontal grid unit
ElevationResidual  = |elevation - average(present axis neighbors)|   // elevation unit, or 0 if none are present
```

Both axis terms are cell-size normalized (`CellSizeX`/`CellSizeY` are independent on `ElevationGrid`) and each
defaults to exactly `0.0` when its own neighbor pair is unavailable, rather than dividing by a shared "number of
available pairs" that can be zero at a corner. `CurvatureMagnitude` sums `|Cxx|` and `|Cyy|` rather than computing
`|Cxx + Cyy|` so that a saddle point — a mountain pass, where the two axis curvatures have opposite sign but
comparable magnitude — is not scored as flat just because its axis terms happen to cancel.
`GridTerrainSimplifierTests.SaddleShapedTerrainIsNotCancelledByOppositeAxisCurvatureSigns` proves this on an exact
quadratic saddle (`elevation = (row-5)^2 - (column-5)^2`) where every true-interior cell has `Cxx = -2` and
`Cyy = +2`: the retained/removed accounting shows a removed-candidate curvature of exactly `4.0`, not the `~0.0`
a naive `|Cxx + Cyy|` implementation would produce. Both metrics are computed once per candidate in Pass 0, for
every candidate (structural and interior alike), because structural truncation (below) uses `CurvatureMagnitude`
as a tie-break and honest removed-point diagnostics need both statistics regardless of which tier a cell falls in.

## Three-pass budget allocation

**Update, Issue #24 (2026-09-20):** Pass 2 and Pass 3 (curvature-ranked interior fill and the coverage floor) run
only when `candidates.Count` exceeds `SimplificationRequest.PointBudget`; Pass 1's structural retention always runs
first, unconditionally, before that check. `SimplifyCurvatureAware` checks that inequality once, immediately after
Pass 1's structural retention and the cancellation checkpoint that follows it, and when the whole candidate set
already fits the budget it retains every candidate directly — in the same row-major order Pass 0 built it in —
instead of running Pass 2 or Pass 3 at all. See "Budget invariant" below for why this bypass was needed, not
merely convenient.

Pass 1 (structural, mandatory) retains every structural candidate unless `StructuralCandidateCount` exceeds
`SimplificationRequest.PointBudget`, in which case it sorts by `(MissingNeighborCount desc, CurvatureMagnitude
desc, Row asc, Column asc)` and truncates to the budget (see "Budget enforcement" below). Refinement can later
replace the whole selection with a lean greedy one that fixes only the cells on the grid edge or beside missing data
(see "Greedy alternatives" below); `StructuralBudgetShortfall` stays false for that choice. Pass 2 (curvature-ranked
interior fill) splits the remaining budget into a `curvatureAllotment` and a `coverageReserve` (`coverageReserve =
floor(remainingBudget * coverageFloorFraction)`, default `GridTerrainSimplifier.DefaultCoverageFloorFraction =
0.2`), then takes the top-`curvatureAllotment` non-structural candidates by `(CurvatureMagnitude desc, Row asc,
Column asc)`. Pass 3 spends the coverage reserve on the remaining interior cells.

Block width in cells is the ceiling of the square root of remaining candidate count divided by the
reserve, with no blocks needed for a zero reserve. Using the remaining population accounts for
areas already sampled by curvature. Within a block, prefer the cell closest to its center in grid
coordinates. Stable ordering breaks distance ties by the existing curvature ranking, then row and
column. This gives the coverage pass a separate purpose from picking more high-curvature neighbors.

Visit the first occupied block of each block row before the second of any row, and so on (the
spread rule from Issue #7). Take one candidate per block in that order, then repeat with the next
candidate from each nonempty block until the reserve is spent. The previous single visit could
leave slots unused even when many interior cells remained.

### Budget invariant

After the retain-all branch, the interior supply exceeds the remaining budget whenever structural
points fit. Pass 2 takes exactly the remaining budget minus the reserve. Pass 3 takes exactly the
reserve from distinct candidates left by Pass 2. When structural points alone fill the budget,
neither interior pass runs. Both methods therefore return the smaller of the valid count and budget.

**Update, Issue #24 (2026-09-20):** the invariant above governs Pass 2/Pass 3's own bookkeeping when the budget
binds (`candidates.Count > PointBudget`); it says nothing about whether a non-binding budget retains everything
it could, which was exactly the gap the retain-all branch closes. When `candidates.Count <= PointBudget`,
`SimplifyCurvatureAware` returns before either pass runs, with `StructuralPointCount = structural.Count`,
`CurvatureSelectedPointCount = nonStructural.Count`, `CoverageFloorPointCount = 0`, and
`InteriorCandidatesExhausted = true` — the same bucket accounting `SimplificationResult`'s constructor already
requires to sum to the retained count. `SimplificationDiagnostics.RetainedEveryCandidate`
(`StructuralPointCount + CurvatureSelectedPointCount + CoverageFloorPointCount + UniformlySampledPointCount ==
CandidatePointCount`) is `true` in exactly this case, and also whenever `SimplifyUniform`'s own `candidateCount
<= PointBudget` check retains everything, letting a caller distinguish "nothing needed to be dropped" from an
actual curvature or coverage-floor selection having taken place.

## Total ordering and determinism

Every sort used anywhere in `GridTerrainSimplifier` terminates in `(Row, Column)`, the only pair unique to a single
candidate in a rectangular grid, so no two distinct candidates ever compare equal and the result cannot depend on
whether `List<T>.Sort` (unstable) or LINQ `OrderBy`/`ThenBy` (stable) was used. The final retained set is always
re-sorted by `(Row asc, Column asc)` as an explicit last step, independent of which pass or method produced each
point, and the aggregate removed-candidate statistics (`Mean...` fields) are summed over the candidate list in
that same row-major order the Pass 0 scan already builds it in — pinned explicitly so summation order is never
ambiguous. `GridTerrainSimplifier` uses no `Parallel.For`, `PLINQ`, `Task.Run`, `System.Random`, `Guid`, or
wall-clock input anywhere; all arithmetic is plain single-threaded `double` operations over an immutable
`ElevationGrid`, so IEEE-754 guarantees byte-identical results across repeated calls with the same input and
options. `GridTerrainSimplifierTests.SimplifyAsyncIsDeterministicAcrossRepeatedRunsOnTheSameGridInstance` and
`...OnAFreshlyConstructedValueEqualGrid` both assert this: the second test rebuilds an equal-by-value but
reference-distinct `ElevationGrid` to rule out any accidental reliance on instance identity or caching.

## Budget enforcement, including an infeasible structural set

An infeasible structural set (`StructuralCandidateCount > PointBudget`) is a **deterministic priority truncation
with a visible diagnostic**, not an exception: `SimplificationDiagnostics.StructuralPointsOmittedForBudget` and
`StructuralBudgetShortfall` make the truncation observable rather than silent, and a positive-budget request never
needs to expect a throw just because the parcel boundary or a hole rim is unusually large. This is a deliberate
contrast with `GridClipper.Clip`, which does throw `GridClipException` when its effective region covers zero
cells — that condition has no reasonable partial result to return, while an over-budget structural set does (the
most-isolated cells first). `GridTerrainSimplifierTests.ATightBudgetBelowTheStructuralCandidateCountTruncatesDeterministicallyAndReportsAShortfall`
and `...ATightBudgetExactlyEqualToTheStructuralCandidateCountFitsWithNoShortfall` cover both sides of that boundary
against an independently computed top-K expectation. An all-NODATA grid (`CandidatePointCount == 0`) is likewise
not an error: it returns an empty, valid `SimplificationResult`, matching the precedent that `TerrainProvenance`
already accepts `originalPointCount == 0` with a `null` `ElevationRange`.

`SimplificationDiagnostics`'s own constructor mirrors `ElevationRange`'s finite/ordered validation for
`MinElevation`/`MaxElevation`, but deliberately does **not** enforce a mean-cannot-exceed-max cross-check for
`MaxRemovedCurvatureMagnitude`/`MeanRemovedCurvatureMagnitude` or `MaxRemovedElevationResidual`/`MeanRemovedElevationResidual`.
Unlike `MinElevation`/`MaxElevation` (each a single stored value), the four removed-candidate statistics are
independently accumulated floating-point sums; IEEE-754 summation of equal inputs can round a computed mean a
single ulp above a max drawn from the very same values (`0.1 + 0.1 + 0.1`, divided by `3`, rounds to slightly more
than `0.1`). Rejecting that would make an honestly computed, entirely correct diagnostics value throw. Only
finiteness and non-negativity are validated for those four fields;
`GridTerrainSimplifierTests.SimplificationDiagnosticsConstructorAllowsAMeanStatisticSlightlyAboveItsMaximumFromFloatingPointSummation`
constructs exactly that rounding case and asserts it succeeds.

### Error taxonomy

| Exception | Trigger |
| --- | --- |
| `ArgumentNullException` | `terrain` or `request` is `null`. |
| `ArgumentException` (paramName `terrain`) | `terrain` is an `ElevationData` other than `ElevationGrid` (for example `TerrainSampleSet`); names the actual runtime type. |
| `TerrainSimplificationException` | `request.Method == SimplificationMethod.TinError`; names both implemented alternatives. |
| `OperationCanceledException` | `cancellationToken` is already cancelled at entry, or becomes cancelled between the structural and interior-fill passes. |
| `ArgumentOutOfRangeException` | `GridTerrainSimplifier(coverageFloorFraction)` outside `[0, 1]` or non-finite; a `SimplificationDiagnostics` count is negative; an elevation bound or removed-statistic is non-finite or negative; `elevationUnit` is undefined. |
| `ArgumentException` | `SimplificationDiagnostics.structuralPointCount > structuralCandidateCount`; exactly one of `minElevation`/`maxElevation` is `null`, or their nullness disagrees with `candidatePointCount == 0`; `minElevation > maxElevation`; a `SimplificationResult`'s `diagnostics.CandidatePointCount` disagrees with `originalPointCount`, or its four selection counts do not sum to the retained sample count. |
| *(none — a valid, empty result)* | An all-NODATA grid, or a structural set larger than the budget. |

## Why TinError is not implemented

`SimplificationMethod.TinError` stays a legal, defined enum value — `SimplificationRequest`'s existing,
byte-for-byte-unchanged `Enum.IsDefined` validation keeps accepting it — but `GridTerrainSimplifier` rejects it at
run time with a `TerrainSimplificationException` naming both implemented alternatives. AGENTS.md's "curvature-aware
selection **or** TIN error simplification" phrasing is explicitly an either/or, and building a
Garland–Heckbert-style greedy-insertion TIN over NetTopologySuite's
`Polygonizer`/`ConstrainedDelaunayTriangulator`/`STRtree` in addition to a working pure-BCL method would be more
than that either/or or the acceptance criteria require. The enum member is left intact as
reserved-but-unimplemented so a future issue can add a second `ITerrainSimplifier` (or extend this one) without a
breaking contract change.

## The comparison sampler: UniformSampler

`SimplificationMethod.UniformSampler` is reachable only via an explicit `new SimplificationRequest(method:
SimplificationMethod.UniformSampler)` — `SimplificationRequest`'s own default stays `CurvatureAware`, unchanged,
proved directly by `GridTerrainSimplifierTests.UniformSamplerNeverPopulatesStructuralOrCurvatureSelectedDiagnosticsAndIsNotTheDefault`.
For complete two-dimensional grids with room for four corners, sample both axes including their
endpoints. Choose the row count from the grid aspect ratio and budget, bounded so each sampled
row can hold its share with at least two columns. Divide the budget evenly among those rows,
giving each of the first few rows one extra point for any remainder. Round evenly spaced row
and column positions to the nearest grid index. The spacing is at least one cell on each axis.
This keeps all four extremes available to triangulation without ranking elevations.

For a masked grid, keep every valid cell touching a missing neighbor or the outer edge
when the rim fits. Spread the rest evenly in Morton order to avoid repeated column patterns.
If the rim does not fit, use the original row-major buckets. The same fallback handles
degenerate complete rectangles. Uniform selection never uses elevation. It may sacrifice
interior fidelity to cover the rim. Every selected point counts as uniformly sampled.

### Error-driven refinement (December 2026)

After the structural and coverage passes, when there is a nonzero coverage reserve and
at least two curvature slots, compare the original selection against a second selection
with exactly the same budget. Keep structural points, coverage picks and the highest
third of curvature picks. Reconstruct the grid, then add the largest remaining absolute
errors in batches. Skip adjacent picks within each batch and preserve curvature order
on ties. Recompute errors before each new batch. Stop when all slots are filled.
These replacements count against the curvature allocation. Prefer fewer uncovered
centers. At equal coverage accept a replacement only if neither maximum nor RMS rises.
This comparison uses the offline triangulation. Revit can choose different triangles.
See [measured results](comparison-benchmark.md#national-property-review-2026-12-15).

### Greedy alternatives (December 2026)

The same comparison now also considers six greedy-insertion selections of exactly the
same size. Greedy insertion follows Garland and Heckbert's terrain method in batches.
Each round rebuilds the Delaunay triangulation with the same builder the error analyzer
uses. Every triangle offers its worst-fitting unused cell, and the worst 3% of the
offers (at least one) are inserted. Ties go to the lowest row, then column. Rebuilding
matters: grid points are often cocircular, and an incrementally maintained triangulation
resolved those ties differently and scored worse.

- Three alternatives keep every structural point and every coverage pick. They start
  from the highest 25%, 50% or 75% of the curvature picks.
- Three lean alternatives keep only the required rim: every valid cell on the grid
  edge or beside a NODATA or excluded cell. Coverage picks return to the pool. Each
  starts from the sharpest 25%, 50% or 75% of the remaining allocation in curvature
  order. Until the live Revit check below, plain grid-edge cells also returned to the
  pool; a grid cropped to its parcel has the parcel outline along its edge, so that
  was withdrawn.

The batched reconstruction and all six greedy selections are built and scored in
parallel. Order in the list, not thread timing, settles ties. The acceptance rule is
unchanged: fewest uncovered centers first. At equal coverage an alternative must
lower the maximum or RMS by more than a nanometer and raise neither by more than one.
Among acceptable alternatives the lowest maximum wins, then the lowest RMS.

Greedy insertion alone loses to the curvature ranking on maximum error, because the
ranking keeps isolated spikes. Seeding with curvature picks keeps those spikes, and
the per-site comparison keeps whichever selection fits best. On the 515 nationwide
survey windows no window's maximum error rose. See
[measured results](comparison-benchmark.md#greedy-alternatives-2026-12-17).

### Either-diagonal scoring (December 2026)

Grid cells often fall four to a circle. Either diagonal of such a quad is a valid
Delaunay choice, and Revit's own triangulation does not always pick the one the
offline builder picks. On 509 field parcels the worse diagonal at every such tie
explained Revit's worst cell at 398 parcels. The comparison therefore scores each
alternative by the worse diagonal: every valid cell inside either triangle pair of a
cocircular convex quad counts with the larger of its two errors. Greedy insertion
offers cells by the same measure, so it adds the point that removes the ambiguity
where it matters. Grids whose cells are not square skip this step; their ties are
not cocircular in grid-index space. The reported error statistics stay those of the
offline triangulation. See
[measured results](comparison-benchmark.md#either-diagonal-scoring-2026-12-17).

### Exchange, and the withdrawn thin rim (December 2026)

On 508 field parcels the rim used a median of 23% of a 1,600-point budget. Three thin
alternatives once fixed only the rim's convex corners, freeing straight runs for the
terrain. They, and the lean alternatives' freeing of grid-edge cells, were withdrawn
the same day after a live Revit 2027 run. Revit adds the parcel outline's own vertices
to the surface and extrapolates their heights from the points. Where a rim run had no
points, an outline vertex took a height far off and pulled cells inside the parcel
with it. The worst case was 11.25 m on field parcel 002, whose rim on the cropped
grid's edge had lost a straight run of points. The offline triangulation covered those
cells, so only Revit showed the fault. Every cell on the grid edge or beside missing
data now keeps its point; `EveryParcelRimCellKeepsItsPoint` and
`EveryGridEdgeCellStaysWithinABudgetThatCoversThem` check this. An outline vertex can
still take a wrong height near a thin strip of rim, as it could before December; see
[the live check](comparison-benchmark.md#live-revit-check-2026-12-17).

After every alternative is scored, the three best by coverage, maximum and RMS are
each improved by exchange. A round removes the k interior points whose heights a
least-squares plane through their triangulation neighbors predicts best, never two
neighbors. It inserts the k worst per-triangle offers by either-diagonal error. The
round is kept only if neither the either-diagonal maximum nor RMS rises and one falls;
otherwise k halves. k starts at 2% of the interior points, and there are at most 12
rounds. A round measures its own triangulation, which also covers bridging triangles
the analyzer rejects. Both the exchanged and the unexchanged version of each therefore
compete under the full acceptance rule. Exchanging only the winner made the result
depend on which alternatives existed; exchanging every alternative cost about 40%
more time on large grids for little further gain.

### Synthetic rolling slope (initial correction through 7dcb4c6)

The 64 by 63 regression grid in RollingSlopeCoversEveryCellAndLimitsInterpolationError uses
one-meter cells and millimeter-rounded elevations. All seven exports passed bundle verification
both before and after the change. Scoring against the input grid gave the following results.
Maximum error is over covered centers only. No external ground measurements were used.

| Method | Budget | Retained before -> after | Uncovered before -> after | Maximum error before -> after (cm) |
| --- | ---: | ---: | ---: | ---: |
| Uniform | 800 | 800 -> 800 | 20 -> 0 | 6.06 -> 2.87 |
| Uniform | 1,600 | 1,600 -> 1,600 | 5 -> 0 | 2.00 -> 1.50 |
| Curvature-aware | 800 | 770 -> 800 | 0 -> 0 | 38.59 -> 12.23 |
| Curvature-aware | 1,600 | 1,542 -> 1,600 | 0 -> 0 | 11.36 -> 5.48 |
| Curvature-aware | 2,400 | 2,153 -> 2,400 | 0 -> 0 | 11.36 -> 2.77 |
| Curvature-aware | 3,200 | 2,836 -> 3,200 | 0 -> 0 | 5.25 -> 2.37 |
| Uniform | 4,032 | 4,032 -> 4,032 | 0 -> 0 | 0 -> 0 |

Uniform RMS error rose from 0.81 to 0.85 cm at 800 and from 0.37 to 0.45 cm at 1,600,
with additional cells included. Curvature-aware RMS error decreased at all four budgets.


`GridTerrainSimplifierTests.TheDefaultCurvatureAwareMethodRetainsMoreOfARidgeLineThanUniformSamplerAtTheSameTightBudget`
and `...CurvatureAwareAchievesALowerMeanRemovedElevationResidualThanUniformSamplerAtTheSameBudget` give this
contrast quantitative evidence: at the same tight budget on the same ridge grid, `CurvatureAware` retains more
near-ridge samples and leaves a strictly lower mean removed elevation residual than `UniformSampler`.

## Accuracy caveat

AGENTS.md frames SolidGround as a site-form tool, not a survey instrument, and this issue changes nothing about
that. `CurvatureMagnitude` and `ElevationResidual` (and the diagnostics built from them) are generalization-quality
proxies for how much local relief a budget-constrained selection left out — they are not a certified geometric
error bound, an RMSE figure, or a substitute for the QL2 bare-earth lidar accuracy limits AGENTS.md already
documents (roughly 10 cm vertical RMSE in favorable conditions, worse under mature canopy such as the owner's
reference parcel). A low `MeanRemovedElevationResidual` means the retained points reproduce the *simplified* surface's
local shape well; it says nothing about how well that surface reproduces the true ground beneath the canopy.

## Boundary: what #8 and #9 still own

| Concern | Owner | Notes |
| --- | --- | --- |
| Mapping `SimplificationResult`/`SimplificationDiagnostics` into `TerrainProvenance`'s `originalPointCount`/`retainedPointCount`/`elevationRange`, and into `TerrainExportPayload` | Issue #8 | This issue adds `GridTerrainSimplifier` and its diagnostics only; `src/SolidGround.Core/Provenance/TerrainProvenance.cs` and `src/SolidGround.Core/Exports/TerrainExportContracts.cs` are untouched. |
| CLI exposure of `SimplificationRequest.PointBudget`/`Method` and `GridTerrainSimplifier`'s `coverageFloorFraction`, plus printing diagnostics | Issue #9 | `src/SolidGround.Cli/Program.cs` is untouched by this issue. |
| Extending simplification to `TerrainSampleSet` (a classified point-cloud source) | A future point-cloud-source issue | `GridTerrainSimplifier` accepts only `ElevationGrid`, by design: structural and curvature classification need raster adjacency `TerrainSampleSet` does not have. |
| True TIN-error simplification | Not scheduled | See "Why TinError is not implemented" above; the enum member remains reserved. |
