namespace Raint.Core;

public sealed partial class Document
{
    private int dabCount;

    private static double TipDistance(Tip tip, double u, double v)
    {
        double x = Math.Abs(u), y = Math.Abs(v);
        return tip switch
        {
            Tip.Square or Tip.Flat or Tip.Image or Tip.Bristles or Tip.Rake => Math.Max(x, y),
            Tip.Leaf => Math.Max(x, y * (1 + 1.45 * x) + .18 * x),
            Tip.Bloom => Math.Sqrt(u * u + v * v) * (1 + .13 * Math.Cos(5 * Math.Atan2(v, u))),
            _ => Math.Sqrt(u * u + v * v)
        };
    }

    private static double TipCoverage(Tip tip, double u, double v, int x, int y, double dual)
    {
        if (tip is not (Tip.Bristles or Tip.Rake or Tip.Splatter or Tip.Leaf) && dual <= 0) return 1;
        double profile = tip switch
        {
            Tip.Bristles => .38 + .62 * Math.Pow(.5 + .5 * Math.Cos((v + .035 * u) * 31), 2),
            Tip.Rake => .12 + .88 * Math.Pow(.5 + .5 * Math.Cos((v + .07 * u * u) * 16), 4),
            Tip.Splatter => Noise(x, y) > .59 ? 1 : .11,
            Tip.Leaf => .77 + .23 * (.5 + .5 * Math.Cos(u * 21 + Math.Abs(v) * 15)),
            _ => 1
        };
        if (dual <= 0) return profile;
        double crossing = .5 + .5 * Math.Cos(u * 17 - v * 23) * Math.Cos(v * 19 + u * 7);
        return profile * (1 - dual * (.82 - .75 * crossing));
    }

    private static double PaperNoise(BrushDynamics d, int x, int y)
    {
        double gx = x / Math.Clamp(d.GrainScale, .45, 32), gy = y / Math.Clamp(d.GrainScale, .45, 32);
        switch (d.Grain)
        {
            case Grain.Custom when d.GrainPixels is { } image && d.GrainWidth > 0 && d.GrainHeight > 0 &&
                                   image.Length == d.GrainWidth * d.GrainHeight:
                int xx = (int)gx % d.GrainWidth, yy = (int)gy % d.GrainHeight;
                return image[yy * d.GrainWidth + xx] / 255.0;
            case Grain.Canvas:
                double sx = .5 + .5 * Math.Cos(gx * Math.PI);
                double sy = .5 + .5 * Math.Cos(gy * Math.PI);
                return .3 * Noise(x, y) + .7 * (sx + sy - sx * sy);
            case Grain.Fibers:
                return .18 * Noise(x, y) + .82 * Noise((int)Math.Floor(gx / 3), (int)Math.Floor(gy * 3));
            case Grain.Crosshatch:
                double line = Math.Min(Fraction((gx + gy) / 2.4), Fraction((gx - gy) / 2.4));
                return Math.Clamp(line * 5, 0, 1);
            case Grain.RoughPaper:
                return .26 * Noise(x, y) + .74 * SmoothNoise(gx, gy);
            case Grain.Pores:
                return Math.Pow(SmoothNoise(gx, gy), 1.55) * .65 + .35 * Noise(x, y);
            case Grain.Salt:
                double pocket = SmoothNoise(gx, gy);
                return pocket > .68 ? 1 : pocket * .45 + .18 * Noise(x, y);
            case Grain.FinePaper:
                return .62 * Noise(x, y) + .38 * SmoothNoise(gx, gy);
            default:
                return Noise(x, y);
        }
        static double Fraction(double q) => q - Math.Floor(q);
    }

    private static double SmoothNoise(double x, double y)
    {
        int xx = (int)Math.Floor(x), yy = (int)Math.Floor(y);
        double a = x - xx, b = y - yy;
        a = a * a * (3 - 2 * a); b = b * b * (3 - 2 * b);
        double top = Noise(xx, yy) * (1 - a) + Noise(xx + 1, yy) * a;
        double bottom = Noise(xx, yy + 1) * (1 - a) + Noise(xx + 1, yy + 1) * a;
        return top * (1 - b) + bottom * b;
    }
}
