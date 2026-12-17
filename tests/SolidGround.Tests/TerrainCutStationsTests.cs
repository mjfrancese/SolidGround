using SolidGround.Core.Accuracy;
using SolidGround.Core.Exports;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.Processing;
using SolidGround.Core.Terrain;
using SolidGround.Core.Transformations;
using SolidGround.Core.Units;

namespace SolidGround.Tests;

/// <summary>Synthetic 5 x 5 grids with 1 m cells whose lower-left corner is the local origin's (100, 200), so
/// cell (row r, column c) has local center (c + 0.5, 4.5 - r).</summary>
public sealed class TerrainCutStationsTests
{
    private const double OriginElevation = 5d;

    [Theory]
    [InlineData(4d, 1d, 4)]
    [InlineData(4.2d, 1d, 5)]
    [InlineData(0.3d, 1d, 1)]
    public void StationStepsNeverExceedThePitch(double length, double pitch, int expected) =>
        Assert.Equal(expected, TerrainCutStations.Count(length, pitch));

    [Fact]
    public void StationsDivideEachSegmentAndTakeGridHeightsInLocalUnits()
    {
        ElevationGrid grid = Grid((r, c) => 10d + (0.5d * c) - (0.25d * r));
        var stations = TerrainCutStations.Generate(Rectangle(), grid, Frame(), LengthUnit.Meter);

        Assert.Equal(16, stations.Count);
        Assert.Equal(new LocalCoordinate2D(0.5, 0.5), stations[0].Position);
        Assert.Equal(new LocalCoordinate2D(1.5, 0.5), stations[1].Position);
        Assert.Equal(new LocalCoordinate2D(4.5, 0.5), stations[4].Position);
        foreach (TerrainCutStation station in stations)
        {
            int column = (int)Math.Floor(station.Position.X), row = 4 - (int)Math.Floor(station.Position.Y);
            Assert.Equal(grid.GetElevation(row, column)!.Value - OriginElevation, station.Elevation!.Value, 12);
            Assert.Equal(station.Elevation, TerrainCutStations.Height(grid, Frame(), station.Position.X, station.Position.Y));
        }
    }

    [Fact]
    public void StationsWithoutValidSupportHaveNoHeight()
    {
        ElevationGrid grid = Grid((_, c) => c == 4 ? null : 10d);
        var stations = TerrainCutStations.Generate(Rectangle(), grid, Frame(), LengthUnit.Meter);

        Assert.Equal(5, stations.Count(s => s.Elevation is null));
        Assert.All(stations.Where(s => s.Elevation is null), s => Assert.Equal(4.5, s.Position.X));
    }

    [Fact]
    public void CutStationsGiveTheOutlineItsGridHeights()
    {
        // A valley across the columns; only the four corners are retained.
        ElevationGrid grid = Grid((_, c) => (c - 2d) * (c - 2d));
        TerrainSample[] corners = [Sample(grid, 0, 0), Sample(grid, 0, 4), Sample(grid, 4, 0), Sample(grid, 4, 4)];
        var stations = TerrainCutStations.Generate(Rectangle(), grid, Frame(), LengthUnit.Meter);

        var points = TerrainErrorAnalyzer.Analyze(grid, corners, LengthUnit.Meter);
        var cut = TerrainErrorAnalyzer.Analyze(grid, corners, Rectangle(), stations, Frame(), LengthUnit.Meter);

        Assert.Equal(4d, points.Measurements.Single(m => m.Row == 0 && m.Column == 2).SignedResidual, 12);
        Assert.Equal(25, cut.ComparedCellCount);
        Assert.Equal(0, cut.UncoveredCellCount);
        Assert.All(cut.Measurements.Where(m => m.Row is 0 or 4 || m.Column is 0 or 4),
            m => Assert.Equal(0d, m.SignedResidual, 12));
    }

    [Fact]
    public void CutSurfaceStopsAtTheOutline()
    {
        // An L whose missing quarter (local x and y above 2.5) holds four valid cells outside the outline.
        ElevationGrid grid = Grid((r, c) => 3d + c - r);
        LocalBoundary outline = Boundary((0.5, 0.5), (4.5, 0.5), (4.5, 2.5), (2.5, 2.5), (2.5, 4.5), (0.5, 4.5));
        TerrainSample[] inside = [.. Enumerable.Range(0, 5).SelectMany(r => Enumerable.Range(0, 5).Select(c => (r, c)))
            .Where(cell => !(cell.r < 2 && cell.c > 2)).Select(cell => Sample(grid, cell.r, cell.c))];
        var stations = TerrainCutStations.Generate(outline, grid, Frame(), LengthUnit.Meter);

        var cut = TerrainErrorAnalyzer.Analyze(grid, inside, outline, stations, Frame(), LengthUnit.Meter);

        Assert.Equal(21, cut.ComparedCellCount);
        Assert.Equal(4, cut.UncoveredCellCount);
        Assert.DoesNotContain(cut.Measurements, m => m.Row < 2 && m.Column > 2);
        Assert.Equal(0d, cut.MaximumAbsoluteResidual, 12);
    }

    [Fact]
    public void CutAnalysisStillRequiresExactRetainedSamples()
    {
        ElevationGrid grid = Grid((_, _) => 1d);
        TerrainSample moved = new(new Coordinate3D(100.6, 200.5, 1d));
        Assert.Throws<ArgumentException>(() => TerrainErrorAnalyzer.Analyze(
            grid, [moved], Rectangle(), [], Frame(), LengthUnit.Meter));
    }

    private static HorizontalReference Horizontal() => new(
        "EPSG:26915", "NAD83", HorizontalReferenceKind.Projected,
        HorizontalUnit.Linear(LengthUnit.Meter), HorizontalAxisOrder.EastingNorthing);

    private static LocalCoordinateFrame Frame() => new(
        new Coordinate3D(100, 200, OriginElevation), Horizontal(), new VerticalReference("NAVD88", LengthUnit.Meter), LengthUnit.Meter);

    private static ElevationGrid Grid(Func<int, int, double?> elevation)
    {
        double?[,] values = new double?[5, 5];
        for (int row = 0; row < 5; row++)
        {
            for (int column = 0; column < 5; column++)
            {
                values[row, column] = elevation(row, column);
            }
        }
        return new ElevationGrid(Horizontal(), new VerticalReference("NAVD88", LengthUnit.Meter), new Coordinate2D(100, 200),
            1, 1, GridAnchorConvention.LowerLeftCorner, GridRowOrder.NorthToSouth, values);
    }

    private static LocalBoundary Rectangle() => Boundary((0.5, 0.5), (4.5, 0.5), (4.5, 4.5), (0.5, 4.5));

    private static LocalBoundary Boundary(params (double X, double Y)[] shell) =>
        new([new LocalBoundaryPolygon(new LocalBoundaryRing([.. shell.Select(p => new LocalCoordinate2D(p.X, p.Y))]), [])]);

    private static TerrainSample Sample(ElevationGrid grid, int row, int column)
    {
        Coordinate2D center = grid.GetCellCenter(row, column);
        return new TerrainSample(new Coordinate3D(center.X, center.Y, grid.GetElevation(row, column)!.Value));
    }
}
