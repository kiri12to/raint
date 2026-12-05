using System.Windows;
using System.Windows.Input;

namespace Raint.Desktop;

internal static class NumberDrag
{
    internal readonly record struct Range(double Minimum, double Maximum, double Step = 1);

    internal static void Attach(FrameworkElement handle, Func<Range> range, Func<double> read, Action<double> change,
        Action? click = null, Func<bool>? start = null, Action? finish = null)
    {
        handle.Cursor = Cursors.SizeWE;
        string hint = "Drag left or right to adjust. Hold Shift for finer control.";
        handle.ToolTip = handle.ToolTip is string tip ? $"{tip}\n{hint}" : hint;
        bool tracking = false, dragging = false, fine = false;
        Point down = default;
        double initial = 0, last = 0;
        Range limits = default;

        void Complete()
        {
            if (!tracking) return;
            tracking = false;
            if (dragging)
            {
                dragging = false;
                finish?.Invoke();
            }
        }

        handle.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!handle.IsEnabled || !handle.CaptureMouse()) return;
            tracking = true;
            dragging = false;
            down = e.GetPosition(null);
            initial = last = read();
            limits = range();
            fine = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            e.Handled = true;
        };
        handle.PreviewMouseMove += (_, e) =>
        {
            if (!tracking || e.LeftButton != MouseButtonState.Pressed) return;
            e.Handled = true;
            Point position = e.GetPosition(null);
            double distance = position.X - down.X;
            if (!dragging)
            {
                if (Math.Abs(distance) < SystemParameters.MinimumHorizontalDragDistance) return;
                if (start?.Invoke() == false) { handle.ReleaseMouseCapture(); return; }
                dragging = true;
            }
            bool finer = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            if (finer != fine)
            {
                fine = finer;
                initial = last;
                down = position;
                return;
            }
            double value = Adjust(initial, distance, limits, fine);
            if (value == last) return;
            last = value;
            change(value);
        };
        handle.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!tracking) return;
            bool tapped = !dragging && new Rect(handle.RenderSize).Contains(e.GetPosition(handle));
            Complete();
            handle.ReleaseMouseCapture();
            e.Handled = true;
            if (tapped) click?.Invoke();
        };
        handle.LostMouseCapture += (_, _) => Complete();
    }

    internal static double Adjust(double initial, double distance, Range range, bool fine)
    {
        double travel = Math.Max(0, Math.Abs(distance) - 3);
        double extra = Math.Max(0, travel - 85);
        double steps = Math.Round(fine ? travel / 18 : travel / 3 + extra * extra / 180,
            MidpointRounding.AwayFromZero);
        return Math.Clamp(Math.Round(initial + Math.CopySign(steps * range.Step, distance), 6), range.Minimum, range.Maximum);
    }
}
