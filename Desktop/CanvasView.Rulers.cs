using System.Windows;
using System.Windows.Media;
using Raint.Core;

namespace Raint.Desktop;

public sealed partial class CanvasView
{
    private Dot? strokeAxis;
    public RulerSettings Ruler { get; set; } = new();
    private bool UsingRuler => Ruler.Mode != RulerMode.Off && dragTool is Tool.Brush or Tool.Eraser or Tool.Smudge or Tool.Mixer or Tool.Line;

    private Point ProjectStroke(Point target, bool final = false)
    {
        if (!UsingRuler || Document is not { } doc) return target;
        if (strokeAxis == null)
        {
            if (!final && (target - down).Length * Zoom < 5) return down;
            strokeAxis = Ruler.Choose(new(down.X, down.Y), new(target.X, target.Y), doc.Width, doc.Height);
        }
        if (strokeAxis is not { } axis) return target;
        var projected = RulerSettings.Project(new(down.X, down.Y), new(target.X, target.Y), axis);
        return new Point(projected.X, projected.Y);
    }

    private void DrawRuler(DrawingContext drawing, Document doc)
    {
        if (Ruler.Mode == RulerMode.Off) return;
        var guide = new Pen(Solid("#619C6676"), 1 / Zoom);
        double horizon = doc.Height * Ruler.Horizon;
        var horizonPen = new Pen(Solid("#AA9A566E"), 1 / Zoom) { DashStyle = DashStyles.Dash };
        if (Ruler.Mode != RulerMode.Parallel)
            drawing.DrawLine(horizonPen, new(0, horizon), new(doc.Width, horizon));

        if (Ruler.Mode == RulerMode.Parallel)
        {
            var dir = Ruler.Directions(default, doc.Width, doc.Height).First();
            var drawVector = new Vector(dir.X, dir.Y);
            var perpendicular = new Vector(-dir.Y, dir.X);
            double reach = Math.Sqrt((double)doc.Width * doc.Width + (double)doc.Height * doc.Height);
            var center = new Point(doc.Width / 2.0, doc.Height / 2.0);
            for (int i = -4; i <= 4; i++)
            {
                Point origin = center + perpendicular * (i * Math.Min(doc.Width, doc.Height) / 7.0);
                drawing.DrawLine(guide, origin - drawVector * reach, origin + drawVector * reach);
            }
        }
        else
        {
            if (Ruler.Mode == RulerMode.OnePoint) Fan(doc.Width / 2.0);
            else { Fan(Ruler.Left * doc.Width); Fan(Ruler.Right * doc.Width); }
        }

        if ((painting || dragging) && UsingRuler && strokeAxis is { } axis)
        {
            double reach = Math.Max(doc.Width, doc.Height) * 2.0;
            Vector v = new Vector(axis.X, axis.Y) * reach;
            drawing.DrawLine(new Pen(Solid("#C8D3A0AD"), 1 / Zoom), down - v, down + v);
        }

        void Fan(double x)
        {
            var point = new Point(x, horizon);
            for (int i = 0; i <= 4; i++)
            {
                double edge = doc.Width * i / 4.0;
                drawing.DrawLine(guide, point, new(edge, 0));
                drawing.DrawLine(guide, point, new(edge, doc.Height));
            }
            for (int i = 1; i <= 3; i++)
            {
                double edge = doc.Height * i / 4.0;
                drawing.DrawLine(guide, point, new(0, edge));
                drawing.DrawLine(guide, point, new(doc.Width, edge));
            }
            drawing.DrawEllipse(null, horizonPen, point, 5 / Zoom, 5 / Zoom);
        }
    }
}
