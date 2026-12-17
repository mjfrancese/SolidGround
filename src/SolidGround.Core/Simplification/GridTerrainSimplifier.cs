using SolidGround.Core.Accuracy;
using SolidGround.Core.Geometry;
using SolidGround.Core.Terrain;

namespace SolidGround.Core.Simplification;

/// <summary>A simplifier could not produce a result for the requested terrain and options.</summary>
public sealed class TerrainSimplificationException : InvalidOperationException
{
    public TerrainSimplificationException()
    {
    }

    public TerrainSimplificationException(string message)
        : base(message)
    {
    }

    public TerrainSimplificationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The first concrete <see cref="ITerrainSimplifier"/>. Accepts only <see cref="ElevationGrid"/> because
/// structural classification and curvature scoring need raster adjacency. Implements
/// <see cref="SimplificationMethod.CurvatureAware"/> (terrain-aware, the request default) and
/// <see cref="SimplificationMethod.UniformSampler"/> (a labeled comparison baseline that ignores elevation). Rejects <see cref="SimplificationMethod.TinError"/>. Stateless aside from its configured
/// coverage-floor fraction; safe to reuse concurrently across calls.
/// </summary>
public sealed class GridTerrainSimplifier : ITerrainSimplifier
{
    /// <summary>Fraction of budget remaining after structural retention reserved for spatial coverage rather than pure curvature ranking.</summary>
    public const double DefaultCoverageFloorFraction = 0.2d;

    private readonly double coverageFloorFraction;

    public GridTerrainSimplifier(double coverageFloorFraction = DefaultCoverageFloorFraction)
    {
        if (!double.IsFinite(coverageFloorFraction) || coverageFloorFraction < 0d || coverageFloorFraction > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(coverageFloorFraction), coverageFloorFraction,
                "Coverage floor fraction must be finite and within [0, 1].");
        }
        this.coverageFloorFraction = coverageFloorFraction;
    }

    public ValueTask<SimplificationResult> SimplifyAsync(
        ElevationData terrain, SimplificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(request);
        if (terrain is not ElevationGrid grid)
        {
            throw new ArgumentException(
                $"{nameof(GridTerrainSimplifier)} requires an {nameof(ElevationGrid)} because structural and " +
                $"curvature classification need raster adjacency; received {terrain.GetType().Name}.",
                nameof(terrain));
        }

        cancellationToken.ThrowIfCancellationRequested();

        // A request can originate outside this simplifier (for example a persisted legacy export), but the
        // instance's validated constructor value is what the algorithm actually uses. Return that actual value
        // with the result so exported provenance never reports a caller-supplied, unused fraction.
        SimplificationRequest effectiveRequest = new(request.PointBudget, request.Method, coverageFloorFraction);

        return effectiveRequest.Method switch
        {
            SimplificationMethod.TinError => throw new TerrainSimplificationException(
                $"{nameof(SimplificationMethod.TinError)} is not implemented by {nameof(GridTerrainSimplifier)}. " +
                $"Use {nameof(SimplificationMethod.CurvatureAware)} (the default, terrain-aware method) or " +
                $"{nameof(SimplificationMethod.UniformSampler)} (a labeled comparison baseline) instead."),
            SimplificationMethod.UniformSampler => new ValueTask<SimplificationResult>(SimplifyUniform(grid, effectiveRequest)),
            _ => new ValueTask<SimplificationResult>(SimplifyCurvatureAware(grid, effectiveRequest, cancellationToken)),
        };
    }

    /// <summary>One valid (non-null) source cell and every metric computed for it during Pass 0.</summary>
    private readonly record struct Candidate(int Row, int Column, double Elevation, int MissingNeighborCount, double CurvatureMagnitude, double ElevationResidual);

