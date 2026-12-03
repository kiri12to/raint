namespace Raint.Core;

public enum EffectKind
{
    Brightness, Curve, Hsl, Balance, ExtractLines, Handwriting, Edges, InkColor, MonoColor, Gray,
    Threshold, Posterize, Invert, GradientMap, Levels, ReplaceColor, Gaussian, Zoom, Motion, Spin, Lens,
    Sharpen, Grain, Vignette, Mosaic, Emboss, Halftone, Exposure, Vibrance, Temperature
}

public readonly record struct EffectRecipe(EffectKind Kind, double A, double B, double C, uint First, uint Second);
public readonly record struct PixelArea(int Left, int Top, int Right, int Bottom)
{
    public bool Hits(TileKey key) => key.Left < Right && key.Left + TileKey.Edge > Left &&
        key.Top < Bottom && key.Top + TileKey.Edge > Top;
}

public sealed partial class Document
{
    public RasterPatch CalculateEffect(EffectRecipe spec, PixelArea? preview = null, CancellationToken token = default)
    {
        if (spec.Kind == EffectKind.Gaussian) return CalculateGaussianBlur((int)Math.Clamp(spec.A, 1, 32), preview, token);
        var layer = Active;
        var selection = Selection;
        var patch = new RasterPatch(state.Layers, layer.Id, selection);
        if (!CanPaint || layer.Paint.Count == 0) return patch;
        var src = layer.Paint;
        const int edge = TileKey.Edge;
        int spread = spec.Kind switch
        {
            EffectKind.Motion or EffectKind.Lens => (int)spec.A + 2,
            EffectKind.Zoom => (int)Math.Ceiling(Math.Sqrt((double)Width * Width + (double)Height * Height) * spec.A / 100) + 2,
            EffectKind.Spin => (int)Math.Ceiling(Math.Sqrt((double)Width * Width + (double)Height * Height) * Math.Sin(spec.A * Math.PI / 180)) + 2,
            EffectKind.Mosaic => (int)spec.A + 1,
            EffectKind.Sharpen or EffectKind.Edges or EffectKind.Handwriting or EffectKind.Emboss => 2,
            _ => 0
        };
        int padding = (spread + edge - 1) / edge;
        var activeArea = new PixelArea(Math.Max(0, selection?.Left ?? 0), Math.Max(0, selection?.Top ?? 0),
            Math.Min(Width, selection?.Right ?? Width), Math.Min(Height, selection?.Bottom ?? Height));
        var candidates = new HashSet<TileKey>();
        foreach (var seed in src.Keys)
        {
            token.ThrowIfCancellationRequested();
            int minY = Math.Max(0, seed.Y - padding), maxY = Math.Min((Height - 1) / edge, seed.Y + padding);
            int minX = Math.Max(0, seed.X - padding), maxX = Math.Min((Width - 1) / edge, seed.X + padding);
            if (preview is { } limit)
            {
                minX = Math.Max(minX, limit.Left / edge);
                minY = Math.Max(minY, limit.Top / edge);
                maxX = Math.Min(maxX, (limit.Right - 1) / edge);
                maxY = Math.Min(maxY, (limit.Bottom - 1) / edge);
            }
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                var key = new TileKey(x, y);
                if (activeArea.Hits(key)) candidates.Add(key);
            }
        }

