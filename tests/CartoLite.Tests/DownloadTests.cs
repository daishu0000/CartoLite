using System.Net;
using CartoLite.Core;
using Xunit;

public class DownloadTests
{
    static readonly Region Area = new(114.343,30.521,114.345,30.523);
    const string Xml = """
        <osm version="0.6" generator="Overpass API">
         <note>OpenStreetMap</note><meta osm_base="2026-01-01T00:00:00Z"/>
         <node id="1" lat="30.522" lon="114.32"/>
         <node id="2" lat="30.522" lon="114.344"/>
         <way id="9"><nd ref="1"/><nd ref="2"/><tag k="highway" v="primary"/></way>
        </osm>
        """;

    sealed class Fake(string data,HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(OnlineMap.Query(Area),message.RequestUri);
            return Task.FromResult(new HttpResponseMessage(status) { Content=new StringContent(data) });
        }
    }

    [Fact]
    public void Coordinates()
    {
        Assert.True(Region.TryParse("114.343，30.521,114.345,30.523",out var area));
        Assert.Equal(Area,area);
        Assert.True(area.Allowed);
        Assert.Equal(Area.ToString(),Region.Between(Pt.Project(area.East,area.North),Pt.Project(area.West,area.South)).ToString());
        Assert.Contains("(30.5210000,114.3430000,30.5230000,114.3450000)",Uri.UnescapeDataString(OnlineMap.Query(area).Query));
        var query = Uri.UnescapeDataString(OnlineMap.Query(area).Query);
        Assert.Contains("way(r.areas);)->.ways;",query);
        Assert.Contains("node(w.ways);.ways;.areas;",query);
        Assert.False(Region.TryParse("110,30,109,31",out _));
        Assert.False(Region.TryParse("NaN,20,109,31",out _));
        Assert.Throws<ArgumentException>(() => OnlineMap.Query(new(114,30,115,31)));
    }

    [Fact]
    public async Task OfflineReopenKeepsSelectedBounds()
    {
        using var client = new HttpClient(new Fake(Xml));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var result = await OnlineMap.DownloadAsync(client,Area,dir.FullName,null,default);
            Assert.Equal(Area.Bounds,result.Data.Bounds);
            var saved = await Osm.LoadAsync(result.File,null,default);
            Assert.Equal(Area.Bounds,saved.Bounds);
            Assert.Equal(1,saved.Count);
            Assert.Single(dir.GetFiles());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task DownloadedRegionGeneratesLevel18Xyz()
    {
        using var client = new HttpClient(new Fake(Xml));
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var downloaded = await OnlineMap.DownloadAsync(client, Area, directory.FullName, null, default);
            string output = Path.Combine(directory.FullName, "tiles");
            var range = TileRange.Cover(Area.Bounds, 18);

            await CartoLite.Tiles.TileGenerator.GenerateAsync(downloaded.Data, output, 18, 18, Area.Bounds);

            Assert.Equal(range.Count, Directory.EnumerateFiles(output, "*.png", SearchOption.AllDirectories).LongCount());
            using var tile = SkiaSharp.SKBitmap.Decode(Path.Combine(output, "18", range.Left.ToString(), $"{range.Top}.png"));
            Assert.NotNull(tile);
            Assert.Equal(256, tile.Width);
            Assert.Equal(256, tile.Height);
            Assert.Contains("OpenStreetMap contributors", File.ReadAllText(Path.Combine(output, "attribution.txt")));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("<osm version='0.6'><remark>runtime error</remark></osm>",200)]
    [InlineData("<osm version='0.6'><node",200)]
    [InlineData("<osm version='0.6'/>",200)]
    [InlineData("busy",429)]
    [InlineData("timeout",504)]
    public async Task RejectIncomplete(string response,int status)
    {
        using var client = new HttpClient(new Fake(response,(HttpStatusCode)status));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var error = await Record.ExceptionAsync(()=>OnlineMap.DownloadAsync(client,Area,dir.FullName,null,default));
            Assert.True(error is InvalidDataException or System.Xml.XmlException or HttpRequestException);
            Assert.Empty(dir.GetFiles());
        }
        finally { dir.Delete(); }
    }

    [Fact]
    public async Task Cancellation()
    {
        using var client = new HttpClient(new Fake(Xml));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            OnlineMap.DownloadAsync(client,Area,Path.GetTempPath(),null,new CancellationToken(true)));
    }
}