    private SimplificationResult SimplifyCurvatureAware(ElevationGrid grid, SimplificationRequest request, CancellationToken cancellationToken)
    {
        (List<Candidate> candidates, int noDataOrExcludedCellCount, double? minElevation, double? maxElevation) =
            BuildCandidates(grid, classifyStructural: true);

        int pointBudget = request.PointBudget;
        List<Candidate> structural = [];
        List<Candidate> nonStructural = [];
        foreach (Candidate candidate in candidates)
        {
            (candidate.MissingNeighborCount > 0 ? structural : nonStructural).Add(candidate);
        }

        List<Candidate> retainedStructural;
        int remainingBudget;
        if (structural.Count <= pointBudget)
        {
            retainedStructural = structural;
            remainingBudget = pointBudget - structural.Count;
        }
        else
        {
            retainedStructural = structural
                .OrderByDescending(candidate => candidate.MissingNeighborCount)
                .ThenByDescending(candidate => candidate.CurvatureMagnitude)
                .ThenBy(candidate => candidate.Row)
                .ThenBy(candidate => candidate.Column)
                .Take(pointBudget)
                .ToList();
            remainingBudget = 0;
        }

        // Checked once here, between the structural (Pass 1) and curvature-ranked interior-fill (Pass 2)
        // passes: Pass 0 (candidate enumeration) and Pass 1 (structural retention) are both cheap, bounded
        // scans/sorts, so this is the one place a caller's cancellation is observed before the remaining,
        // potentially larger interior sort runs. See the "Error taxonomy" section of
        // docs/architecture/terrain-aware-decimation.md for the resulting OperationCanceledException contract.
        cancellationToken.ThrowIfCancellationRequested();

        // No spatial ranking is necessary when every candidate fits (Issue #24).
        if (candidates.Count <= pointBudget)
        {
            SimplificationDiagnostics retainAllDiagnostics = BuildDiagnostics(
                grid, candidates, candidates, noDataOrExcludedCellCount, minElevation, maxElevation,
                structuralCandidateCount: structural.Count,
                structuralPointCount: structural.Count,
                curvatureSelectedPointCount: nonStructural.Count,
                coverageFloorPointCount: 0,
                uniformlySampledPointCount: 0,
                interiorCandidatesExhausted: true);

            List<TerrainSample> retainAllSamples = [.. candidates
                .OrderBy(candidate => candidate.Row)
                .ThenBy(candidate => candidate.Column)
                .Select(candidate => ToSample(grid, candidate))];
            return new SimplificationResult(candidates.Count, retainAllSamples, request, retainAllDiagnostics);
        }

        List<Candidate> curvatureSelected = [];
        List<Candidate> coverageSelected = [];

        if (remainingBudget > 0 && nonStructural.Count > 0)
        {
            int coverageReserve = (int)Math.Floor(remainingBudget * coverageFloorFraction);
            int curvatureAllotment = remainingBudget - coverageReserve;

            List<Candidate> sortedByCurvature = nonStructural
                .OrderByDescending(candidate => candidate.CurvatureMagnitude)
                .ThenBy(candidate => candidate.Row)
                .ThenBy(candidate => candidate.Column)
                .ToList();

            curvatureSelected.AddRange(sortedByCurvature.Take(curvatureAllotment));

            if (coverageReserve > 0)
            {
                int remainingCount = sortedByCurvature.Count - curvatureAllotment;
                int blockSize = (int)Math.Ceiling(Math.Sqrt((double)remainingCount / coverageReserve));

                List<IGrouping<(int BlockRow, int BlockColumn), Candidate>> blocksByRowThenColumn = sortedByCurvature.Skip(curvatureAllotment)
                    .GroupBy(candidate => (BlockRow: candidate.Row / blockSize, BlockColumn: candidate.Column / blockSize))
                    .OrderBy(block => block.Key.BlockRow)
                    .ThenBy(block => block.Key.BlockColumn)
                    .ToList();

                // Round-robin across BlockRows (SolidGround Issue #7 review): visiting every block in strict
                // (BlockRow asc, BlockColumn asc) order and stopping the instant coverageReserve picks are
                // made meant a coverageReserve smaller than the number of blocks spanned by the first
                // BlockRow(s) never reached any later BlockRow at all -- the opposite of this pass's spreading
                // purpose. Visiting the earliest not-yet-visited block of every BlockRow (BlockRow ascending)
                // before visiting any BlockRow's second block, and so on, guarantees every BlockRow that still
                // has an unselected candidate gets a pick before any BlockRow gets a second one.
                List<List<IGrouping<(int BlockRow, int BlockColumn), Candidate>>> blocksByBlockRow = [.. blocksByRowThenColumn
                    .GroupBy(block => block.Key.BlockRow)
                    .OrderBy(group => group.Key)
                    .Select(group => group.ToList())];

                List<IGrouping<(int BlockRow, int BlockColumn), Candidate>> blocks = [];
                int maxBlocksInAnyBlockRow = blocksByBlockRow.Count == 0 ? 0 : blocksByBlockRow.Max(blockRow => blockRow.Count);
                for (int wave = 0; wave < maxBlocksInAnyBlockRow; wave++)
                {
                    foreach (List<IGrouping<(int BlockRow, int BlockColumn), Candidate>> blockRow in blocksByBlockRow)
                    {
                        if (wave < blockRow.Count)
                        {
                            blocks.Add(blockRow[wave]);
                        }
                    }
                }

                // Favor the center of each block so that steep edges don't attract both passes.
                // Revisit occupied blocks in waves until the reserve is spent.
                double CenterDistance(Candidate candidate)
                {
                    double dr = candidate.Row % blockSize - (blockSize - 1) / 2d;
                    double dc = candidate.Column % blockSize - (blockSize - 1) / 2d;
                    return dr * dr + dc * dc;
                }

                coverageSelected.AddRange(blocks
                    .SelectMany(block => block.OrderBy(CenterDistance)
                        .Select((candidate, rank) => (candidate, rank)))
                    .OrderBy(item => item.rank)
                    .Take(coverageReserve)
                    .Select(item => item.candidate));

                if (curvatureAllotment > 1)
                {
                    Selection refined = Refine(grid, retainedStructural, coverageSelected, sortedByCurvature,
                        curvatureSelected, cancellationToken);
                    (retainedStructural, coverageSelected, curvatureSelected) = (refined.Structural, refined.Coverage, refined.Interior);
                }
            }
        }

        bool interiorCandidatesExhausted = (curvatureSelected.Count + coverageSelected.Count) >= nonStructural.Count;

        List<Candidate> retained = new(retainedStructural.Count + curvatureSelected.Count + coverageSelected.Count);
        retained.AddRange(retainedStructural);
        retained.AddRange(curvatureSelected);
        retained.AddRange(coverageSelected);
        retained = [.. retained.OrderBy(candidate => candidate.Row).ThenBy(candidate => candidate.Column)];

        SimplificationDiagnostics diagnostics = BuildDiagnostics(
            grid, candidates, retained, noDataOrExcludedCellCount, minElevation, maxElevation,
            structuralCandidateCount: structural.Count,
            structuralPointCount: retainedStructural.Count,
            curvatureSelectedPointCount: curvatureSelected.Count,
            coverageFloorPointCount: coverageSelected.Count,
            uniformlySampledPointCount: 0,
            interiorCandidatesExhausted: interiorCandidatesExhausted);

        List<TerrainSample> samples = [.. retained.Select(candidate => ToSample(grid, candidate))];
        return new SimplificationResult(candidates.Count, samples, request, diagnostics);
    }

    /// <summary>One complete curvature-aware selection, split by the reason each point was kept.</summary>
    private sealed record Selection(List<Candidate> Structural, List<Candidate> Coverage, List<Candidate> Interior)
    {
        public int Count => Structural.Count + Coverage.Count + Interior.Count;
        public IEnumerable<Candidate> All => Structural.Concat(Coverage).Concat(Interior);
    }

    /// <summary>Shares of the curvature ranking that seed each greedy alternative, in percent.</summary>
    private static readonly int[] GreedySeedPercentages = [25, 50, 75];

    /// <summary>Share of the current per-triangle offers inserted in each greedy round, in percent.</summary>
    private const int GreedyBatchPercent = 3;

    /// <summary>Most exchange rounds after the selection; more rounds did not lower error on the national windows.</summary>
    private const int ExchangeRounds = 12;

    /// <summary>How many of the best alternatives are exchanged.</summary>
    private const int ExchangedAlternatives = 3;

