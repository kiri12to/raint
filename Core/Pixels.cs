namespace Raint.Core;

public readonly record struct TileKey(int X, int Y)
{
    public const int Edge = 128;
    public const int Area = Edge * Edge;
    public int Left => X * Edge;
    public int Top => Y * Edge;
    public static TileKey At(int x, int y) => new(x / Edge, y / Edge);
    public static int Index(int x, int y) => (y % Edge) * Edge + x % Edge;
}

public enum Blend
{
    Normal, Multiply, Screen, Overlay, Darken, Lighten, Add, Difference, SoftLight, HardLight,
    ColorDodge, ColorBurn, Subtract, Exclusion, Hue, Saturation, Color, Luminosity
}

public static class Pixels
{
    public static byte A(uint p) => (byte)(p >> 24);
    public static byte R(uint p) => (byte)(p >> 16);
    public static byte G(uint p) => (byte)(p >> 8);
    public static byte B(uint p) => (byte)p;
    private static int M(int a, int b) => (a * b + 127) / 255;
    private static int Un(int v, int a) => a == 0 ? 0 : Math.Min(255, (v * 255 + a / 2) / a);
    private static uint Pack(int a, int r, int g, int b) => (uint)(a << 24 | r << 16 | g << 8 | b);

    public static uint FromStraight(uint p)
    {
        int a = A(p);
        return Pack(a, M(R(p), a), M(G(p), a), M(B(p), a));
    }

    public static uint Straight(uint p) => Pack(A(p), Un(R(p), A(p)), Un(G(p), A(p)), Un(B(p), A(p)));
    public static uint Scale(uint p, int amount) => amount == 255 ? p : Pack(M(A(p), amount), M(R(p), amount), M(G(p), amount), M(B(p), amount));
    public static uint Mix(uint a, uint b, int amount) => Pack(
        M(A(a), 255 - amount) + M(A(b), amount), M(R(a), 255 - amount) + M(R(b), amount),
        M(G(a), 255 - amount) + M(G(b), amount), M(B(a), 255 - amount) + M(B(b), amount));

    public static uint Over(uint bottom, uint top, Blend mode = Blend.Normal)
    {
        int topAlpha = A(top);
        if (topAlpha == 0) return bottom;
        int bottomAlpha = A(bottom);
        if (bottomAlpha == 0) return top;
        if (mode == Blend.Normal)
        {
            if (topAlpha == 255) return top;
            return Pack(topAlpha + M(bottomAlpha, 255 - topAlpha), R(top) + M(R(bottom), 255 - topAlpha),
                G(top) + M(G(bottom), 255 - topAlpha), B(top) + M(B(bottom), 255 - topAlpha));
        }
        int alpha = topAlpha + M(bottomAlpha, 255 - topAlpha);
        if (mode is Blend.Hue or Blend.Saturation or Blend.Color or Blend.Luminosity)
        {
            var baseColor = new BlendRgb(Un(R(bottom), bottomAlpha), Un(G(bottom), bottomAlpha), Un(B(bottom), bottomAlpha));
            var overColor = new BlendRgb(Un(R(top), topAlpha), Un(G(top), topAlpha), Un(B(top), topAlpha));
            var mixed = mode switch
            {
                Blend.Hue => overColor.WithSaturation(baseColor.Saturation).WithLight(baseColor.Light),
                Blend.Saturation => baseColor.WithSaturation(overColor.Saturation).WithLight(baseColor.Light),
                Blend.Color => overColor.WithLight(baseColor.Light),
                _ => baseColor.WithLight(overColor.Light)
            };
            return Pack(alpha, AlphaChannel(R(bottom), R(top), (int)Math.Round(mixed.R)),
                AlphaChannel(G(bottom), G(top), (int)Math.Round(mixed.G)), AlphaChannel(B(bottom), B(top), (int)Math.Round(mixed.B)));
        }
        return Pack(alpha, Channel(R(bottom), R(top)), Channel(G(bottom), G(top)), Channel(B(bottom), B(top)));

        int Channel(int lower, int upper)
        {
            int a = Un(lower, bottomAlpha), b = Un(upper, topAlpha);
            int mixed = mode switch
            {
                Blend.Multiply => M(a, b),
                Blend.Screen => 255 - M(255 - a, 255 - b),
                Blend.Overlay => a < 128 ? M(2 * a, b) : 255 - M(2 * (255 - a), 255 - b),
                Blend.HardLight => b < 128 ? M(a, 2 * b) : 255 - M(255 - a, 2 * (255 - b)),
                Blend.SoftLight => b < 128
                    ? (int)(a - (1 - 2 * b / 255.0) * a * (1 - a / 255.0))
                    : (int)(a + (2 * b / 255.0 - 1) * (SoftLightCurve(a) - a)),
                Blend.Darken => Math.Min(a, b),
                Blend.Lighten => Math.Max(a, b),
                Blend.Add => Math.Min(255, a + b),
                Blend.Subtract => Math.Max(0, a - b),
                Blend.Difference => Math.Abs(a - b),
                Blend.Exclusion => a + b - 2 * M(a, b),
                Blend.ColorDodge => a == 0 ? 0 : b == 255 ? 255 : Math.Min(255, a * 255 / (255 - b)),
                Blend.ColorBurn => a == 255 ? 255 : b == 0 ? 0 : 255 - Math.Min(255, (255 - a) * 255 / b),
                _ => b
            };
            return AlphaChannel(lower, upper, mixed);
        }

        int AlphaChannel(int lower, int upper, int mixed) =>
            Math.Clamp(M(lower, 255 - topAlpha) + M(upper, 255 - bottomAlpha) + M(M(mixed, bottomAlpha), topAlpha), 0, alpha);
    }

