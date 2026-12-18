using SolidGround.Core.Exports;

namespace SolidGround.Tests;

public sealed class TerrainExportBaseNameTests
{
    [Fact]
    public void ForRunAppendsTheUtcCreationTimeAndStaysAValidBaseName()
    {
        DateTimeOffset createdAt = new(2026, 12, 17, 9, 30, 45, TimeSpan.FromHours(-6));

        string runName = TerrainExportBaseName.ForRun("terrain", createdAt);

        Assert.Equal("terrain-20261217T153045Z", runName);
        TerrainExportBaseName.Validate(runName, "runName");
    }

    [Fact]
    public void TwoRunsInOneSharedFolderGetDifferentFileNames()
    {
        DateTimeOffset first = new(2026, 12, 17, 15, 30, 45, TimeSpan.Zero);

        Assert.NotEqual(
            TerrainExportBaseName.ForRun("terrain", first),
            TerrainExportBaseName.ForRun("terrain", first.AddSeconds(1)));
    }

    [Fact]
    public void ForRunRejectsAnInvalidConfiguredBaseName()
    {
        Assert.Throws<ArgumentException>(() => TerrainExportBaseName.ForRun("bad name", DateTimeOffset.UnixEpoch));
    }
}
