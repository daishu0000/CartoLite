namespace CartoLite.Core;

public readonly record struct Pt(double X, double Y)
{
    public static Pt Project(double lon, double lat)
    {
        var phi = Math.Clamp(lat, -85.05112878, 85.05112878) * Math.PI / 180;
        return new((lon + 180) / 360, Math.Clamp((1 - Math.Asinh(Math.Tan(phi)) / Math.PI) / 2, 0, 1));
    }

    public Pt Degrees() => new(X * 360 - 180, Math.Atan(Math.Sinh(Math.PI * (1 - 2 * Y))) * 180 / Math.PI);
    public (int, int) Tile(int z)
    {
        int n = 1 << z;
        int Index(double v) => Math.Clamp((int)Math.Floor(v * n), 0, n - 1);
        return (Index(X), Index(Y));
    }
}

public readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    public static Box Around(IEnumerable<Pt> points) =>
        new(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
}

public readonly record struct View(Pt Center, double Zoom, double Width, double Height)
{
    public double Scale => 256 * Math.Pow(2, Zoom);
    public Pt Screen(Pt p) => new((p.X - Center.X) * Scale + Width / 2, (p.Y - Center.Y) * Scale + Height / 2);
    public Pt World(double x, double y) => new(Center.X + (x - Width / 2) / Scale, Center.Y + (y - Height / 2) / Scale);
    public View Pan(double dx, double dy) => this with { Center = World(Width / 2 - dx, Height / 2 - dy) };
    public View ZoomAt(double x, double y, double delta)
    {
        var next = this with { Zoom = Math.Clamp(Zoom + delta, 0, 22) };
        var anchor = next.Screen(World(x, y));
        return next.Pan(x - anchor.X, y - anchor.Y);
    }
    public static View Fit(Box b, double width, double height)
    {
        var scale = Math.Min(width / (b.Right - b.Left), height / (b.Bottom - b.Top));
        return new(new((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2),
            Math.Clamp(Math.Log2(scale * .92 / 256), 0, 19), width, height);
    }
}
