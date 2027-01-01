using CartoLite.Core;
using CartoLite.Rendering;
using SkiaSharp;
using System.Diagnostics;
using System.Globalization;

internal static class Tiles
{
    const int Size = 256, Block = 4, Padding = 128;
    const string Credit = "© OpenStreetMap contributors\nhttps://www.openstreetmap.org/copyright\n";

    public static async Task<int> Run(string[] args, string usage, Action<SKBitmap,string> writePng)
    {
        int Invalid()
        {
            Console.Error.WriteLine("Invalid tile arguments.\n"+usage);
            return 2;
        }
        if (args.Length < 2 || !args[1].EndsWith(".osm",StringComparison.OrdinalIgnoreCase)) return Invalid();
        var options = new Dictionary<string,string>();
        for (int i=2; i<args.Length; i++)
        {
            string key = args[i];
            if (key is "--resume" or "--dry-run")
            {
                if (!options.TryAdd(key,"")) return Invalid();
            }
            else if (key is not ("--min-zoom" or "--max-zoom" or "--output" or "--bbox") ||
                ++i >= args.Length || args[i].StartsWith("--") || !options.TryAdd(key,args[i])) return Invalid();
        }
        bool Zoom(string key,out int z) => int.TryParse(options.GetValueOrDefault(key),
            NumberStyles.None,CultureInfo.InvariantCulture,out z) && z <= 22;
        if (!Zoom("--min-zoom",out int min) || !Zoom("--max-zoom",out int max) || min > max ||
            !options.TryGetValue("--output",out var output) || string.IsNullOrWhiteSpace(output)) return Invalid();
        Box? bounds = null;
        if (options.TryGetValue("--bbox",out var bbox))
        {
            if (!Region.TryParse(bbox,out var region)) return Invalid();
            bounds = region.Bounds;
        }

        using var cancel = new CancellationTokenSource();
        void Stop(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; cancel.Cancel(); }
        Console.CancelKeyPress += Stop;
        try
        {
            var token = cancel.Token;
            var map = await Osm.LoadAsync(args[1],null,token);
            var ranges = Enumerable.Range(min,max-min+1).Select(z => TileRange.Cover(bounds ?? map.Bounds,z)).ToArray();
            long total = ranges.Sum(r => r.Count);
            foreach (var r in ranges)
                Console.WriteLine($"z{r.Zoom}: x={r.Left}..{r.Right} y={r.Top}..{r.Bottom} ({r.Count})");
            Console.WriteLine($"Total: {total} tiles");
            if (options.ContainsKey("--dry-run")) return 0;

            string root = Directory.CreateDirectory(output).FullName;
            bool resume = options.ContainsKey("--resume");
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
                            writePng(tile,path);
                            written++;
                        }
                    }
                }
                finally { block?.Dispose(); }
                if (timer.ElapsedMilliseconds >= 500 || written+skipped == total)
                {
                    Console.Error.WriteLine($"{written+skipped}/{total} tiles, written {written}, skipped {skipped}");
                    timer.Restart();
                }
            }
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled. Run again with --resume to continue.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Tile generation failed: {ex.Message}");
            return 1;
        }
        finally { Console.CancelKeyPress -= Stop; }
    }
}
