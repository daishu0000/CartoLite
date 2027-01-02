using System.Diagnostics;
using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;

namespace CartoLite.Tiles;

public readonly record struct TileProgress(long Total, long Written, long Skipped);

public static class TileGenerator
{
    public const int MaximumZoom = 18;
    const int Size = 256, Block = 4, Padding = 128;
    const string Credit = "© OpenStreetMap contributors\nhttps://www.openstreetmap.org/copyright\n";

    // Callbacks run on a worker thread. UI clients can dispatch updates to their UI thread.
    public static async Task GenerateAsync(string input, string output, int minZoom, int maxZoom,
        Box? bounds = null, bool dryRun = false, bool resume = false,
        Action<IReadOnlyList<TileRange>>? onPlan = null, Action<TileProgress>? onProgress = null,
        CancellationToken token = default)
    {
        var map = await Osm.LoadAsync(input, null, token).ConfigureAwait(false);
        await GenerateAsync(map, output, minZoom, maxZoom, bounds, dryRun, resume,
            onPlan, onProgress, token).ConfigureAwait(false);
    }

    public static Task GenerateAsync(Map map, string output, int minZoom, int maxZoom,
        Box? bounds = null, bool dryRun = false, bool resume = false,
        Action<IReadOnlyList<TileRange>>? onPlan = null, Action<TileProgress>? onProgress = null,
        CancellationToken token = default)
    {
        var ranges = Plan(bounds ?? map.Bounds, minZoom, maxZoom);
        return Task.Run(() =>
        {
            onPlan?.Invoke(ranges);
            if (!dryRun)
                Generate(map, ranges, output, resume, onProgress, token);
        }, token);
    }

    public static IReadOnlyList<TileRange> Plan(Box bounds, int minZoom, int maxZoom)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minZoom);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxZoom, MaximumZoom);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxZoom, minZoom);
        return Array.AsReadOnly(Enumerable.Range(minZoom, maxZoom - minZoom + 1)
            .Select(zoom => TileRange.Cover(bounds, zoom)).ToArray());
    }

    static void Generate(Map map, IReadOnlyList<TileRange> ranges, string output, bool resume,
        Action<TileProgress>? onProgress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long total = ranges.Sum(range => range.Count);
        string root = Directory.CreateDirectory(output).FullName;
        if (!resume && Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException("Output directory is not empty. Use --resume or a new directory.");
        string credit = Path.Combine(root,"attribution.txt");
        if (File.Exists(credit))
        {
            if (File.ReadAllText(credit) != Credit) throw new IOException("Conflicting attribution.txt");
        }
        else File.WriteAllText(credit,Credit);

        var renderer = new Renderer();
        var timer = Stopwatch.StartNew();
        long written = 0, skipped = 0;
        foreach (var r in ranges)
        for (int x=r.Left/Block*Block; x<=r.Right; x+=Block)
        for (int y=r.Top/Block*Block; y<=r.Bottom; y+=Block)
        {
            token.ThrowIfCancellationRequested();
            // Anchor blocks to the global grid so changing the selection never shifts labels.
            int span = Math.Min(Block,1 << r.Zoom);
            int pixels = span*Size+2*Padding;
            double n = 1 << r.Zoom;
            var view = new View(new((x+span/2d)/n,(y+span/2d)/n),r.Zoom,pixels,pixels);
            SKBitmap? block = null;
            try
            {
                for (int i=Math.Max(x,r.Left); i<=Math.Min(x+span-1,r.Right); i++)
                {
                    string dir = Directory.CreateDirectory(Path.Combine(root,$"{r.Zoom}",$"{i}")).FullName;
                    for (int j=Math.Max(y,r.Top); j<=Math.Min(y+span-1,r.Bottom); j++)
                    {
                        token.ThrowIfCancellationRequested();
                        string path = Path.Combine(dir,$"{j}.png");
                        if (resume && File.Exists(path)) { skipped++; continue; }
                        block ??= renderer.Render(map,view,attribution:false);
                        token.ThrowIfCancellationRequested();
                        using var tile = new SKBitmap();
                        if (!block.ExtractSubset(tile,SKRectI.Create(Padding+(i-x)*Size,Padding+(j-y)*Size,Size,Size)))
                            throw new InvalidOperationException("Cannot crop tile.");
                        PngFile.Write(tile,path);
                        written++;
                    }
                }
            }
            finally { block?.Dispose(); }
            if (timer.ElapsedMilliseconds >= 500 || written+skipped == total)
            {
                onProgress?.Invoke(new(total, written, skipped));
                timer.Restart();
            }
        }
    }
}
