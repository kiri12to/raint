using System.Windows;
using System.Windows.Media;
using Raint.Core;

namespace Raint.Desktop;

public sealed partial class CanvasView
{
    private enum Grip { Move, Scale, Rotate }
    private Grip grip;
    private Rect transformArea;
    private Layer? boundsLayer;
    private Selection? boundsSelection;
    private Rect cachedBounds = Rect.Empty;
    private ImageSource? transformImage;

    private Rect ContentArea(Document doc)
    {
        if (!ReferenceEquals(doc.Active, boundsLayer) || !ReferenceEquals(doc.Selection, boundsSelection))
        {
            boundsLayer = doc.Active;
            boundsSelection = doc.Selection;
            var area = doc.Selection ?? doc.SelectLayerPixels();
            int x = Math.Clamp(area.Left, 0, doc.Width), y = Math.Clamp(area.Top, 0, doc.Height);
            int right = Math.Clamp(area.Right, x, doc.Width), bottom = Math.Clamp(area.Bottom, y, doc.Height);
            cachedBounds = right > x && bottom > y ? new Rect(x, y, right - x, bottom - y) : Rect.Empty;
        }
        return cachedBounds;
    }

    private void StartTransform(Document doc)
    {
        transformArea = ContentArea(doc);
        if (transformArea.IsEmpty || !doc.CanPaint) { dragging = false; return; }
        var a = transformArea;
        grip = (RotationHandle(a) - down).Length <= 11 / Zoom ? Grip.Rotate
            : Corners(a).Any(corner => (down - corner).Length <= 11 / Zoom) ? Grip.Scale : Grip.Move;
        double reduce = Math.Min(1, 950 / Math.Max(a.Width, a.Height));
        int width = Math.Max(1, (int)Math.Ceiling(a.Width * reduce));
        int height = Math.Max(1, (int)Math.Ceiling(a.Height * reduce));
        var pixels = new uint[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int px = (int)(a.Left + (x + .5) * a.Width / width), py = (int)(a.Top + (y + .5) * a.Height / height);
            if (doc.Selection?.Contains(px, py) != false) pixels[y * width + x] = doc.Pixel(px, py);
        }
        transformImage = Codec.Bitmap(width, height, pixels);
    }

    private void EndTransform(Document doc, Point point)
    {
        if (transformArea.IsEmpty) return;
        var (delta, scale, angle) = TransformValues(point);
        transformImage = null;
        if (delta.Length < 1 && Math.Abs(scale - 1) < .001 && Math.Abs(angle) < .1) return;
        doc.Selection ??= new Selection(SelectionKind.Rectangle, (int)transformArea.Left, (int)transformArea.Top,
            (int)transformArea.Right, (int)transformArea.Bottom);
        doc.Transform((int)Math.Round(delta.X), (int)Math.Round(delta.Y), scale, angle);
    }

    private void DrawTransform(DrawingContext drawing, Document doc)
    {
        if (Tool != Tool.Move || !doc.CanPaint) return;
        var active = dragging && dragTool == Tool.Move;
        var area = active ? transformArea : ContentArea(doc);
        if (area.IsEmpty) return;
        var center = Center(area);
        if (active)
        {
            var (delta, scale, angle) = TransformValues(current);
            var matrix = Matrix.Identity;
            matrix.ScaleAt(scale, scale, center.X, center.Y);
            matrix.RotateAt(angle, center.X, center.Y);
            matrix.Translate(delta.X, delta.Y);
            drawing.PushTransform(new MatrixTransform(matrix));
            if (transformImage != null)
            {
                drawing.PushOpacity(.67);
                drawing.DrawImage(transformImage, area);
                drawing.Pop();
            }
        }
        var ink = new Pen(Solid("#45202E"), 2 / Zoom);
        var edge = new Pen(Solid("#F3A1AB"), 1 / Zoom);
        drawing.DrawRectangle(null, ink, area);
        drawing.DrawRectangle(null, edge, area);
        double side = 7 / Zoom;
        foreach (Point corner in Corners(area))
            drawing.DrawRectangle(Solid("#F3A1AB"), ink, new Rect(corner.X - side / 2, corner.Y - side / 2, side, side));
        Point handle = RotationHandle(area);
        drawing.DrawLine(edge, new(center.X, area.Top), handle);
        drawing.DrawEllipse(Solid("#F3A1AB"), edge, handle, 4 / Zoom, 4 / Zoom);
        if (active) drawing.Pop();
    }

    private (Vector Delta, double Scale, double Angle) TransformValues(Point point)
    {
        Point pivot = Center(transformArea);
        var origin = down - pivot;
        var end = point - pivot;
        return grip switch
        {
            Grip.Scale => (default, Math.Clamp(end.Length / Math.Max(.01, origin.Length), .04, 8), 0),
            Grip.Rotate => (default, 1, (Math.Atan2(end.Y, end.X) - Math.Atan2(origin.Y, origin.X)) * 180 / Math.PI),
            _ => (point - down, 1, 0)
        };
    }

    private Point RotationHandle(Rect a) => new(a.Left + a.Width / 2, a.Top - 23 / Zoom);
    private static Point Center(Rect a) => new(a.Left + a.Width / 2, a.Top + a.Height / 2);
    private static Point[] Corners(Rect a) => new[] { a.TopLeft, a.TopRight, a.BottomLeft, a.BottomRight };
}
