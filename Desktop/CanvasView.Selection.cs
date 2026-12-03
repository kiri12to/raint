using System.Windows;
using System.Windows.Media;
using Raint.Core;

namespace Raint.Desktop;

public sealed partial class CanvasView
{
    private Selection? contouredSelection;
    private StreamGeometry? selectionContour;

    private StreamGeometry MaskContour(Selection selection)
    {
        if (ReferenceEquals(contouredSelection, selection) && selectionContour != null) return selectionContour;
        contouredSelection = selection;
        var geometry = new StreamGeometry();
        int step = Math.Max(1, Math.Max(selection.Right - selection.Left, selection.Bottom - selection.Top) / 750);
        using (var path = geometry.Open())
        {
            for (int y = selection.Top; y <= selection.Bottom; y += step)
            {
                int start = -1;
                for (int x = selection.Left; x <= selection.Right; x += step)
                {
                    bool boundary = x < selection.Right && Sample(x, y - step) != Sample(x, y);
                    if (boundary && start < 0) start = x;
                    if (!boundary && start >= 0) { Line(new(start, y), new(x, y)); start = -1; }
                }
                if (start >= 0) Line(new(start, y), new(selection.Right, y));
            }
            for (int x = selection.Left; x <= selection.Right; x += step)
            {
                int start = -1;
                for (int y = selection.Top; y <= selection.Bottom; y += step)
                {
                    bool boundary = y < selection.Bottom && Sample(x - step, y) != Sample(x, y);
                    if (boundary && start < 0) start = y;
                    if (!boundary && start >= 0) { Line(new(x, start), new(x, y)); start = -1; }
                }
                if (start >= 0) Line(new(x, start), new(x, selection.Bottom));
            }

            bool Sample(int x, int y) => x >= selection.Left && x < selection.Right && y >= selection.Top && y < selection.Bottom
                && selection.Contains(Math.Min(selection.Right - 1, x + step / 2), Math.Min(selection.Bottom - 1, y + step / 2));
            void Line(Point a, Point b) { path.BeginFigure(a, false, false); path.LineTo(b, true, false); }
        }
        geometry.Freeze();
        return selectionContour = geometry;
    }
}
