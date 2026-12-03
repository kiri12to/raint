using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Raint.Desktop;

internal static class Icons
{
    private static readonly Dictionary<string, string> Paths = new()
    {
        ["Brush"] = "M5,15 L15,4 Q19,1 20,4 Q21,6 18,9 L10,17 M5,15 Q2,16 3,21 Q8,21 10,17 Z",
        ["Eraser"] = "M3,13 L12,3 L21,11 L12,21 L7,21 Z M7,9 L16,17",
        ["Smudge"] = "M11,3 Q17,10 17,14 A6,6 0 0 1 5,14 Q5,10 11,3 Z M8,15 Q8,18 11,19",
        ["Mixer"] = "M7,11 Q11,6 14,2 Q19,9 18,12 Q17,18 12,18 Q8,18 7,15 M4,16 Q5,21 12,21 Q17,21 20,17 M5,8 L3,12 L7,12",
        ["Liquify"] = "M3,7 C8,1 14,13 21,7 M3,12 C8,6 14,18 21,12 M3,17 C8,11 14,23 21,17",
        ["Rectangle"] = "M3,8 L3,4 L7,4 M10,4 L13,4 M16,4 L20,4 L20,8 M20,10 L20,13 M20,16 L20,20 L16,20 M13,20 L10,20 M7,20 L3,20 L3,16 M3,13 L3,10",
        ["Ellipse"] = "M10,4 Q13,3 16,5 M18,6 Q21,9 21,11 M21,14 Q20,17 17,19 M15,20 Q12,21 9,20 M7,19 Q4,17 3,14 M3,11 Q4,8 6,6",
        ["Lasso"] = "M19,9 C20,4 13,2 7,5 C2,7 2,13 7,15 C12,18 21,13 19,9 M8,15 C5,17 9,21 12,18 C14,16 12,13 9,15",
        ["LassoFill"] = "M19,9 C20,4 13,2 7,5 C2,7 2,13 7,15 C12,18 21,13 19,9 M6,14 L13,6 M9,16 L17,7 M14,15 L20,9",
        ["Wand"] = "M3,21 L14,10 L17,13 L6,24 Z M14,3 L14,7 M12,5 L16,5 M21,5 L21,9 M19,7 L23,7 M20,13 L20,17 M18,15 L22,15",
        ["Move"] = "M12,3 L12,21 M3,12 L21,12 M9,6 L12,3 L15,6 M9,18 L12,21 L15,18 M6,9 L3,12 L6,15 M18,9 L21,12 L18,15",
        ["Fill"] = "M3,12 L10,5 L17,12 L10,19 Z M8,3 L14,9 M3,12 L17,12 M19,13 Q23,18 20,19 Q17,19 19,13",
        ["Picker"] = "M5,15 L14,6 M8,18 L17,9 M12,5 L19,12 M14,6 L17,3 Q20,2 21,5 L17,9 M5,15 L4,20 L8,18",
        ["Hand"] = "M4,13 L7,16 L7,7 Q8,5 10,7 L10,12 L10,4 Q12,2 13,4 L13,11 L13,5 Q15,3 16,5 L16,12 L16,7 Q18,5 19,7 L19,14 Q18,21 14,21 L10,21 Q7,20 4,13 Z",
        ["Line"] = "M4,19 L20,4 M2,19 A2,2 0 1 0 6,19 A2,2 0 1 0 2,19 M18,4 A2,2 0 1 0 22,4 A2,2 0 1 0 18,4",
        ["Oval"] = "M4,12 A8,6 0 1 0 20,12 A8,6 0 1 0 4,12",
        ["Box"] = "M4,5 L20,5 L20,19 L4,19 Z",
        ["Text"] = "M5,8 L5,4 L19,4 L19,8 M12,4 L12,20 M8,20 L16,20",
        ["Gradient"] = "M3,5 L21,5 L21,19 L3,19 Z M7,5 L7,19 M10,5 L10,19 M14,5 L14,19",
        ["Eye"] = "M2,12 Q12,1 22,12 Q12,23 2,12 Z M9,12 A3,3 0 1 0 15,12 A3,3 0 1 0 9,12",
        ["Hidden"] = "M2,12 Q12,1 22,12 Q12,23 2,12 Z M3,3 L21,21",
        ["Lock"] = "M5,11 L19,11 L19,21 L5,21 Z M8,11 L8,7 A4,4 0 0 1 16,7 L16,11",
        ["Mask"] = "M4,5 L20,5 L20,19 L4,19 Z M8,12 A4,4 0 1 0 16,12 A4,4 0 1 0 8,12",
        ["Clip"] = "M5,4 L5,15 L18,15 M14,11 L18,15 L14,19",
        ["Folder"] = "M3,5 L10,5 L12,8 L21,8 L21,19 L3,19 Z",
        ["File"] = "M5,3 L14,3 L19,8 L19,21 L5,21 Z M14,3 L14,8 L19,8 M8,12 L16,12 M8,16 L16,16"
    };

    public static Path Get(string name, Brush stroke, double size = 19)
    {
        return new Path { Data = Geometry.Parse(Paths[name]), Stroke = stroke, StrokeThickness = 1.45,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = size, Height = size, Stretch = Stretch.Uniform };
    }
}
