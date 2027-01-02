using CartoLite.Tiles;
using Xunit;

public class TileGeneratorTests
{
    [Fact]
    public void GenerationStopsAtZoom18()
    {
        var world = new CartoLite.Core.Box(0, 0, 1, 1);
        Assert.Equal(18, Assert.Single(TileGenerator.Plan(world, 18, 18)).Zoom);
        Assert.Throws<ArgumentOutOfRangeException>(() => TileGenerator.Plan(world, 18, 19));
    }

    [Fact]
    public async Task CancellationAfterPlanningLeavesOutputUntouched()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string input = Path.Combine(directory.FullName, "map.osm");
            await File.WriteAllTextAsync(input, """
                <osm version="0.6">
                  <bounds minlat="30" minlon="120" maxlat="31" maxlon="121"/>
                  <node id="1" lat="30" lon="120"/>
                  <node id="2" lat="31" lon="121"/>
                  <way id="3"><nd ref="1"/><nd ref="2"/><tag k="highway" v="residential"/></way>
                </osm>
                """);
            string output = Path.Combine(directory.FullName, "tiles");
            using var cancel = new CancellationTokenSource();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                TileGenerator.GenerateAsync(input, output, 0, 0,
                    onPlan: ranges =>
                    {
                        Assert.Equal(1L, Assert.Single(ranges).Count);
                        cancel.Cancel();
                    },
                    token: cancel.Token));

            Assert.False(Directory.Exists(output));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