    // Compare the original selection with same-size alternatives on the offline triangulation:
    // a batched reconstruction from measured residuals, greedy insertion that keeps the boundary
    // and coverage picks, lean greedy insertion that keeps only the rim around missing data and
    // the grid corners, and thin greedy insertion that keeps only that rim's convex corners.
    // Prefer fewer uncovered centers. At equal coverage accept a replacement only when neither
    // maximum nor RMS rises; then prefer the lowest maximum, then the lowest RMS.
    // The best few alternatives also compete after exchanging interior points to lower their error.
    private static Selection Refine(ElevationGrid grid, List<Candidate> structural,
        List<Candidate> coverage, List<Candidate> ranked, List<Candidate> original, CancellationToken token)
    {
        TerrainErrorReport Analyze(Selection selection)
        {
            token.ThrowIfCancellationRequested();
            return TerrainErrorAnalyzer.Analyze(grid, selection.All.Select(c => ToSample(grid, c)), grid.VerticalReference.Unit);
        }

        Fit Score(Selection selection) => Fit.Of(grid, selection, Analyze(selection));

        Selection start = new(structural, coverage, original);
        var baseline = Score(start);
        // Differences below a nanometer are floating-point noise, not a better surface.
        const double tolerance = 1e-9;
        if (baseline.Maximum <= tolerance && baseline.Gaps == 0) return start;

        int total = start.Count;
        List<Func<Selection>> builders = [() => new(structural, coverage, Batched())];
        foreach (int share in GreedySeedPercentages)
        {
            builders.Add(() => GreedyInsertion(grid, structural, coverage, ranked,
                [.. original.Take(original.Count * share / 100)], ranked, total, token));
        }

        // Lean alternatives free grid-edge cells and coverage picks for greedy placement. The rim
        // around missing data and the valid grid corners stay fixed so triangles cannot bridge gaps.
        List<Candidate> rim = [.. structural.Where(c => IsRequiredRim(grid, c))];
        if (rim.Count >= 3 && rim.Count < structural.Count + coverage.Count)
        {
            List<Candidate> pool = [.. ranked, .. structural.Where(c => !IsRequiredRim(grid, c))];
            foreach (int share in GreedySeedPercentages)
            {
                int seedCount = Math.Min((total - rim.Count) * share / 100, ranked.Count);
                builders.Add(() => GreedyInsertion(grid, rim, [], pool, [.. ranked.Take(seedCount)], ranked, total, token));
            }
        }

        // Thin alternatives also free the straight and inward-stepping cells of the rim around missing data.
        // Only convex corners stay fixed, plus any freed cell that the coverage check shows is needed.
        List<Candidate> thin = ThinRim(grid, structural, rim.Count, new Selection(structural, coverage, original), baseline.Gaps, Analyze);
        if (thin.Count >= 3 && thin.Count < rim.Count)
        {
            var fixedThin = thin.ToHashSet();
            List<Candidate> pool = [.. ranked, .. structural.Where(c => !fixedThin.Contains(c))];
            foreach (int share in GreedySeedPercentages)
            {
                int seedCount = Math.Min((total - thin.Count) * share / 100, ranked.Count);
                builders.Add(() => GreedyInsertion(grid, thin, [], pool, [.. ranked.Take(seedCount)], ranked, total, token));
            }
        }

        builders.Add(() => start);

        // The alternatives are independent. Build and score them in parallel, then exchange the best few: each of
        // those competes both before and after its exchange, because the exchange cannot see coverage the
        // analyzer rejects across concavities. Arrays keep list order, so the choice does not depend on timing.
        var built = new (Selection Selection, Fit Report)[builders.Count];
        var exchanged = new (Selection Selection, Fit Report)[Math.Min(ExchangedAlternatives, builders.Count)];
        try
        {
            var options = new ParallelOptions { CancellationToken = token };
            Parallel.For(0, builders.Count, options, i =>
            {
                Selection selection = builders[i]();
                built[i] = (selection, ReferenceEquals(selection, start) ? baseline : Score(selection));
            });
            var best = built.OrderBy(a => a.Report.Gaps).ThenBy(a => a.Report.Maximum).ThenBy(a => a.Report.Rms).Take(exchanged.Length).ToArray();
            Parallel.For(0, best.Length, options, i =>
            {
                Selection selection = Exchange(grid, best[i].Selection, ranked, token);
                exchanged[i] = ReferenceEquals(selection, best[i].Selection) ? best[i] : (selection, Score(selection));
            });
        }
        catch (AggregateException error) when (error.InnerExceptions.All(inner => inner is OperationCanceledException))
        {
            token.ThrowIfCancellationRequested();
            throw;
        }

        var alternatives = built.Concat(exchanged).ToArray();
        int fewestGaps = alternatives.Min(a => a.Report.Gaps);
        if (fewestGaps < baseline.Gaps)
        {
            return alternatives.Where(a => a.Report.Gaps == fewestGaps)
                .OrderBy(a => a.Report.Maximum).ThenBy(a => a.Report.Rms).First().Selection;
        }

        return alternatives
            .Where(a => a.Report.Gaps == baseline.Gaps
                && a.Report.Maximum <= baseline.Maximum + tolerance
                && a.Report.Rms <= baseline.Rms + tolerance
                && (a.Report.Maximum < baseline.Maximum - tolerance || a.Report.Rms < baseline.Rms - tolerance))
            .OrderBy(a => a.Report.Maximum).ThenBy(a => a.Report.Rms)
            .Select(a => a.Selection).FirstOrDefault() ?? start;

        List<Candidate> Batched()
        {
            List<Candidate> refined = [.. original.Take(original.Count / 3)];
            HashSet<Candidate> taken = [.. coverage, .. refined];
            while (refined.Count < original.Count)
            {
                token.ThrowIfCancellationRequested();
                int remaining = original.Count - refined.Count;
                int batch = remaining <= 32 ? remaining : (remaining * 2 / 3);
                // Residuals on the plain triangulation; cells the analyzer would leave uncovered may also rank.
                double[,] error = new double[grid.RowCount, grid.ColumnCount];
                var builder = new NetTopologySuite.Triangulate.DelaunayTriangulationBuilder();
                builder.SetSites([.. structural.Concat(coverage).Concat(refined).Select(c => new NetTopologySuite.Geometries.Coordinate(c.Column, c.Row))]);
                foreach (var v in builder.GetSubdivision().GetTriangleCoordinates(false))
                {
                    VisitCells(grid, ((int)v[0].Y, (int)v[0].X), ((int)v[1].Y, (int)v[1].X), ((int)v[2].Y, (int)v[2].X),
                        (r, c, e) => error[r, c] = e);
                }
                // Stable ordering preserves curvature priority on equal residuals.
                // Separate additions in each batch. Adjacent errors often belong to the
                // same triangle and may disappear when its highest-error cell is inserted.
                var blocked = new bool[grid.RowCount, grid.ColumnCount];
                foreach (Candidate c in ranked.Where(c => !taken.Contains(c)).OrderByDescending(c => error[c.Row, c.Column]))
                {
                    if (blocked[c.Row, c.Column]) continue;
                    refined.Add(c);
                    taken.Add(c);
                    if (--batch == 0) break;
                    // Only nonstructural cells participate, so every neighbor is in bounds.
                    for (int row = c.Row - 1; row <= c.Row + 1; row++)
                        for (int column = c.Column - 1; column <= c.Column + 1; column++)
                            blocked[row, column] = true;
                }
            }

            return refined;
        }
    }

