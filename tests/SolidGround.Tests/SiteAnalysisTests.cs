using System.Text.Json;
using NetTopologySuite.Geometries;
using SolidGround.Core.Geometry;
using SolidGround.Core.Metadata;
using SolidGround.Core.SiteAnalysis;
using SolidGround.Core.Terrain;
using SolidGround.Core.Units;

namespace SolidGround.Tests;

public sealed class SiteAnalysisTests
{
    private static ElevationGrid Grid(double?[,] cells, GridRowOrder order = GridRowOrder.NorthToSouth) =>
        new(new HorizontalReference("EPSG:26915", "NAD83", HorizontalReferenceKind.Projected,
            HorizontalUnit.Linear(LengthUnit.Meter), HorizontalAxisOrder.EastingNorthing),
            new VerticalReference("NAVD88", LengthUnit.Meter), new Coordinate2D(0, 0),
            1, 1, GridAnchorConvention.LowerLeftCorner, order, cells);

    [Theory]
    [InlineData(GridRowOrder.NorthToSouth, 1)]
    [InlineData(GridRowOrder.SouthToNorth, -1)]
    public void GradeUsesHorizontalRunAndDownhillDirection(GridRowOrder order, int sign)
    {
        var grid = Grid(new double?[,] { { 0, .03, .06 }, { .04, .07, .10 }, { .08, .11, .14 } }, order);
        var (grade, direction) = SlopeMap.Gradient(grid, 1, 1)!.Value;
        Assert.Equal(5, grade, 9);
        Assert.Equal(-.6, Math.Cos(direction), 9);
        Assert.Equal(sign * .8, Math.Sin(direction), 9);
        Assert.Null(SlopeMap.Gradient(grid, 0, 1));
    }

    [Fact]
    public void PartialCellsAndMissingSupportReconcile()
    {
        var cells = new double?[4, 4];
        for (int i = 0; i < 4; i++)
        for (int j = 0; j < 4; j++) cells[i, j] = 10;
        cells[0, 0] = null;
        var lot = new GeometryFactory().ToGeometry(new Envelope(1.5, 3, 1, 3));
        var map = SlopeMap.Calculate(Grid(cells), lot, new Coordinate(0, 0), LengthUnit.Meter);
        Assert.Equal(.5, map.Bands[5].Area, 8);
        Assert.Equal(2.5, map.Bands[0].Area, 8);
        Assert.Empty(map.Arrows);
    }

    [Fact]
    public void ArcIncludesSagittaAndKeepsTheJog()
    {
        var arc = Enumerable.Range(0, 17).Select(i => new Coordinate(400 * Math.Cos(i * .08), 400 * Math.Sin(i * .08))).ToArray();
        Coordinate[] ring = [.. arc, new(0, 0), new(200, 0), arc[0]];
        var runs = BoundaryRuns.Describe(ring, 100);
        var curve = Assert.Single(runs, r => r.Radius > 0);
        Assert.Equal(400, curve.Radius, 6);
        Assert.Equal(512, curve.Length, 6);
        Assert.Equal(400 * (1 - Math.Cos(.04)), curve.Deviation, 6);
        Assert.Equal(3, runs.Count);
        Assert.Equal("N 45\u00B0 W", BoundaryRuns.Bearing(new(0, 0), new(-1, 1)));
        Assert.DoesNotContain(BoundaryRuns.Describe(ring, 20), r => r.Radius > 0);
    }

    [Fact]
    public void FloodCoverageSeparatesTouchesAndMissingData()
    {
        var lot = new GeometryFactory().ToGeometry(new Envelope(0, 10, 0, 10));
        var empty = JsonSerializer.Deserialize<JsonElement>("""{"features":[]}""");
        var data = new Dictionary<int, JsonElement> { [1] = empty, [3] = empty, [34] = empty, [28] = empty };
        FloodScreen Screen() => FloodScreen.Read(lot, 26915, new(0, 0), 1, data);
        Assert.Equal(100, Screen().Unmapped);
        data[28] = JsonSerializer.Deserialize<JsonElement>("""
            {"spatialReference":{"wkid":26915},"features":[
            {"attributes":{"FLD_ZONE":"A"},"geometry":{"rings":[[[0,0],[6,0],[6,10],[0,10],[0,0]],[[1,1],[1,3],[3,3],[3,1],[1,1]]]}},
            {"attributes":{"FLD_ZONE":"X"},"geometry":{"rings":[[[10,0],[12,0],[12,2],[10,2],[10,0]]]}}]}
            """);
        var result = Screen();
        Assert.Equal(56, result.Zones[0].Area.Area);
        Assert.Equal(0, result.Zones[1].Area.Area);
        Assert.Equal(44, result.Unmapped);
        Assert.Equal(100, FloodScreen.Read(lot, 26916, new(0, 0), 1, data).Unmapped);
        data[1] = JsonSerializer.Deserialize<JsonElement>("""{"features":[],"exceededTransferLimit":true}""");
        Assert.Empty(Screen().Zones);
    }
    [Fact]
    public void ThreeChordBendKeepsItsMappedLengthAndCandidateRadius()
    {
        var arc = Enumerable.Range(0, 4).Select(i => new Coordinate(390 * Math.Cos(i * .05), 390 * Math.Sin(i * .05))).ToArray();
        var runs = BoundaryRuns.Describe([.. arc, new(0, 0), arc[0]], 100);
        var bend = Assert.Single(runs, r => r.Key == "R1");
        Assert.Equal(390, bend.Radius, 6);
        Assert.Equal(3 * arc[0].Distance(arc[1]), bend.Length, 6);
        Assert.Equal("W", BoundaryRuns.Bearing(new(1, 0), new(0, 0)));
        Assert.Equal("S", BoundaryRuns.Bearing(new(0, 1), new(0, 0)));
    }

    [Fact]
    public void EditedSurfaceUsesFaceGradeAndDoesNotExtendAcrossMissingTerrain()
    {
        var lot = new GeometryFactory().ToGeometry(new Envelope(0, 12, 0, 10));
        CoordinateZ a = new(0,0,5), b = new(10,0,6.5), c = new(10,10,6.5), d = new(0,10,5);
        var map = SlopeMap.FromSurface(lot, 1, 1, [(a,b,c),(a,c,d)]);
        Assert.Equal(100, map.Bands[2].Area, 8);
        Assert.Equal(20, map.Bands[5].Area, 8);
        Assert.NotEmpty(map.Arrows);
        Assert.All(map.Arrows, arrow => Assert.Equal(-1, Math.Cos(arrow.Angle), 8));
    }
}