        var colorEffect = BuildColorEffect(spec);
        bool spatial = colorEffect == null;
        int samples = preview == null ? 15 : 9;
        int coarse = preview != null && spec.Kind is EffectKind.Motion or EffectKind.Lens or EffectKind.Zoom or EffectKind.Spin
            ? candidates.Count switch { > 240 => 4, > 65 => 2, _ => 1 } : 1;
        double angle = spec.B * Math.PI / 180;
        double mx = Math.Cos(angle) * spec.A, my = Math.Sin(angle) * spec.A;
        double cx = (Width - 1) * spec.B / 100, cy = (Height - 1) * spec.C / 100;
        var offsets = MakeOffsets(spec, samples, mx, my);
        foreach (var key in candidates)
        {
            token.ThrowIfCancellationRequested();
            src.TryGetValue(key, out var oldTile);
            uint[]? next = null;
            int bottom = Math.Min(Height, key.Top + edge), right = Math.Min(Width, key.Left + edge);
            int gridWidth = (right - key.Left + coarse - 1) / coarse + 1;
            int gridHeight = (bottom - key.Top + coarse - 1) / coarse + 1;
            uint[]? grid = coarse > 1 ? new uint[gridWidth * gridHeight] : null;
            if (grid != null)
                for (int gy = 0; gy < gridHeight; gy++)
                for (int gx = 0; gx < gridWidth; gx++)
                    grid[gy * gridWidth + gx] = SampleEffect(Math.Min(Width - 1, key.Left + gx * coarse),
                        Math.Min(Height - 1, key.Top + gy * coarse), 0);
            for (int y = key.Top; y < bottom; y++)
            for (int x = key.Left; x < right; x++)
            {
                if (selection?.Contains(x, y) == false) continue;
                int i = TileKey.Index(x, y);
                uint prior = oldTile?[i] ?? 0;
                if (!spatial && prior == 0) continue;
                uint after = spatial ? grid == null ? SampleEffect(x, y, prior) : PreviewAt(x - key.Left, y - key.Top)
                    : colorEffect!(Pixels.Straight(prior), x, y, Width, Height);
                if (layer.AlphaLock)
                    after = prior == 0 ? 0 : after == 0 ? prior : Pixels.Scale(Pixels.Straight(after) | 0xff000000, Pixels.A(prior));
                if (prior == after) continue;
                next ??= oldTile == null ? new uint[TileKey.Area] : (uint[])oldTile.Clone();
                next[i] = after;
            }
            if (next != null) patch.Tiles.Add(key, next);

            uint PreviewAt(int x, int y)
            {
                int index = y / coarse * gridWidth + x / coarse;
                int wx = x % coarse * 255 / coarse, wy = y % coarse * 255 / coarse;
                return Pixels.Mix(Pixels.Mix(grid![index], grid[index + 1], wx),
                    Pixels.Mix(grid[index + gridWidth], grid[index + gridWidth + 1], wx), wy);
            }
        }
        return patch;

        uint At(int x, int y)
        {
            if ((uint)x >= Width || (uint)y >= Height) return 0;
            return src.TryGetValue(TileKey.At(x, y), out var tile) ? tile[TileKey.Index(x, y)] : 0;
        }

        uint Interpolate(double x, double y)
        {
            int sx = (int)Math.Floor(x), sy = (int)Math.Floor(y);
            int wx = (int)((x - sx) * 255 + .5), wy = (int)((y - sy) * 255 + .5);
            return Pixels.Mix(Pixels.Mix(At(sx, sy), At(sx + 1, sy), wx), Pixels.Mix(At(sx, sy + 1), At(sx + 1, sy + 1), wx), wy);
        }