    // Move interior points from where they matter least to where the surface is worst. Each round removes
    // the k interior points whose height a plane through their triangulation neighbors predicts best (no two
    // adjacent), inserts the k worst per-triangle offers, and keeps the result only if neither the
    // either-diagonal maximum nor RMS rises and one of them falls. Interior points never lie on the hull, so
    // coverage cannot change and each round needs only its own triangulation.
    private static Selection Exchange(ElevationGrid grid, Selection selection, List<Candidate> ranked, CancellationToken token)
    {
        const double tolerance = 1e-9;
        int rows = grid.RowCount, columns = grid.ColumnCount;
        var current = Evaluate(selection);
        int k = Math.Max(1, selection.Interior.Count / 50);
        for (int round = 0; round < ExchangeRounds && k > 0 && current.Maximum > tolerance; round++)
        {
            token.ThrowIfCancellationRequested();
            var blocked = new HashSet<(int R, int C)>();
            List<Candidate> remove = [];
            foreach (Candidate c in selection.Interior.OrderBy(c => Importance(c, current.Neighbors)).ThenBy(c => c.Row).ThenBy(c => c.Column))
            {
                if (remove.Count == k) break;
                if (!blocked.Add((c.Row, c.Column))) continue;
                remove.Add(c);
                if (current.Neighbors.TryGetValue((c.Row, c.Column), out var ring)) blocked.UnionWith(ring);
            }

            List<Candidate> add = [.. current.Offers.Take(remove.Count)];
            if (add.Count == 0) break;
            var removed = remove.Take(add.Count).ToHashSet();
            Selection next = new(selection.Structural, selection.Coverage, [.. selection.Interior.Where(c => !removed.Contains(c)), .. add]);
            var candidate = Evaluate(next);
            if (candidate.Maximum <= current.Maximum + tolerance && candidate.Rms <= current.Rms + tolerance
                && (candidate.Maximum < current.Maximum - tolerance || candidate.Rms < current.Rms - tolerance))
            {
                (selection, current) = (next, candidate);
            }
            else
            {
                k /= 2;
            }
        }
        return selection;

        // Either-diagonal error of every covered valid cell, triangulation neighbors, and the worst
        // unused interior cell of each triangle, worst first.
        (double Maximum, double Rms, Dictionary<(int R, int C), List<(int R, int C)>> Neighbors, List<Candidate> Offers) Evaluate(Selection s)
        {
            var taken = new bool[rows, columns];
            foreach (Candidate c in s.All) taken[c.Row, c.Column] = true;
            var builder = new NetTopologySuite.Triangulate.DelaunayTriangulationBuilder();
            builder.SetSites([.. s.All.Select(c => new NetTopologySuite.Geometries.Coordinate(c.Column, c.Row))]);
            var subdivision = builder.GetSubdivision();
            var error = new double[rows, columns];
            var covered = new bool[rows, columns];
            void Raise(int r, int c, double e) { covered[r, c] = true; if (e > error[r, c]) error[r, c] = e; }
            List<(int R, int C)[]> triangles = [.. subdivision.GetTriangleCoordinates(false)
                .Select(v => new[] { ((int)v[0].Y, (int)v[0].X), ((int)v[1].Y, (int)v[1].X), ((int)v[2].Y, (int)v[2].X) })];
            foreach (var t in triangles) VisitCells(grid, t[0], t[1], t[2], Raise);
            foreach (var t in AlternateTriangles(grid, subdivision)) VisitCells(grid, t.A, t.B, t.D, Raise);

            double maximum = 0d, squares = 0d; int count = 0;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                    if (covered[r, c]) { maximum = Math.Max(maximum, error[r, c]); squares += error[r, c] * error[r, c]; count++; }

            var eligible = new bool[rows, columns];
            var byCell = new Dictionary<(int R, int C), Candidate>();
            foreach (Candidate c in ranked) if (!taken[c.Row, c.Column]) { eligible[c.Row, c.Column] = true; byCell[(c.Row, c.Column)] = c; }
            var worst = new Dictionary<(int R, int C), double>();
            foreach (var t in triangles)
            {
                double largest = 0d; (int R, int C) at = default;
                VisitCells(grid, t[0], t[1], t[2], (r, c, _) => { if (eligible[r, c] && error[r, c] > largest) { largest = error[r, c]; at = (r, c); } });
                if (largest > 0d) worst[at] = largest;
            }

            var neighbors = new Dictionary<(int R, int C), List<(int R, int C)>>();
            foreach (NetTopologySuite.Triangulate.QuadEdge.QuadEdge e in subdivision.GetPrimaryEdges(false))
            {
                if (subdivision.IsFrameVertex(e.Orig) || subdivision.IsFrameVertex(e.Dest)) continue;
                (int R, int C) a = ((int)e.Orig.Y, (int)e.Orig.X), b = ((int)e.Dest.Y, (int)e.Dest.X);
                (neighbors.TryGetValue(a, out var la) ? la : neighbors[a] = []).Add(b);
                (neighbors.TryGetValue(b, out var lb) ? lb : neighbors[b] = []).Add(a);
            }
            return (maximum, count == 0 ? 0d : Math.Sqrt(squares / count), neighbors,
                [.. worst.OrderByDescending(w => w.Value).ThenBy(w => w.Key.R).ThenBy(w => w.Key.C).Select(w => byCell[w.Key])]);
        }

        // Distance between a point's height and a least-squares plane through its neighbors.
        double Importance(Candidate c, Dictionary<(int R, int C), List<(int R, int C)>> neighbors)
        {
            if (!neighbors.TryGetValue((c.Row, c.Column), out var ring) || ring.Count < 3) return double.MaxValue;
            double sxx = 0, sxy = 0, syy = 0, sx = 0, sy = 0, sz = 0, sxz = 0, syz = 0;
            int n = ring.Count;
            foreach (var (r, col) in ring)
            {
                double x = col - c.Column, y = r - c.Row, z = grid.GetElevation(r, col)!.Value;
                sxx += x * x; sxy += x * y; syy += y * y; sx += x; sy += y; sz += z; sxz += x * z; syz += y * z;
            }
            // Cramer's rule for the plane's height at the point.
            double det = sxx * (syy * n - sy * sy) - sxy * (sxy * n - sy * sx) + sx * (sxy * sy - syy * sx);
            if (Math.Abs(det) < 1e-12) return double.MaxValue;
            double height = (sxx * (syy * sz - sy * syz) - sxy * (sxy * sz - sy * sxz) + sx * (sxy * syz - syy * sxz)) / det;
            return Math.Abs(c.Elevation - height);
        }
    }

