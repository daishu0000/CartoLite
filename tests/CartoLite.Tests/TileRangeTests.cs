using CartoLite.Core;
using Xunit;

public class TileRangeTests
{
    [Fact]
    public void WorldCountsUseLong()
    {
        Assert.Equal(1L << 44, TileRange.Cover(new(0,0,1,1),22).Count);
        Assert.Equal(new TileRange(0,0,0,0,0),TileRange.Cover(new(0,0,1,1),0));
    }

    [Fact]
    public void ExactWuhanTileSurvivesDegreeRoundTrip()
    {
        const double n = 1 << 17;
        var region = Region.Between(new(107170/n,53857/n),new(107171/n,53858/n));
        Assert.Equal(new TileRange(17,107170,53857,107170,53857),TileRange.Cover(region.Bounds,17));
    }

    [Fact]
    public void CoversPartialTilesAndClampsPointAtWorldEdge()
    {
        Assert.Equal(new TileRange(2,0,1,2,3),TileRange.Cover(new(.24,.25,.51,.99),2));
        Assert.Equal(new TileRange(2,3,3,3,3),TileRange.Cover(new(1,1,1,1),2));
    }
}