        uint SampleEffect(int x, int y, uint prior)
        {
            switch (spec.Kind)
            {
                case EffectKind.Motion:
                case EffectKind.Lens:
                case EffectKind.Zoom:
                case EffectKind.Spin:
                    int a = 0, r = 0, g = 0, b = 0;
                    double dx = x - cx, dy = y - cy;
                    foreach (var offset in offsets)
                    {
                        uint p = spec.Kind switch
                        {
                            EffectKind.Zoom => Interpolate(x + dx * offset.X, y + dy * offset.X),
                            EffectKind.Spin => Interpolate(cx + dx * offset.X - dy * offset.Y, cy + dx * offset.Y + dy * offset.X),
                            _ => Interpolate(x + offset.X, y + offset.Y)
                        };
                        a += Pixels.A(p); r += Pixels.R(p); g += Pixels.G(p); b += Pixels.B(p);
                    }
                    return Pack(a / offsets.Length, r / offsets.Length, g / offsets.Length, b / offsets.Length);
                case EffectKind.Mosaic:
                    int size = Math.Max(1, (int)spec.A);
                    return At(Math.Min(Width - 1, x / size * size + size / 2), Math.Min(Height - 1, y / size * size + size / 2));
                case EffectKind.Edges:
                case EffectKind.Handwriting:
                    double left = LightAt(x - 1, y - 1) + 2 * LightAt(x - 1, y) + LightAt(x - 1, y + 1);
                    double right = LightAt(x + 1, y - 1) + 2 * LightAt(x + 1, y) + LightAt(x + 1, y + 1);
                    double top = LightAt(x - 1, y - 1) + 2 * LightAt(x, y - 1) + LightAt(x + 1, y - 1);
                    double bottom = LightAt(x - 1, y + 1) + 2 * LightAt(x, y + 1) + LightAt(x + 1, y + 1);
                    double edgeValue = Math.Sqrt(Math.Pow(right - left, 2) + Math.Pow(bottom - top, 2)) / 4;
                    if (spec.Kind == EffectKind.Handwriting)
                        edgeValue = Math.Max(edgeValue, Math.Max(0, (left + right + top + bottom) / 16 - LightAt(x, y)) * 1.9);
                    return Pixels.FromStraight(((uint)Byte((edgeValue - spec.B) * spec.A / 35.0) << 24) | (spec.First & 0xffffff));
                case EffectKind.Sharpen:
                    if (prior == 0) return 0;
                    uint l = Neighbor(x - 1, y), rr = Neighbor(x + 1, y), t = Neighbor(x, y - 1), bb = Neighbor(x, y + 1);
                    uint straight = Pixels.Straight(prior);
                    return Pixels.FromStraight(Pack(Pixels.A(prior),
                        Byte(Pixels.R(straight) + spec.A * (Pixels.R(straight) - (Pixels.R(l) + Pixels.R(rr) + Pixels.R(t) + Pixels.R(bb)) / 4.0) / 100),
                        Byte(Pixels.G(straight) + spec.A * (Pixels.G(straight) - (Pixels.G(l) + Pixels.G(rr) + Pixels.G(t) + Pixels.G(bb)) / 4.0) / 100),
                        Byte(Pixels.B(straight) + spec.A * (Pixels.B(straight) - (Pixels.B(l) + Pixels.B(rr) + Pixels.B(t) + Pixels.B(bb)) / 4.0) / 100)));
                    uint Neighbor(int xx, int yy)
                    {
                        uint value = At(xx, yy);
                        return value == 0 ? Pixels.Straight(prior) : Pixels.Straight(value);
                    }
                case EffectKind.Emboss:
                    if (prior == 0) return 0;
                    int relief = Byte(128 + (LightAt(x + 1, y + 1) - LightAt(x - 1, y - 1)) * spec.A / 50);
                    return Pixels.FromStraight(Pack(Pixels.A(prior), relief, relief, relief));
                default: return prior;
            }
        }

