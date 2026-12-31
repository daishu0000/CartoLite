using System.Text;
using CartoLite.Core;
using CartoLite.Rendering;
using Xunit;

public class WalkingTests
{
    static bool[] Scan(string kind, string surface, int zoom = 17)
    {
        var xml = $"""
            <osm version="0.6">
              <node id="1" lon="-.004" lat="0"/><node id="2" lon=".004" lat="0"/>
              <way id="1"><nd ref="1"/><nd ref="2"/><tag k="highway" v="{kind}"/>
                <tag k="surface" v="{surface}"/></way>
            </osm>
            """;
        var map = Osm.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
        using var image = new Renderer().Render(map,new(Pt.Project(0,0),zoom,256,101));
        return Enumerable.Range(0,256).Select(x => image.GetPixel(x,50).Green < 200).ToArray();
    }

    [Theory]
    [InlineData("footway","",10)]
    [InlineData("footway","asphalt",6)]
    [InlineData("path","gravel",5)]
    [InlineData("steps","",3)]
    public void DashPeriod(string kind,string surface,int period)
    {
        var pixels = Scan(kind,surface);
        Assert.Contains(true,pixels);
        Assert.Contains(false,pixels);
        Assert.Equal(pixels[..^period],pixels[period..]);
    }

    [Fact]
    public void HiddenBeforeZoom14() => Assert.DoesNotContain(true,Scan("footway","",13));
}
