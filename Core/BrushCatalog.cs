namespace Raint.Core;

public enum BrushFamily { Ink, Graphite, Charcoal, Pastel, Watercolor, Paint, Oil, Airbrush, Rendering, Fabric, Nature, Effects, Mixing, Erasers }
public enum Grain { Plain, FinePaper, RoughPaper, Canvas, Fibers, Pores, Salt, Crosshatch, Custom }

public sealed record BrushDynamics(BrushFamily Family = BrushFamily.Ink, Grain Grain = Grain.Plain, double GrainScale = 2,
    double Scatter = 0, double SizeJitter = 0, double AngleJitter = 0, double FlowJitter = 0, bool FollowStroke = false,
    double PressureFlow = 0, double Dual = 0, bool Wet = false, int GrainWidth = 0, int GrainHeight = 0, byte[]? GrainPixels = null);

public static class BrushCatalog
{
    public static BrushFamily FamilyOf(BrushPreset brush) => brush.Dynamics?.Family ?? brush.Tip switch
    {
        Tip.Grain => BrushFamily.Graphite,
        Tip.Speckle or Tip.Splatter => BrushFamily.Effects,
        _ => BrushFamily.Ink
    };

    internal static BrushPreset[] OriginalPresets()
    {
        return new[]
        {
            B("Contour Ink", BrushFamily.Ink, Tip.Round, .96, 1, .075, minPressure: .08, taper: 4),
            B("Architect Nib", BrushFamily.Ink, Tip.Bristles, .99, 1, .08, .46, 0, follow: true, minPressure: .48),
            B("Broad Lettering", BrushFamily.Ink, Tip.Square, .99, 1, .10, .26, -36, minPressure: .28),
            B("Silk Liner", BrushFamily.Ink, Tip.Round, .87, .89, .09, taper: 8, minPressure: .04),
            B("Rough Nib", BrushFamily.Ink, Tip.Ellipse, .85, .94, .16, .82, -14, .47, Grain.RoughPaper, 2.1, .012, .07, 12),
            B("Bleeding Ink", BrushFamily.Ink, Tip.Bristles, .58, .83, .105, .78, 20, .34, Grain.Pores, 2.8, dual: .38),
            B("Ribbon Ink", BrushFamily.Ink, Tip.Ellipse, .92, .91, .095, .20, 0, follow: true, taper: 7),
            B("Grainy Linework", BrushFamily.Ink, Tip.Round, .87, .91, .11, .87, 0, .52, Grain.FinePaper, 1.3, minPressure: .18),
            B("Drafting H", BrushFamily.Graphite, Tip.Ellipse, .91, .42, .13, .70, -42, .49, Grain.FinePaper, 1.3, pressureFlow: .30),
            B("Shading Graphite", BrushFamily.Graphite, Tip.Flat, .45, .32, .22, .53, 15, .57, Grain.RoughPaper, 3.5, flowJitter: .22, follow: true),
            B("Graphite 4B", BrushFamily.Graphite, Tip.Grain, .66, .55, .16, .80, -14, .66, Grain.FinePaper, 1.9, .025, .11, pressureFlow: .52),
            B("Powder Graphite", BrushFamily.Graphite, Tip.Speckle, .64, .23, .26, .8, 8, .70, Grain.Pores, 4, .16, .24, 28),
            B("Paper Sketch", BrushFamily.Graphite, Tip.Grain, .64, .48, .17, .54, -26, .58, Grain.Fibers, 2.3, .035, .18, 10),
            B("Tilt Shade", BrushFamily.Graphite, Tip.Ellipse, .4, .38, .18, .34, 0, .74, Grain.Canvas, 3.3, follow: true, pressureFlow: .73),
            B("Charcoal Block", BrushFamily.Charcoal, Tip.Square, .65, .53, .19, .57, -23, .82, Grain.RoughPaper, 4, .10, .14, 22),
            B("Vine Charcoal", BrushFamily.Charcoal, Tip.Bristles, .68, .49, .15, .45, -18, .82, Grain.Fibers, 2.1, .015, .15, 12, follow: true),
            B("Compressed Stick", BrushFamily.Charcoal, Tip.Flat, .88, .70, .095, .65, 0, .72, Grain.Canvas, 2.4, dual: .42),
            B("Charcoal Dust", BrushFamily.Charcoal, Tip.Splatter, .61, .27, .29, .83, 0, .85, Grain.Pores, 3.1, .24, .40, 100, .36),
            B("Lifted Chalk", BrushFamily.Charcoal, Tip.Speckle, .55, .30, .16, .8, 42, .79, Grain.RoughPaper, 3.9, .08, .27, 18),
            B("Hard Pastel Edge", BrushFamily.Pastel, Tip.Flat, .85, .65, .14, .43, -19, .48, Grain.FinePaper, 2.6, dual: .27),
            B("Broken Pastel", BrushFamily.Pastel, Tip.Flat, .58, .53, .20, .74, 14, .72, Grain.RoughPaper, 3.5, .08, .17, 16),
            B("Pastel Veil", BrushFamily.Pastel, Tip.Round, .22, .19, .2, .9, 0, .61, Grain.Pores, 3.9, .07, .23, flowJitter: .24),
            B("Sidewalk Chalk", BrushFamily.Pastel, Tip.Square, .70, .62, .23, .63, 11, .65, Grain.Canvas, 4.3, .04, .12, 16),
            B("Powdered Conté", BrushFamily.Pastel, Tip.Grain, .56, .31, .24, .68, 30, .61, Grain.FinePaper, 2.9, .19, .21, 17),
            B("Cold Press Wash", BrushFamily.Watercolor, Tip.Bloom, .19, .20, .19, .88, 0, .55, Grain.RoughPaper, 5.2, .07, .18, 30, .24, wet: true),
            B("Round Wash", BrushFamily.Watercolor, Tip.Round, .35, .21, .13, .84, -5, .35, Grain.Pores, 3.9, wet: true, pressureFlow: .62),
            B("Flat Wash", BrushFamily.Watercolor, Tip.Flat, .62, .27, .15, .45, 0, .27, Grain.FinePaper, 5.4, follow: true, wet: true),
            B("Salt Wash", BrushFamily.Watercolor, Tip.Bloom, .26, .23, .22, .92, 0, .77, Grain.Salt, 4.3, .10, .16, 90, wet: true),
            B("Soft Bloom", BrushFamily.Watercolor, Tip.Bloom, .16, .14, .42, .92, 0, .38, Grain.Pores, 7.2, .16, .32, 130, .26, wet: true),
            B("Dry Watercolor", BrushFamily.Watercolor, Tip.Bristles, .49, .25, .24, .46, 18, .77, Grain.RoughPaper, 4.6, .07, .17, 18, follow: true),
            B("Watercolor Pencil", BrushFamily.Watercolor, Tip.Grain, .78, .50, .13, .70, -24, .48, Grain.FinePaper, 2.1, pressureFlow: .8, wet: true),
            B("Granulated Glaze", BrushFamily.Watercolor, Tip.Ellipse, .27, .24, .16, .64, -8, .70, Grain.Salt, 3.2, .055, .09, 13, wet: true),
            B("Gouache Round", BrushFamily.Paint, Tip.Round, .78, .86, .10, .87, 18, .19, Grain.FinePaper, 2.4, pressureFlow: .54),
            B("Gouache Dry Edge", BrushFamily.Paint, Tip.Bristles, .73, .66, .16, .54, -14, .47, Grain.RoughPaper, 3.1, dual: .20, follow: true),
            B("Ceramic Glaze", BrushFamily.Paint, Tip.Ellipse, .46, .23, .10, .75, 3, .26, Grain.Pores, 3.5, wet: true),
            B("Acrylic Chisel", BrushFamily.Paint, Tip.Flat, .94, .84, .14, .43, -30, .22, Grain.Canvas, 3, dual: .23, follow: true),
            B("Acrylic Block-In", BrushFamily.Paint, Tip.Square, .96, .89, .14, .63, 13, .21, Grain.Canvas, 3.8, angleJitter: 5),
            B("Acrylic Scumble", BrushFamily.Paint, Tip.Bristles, .55, .46, .21, .64, 7, .67, Grain.Canvas, 4.4, .12, .19, 24),
            B("Tempera Round", BrushFamily.Paint, Tip.Round, .86, .69, .12, .93, 0, .39, Grain.FinePaper, 1.6, pressureFlow: .61),
            B("Opaque Palette Knife", BrushFamily.Paint, Tip.Leaf, .99, .97, .20, .45, 0, .16, Grain.Canvas, 2.6, follow: true),
            B("Oil Filbert", BrushFamily.Oil, Tip.Bristles, .7, .51, .13, .66, 0, .19, Grain.Canvas, 3.2, follow: true, wet: true),
            B("Oil Round", BrushFamily.Oil, Tip.Ellipse, .67, .60, .125, .88, -6, .33, Grain.Canvas, 3.1, wet: true),
            B("Hog Bristle", BrushFamily.Oil, Tip.Rake, .90, .79, .18, .51, 0, .36, Grain.Fibers, 3.4, follow: true, dual: .44),
            B("Impasto Ridge", BrushFamily.Oil, Tip.Rake, .96, .83, .14, .46, 0, .32, Grain.Canvas, 3.6, follow: true, wet: true),
            B("Oil Fan", BrushFamily.Oil, Tip.Leaf, .57, .45, .20, .91, 90, .43, Grain.Fibers, 2.9, follow: true, dual: .32),
            B("Linen Scumble", BrushFamily.Oil, Tip.Flat, .56, .45, .20, .55, -14, .75, Grain.Canvas, 4.8, .11, .21, 20),
            B("Plein Air Knife", BrushFamily.Oil, Tip.Leaf, .97, .79, .25, .35, 10, .27, Grain.Canvas, 3.3, .025, .11, 14, follow: true, wet: true),
            B("Fine Mist", BrushFamily.Airbrush, Tip.Round, .01, .065, .085, 1, 0, .10, Grain.Pores, 2.3),
            B("Narrow Airbrush", BrushFamily.Airbrush, Tip.Ellipse, .09, .19, .105, .43, 0, .08, Grain.FinePaper, 2.1, follow: true),
            B("Particle Mist", BrushFamily.Airbrush, Tip.Splatter, .18, .14, .29, .87, 0, .69, Grain.Pores, 3.7, .32, .38, 60, .27),
            B("Cloud Edge", BrushFamily.Airbrush, Tip.Bloom, .23, .17, .22, .83, 0, .37, Grain.Pores, 4.6, .10, .25, 45),
            B("Velvet Air", BrushFamily.Airbrush, Tip.Round, .12, .12, .12, .76, -13, .17, Grain.FinePaper, 3.8, pressureFlow: .76),
            B("Fog Brush", BrushFamily.Airbrush, Tip.Bloom, .015, .089, .18, .67, 8, .36, Grain.Pores, 8.0, .18, .29, 38),
            B("Skin Half Tone", BrushFamily.Rendering, Tip.Round, .53, .17, .095, .92, 0, .11, Grain.FinePaper, 2.0, pressureFlow: .41),
            B("Velvet Glaze", BrushFamily.Rendering, Tip.Ellipse, .34, .12, .12, .64, -8, .14, Grain.FinePaper, 2.6, wet: true),
            B("Terminator Edge", BrushFamily.Rendering, Tip.Ellipse, .73, .54, .095, .45, 0, follow: true, minPressure: .34),
            B("Metal Facet", BrushFamily.Rendering, Tip.Flat, .97, .94, .085, .48, -10, .04, Grain.FinePaper, 2.2, follow: true),
            B("Micro Highlight", BrushFamily.Rendering, Tip.Round, .96, .98, .07, 1, 0, minPressure: .12, taper: 8),
            B("Reflected Light", BrushFamily.Rendering, Tip.Ellipse, .45, .23, .095, .57, -13, .10, Grain.Pores, 2.8, pressureFlow: .61),
            B("Matte Plane", BrushFamily.Rendering, Tip.Flat, .75, .56, .13, .67, 11, .28, Grain.FinePaper, 2.3),
            B("Opaque Detail", BrushFamily.Rendering, Tip.Round, .89, .77, .075, .9, 0, .11, Grain.FinePaper, 2.5, minPressure: .32),
            B("Satin Fold", BrushFamily.Fabric, Tip.Ellipse, .54, .46, .11, .34, 0, .14, Grain.Fibers, 3.0, follow: true),
            B("Velour Pile", BrushFamily.Fabric, Tip.Speckle, .44, .34, .19, .72, 0, .62, Grain.Fibers, 3.3, .10, .22, 10),
            B("Brocade", BrushFamily.Fabric, Tip.Bloom, .78, .77, .98, .84, 0, .38, Grain.Canvas, 3.4, dual: .58),
            B("Twilled Cloth", BrushFamily.Fabric, Tip.Flat, .71, .42, .22, .79, 19, .68, Grain.Crosshatch, 2.6, angleJitter: 7),
            B("Fine Seams", BrushFamily.Fabric, Tip.Ellipse, .88, .80, .89, .36, 0, .17, Grain.Fibers, 2, follow: true),
            B("Lace Dots", BrushFamily.Fabric, Tip.Splatter, .91, .81, .55, .95, 12, .29, Grain.Canvas, 2.8, .02, .08, 14, dual: .74),
            B("Hair Ribbon", BrushFamily.Nature, Tip.Bristles, .70, .66, .13, .30, 0, .24, Grain.Fibers, 2.0, follow: true, taper: 9),
            B("Flyaway Strands", BrushFamily.Nature, Tip.Rake, .89, .82, .19, .24, 0, .42, Grain.Fibers, 2.3, .04, .11, 9, follow: true),
            B("Short Fur", BrushFamily.Nature, Tip.Bristles, .58, .62, .27, .72, 0, .44, Grain.Fibers, 3.6, .13, .27, 31, .24, true),
            B("Fern Frond", BrushFamily.Nature, Tip.Leaf, .67, .77, .53, .49, -18, .33, Grain.Fibers, 2.3, .09, .26, 28, follow: true),
            B("Bramble Leaves", BrushFamily.Nature, Tip.Leaf, .90, .85, .58, .72, 4, .25, Grain.Pores, 2.6, .34, .39, 140),
            B("Petal Cluster", BrushFamily.Nature, Tip.Bloom, .50, .50, .43, .82, 0, .26, Grain.FinePaper, 2.6, .21, .37, 90),
            B("Grass Tufts", BrushFamily.Nature, Tip.Rake, .79, .66, .31, .50, 62, .35, Grain.Fibers, 2.5, .24, .34, 26, .17),
            B("Stone Fracture", BrushFamily.Nature, Tip.Splatter, .71, .47, .23, .72, 24, .67, Grain.Salt, 5.5, .13, .25, 64),
            B("Bark Grain", BrushFamily.Nature, Tip.Bristles, .86, .64, .24, .38, 31, .61, Grain.Fibers, 4.4, .18, .26, 17),
            B("Foam Fragments", BrushFamily.Nature, Tip.Bloom, .63, .57, .41, .87, 0, .53, Grain.Salt, 3.5, .26, .41, 120),
            B("Fine Spatter", BrushFamily.Effects, Tip.Splatter, .82, .56, .35, .91, 0, .52, Grain.Pores, 2.4, .35, .28, 100, .21),
            B("Ink Scatter", BrushFamily.Effects, Tip.Speckle, .93, .83, .52, .79, 9, .64, Grain.RoughPaper, 2.3, .28, .45, 105, .23),
            B("Light Dust", BrushFamily.Effects, Tip.Round, .31, .22, .62, .82, 0, .30, Grain.FinePaper, 2.2, .55, .68, 0, .40),
            B("Point Spark", BrushFamily.Effects, Tip.Rake, .97, .96, 1.22, .83, 0, .19, Grain.Salt, 2.1, .21, .44, 42, dual: .69),
            B("Scratch Marks", BrushFamily.Effects, Tip.Rake, .96, .75, .24, .23, 0, .54, Grain.Fibers, 3.7, .08, .17, 9, follow: true),
            B("Stipple Gradient", BrushFamily.Effects, Tip.Speckle, .53, .42, .26, .82, 0, .77, Grain.Pores, 3.9, .14, .20, 44),
            B("Cross Hatch", BrushFamily.Effects, Tip.Flat, .94, .61, .22, .74, 0, .75, Grain.Crosshatch, 5.5, follow: true),
            B("Glint", BrushFamily.Effects, Tip.Leaf, .84, .90, .69, .19, -31, .07, Grain.Plain, 2, .18, .32, 19),
            B("Wet Round Mixer", BrushFamily.Mixing, Tip.Round, .48, .64, .11, .90, 0, .10, Grain.FinePaper, 2.3, wet: true, load: .27, pickup: .55),
            B("Wet Bristle Mixer", BrushFamily.Mixing, Tip.Bristles, .64, .69, .13, .46, 0, .24, Grain.Fibers, 2.8, follow: true, wet: true, load: .15),
            B("Soft Color Pickup", BrushFamily.Mixing, Tip.Round, .26, .45, .13, 1, 0, wet: true, load: .06, pickup: .76),
            B("Loaded Painter", BrushFamily.Mixing, Tip.Ellipse, .76, .84, .12, .68, -18, .23, Grain.Canvas, 3.2, wet: true, load: .61),
            B("Wet Feather", BrushFamily.Mixing, Tip.Leaf, .47, .47, .19, .81, 15, .28, Grain.Fibers, 3.6, follow: true, wet: true, load: .22),
            B("Hard Edge Eraser", BrushFamily.Erasers, Tip.Round, .99, 1, .08, minPressure: .25),
            B("Grain Eraser", BrushFamily.Erasers, Tip.Grain, .56, .62, .16, .89, 0, .63, Grain.FinePaper, 3.2),
            B("Bristle Eraser", BrushFamily.Erasers, Tip.Rake, .80, .72, .15, .51, 0, .32, Grain.Fibers, 2.9, follow: true),
            B("Feathered Eraser", BrushFamily.Erasers, Tip.Round, .06, .24, .12, .91, 0, .15, Grain.FinePaper, 3)
        };
    }

    private static BrushPreset B(string name, BrushFamily family, Tip tip, double hardness, double flow, double spacing,
        double aspect = 1, double angle = 0, double texture = 0, Grain grain = Grain.Plain, double grainScale = 2,
        double scatter = 0, double sizeJitter = 0, double angleJitter = 0, double flowJitter = 0,
        bool follow = false, double pressureFlow = 0, double dual = 0, bool wet = false, double load = .28,
        double pickup = .42, double taper = 0, double minPressure = .12) =>
        new(name, tip, hardness, flow, spacing, aspect, angle, texture, ColorLoad: load, Pickup: pickup, StartTaper: taper,
            MinimumPressureSize: minPressure, Dynamics: new(family, grain, grainScale, scatter, sizeJitter, angleJitter,
                flowJitter, follow, pressureFlow, dual, wet));
}
