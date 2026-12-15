using SolidGround.Core.Accuracy;
using SolidGround.Core.Aois;
using SolidGround.Core.Clipping;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Provenance;
using SolidGround.Core.Simplification;
using SolidGround.Core.Sources;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

namespace SolidGround.Core.Processing;

/// <summary>
/// <see cref="TerrainProcessingPipeline.RunAsync"/>'s result: the assembled export payload plus the
/// diagnostic-only intermediate values a command's own <c>--verbose</c> output needs (see
/// docs/architecture/cli-workflow.md's "Diagnostics and redaction" section: clip statistics and the full
/// simplification diagnostics) but that <see cref="TerrainExportPayload"/>/<see cref="TerrainProvenance"/>
/// do not themselves retain. <see cref="ClipResult"/> is <see langword="null"/> exactly when no AOI was
/// given (the whole grid was processed).
/// </summary>
public sealed record TerrainProcessingOutcome(
    TerrainExportPayload Payload,
    GridClipResult? ClipResult,
    SimplificationDiagnostics? SimplificationDiagnostics,
    TerrainExtentPlan? TerrainExtentPlan = null,
    string? FidelitySummary = null);

/// <summary>
/// Clips (optionally), snaps a local origin, simplifies, and assembles a self-describing export payload from
/// an already-parsed grid and an already-built WGS84-to-grid transform. Shared verbatim by `process` and
/// `run` -- see docs/architecture/cli-workflow.md's "Commands" section: "share one internal processing
/// pipeline... so their clipping, local-origin, unit, and simplification behavior can never drift apart from
/// each other". Lifted into <c>SolidGround.Core</c> for SolidGround Issue #15 so <c>SolidGround.Revit</c> can
/// reuse it without a back-reference to <c>SolidGround.Cli</c>; the CLI's `process` and `run` commands call
/// this same type unchanged. Callers are responsible for building <paramref name="grid"/>/<paramref name="wgs84ToGridTransform"/>
/// such that <c>wgs84ToGridTransform.Definition.TargetReference == grid.HorizontalReference</c> already holds
/// (true by construction for `process`; explicitly checked by `RunCommand` before calling this) and that
/// <paramref name="verticalReference"/> is the exact same value used to parse <paramref name="grid"/>, so
/// `TerrainExportPayloadAssembler.Assemble`'s own equality checks hold trivially. <see cref="RunAsync"/>'s own
/// optional, trailing <c>addressParcel</c> parameter (SolidGround Issue #31) is threaded straight into that
/// same `Assemble` call's identically-optional parameter and defaults to <see langword="null"/>, so every
/// existing caller -- both CLI commands and both `SolidGround.Revit` call sites -- keeps compiling and
/// behaving unchanged. See docs/architecture/address-parcel-provenance.md's "Population path".
/// </summary>
public static class TerrainProcessingPipeline
{
    public static async Task<TerrainProcessingOutcome> RunAsync(
        ElevationGrid grid,
        IHorizontalCoordinateTransform wgs84ToGridTransform,
        VerticalReference verticalReference,
        ReferenceOrigins referenceOrigins,
        ElevationSourceMetadata sourceMetadata,
        AreaOfInterest? aoi,
        LocalOriginRequest origin,
        LengthUnit outputUnit,
        SimplificationMethod method,
        int pointBudget,
        double coverageFloorFraction,
        CancellationToken cancellationToken,
        AddressParcelProvenance? addressParcel = null,
        ParcelExtentGeometry? parcelExtentGeometry = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(wgs84ToGridTransform);
        ArgumentNullException.ThrowIfNull(verticalReference);
        ArgumentNullException.ThrowIfNull(referenceOrigins);
        ArgumentNullException.ThrowIfNull(sourceMetadata);
        ArgumentNullException.ThrowIfNull(origin);

        // The opt-in Revit parcel path owns its legal/terrain separation. Existing callers, including every
        // CLI path, still take the untouched AOI branch below.
        TerrainExtentPlan? terrainExtentPlan = null;
        GridClipResult? clipResult = null;
        ElevationGrid candidateGrid = grid;
        Coordinate3D originPoint;
        LocalCoordinateFrame localFrame;
        if (parcelExtentGeometry is not null)
        {
            originPoint = LocalOriginFactory.ComputeOrigin(
                origin, parcelExtentGeometry.LegalParcelRegion, grid.HorizontalReference, verticalReference);
            localFrame = new LocalCoordinateFrame(originPoint, grid.HorizontalReference, verticalReference, outputUnit);
            terrainExtentPlan = TerrainExtentPlanner.Resolve(grid, parcelExtentGeometry, localFrame);
            clipResult = terrainExtentPlan.TerrainClipResult;
            candidateGrid = clipResult.Grid;
        }
        else
        {
            // Step 1: clip region (optional). No AOI means no clip -- the candidate grid is the source grid
            // itself and there is no GridClipResult to report clip statistics from.
            if (aoi is not null)
            {
                ClipRegion clipRegion = ClipRegionFactory.Build(aoi, wgs84ToGridTransform);
                clipResult = GridClipper.Clip(grid, clipRegion);
                candidateGrid = clipResult.Grid;
            }

            // Step 3: local origin.
            originPoint = LocalOriginFactory.ComputeOrigin(origin, candidateGrid, grid.HorizontalReference, verticalReference);
            localFrame = new LocalCoordinateFrame(originPoint, grid.HorizontalReference, verticalReference, outputUnit);
        }

        // Step 2 (run only) is performed by the caller, before this method is ever invoked: see RunCommand's
        // own transform-versus-grid reference check, documented in docs/architecture/cli-workflow.md's "AOI
        // and clip derivation" section.

        // Step 5: simplify.
        GridTerrainSimplifier simplifier = new(coverageFloorFraction);
        SimplificationResult simplification = await simplifier.SimplifyAsync(
            candidateGrid, new SimplificationRequest(pointBudget, method), cancellationToken).ConfigureAwait(false);

        // Step 6: assemble.
        TerrainExportPayload payload = TerrainExportPayloadAssembler.Assemble(
            sourceMetadata, wgs84ToGridTransform.Definition, verticalReference, referenceOrigins, localFrame, candidateGrid, simplification,
            addressParcel);

        cancellationToken.ThrowIfCancellationRequested();
        var report = TerrainErrorAnalyzer.Analyze(candidateGrid, simplification.RetainedSamples, LengthUnit.Meter);
        int missing = clipResult?.NoDataCellsInsideRegion ?? (candidateGrid.RowCount * candidateGrid.ColumnCount - simplification.OriginalPointCount);
        string coverage = FormattableString.Invariant($"Source-grid reconstruction: {report.ComparedCellCount} measured, {report.UncoveredCellCount} uncovered, {missing} missing inside the area, {clipResult?.ExcludedCellCount ?? 0} excluded.");
        string accuracy = report.WorstCell is { } worst
            ? FormattableString.Invariant($"Maximum difference {report.MaximumAbsoluteResidual * 100:G4} cm at zero-based row {worst.Row}, column {worst.Column} of the processed grid. RMS {report.RootMeanSquareResidual * 100:G4} cm.")
            : "No measurable surface. Elevation error is unknown.";
        if (simplification.Diagnostics is { } diagnostics &&
            diagnostics.StructuralPointCount == simplification.RetainedPointCount &&
            diagnostics.StructuralCandidateCount < diagnostics.CandidatePointCount)
        {
            accuracy += FormattableString.Invariant($" Only edge samples retained. The grid has {diagnostics.StructuralCandidateCount} edge and hole-rim samples. Increase the point budget above that count to include interior terrain.");
        }
        return new TerrainProcessingOutcome(payload, clipResult, simplification.Diagnostics, terrainExtentPlan, coverage + " " + accuracy);
    }
}
