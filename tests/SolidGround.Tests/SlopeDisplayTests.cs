using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using SolidGround.Core.SiteAnalysis;

namespace SolidGround.Tests;

public sealed class SlopeDisplayTests
{
    [Fact]
    public void DistantTurnsCannotRebalanceAnUnchangedStaircase()
    {
        var reader = new WKTReader();
        var lot = reader.Read("POLYGON ((0 0,8 0,8 8,0 8,0 0))");
        var low = reader.Read("POLYGON ((0 0,2 0,2 2,4 2,4 4,6 4,6 8,0 8,0 0))");
        var high = lot.Difference(low);
        var far = reader.Read("POLYGON ((24 0,32 0,32 8,24 8,24 0))");
        var patch = reader.Read("POLYGON ((26 2,29 2,29 6,26 6,26 2))");
        var missing = lot.Factory.CreatePolygon();
        var before = SlopeDisplay.Smooth(new([low, high, missing], [], 1, 1));
        var after = SlopeDisplay.Smooth(new([low.Union(patch), high.Union(far.Difference(patch)), missing], [], 1, 1));
        Assert.True(before[0].Length < low.Length);
        Assert.True(before[0].EqualsTopologically(after[0].Intersection(lot)));
        Assert.Equal(low.Area + patch.Area, after[0].Area, 8);
    }

    [Fact]
    public void NeighborhoodsKeepWholeRingsAndIgnoreRemoteInsertions()
    {
        var reader = new WKTReader();
        var island = (Polygon)reader.Read("POLYGON ((1 1,14 1,14 6,1 6,1 1),(2 2,3 2,3 3,2 3,2 2))");
        var nearby = (Polygon)reader.Read("POLYGON ((1 7,2 7,2 8,1 8,1 7))");
        var contact = (Polygon)reader.Read("POLYGON ((2 8,3 8,3 9,2 9,2 8))");
        var remote = (Polygon)reader.Read("POLYGON ((-5 0,-4 0,-4 1,-5 1,-5 0))");
        Polygon[][] Groups(params Polygon[] parts) =>
            SlopeDisplay.Neighborhoods(island.Factory.CreateMultiPolygon(parts), 1, 1).ToArray();

        var before = Groups(island, nearby, contact);
        var after = Groups(remote, island, nearby, contact);
        Assert.Equal(2, before.Length);
        Assert.Equal(3, after.Length);
        Assert.Same(remote, Assert.Single(after[0]));
        Assert.Same(island, after[1][0]);
        Assert.Same(nearby, after[1][1]);
        Assert.Same(contact, Assert.Single(after[2]));
        Assert.Equal(before[0], after[1]);
        Assert.Equal(before[1], after[2]);
    }

    [Fact]
    public void AGapInsideTheCornerBoxStillPreventsThatCut()
    {
        var reader = new WKTReader();
        var lot = reader.Read("POLYGON ((0 0,6 0,6 6,0 6,0 0))");
        var low = reader.Read("POLYGON ((0 0,2 0,2 1,3 1,3 2,4 2,4 4,6 4,6 6,0 6,0 0))");
        var gap = reader.Read("POLYGON ((3.85 2.05,3.95 2.05,3.95 2.15,3.85 2.15,3.85 2.05))");
        var high = lot.Difference(low);
        var result = SlopeDisplay.Smooth(new([low.Difference(gap), high, gap], [], 1, 1));
        Assert.True(result[0].Union(result[1]).EqualsTopologically(lot.Difference(gap)));
        Assert.True(result[0].Boundary.Covers(lot.Factory.CreatePoint(new Coordinate(4, 2))));
        Assert.True(result[1].Length < high.Length);
    }

    [Fact]
    public void ClippedCornerTouchingAnIslandKeepsItsSharedVertex()
    {
        var reader = new WKTReader();
        var lot = reader.Read("POLYGON ((0 0.2,6 0.2,6 6,0 6,0 0.2))");
        var low = reader.Read("POLYGON ((0 1,2 1,2 0.2,6 0.2,6 6,4 6,4 4,3 4,3 6,0 6,0 1),(2 1,2 2,3 2,3 1,2 1))");
        var high = lot.Difference(low);
        var result = SlopeDisplay.Smooth(new([low, high, low.Factory.CreatePolygon()], [], 1, 1));
        Assert.All(result, part => Assert.True(part.IsValid));
        Assert.Equal(low.Area, result[0].Area, 8);
        Assert.True(result[0].Union(result[1]).EqualsTopologically(lot));
    }

    [Fact]
    public void SharedStepsSmoothWithoutChangingBandAreasOrCellAssignments()
    {
        var reader = new WKTReader();
        var lot = reader.Read("POLYGON ((0 0,12 0,12 6,0 6,0 0))");
        var low = reader.Read("POLYGON ((0 0,2 0,2 1,4 1,4 2,6 2,6 3,8 3,8 4,10 4,10 6,0 6,0 0))");
        var high = lot.Difference(low);
        var missing = low.Factory.CreatePolygon();
        var map = new SlopeMap([low, high, missing], [], 2, 1);
        var display = SlopeDisplay.Smooth(map);
        Assert.True(display[0].Length < low.Length);
        Assert.Equal(2 + 4 + 6 + 8 + 2 * 10, low.Area, 8);
        Assert.Equal(low.Area, display[0].Area, 8);
        Assert.Equal(high.Area, display[1].Area, 8);
        Assert.True(display[0].Union(display[1]).EqualsTopologically(lot));
        Assert.Equal(0, display[0].Intersection(display[1]).Area, 8);
        for (int x = 1; x < 12; x += 2)
        for (double y = .5; y < 6; y++)
        {
            var point = low.Factory.CreatePoint(new Coordinate(x,y));
            Assert.Equal(low.Contains(point), display[0].Contains(point));
        }
    }

    [Fact]
    public void MissingHoleAndParcelOutlineRemainFixedWithUnequalTurns()
    {
        var reader = new WKTReader();
        var lot = reader.Read("POLYGON ((0 0,8 0,8 9,0 8,0 0))");
        var hole = reader.Read("POLYGON ((1 1,2 1,2 2,1 2,1 1))");
        var middle = reader.Read("POLYGON ((2 2,6 2,6 4,5 4,5 6,2 6,2 2))");
        var outside = lot.Difference(middle).Difference(hole);
        var result = SlopeDisplay.Smooth(new([outside, middle, hole], [], 1, 1));
        Assert.Same(hole, result[2]);
        Assert.True(result[1].Length < middle.Length);
        Assert.Equal(middle.Area, result[1].Area, 8);
        Assert.Equal(outside.Area, result[0].Area, 8);
        Assert.True(result[0].Union(result[1]).EqualsTopologically(lot.Difference(hole)));
        Assert.All(result, band => Assert.True(band.IsValid));
    }
}
