namespace Raint.Core;

public enum Tip { Round, Ellipse, Square, Grain, Speckle, Flat, Image, Bristles, Rake, Leaf, Bloom, Splatter }
public sealed record BrushPreset(string Name, Tip Tip, double Hardness, double Flow, double Spacing,
    double Aspect = 1, double Angle = 0, double Texture = 0,
    int TipWidth = 0, int TipHeight = 0, byte[]? TipPixels = null,
    double ColorLoad = .28, double Pickup = .42, double SampleRadius = .23, int Stabilizer = -1,
    double StartTaper = 0, double MinimumPressureSize = .12, BrushDynamics? Dynamics = null);

public static class Brushes
{
    private static readonly BrushPreset[] Classics =
    {
        new("Tapered Ink", Tip.Round, .97, 1, .10),
        new("Soft Graphite", Tip.Grain, .75, .64, .16, .75, -25, .53, Dynamics: new(BrushFamily.Graphite, Grain.FinePaper, 2)),
        new("Dry Wash", Tip.Grain, .38, .28, .20, .7, 18, .78, Dynamics: new(BrushFamily.Watercolor, Grain.RoughPaper, 4)),
        new("Technical Pen", Tip.Round, .99, 1, .10),
        new("Calligraphy", Tip.Ellipse, .98, 1, .11, .24, -36),
        new("Fountain Pen", Tip.Ellipse, .91, .93, .12, .69, -25),
        new("Mechanical Pencil", Tip.Round, .79, .58, .12, Dynamics: new(BrushFamily.Graphite)),
        new("Charcoal", Tip.Grain, .61, .58, .22, .78, 27, .80, Dynamics: new(BrushFamily.Charcoal, Grain.RoughPaper, 2.5)),
        new("Chalk", Tip.Square, .51, .45, .25, .75, -14, .70, Dynamics: new(BrushFamily.Pastel, Grain.Canvas, 3)),
        new("Soft Pastel", Tip.Grain, .31, .47, .20, .83, 8, .47, Dynamics: new(BrushFamily.Pastel, Grain.FinePaper, 2)),
        new("Airbrush", Tip.Round, .03, .15, .09, Dynamics: new(BrushFamily.Airbrush)),
        new("Soft Shade", Tip.Round, .20, .24, .13, Dynamics: new(BrushFamily.Rendering)),
        new("Gouache", Tip.Round, .70, .81, .14, .8, 14, .11, Dynamics: new(BrushFamily.Paint, Grain.FinePaper)),
        new("Flat Acrylic", Tip.Flat, .87, .81, .19, .52, -18, .18, Dynamics: new(BrushFamily.Paint, Grain.Canvas)),
        new("Stipple", Tip.Speckle, .90, .58, .36, .88, 0, .83),
        new("Marker", Tip.Square, .96, .41, .12, .70, 0),
        new("Pixel", Tip.Square, 1, 1, .12),
        new("Soft Eraser", Tip.Round, .25, .33, .13, Dynamics: new(BrushFamily.Erasers)),
        new("Soft Glaze", Tip.Round, .36, .16, .12, Pickup: .33, SampleRadius: .36, Dynamics: new(BrushFamily.Rendering)),
        new("Fine Ink", Tip.Round, .98, 1, .085, Stabilizer: 26, StartTaper: 6, MinimumPressureSize: .06)
    };
    public static readonly IReadOnlyList<BrushPreset> BuiltIn = Classics.Concat(BrushCatalog.OriginalPresets()).ToArray();
}