    // Rim cells with at least four of eight neighbors missing or off the grid: convex corners of the valid
    // region, which a triangulation of the remaining cells could not reach. Freed cells next to any newly
    // uncovered center return, up to ten times; an empty list means no thinner rim kept coverage.
    private static List<Candidate> ThinRim(ElevationGrid grid, List<Candidate> structural, int leanCount,
        Selection current, int gaps, Func<Selection, TerrainErrorReport> analyze)
    {
        const int MaximumRepairs = 10;
        int rows = grid.RowCount, columns = grid.ColumnCount;
        var keep = new HashSet<Candidate>(structural.Where(c => MissingOrOffGrid(c) >= 4));
        if (keep.Count >= leanCount) return [];
        for (int attempt = 0; ; attempt++)
        {
            var report = analyze(new([.. structural.Where(keep.Contains)], current.Coverage, current.Interior));
            if (report.UncoveredCellCount <= gaps) return [.. structural.Where(keep.Contains)];
            if (attempt == MaximumRepairs || keep.Count >= leanCount) return [];
            var measured = new bool[rows, columns];
            foreach (CellResidual m in report.Measurements) measured[m.Row, m.Column] = true;
            var uncovered = new bool[rows, columns];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < columns; c++)
                    uncovered[r, c] = !measured[r, c] && grid.GetElevation(r, c) is not null;
            int before = keep.Count;
            foreach (Candidate c in structural)
            {
                if (keep.Contains(c)) continue;
                for (int r = Math.Max(0, c.Row - 1); r <= Math.Min(rows - 1, c.Row + 1) && !keep.Contains(c); r++)
                    for (int col = Math.Max(0, c.Column - 1); col <= Math.Min(columns - 1, c.Column + 1); col++)
                        if (uncovered[r, col]) { keep.Add(c); break; }
            }
            if (keep.Count == before) return [];
        }

