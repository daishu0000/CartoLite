using System.Globalization;
using CartoLite.Core;
using CartoLite.Tiles;

namespace CartoLite.Desktop;

internal sealed record RasterTiles(string Root, int[] Zooms, Box Bounds)
{
    public static RasterTiles Open(string root, CancellationToken token)
    {
        var zooms = new List<int>();
        Box bounds = default;
        for (int z = 0; z <= TileGenerator.MaximumZoom; z++)
        {
            var directory = Path.Combine(root, z.ToString(CultureInfo.InvariantCulture));
            if (!Directory.Exists(directory)) continue;
            int n = 1 << z;
            int left = n, top = n, right = -1, bottom = -1;
            foreach (var column in Directory.EnumerateDirectories(directory))
            {
                token.ThrowIfCancellationRequested();
                if (!Index(Path.GetFileName(column), n, out int x)) continue;
                foreach (var file in Directory.EnumerateFiles(column, "*.png"))
                {
                    token.ThrowIfCancellationRequested();
                    if (!Index(Path.GetFileNameWithoutExtension(file), n, out int y)) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (right < 0) continue;
            zooms.Add(z);
            bounds = new((double)left / n, (double)top / n, (double)(right + 1) / n, (double)(bottom + 1) / n);
        }
        if (zooms.Count == 0) throw new InvalidDataException("目录中没有 0–18 级的 XYZ PNG 瓦片。");
        return new(root, zooms.ToArray(), bounds);
    }

    public string FilePath(int z, int x, int y) =>
        Path.Combine(Root, FormattableString.Invariant($"{z}/{x}/{y}.png"));

    static bool Index(string value, int count, out int index) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out index) &&
        index < count && index.ToString(CultureInfo.InvariantCulture) == value;
}
