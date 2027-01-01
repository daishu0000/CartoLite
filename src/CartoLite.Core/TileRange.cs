namespace CartoLite.Core;

// Inclusive XYZ indices. The east and south edges of a non-empty box are exclusive.
public readonly record struct TileRange(int Zoom, int Left, int Top, int Right, int Bottom)
{
    public long Count => (long)(Right-Left+1)*(Bottom-Top+1);

    public static TileRange Cover(Box bounds, int zoom)
    {
        if (zoom is < 0 or > 22) throw new ArgumentOutOfRangeException(nameof(zoom));
        int n = 1 << zoom;
        // Round away projection noise at exact tile boundaries.
        double Index(double v)
        {
            double t = Math.Clamp(v,0,1)*n;
            return Math.Abs(t-Math.Round(t)) < 2e-15*n ? Math.Round(t) : t;
        }
        int First(double v) => Math.Min(n-1,(int)Index(v));
        int Last(double v) => (int)Math.Ceiling(Index(v))-1;
        int left = First(bounds.Left), top = First(bounds.Top);
        return new(zoom,left,top,Math.Max(left,Last(bounds.Right)),Math.Max(top,Last(bounds.Bottom)));
    }
}