        int MissingOrOffGrid(Candidate c)
        {
            int count = 0;
            for (int r = c.Row - 1; r <= c.Row + 1; r++)
                for (int col = c.Column - 1; col <= c.Column + 1; col++)
                    if ((r != c.Row || col != c.Column) && (r < 0 || col < 0 || r >= rows || col >= columns || grid.GetElevation(r, col) is null))
                        count++;
            return count;
        }
    }

    // A structural cell that must stay fixed in a lean alternative: it touches an in-grid
    // NODATA or excluded cell, or it is a grid corner.
    private static bool IsRequiredRim(ElevationGrid grid, Candidate c)
    {
        if ((c.Row == 0 || c.Row == grid.RowCount - 1) && (c.Column == 0 || c.Column == grid.ColumnCount - 1)) return true;
        for (int r = Math.Max(0, c.Row - 1); r <= Math.Min(grid.RowCount - 1, c.Row + 1); r++)
            for (int col = Math.Max(0, c.Column - 1); col <= Math.Min(grid.ColumnCount - 1, c.Column + 1); col++)
                if (grid.GetElevation(r, col) is null) return true;
        return false;
    }

    /// <summary>
    /// Error of a selection as Revit may build it. Coverage comes from <see cref="TerrainErrorAnalyzer"/>.
    /// Each measured cell's error is raised to the worse of the two diagonals wherever four retained points
    /// are cocircular, because either diagonal is a valid Delaunay choice and Revit may pick the other one.
    /// </summary>
    private sealed record Fit(int Gaps, double Maximum, double Rms)
    {
        public static Fit Of(ElevationGrid grid, Selection selection, TerrainErrorReport report)
        {
            var builder = new NetTopologySuite.Triangulate.DelaunayTriangulationBuilder();
            builder.SetSites([.. selection.All.Select(c => new NetTopologySuite.Geometries.Coordinate(c.Column, c.Row))]);
            var raised = new double[grid.RowCount, grid.ColumnCount];
            foreach (var t in AlternateTriangles(grid, builder.GetSubdivision()))
            {
                VisitCells(grid, t.A, t.B, t.D, (r, c, e) => raised[r, c] = Math.Max(raised[r, c], e));
            }

            double maximum = 0d, squares = 0d;
            foreach (CellResidual m in report.Measurements)
            {
                double e = Math.Max(Math.Abs(m.SignedResidual), raised[m.Row, m.Column]);
                maximum = Math.Max(maximum, e);
                squares += e * e;
            }
            return new Fit(report.UncoveredCellCount, maximum,
                report.Measurements.Count == 0 ? 0d : Math.Sqrt(squares / report.Measurements.Count));
        }
    }

    // Visit every valid cell center inside or on triangle (a, b, d) of retained cells with its absolute
    // difference from the planar interpolation. Cells are (Row, Column); degenerate triangles are skipped.
    private static void VisitCells(ElevationGrid grid, (int R, int C) a, (int R, int C) b, (int R, int C) d, Action<int, int, double> visit)
    {
        double det = (double)(b.C - a.C) * (d.R - a.R) - (double)(d.C - a.C) * (b.R - a.R);
        if (det == 0d) return;
        double za = grid.GetElevation(a.R, a.C)!.Value, zb = grid.GetElevation(b.R, b.C)!.Value, zd = grid.GetElevation(d.R, d.C)!.Value;
        for (int r = Math.Min(a.R, Math.Min(b.R, d.R)); r <= Math.Max(a.R, Math.Max(b.R, d.R)); r++)
        {
            for (int c = Math.Min(a.C, Math.Min(b.C, d.C)); c <= Math.Max(a.C, Math.Max(b.C, d.C)); c++)
            {
                if (grid.GetElevation(r, c) is not double z) continue;
                double wb = ((c - a.C) * (double)(d.R - a.R) - (d.C - a.C) * (double)(r - a.R)) / det;
                double wd = ((b.C - a.C) * (double)(r - a.R) - (c - a.C) * (double)(b.R - a.R)) / det;
                double wa = 1d - wb - wd;
                if (wa < -1e-12 || wb < -1e-12 || wd < -1e-12) continue;
                visit(r, c, Math.Abs(z - (wa * za + wb * zb + wd * zd)));
            }
        }
    }

    // For every interior edge whose two triangles have four cocircular corners, yield the two triangles
    // of the other diagonal. Grid indices are small integers, so the in-circle test is exact. Index space
    // matches real space only for square cells; other grids yield nothing.
    private static IEnumerable<((int R, int C) A, (int R, int C) B, (int R, int C) D)> AlternateTriangles(
        ElevationGrid grid, NetTopologySuite.Triangulate.QuadEdge.QuadEdgeSubdivision subdivision)
    {
        if (grid.CellSizeX != grid.CellSizeY) yield break;
        foreach (NetTopologySuite.Triangulate.QuadEdge.QuadEdge e in subdivision.GetPrimaryEdges(false))
        {
            var p = e.LNext.Dest;
            var q = e.Sym.LNext.Dest;
            if (subdivision.IsFrameVertex(e.Orig) || subdivision.IsFrameVertex(e.Dest)
                || subdivision.IsFrameVertex(p) || subdivision.IsFrameVertex(q)) continue;
            (int R, int C) a = ((int)e.Orig.Y, (int)e.Orig.X), b = ((int)e.Dest.Y, (int)e.Dest.X);
            (int R, int C) c = ((int)p.Y, (int)p.X), d = ((int)q.Y, (int)q.X);
            double ax = a.C - d.C, ay = a.R - d.R, bx = b.C - d.C, by = b.R - d.R, cx = c.C - d.C, cy = c.R - d.R;
            double inCircle = (ax * ax + ay * ay) * (bx * cy - cx * by) - (bx * bx + by * by) * (ax * cy - cx * ay)
                + (cx * cx + cy * cy) * (ax * by - bx * ay);
            if (inCircle != 0d) continue;
            // The other diagonal must cross this edge, or the quad is not convex.
            double sideA = (double)(d.C - c.C) * (a.R - c.R) - (double)(d.R - c.R) * (a.C - c.C);
            double sideB = (double)(d.C - c.C) * (b.R - c.R) - (double)(d.R - c.R) * (b.C - c.C);
            if (sideA * sideB >= 0d) continue;
            yield return (c, d, a);
            yield return (c, d, b);
        }
    }

    // Greedy insertion on the offline Delaunay triangulation. Each round finds the worst cell
    // from the pool inside every triangle and inserts the worst 3% of those (at least one).
    // Each round rebuilds the triangulation with the same builder the error analyzer uses:
    // grid points are often cocircular, and an incrementally maintained triangulation can
    // resolve those ties differently from the surface that is finally scored.
    // Inserted grid-edge cells count as structural; others count as curvature-selected.
    private static Selection GreedyInsertion(ElevationGrid grid, List<Candidate> fixedStructural, List<Candidate> fixedCoverage,
        List<Candidate> pool, List<Candidate> seeds, List<Candidate> fallback, int total, CancellationToken token)
    {
        int rows = grid.RowCount, columns = grid.ColumnCount;
        var eligible = new Candidate?[rows, columns];
        foreach (Candidate c in pool) eligible[c.Row, c.Column] = c;
        var taken = new bool[rows, columns];
        List<Candidate> structural = [], interior = [];
        var points = new List<(int Row, int Column)>(total);
        void Take(Candidate c, List<Candidate> into)
        {
            taken[c.Row, c.Column] = true;
            points.Add((c.Row, c.Column));
            into.Add(c);
        }
        void Insert(Candidate c) => Take(c, c.MissingNeighborCount > 0 ? structural : interior);

        foreach (Candidate c in fixedStructural) Take(c, structural);
        List<Candidate> coverage = [];
        foreach (Candidate c in fixedCoverage) Take(c, coverage);
        foreach (Candidate c in seeds) Insert(c);

        while (points.Count < total)
        {
            token.ThrowIfCancellationRequested();
            var builder = new NetTopologySuite.Triangulate.DelaunayTriangulationBuilder();
            builder.SetSites([.. points.Select(p => new NetTopologySuite.Geometries.Coordinate(p.Column, p.Row))]);
            var subdivision = builder.GetSubdivision();
            // Raw triangle coordinates avoid building a polygon per triangle on every round.
            List<(int R, int C)[]> triangles = [.. subdivision.GetTriangleCoordinates(false)
                .Select(v => new[] { ((int)v[0].Y, (int)v[0].X), ((int)v[1].Y, (int)v[1].X), ((int)v[2].Y, (int)v[2].X) })];
            var error = new double[rows, columns];
            void Raise(int r, int c, double e)
            {
                if (!taken[r, c] && eligible[r, c] is not null && e > error[r, c]) error[r, c] = e;
            }
            foreach (var t in triangles) VisitCells(grid, t[0], t[1], t[2], Raise);
            foreach (var t in AlternateTriangles(grid, subdivision)) VisitCells(grid, t.A, t.B, t.D, Raise);

            var worst = new Dictionary<(int Row, int Column), double>();
            foreach (var t in triangles)
            {
                double largest = 0d;
                (int Row, int Column) at = default;
                VisitCells(grid, t[0], t[1], t[2], (r, c, _) =>
                {
                    if (error[r, c] > largest) { largest = error[r, c]; at = (r, c); }
                });
                if (largest > 0d && (!worst.TryGetValue(at, out double prior) || prior < largest)) worst[at] = largest;
            }

            int remaining = total - points.Count;
            if (worst.Count == 0)
            {
                // Every reachable cell is reproduced exactly: finish in curvature order.
                foreach (Candidate c in fallback.Concat(pool))
                {
                    if (remaining == 0) break;
                    if (taken[c.Row, c.Column]) continue;
                    Insert(c);
                    remaining--;
                }
                break;
            }

            int batch = Math.Min(remaining, Math.Max(1, (worst.Count * GreedyBatchPercent + 99) / 100));
            foreach (var pick in worst.OrderByDescending(w => w.Value).ThenBy(w => w.Key.Row).ThenBy(w => w.Key.Column).Take(batch))
            {
                Insert(eligible[pick.Key.Row, pick.Key.Column]!.Value);
            }
        }
        return new Selection(structural, coverage, interior);
    }

    /// <summary>
    /// Sample both axes of complete rectangles including their endpoints when four corners fit.
    /// On masks, keep the rim when it fits and spread remaining points in spatial order. Neither strategy ranks terrain features.
    /// </summary>
    private static SimplificationResult SimplifyUniform(ElevationGrid grid, SimplificationRequest request)
    {
        (List<Candidate> candidates, int noDataOrExcludedCellCount, double? minElevation, double? maxElevation) =
            BuildCandidates(grid, classifyStructural: false);

        int candidateCount = candidates.Count;
        int pointBudget = request.PointBudget;

        List<Candidate> retained;
        if (candidateCount <= pointBudget)
        {
            retained = new List<Candidate>(candidates);
        }
        else if (pointBudget >= 4 && grid.RowCount > 1 && grid.ColumnCount > 1 && noDataOrExcludedCellCount == 0)
        {
            // Spread a rectangular sample over both axes, including both endpoints. Each
            // selected row needs at least two points and can hold at most ColumnCount.
            int rows = Math.Clamp((int)Math.Ceiling(Math.Sqrt((double)pointBudget * grid.RowCount / grid.ColumnCount)),
                Math.Max(2, 1 + (pointBudget - 1) / grid.ColumnCount), Math.Min(grid.RowCount, pointBudget / 2));
            retained = new List<Candidate>(pointBudget);
            for (int i = 0; i < rows; i++)
            {
                int row = (int)Math.Round((double)i * (grid.RowCount - 1) / (rows - 1));
                int columns = pointBudget / rows + (i < pointBudget % rows ? 1 : 0);
                for (int j = 0; j < columns; j++)
                {
                    int column = (int)Math.Round((double)j * (grid.ColumnCount - 1) / (columns - 1));
                    retained.Add(candidates[row * grid.ColumnCount + column]);
                }
            }
        }
        else
        {
            // A clipped grid cannot use rectangular endpoint sampling. Keep its rim when
            // feasible and distribute the rest uniformly without considering elevations.
            retained = [];
            if (noDataOrExcludedCellCount > 0)
            {
                retained.AddRange(candidates.Where(c => CountMissingNeighbors(grid, c.Row, c.Column) > 0));
                if (retained.Count > pointBudget) retained.Clear();
            }
            var pool = retained.Count == 0 ? candidates : candidates.Except(retained).OrderBy(c => SpatialKey(c.Row, c.Column)).ToList();
            int slots = pointBudget - retained.Count;
            for (int i = 0; i < slots; i++)
            {
                int index = (int)(((long)i * pool.Count) / slots);
                retained.Add(pool[index]);
            }
        }

        // Apply the same final ordering as the terrain-aware method.
        retained = [.. retained.OrderBy(candidate => candidate.Row).ThenBy(candidate => candidate.Column)];

        SimplificationDiagnostics diagnostics = BuildDiagnostics(
            grid, candidates, retained, noDataOrExcludedCellCount, minElevation, maxElevation,
            structuralCandidateCount: 0,
            structuralPointCount: 0,
            curvatureSelectedPointCount: 0,
            coverageFloorPointCount: 0,
            uniformlySampledPointCount: retained.Count,
            interiorCandidatesExhausted: true);

        List<TerrainSample> samples = [.. retained.Select(candidate => ToSample(grid, candidate))];
        return new SimplificationResult(candidates.Count, samples, request, diagnostics);
    }

    // Interleave coordinate bits so buckets follow two-dimensional neighborhoods
    // instead of repeatedly sampling the same columns of equal-length rows.
    private static ulong SpatialKey(int row, int column)
    {
        ulong key = 0;
        for (int bit = 0; bit < 31; bit++)
        {
            key |= ((ulong)(column >> bit) & 1) << (2 * bit);
            key |= ((ulong)(row >> bit) & 1) << (2 * bit + 1);
        }
        return key;
    }

    /// <summary>
    /// Pass 0: a single row-major scan shared by both methods. Always computes curvature/residual metrics
    /// (needed for removed-point diagnostics regardless of method); computes <see cref="Candidate.MissingNeighborCount"/>
    /// only when <paramref name="classifyStructural"/> is <see langword="true"/> (CurvatureAware), leaving it
    /// 0 for UniformSampler, which never classifies a cell as structural.
    /// </summary>
    private static (List<Candidate> Candidates, int NoDataOrExcludedCellCount, double? MinElevation, double? MaxElevation) BuildCandidates(
        ElevationGrid grid, bool classifyStructural)
    {
        int rowCount = grid.RowCount;
        int columnCount = grid.ColumnCount;
        List<Candidate> candidates = new(rowCount * columnCount);
        int noDataOrExcludedCellCount = 0;
        double? minElevation = null;
        double? maxElevation = null;

        for (int row = 0; row < rowCount; row++)
        {
            for (int column = 0; column < columnCount; column++)
            {
                double? elevation = grid.GetElevation(row, column);
                if (elevation is null)
                {
                    noDataOrExcludedCellCount++;
                    continue;
                }

                int missingNeighborCount = classifyStructural ? CountMissingNeighbors(grid, row, column) : 0;
                (double curvatureMagnitude, double elevationResidual) = ComputeCellMetrics(grid, row, column, elevation.Value);
                candidates.Add(new Candidate(row, column, elevation.Value, missingNeighborCount, curvatureMagnitude, elevationResidual));

                minElevation = minElevation is null ? elevation.Value : Math.Min(minElevation.Value, elevation.Value);
                maxElevation = maxElevation is null ? elevation.Value : Math.Max(maxElevation.Value, elevation.Value);
            }
        }

        return (candidates, noDataOrExcludedCellCount, minElevation, maxElevation);
    }

    /// <summary>
    /// Returns <see langword="null"/> when <paramref name="row"/>/<paramref name="column"/> is outside the
    /// grid, since <see cref="ElevationGrid.GetElevation"/> performs no bounds check of its own.
    /// </summary>
    private static double? SafeElevation(ElevationGrid grid, int row, int column)
    {
        if (row < 0 || row >= grid.RowCount || column < 0 || column >= grid.ColumnCount)
        {
            return null;
        }

        return grid.GetElevation(row, column);
    }

    /// <summary>Counts how many of the 8 Moore-neighborhood offsets are off-grid or NODATA (0-8).</summary>
    private static int CountMissingNeighbors(ElevationGrid grid, int row, int column)
    {
        int missingNeighborCount = 0;
        for (int rowOffset = -1; rowOffset <= 1; rowOffset++)
        {
            for (int columnOffset = -1; columnOffset <= 1; columnOffset++)
            {
                if (rowOffset == 0 && columnOffset == 0)
                {
                    continue;
                }

                if (SafeElevation(grid, row + rowOffset, column + columnOffset) is null)
                {
                    missingNeighborCount++;
                }
            }
        }

        return missingNeighborCount;
    }

    /// <summary>Computes the curvature magnitude and elevation residual for one candidate cell, per the "Curvature
    /// and elevation-residual scoring" section of docs/architecture/terrain-aware-decimation.md.</summary>
    private static (double CurvatureMagnitude, double ElevationResidual) ComputeCellMetrics(ElevationGrid grid, int row, int column, double elevation)
    {
        double? west = SafeElevation(grid, row, column - 1);
        double? east = SafeElevation(grid, row, column + 1);
        double? north = SafeElevation(grid, row - 1, column);
        double? south = SafeElevation(grid, row + 1, column);

        double cxx = west is double westValue && east is double eastValue
            ? (westValue + eastValue - (2d * elevation)) / (grid.CellSizeX * grid.CellSizeX)
            : 0d;
        double cyy = north is double northValue && south is double southValue
            ? (northValue + southValue - (2d * elevation)) / (grid.CellSizeY * grid.CellSizeY)
            : 0d;
        double curvatureMagnitude = Math.Abs(cxx) + Math.Abs(cyy);

        double residualSum = 0d;
        int residualCount = 0;
        if (west is double westResidual) { residualSum += westResidual; residualCount++; }
        if (east is double eastResidual) { residualSum += eastResidual; residualCount++; }
        if (north is double northResidual) { residualSum += northResidual; residualCount++; }
        if (south is double southResidual) { residualSum += southResidual; residualCount++; }
        double elevationResidual = residualCount > 0 ? Math.Abs(elevation - (residualSum / residualCount)) : 0d;

        return (curvatureMagnitude, elevationResidual);
    }

    private static TerrainSample ToSample(ElevationGrid grid, Candidate candidate)
    {
        Coordinate2D center = grid.GetCellCenter(candidate.Row, candidate.Column);
        return new TerrainSample(new Coordinate3D(center.X, center.Y, candidate.Elevation));
    }

    /// <summary>
    /// Builds the shared <see cref="SimplificationDiagnostics"/> for either method: the removed set (Section
    /// 6 rule 5) is derived by filtering the already row-major-ordered full <paramref name="candidates"/> list,
    /// which preserves that ordering for the aggregate max/mean summation.
    /// </summary>
    private static SimplificationDiagnostics BuildDiagnostics(
        ElevationGrid grid,
        List<Candidate> candidates,
        List<Candidate> retained,
        int noDataOrExcludedCellCount,
        double? minElevation,
        double? maxElevation,
        int structuralCandidateCount,
        int structuralPointCount,
        int curvatureSelectedPointCount,
        int coverageFloorPointCount,
        int uniformlySampledPointCount,
        bool interiorCandidatesExhausted)
    {
        HashSet<(int Row, int Column)> retainedPositions = new(retained.Select(candidate => (candidate.Row, candidate.Column)));
        List<Candidate> removed = candidates.Where(candidate => !retainedPositions.Contains((candidate.Row, candidate.Column))).ToList();

        double maxRemovedCurvatureMagnitude = 0d;
        double curvatureSum = 0d;
        double maxRemovedElevationResidual = 0d;
        double residualSum = 0d;
        foreach (Candidate candidate in removed)
        {
            maxRemovedCurvatureMagnitude = Math.Max(maxRemovedCurvatureMagnitude, candidate.CurvatureMagnitude);
            curvatureSum += candidate.CurvatureMagnitude;
            maxRemovedElevationResidual = Math.Max(maxRemovedElevationResidual, candidate.ElevationResidual);
            residualSum += candidate.ElevationResidual;
        }

        double meanRemovedCurvatureMagnitude = removed.Count > 0 ? curvatureSum / removed.Count : 0d;
        double meanRemovedElevationResidual = removed.Count > 0 ? residualSum / removed.Count : 0d;

        return new SimplificationDiagnostics(
            candidatePointCount: candidates.Count,
            noDataOrExcludedCellCount: noDataOrExcludedCellCount,
            structuralCandidateCount: structuralCandidateCount,
            structuralPointCount: structuralPointCount,
            curvatureSelectedPointCount: curvatureSelectedPointCount,
            coverageFloorPointCount: coverageFloorPointCount,
            uniformlySampledPointCount: uniformlySampledPointCount,
            interiorCandidatesExhausted: interiorCandidatesExhausted,
            minElevation: minElevation,
            maxElevation: maxElevation,
            elevationUnit: grid.VerticalReference.Unit,
            maxRemovedCurvatureMagnitude: maxRemovedCurvatureMagnitude,
            meanRemovedCurvatureMagnitude: meanRemovedCurvatureMagnitude,
            maxRemovedElevationResidual: maxRemovedElevationResidual,
            meanRemovedElevationResidual: meanRemovedElevationResidual);
    }
}
