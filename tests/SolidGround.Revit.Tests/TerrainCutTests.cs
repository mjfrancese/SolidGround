using SolidGround.Revit.Geometry;

namespace SolidGround.Revit.Tests;

public sealed class TerrainCutTests
{
    [Theory]
    [InlineData(0.006, true)]
    [InlineData(-89.994, true)]
    [InlineData(134.86, true)]
    [InlineData(-45.199, true)]
    [InlineData(45.204, false)]
    [InlineData(1.923, false)]
    [InlineData(0, false)]
    public void OnlyNearAxisRunsUseIndependentHeightPoints(double degrees, bool expected)
    {
        double angle = degrees * Math.PI / 180;
        double x = 300 * Math.Cos(angle), y = 300 * Math.Sin(angle);
        Assert.Equal(expected, TerrainCut.UseEdgePoints(x, y));
        Assert.Equal(expected, TerrainCut.UseEdgePoints(-x, -y));
    }
}