        double LightAt(int x, int y)
        {
            uint p = At(x, y);
            return Light(Pixels.R(p), Pixels.G(p), Pixels.B(p)) + 255 - Pixels.A(p);
        }
    }

    private static Dot[] MakeOffsets(EffectRecipe spec, int count, double mx, double my)
    {
        if (spec.Kind == EffectKind.Lens)
        {
            var disk = new Dot[count + 1];
            for (int i = 1; i < disk.Length; i++)
            {
                double angle = i * 2.399963229728653, radius = spec.A * Math.Sqrt((i - .5) / count);
                disk[i] = new(Math.Cos(angle) * radius, Math.Sin(angle) * radius);
            }
            return disk;
        }
        if (spec.Kind is not (EffectKind.Motion or EffectKind.Zoom or EffectKind.Spin)) return Array.Empty<Dot>();
        var offsets = new Dot[count];
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / (count - 1) - .5;
            offsets[i] = spec.Kind switch
            {
                EffectKind.Zoom => new(t * spec.A / 100, 0),
                EffectKind.Spin => new(Math.Cos(t * spec.A * Math.PI / 180), Math.Sin(t * spec.A * Math.PI / 180)),
                _ => new(t * mx, t * my)
            };
        }
        return offsets;
    }

    private static Func<uint, int, int, int, int, uint>? BuildColorEffect(EffectRecipe s)
    {
        if (s.Kind is EffectKind.Gaussian or EffectKind.Motion or EffectKind.Zoom or EffectKind.Spin or EffectKind.Lens or
            EffectKind.Mosaic or EffectKind.Edges or EffectKind.Handwriting or EffectKind.Sharpen or EffectKind.Emboss) return null;
        var curve = s.Kind is EffectKind.Curve or EffectKind.Levels
            ? Enumerable.Range(0, 256).Select(i => EffectCurve(s, i)).ToArray() : Array.Empty<double>();
        double exposure = Math.Pow(2, s.A);
        return (p, x, y, width, height) =>
        {
            int a = Pixels.A(p), r = Pixels.R(p), g = Pixels.G(p), b = Pixels.B(p);
            double l = Light(r, g, b);
            (double R, double G, double B) c = (r, g, b);
            switch (s.Kind)
            {
                case EffectKind.Brightness:
                    double factor = 1 + s.B / 100;
                    c = ((r - 127.5) * factor + 127.5 + 2.55 * s.A, (g - 127.5) * factor + 127.5 + 2.55 * s.A,
                        (b - 127.5) * factor + 127.5 + 2.55 * s.A);
                    break;
                case EffectKind.Curve:
                case EffectKind.Levels: c = (curve[r], curve[g], curve[b]); break;
                case EffectKind.Hsl: c = AdjustHsl(r, g, b, s.A, s.B, s.C); break;
                case EffectKind.Balance:
                    double strength = .3 + .7 * (1 - Math.Abs(2 * l / 255 - 1));
                    c = (r + s.A * strength, g + s.B * strength, b + s.C * strength); break;
                case EffectKind.ExtractLines:
                    a = Byte(a * Math.Clamp((s.A - l) / Math.Max(1, s.A - s.B), 0, 1));
                    c = RGB(s.First); break;
                case EffectKind.InkColor:
                    c = RGB(s.First);
                    a = Byte(a * s.A / 100); break;
                case EffectKind.MonoColor:
                    c = (l * Pixels.R(s.First) / 255, l * Pixels.G(s.First) / 255, l * Pixels.B(s.First) / 255); break;
                case EffectKind.Gray: c = (l, l, l); break;
                case EffectKind.Threshold:
                    double bw = l >= s.A ? 255 : 0; c = (bw, bw, bw); break;
                case EffectKind.Posterize:
                    double n = Math.Max(2, Math.Round(s.A)) - 1;
                    c = (Level(r), Level(g), Level(b)); break;
                    double Level(double v) => Math.Round(v * n / 255) * 255 / n;
                case EffectKind.Invert: c = (255 - r, 255 - g, 255 - b); break;
                case EffectKind.GradientMap:
                    double t = Math.Pow(Math.Clamp(l / 255, 0, 1), Math.Max(.1, s.B));
                    var low = RGB(s.First); var high = RGB(s.Second);
                    c = (r + (low.R + (high.R - low.R) * t - r) * s.A / 100,
                        g + (low.G + (high.G - low.G) * t - g) * s.A / 100, b + (low.B + (high.B - low.B) * t - b) * s.A / 100);
                    break;
                case EffectKind.ReplaceColor:
                    double distance = Math.Sqrt(Math.Pow(r - Pixels.R(s.First), 2) + Math.Pow(g - Pixels.G(s.First), 2) + Math.Pow(b - Pixels.B(s.First), 2));
                    double replace = s.B <= 0 ? (distance <= s.A ? 1 : 0) : Math.Clamp((s.A + s.B - distance) / s.B, 0, 1);
                    c = (r + (Pixels.R(s.Second) - r) * replace, g + (Pixels.G(s.Second) - g) * replace,
                        b + (Pixels.B(s.Second) - b) * replace); break;
                case EffectKind.Grain:
                    double noise = (Noise(x, y) - .5) * s.A * 2;
                    c = (r + noise, g + noise, b + noise); break;
                case EffectKind.Vignette:
                    double xx = (2.0 * x + 1 - width) / width, yy = (2.0 * y + 1 - height) / height;
                    double start = Math.Min(.99, s.B / 100);
                    double fade = Math.Clamp((Math.Sqrt(xx * xx + yy * yy) - start) / (1.4 - start), 0, 1) * s.A / 100;
                    c = (r * (1 - fade), g * (1 - fade), b * (1 - fade)); break;
                case EffectKind.Halftone:
                    double angle = s.B * Math.PI / 180, pitch = Math.Max(2, s.A);
                    double u = (x * Math.Cos(angle) - y * Math.Sin(angle)) / pitch;
                    double v = (x * Math.Sin(angle) + y * Math.Cos(angle)) / pitch;
                    double pattern = Math.Clamp((1 - l / 255 - 2 * (Math.Pow(u - Math.Floor(u) - .5, 2) + Math.Pow(v - Math.Floor(v) - .5, 2))) * pitch, 0, 1);
                    a = Byte(a * pattern); c = RGB(s.First); break;
                case EffectKind.Exposure: c = (r * exposure, g * exposure, b * exposure); break;
                case EffectKind.Vibrance:
                    double saturation = (Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b))) / 255.0;
                    c = AdjustHsl(r, g, b, 0, s.A * (1 - saturation), 0); break;
                case EffectKind.Temperature: c = (r + s.A, g + s.B, b - s.A); break;
            }
            return Pixels.FromStraight(Pack(a, Byte(c.R), Byte(c.G), Byte(c.B)));
        };
    }

    public static double EffectCurve(EffectRecipe effect, int i)
    {
        if (effect.Kind == EffectKind.Levels)
            return 255 * Math.Pow(Math.Clamp((i - effect.A) / Math.Max(1, effect.B - effect.A), 0, 1), 1 / Math.Max(.1, effect.C));
        double f = i / 255.0 * 4;
        int segment = Math.Min(3, (int)f);
        f -= segment;
        double Point(int n) => n switch { <= 0 => 0, 1 => effect.A, 2 => effect.B, 3 => effect.C, _ => 255 };
        double a = Point(segment), b = Point(segment + 1);
        double m1 = (b - Point(segment - 1)) / 2, m2 = (Point(segment + 2) - a) / 2;
        return Math.Clamp((2 * f * f * f - 3 * f * f + 1) * a + (f * f * f - 2 * f * f + f) * m1
            + (-2 * f * f * f + 3 * f * f) * b + (f * f * f - f * f) * m2, 0, 255);
    }

    private static (double, double, double) AdjustHsl(double r, double g, double b, double hue, double saturation, double light)
    {
        r /= 255; g /= 255; b /= 255;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double l = (max + min) / 2;
        double s = delta == 0 ? 0 : delta / (1 - Math.Abs(2 * l - 1));
        double h = delta == 0 ? 0 : max == r ? (g - b) / delta : max == g ? 2 + (b - r) / delta : 4 + (r - g) / delta;
        h = (h + hue / 60 + 12) % 6;
        s = Math.Clamp(s * (1 + saturation / 100), 0, 1);
        l = Math.Clamp(l + light / 100, 0, 1);
        double c = (1 - Math.Abs(2 * l - 1)) * s, m = l - c / 2, x = c * (1 - Math.Abs(h % 2 - 1));
        (double R, double G, double B) rgb = (int)h switch { 0 => (c, x, 0), 1 => (x, c, 0), 2 => (0, c, x), 3 => (0, x, c), 4 => (x, 0, c), _ => (c, 0, x) };
        return ((rgb.R + m) * 255, (rgb.G + m) * 255, (rgb.B + m) * 255);
    }

    private static (double R, double G, double B) RGB(uint p) => (Pixels.R(p), Pixels.G(p), Pixels.B(p));
    private static double Light(double r, double g, double b) => .2126 * r + .7152 * g + .0722 * b;
    private static int Byte(double value) => (int)Math.Clamp(Math.Round(value), 0, 255);
    private static uint Pack(int a, int r, int g, int b) => (uint)(a << 24 | r << 16 | g << 8 | b);
}