    private readonly record struct BlendRgb(double R, double G, double B)
    {
        private double Min => Math.Min(R, Math.Min(G, B));
        private double Max => Math.Max(R, Math.Max(G, B));
        public double Light => .30 * R + .59 * G + .11 * B;
        public double Saturation => Max - Min;

        public BlendRgb WithSaturation(double target)
        {
            double min = Min, range = Max - min;
            if (range <= 0) return default;
            double scale = target / range;
            return new((R - min) * scale, (G - min) * scale, (B - min) * scale);
        }

        public BlendRgb WithLight(double target)
        {
            double shift = target - Light;
            var color = new BlendRgb(R + shift, G + shift, B + shift);
            double low = color.Min, high = color.Max;
            if (low < 0) return Scale(target / Math.Max(.001, target - low));
            if (high > 255) return Scale((255 - target) / Math.Max(.001, high - target));
            return color;

            BlendRgb Scale(double scale) => new(target + (color.R - target) * scale,
                target + (color.G - target) * scale, target + (color.B - target) * scale);
        }
    }

    private static double SoftLightCurve(int value)
    {
        double normalized = value / 255.0;
        return 255 * (normalized <= 0.25 ? ((16 * normalized - 12) * normalized + 4) * normalized : Math.Sqrt(normalized));
    }
}

public readonly record struct Dot(double X, double Y);
public enum SelectionKind { Rectangle, Ellipse, Lasso, Mask }

public sealed record Selection(SelectionKind Kind, int Left, int Top, int Right, int Bottom, Dot[]? Outline = null, SelectionMask? Mask = null)
{
    public bool Contains(int x, int y)
    {
        if (x < Left || x >= Right || y < Top || y >= Bottom) return false;
        if (Kind == SelectionKind.Rectangle) return true;
        if (Mask != null) return Mask.Contains(x, y);
        if (Kind == SelectionKind.Ellipse)
        {
            double dx = (2.0 * x + 1 - Left - Right) / (Right - Left);
            double dy = (2.0 * y + 1 - Top - Bottom) / (Bottom - Top);
            return dx * dx + dy * dy <= 1;
        }
        if (Outline is not { Length: > 2 } points) return false;
        bool inside = false;
        var previous = points[^1];
        foreach (var current in points)
        {
            if ((current.Y > y + .5) != (previous.Y > y + .5)
                && x + .5 < (previous.X - current.X) * (y + .5 - current.Y) / (previous.Y - current.Y) + current.X)
                inside = !inside;
            previous = current;
        }
        return inside;
    }
}
