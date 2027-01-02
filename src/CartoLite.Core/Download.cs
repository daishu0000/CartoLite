using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;

namespace CartoLite.Core;

public readonly record struct Region(double West, double South, double East, double North)
{
    public Box Bounds => Box.Around([Pt.Project(West,North),Pt.Project(East,South)]);
    public double Km2 => (East-West)*(North-South)*111.32*111.32*Math.Cos((South+North)*Math.PI/360);
    public bool Valid => West >= -180 && East <= 180 && South >= -85.051129 && North <= 85.051129 &&
        East > West && North > South;
    public bool Allowed => Valid && Km2 <= 25 && East-West <= 1 && North-South <= .25;
    public override string ToString() => FormattableString.Invariant($"{West:F7}, {South:F7}, {East:F7}, {North:F7}");
    public static Region Between(Pt a,Pt b)
    {
        var p = a.Degrees();
        var q = b.Degrees();
        return new(Math.Min(p.X,q.X),Math.Min(p.Y,q.Y),Math.Max(p.X,q.X),Math.Max(p.Y,q.Y));
    }
    public static bool TryParse(string text, out Region region)
    {
        var parts = text.Replace('，',',').Split(',',StringSplitOptions.TrimEntries);
        region = default;
        var n = new double[4];
        if (parts.Length != 4) return false;
        for (int i=0;i<4;i++)
            if (!double.TryParse(parts[i],NumberStyles.Float,CultureInfo.InvariantCulture,out n[i])) return false;
        region = new(n[0],n[1],n[2],n[3]);
        return region.Valid;
    }
}

public static class OnlineMap
{
    public static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 2 }) { Timeout = TimeSpan.FromSeconds(75) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"CartoLite/{CartoLiteVersion.Value} (+https://github.com/daishu0000/CartoLite)");
        return client;
    }

    public static Uri Query(Region area)
    {
        if (!area.Allowed) throw new ArgumentException("请缩小选区，单次最多下载 25 平方公里。");
        var bbox = FormattableString.Invariant($"({area.South:F7},{area.West:F7},{area.North:F7},{area.East:F7})");
        // Expand members before fetching way nodes so neither is clipped to the selected bounds.
        var query = $"[out:xml][timeout:45];rel[type=multipolygon]{bbox}->.areas;" +
            $"(way{bbox};way(r.areas);)->.ways;" +
            $"(node{bbox};node(w.ways);.ways;.areas;);out body;";
        return new Uri("https://overpass-api.de/api/interpreter?data="+Uri.EscapeDataString(query));
    }

    public static async Task<(Map Data,string File)> DownloadAsync(HttpClient client, Region area,
        string directory, IProgress<string>? progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await client.GetAsync(Query(area),HttpCompletionOption.ResponseHeadersRead,timeout.Token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException(response.StatusCode switch {
                HttpStatusCode.TooManyRequests => "Overpass 请求过多，请稍后再试。",
                HttpStatusCode.GatewayTimeout or HttpStatusCode.ServiceUnavailable => "Overpass 繁忙，请缩小选区或稍后再试。",
                _ => $"下载失败，Overpass 返回 HTTP {(int)response.StatusCode}。"
            });
        Directory.CreateDirectory(directory);
        string name = $"CartoLite-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        string output = Path.Combine(directory,name+".osm");
        string raw = output+".part", temp = output+".tmp";
        try
        {
            await using (var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
            await using (var dest = new FileStream(raw,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer,timeout.Token).ConfigureAwait(false)) != 0)
                {
                    total += read;
                    if (total > 64L*1024*1024) throw new InvalidDataException("数据超过 64 MiB，请缩小选区。");
                    await dest.WriteAsync(buffer.AsMemory(0,read),timeout.Token).ConfigureAwait(false);
                    if (total/262144 != (total-read)/262144) progress?.Report($"已下载 {total/1048576.0:F1} MiB");
                }
            }
            progress?.Report("正在校验地图并建立索引…");
            var map = await Task.Run(() =>
            {
                SaveSnapshot(raw,temp,area,token);
                using var stream = File.OpenRead(temp);
                return Osm.Read(stream,progress,token);
            },token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp,output);
            return (map,output);
        }
        finally
        {
            File.Delete(raw);
            File.Delete(temp);
        }
    }

    // Overpass may return an XML remark after partial data. Never publish that as a snapshot.
    static void SaveSnapshot(string raw,string target,Region area,CancellationToken token)
    {
        using var reader = XmlReader.Create(raw,new XmlReaderSettings {
            XmlResolver=null, DtdProcessing=DtdProcessing.Prohibit, IgnoreWhitespace=true });
        if (reader.MoveToContent()!=XmlNodeType.Element || reader.Name!="osm" || reader["version"]!="0.6")
            throw new InvalidDataException("服务未返回 OSM 0.6 数据。");
        using var writer = XmlWriter.Create(target,new XmlWriterSettings { Indent=true });
        writer.WriteStartElement("osm");
        writer.WriteAttributeString("version","0.6");
        writer.WriteAttributeString("generator","CartoLite via Overpass API");
        writer.WriteAttributeString("attribution","https://www.openstreetmap.org/copyright");
        new XElement("bounds",new XAttribute("minlon",area.West),new XAttribute("minlat",area.South),
            new XAttribute("maxlon",area.East),new XAttribute("maxlat",area.North)).WriteTo(writer);
        reader.Read();
        while (!reader.EOF)
        {
            token.ThrowIfCancellationRequested();
            if (reader.NodeType==XmlNodeType.Element && reader.Depth==1)
            {
                if (reader.Name=="remark") throw new InvalidDataException("Overpass 未完成查询，请缩小范围或稍后重试。");
                if (reader.Name=="bounds") reader.Skip();
                else writer.WriteNode(reader,false);
            }
            else reader.Read();
        }
        writer.WriteEndElement();
    }
}
