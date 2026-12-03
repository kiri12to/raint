using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Raint.Desktop;

public sealed class ColorWheel : FrameworkElement
{
    private BitmapSource? ring;
    private BitmapSource? square;
    private double squareHue = -1;
    private double hue, saturation, value = 1;
    private byte alpha = 255;
    private int dragging;
    public event Action<uint>? Changed;

    public void Set(uint argb)
    {
        var hsv = ToHsv(Codec.Color(argb));
        if (hsv.S > .0001) hue = hsv.H;
        saturation = hsv.S;
        value = hsv.V;
        alpha = (byte)(argb >> 24);
        InvalidateVisual();
    }

    public static (double H, double S, double V) ToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        double h = d == 0 ? 0 : max == r ? (g - b) / d : max == g ? 2 + (b - r) / d : 4 + (r - g) / d;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }

    public static Color FromHsv(double hue, double saturation, double value, byte alpha = 255)
    {
        hue = (hue % 360 + 360) % 360 / 60;
        double c = saturation * value, x = c * (1 - Math.Abs(hue % 2 - 1)), m = value - c;
        (double r, double g, double b) = (int)hue switch
        {
            0 => (c, x, 0d), 1 => (x, c, 0d), 2 => (0d, c, x),
            3 => (0d, x, c), 4 => (x, 0d, c), _ => (c, 0d, x)
        };
        return Color.FromArgb(alpha, Byte(r + m), Byte(g + m), Byte(b + m));
        static byte Byte(double f) => (byte)(Math.Clamp(f, 0, 1) * 255 + .5);
    }

    private double Side => Math.Max(1, Math.Min(ActualWidth, ActualHeight) - 5);
    private Point Center => new(ActualWidth / 2, ActualHeight / 2);
    private Rect Inner => new(Center.X - Side * .267, Center.Y - Side * .267, Side * .534, Side * .534);

    protected override void OnRender(DrawingContext drawing)
    {
        var baseRect = new Rect(Center.X - Side / 2, Center.Y - Side / 2, Side, Side);
        ring ??= BuildRing();
        if (square == null || Math.Abs(squareHue - hue) > .1) { square = BuildSquare(hue); squareHue = hue; }
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        drawing.DrawImage(ring, baseRect);
        drawing.DrawImage(square, Inner);
        double rad = hue * Math.PI / 180;
        Point p = Center + new Vector(Math.Cos(rad), Math.Sin(rad)) * (Side * .444);
        Mark(drawing, p, 5.5);
        Mark(drawing, new Point(Inner.Left + saturation * Inner.Width, Inner.Bottom - value * Inner.Height), 4);
    }

    private static void Mark(DrawingContext drawing, Point p, double radius)
    {
        drawing.DrawEllipse(null, new Pen(Brushes.Black, 2.8), p, radius, radius);
        drawing.DrawEllipse(null, new Pen(Brushes.White, 1.3), p, radius, radius);
    }

    private static BitmapSource BuildRing()
    {
        const int size = 192;
        var data = new uint[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            double dx = (x + .5) / size - .5, dy = (y + .5) / size - .5;
            double radius = Math.Sqrt(dx * dx + dy * dy);
            double coverage = Math.Clamp(Math.Min(.496 - radius, radius - .39) * size + .5, 0, 1);
            if (coverage <= 0) continue;
            data[y * size + x] = Core.Pixels.FromStraight(Codec.Value(FromHsv(Math.Atan2(dy, dx) * 180 / Math.PI, .88, .95, (byte)(coverage * 255))));
        }
        return Codec.Bitmap(size, size, data);
    }

    private static BitmapSource BuildSquare(double hue)
    {
        const int size = 112;
        var data = new uint[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            data[y * size + x] = Codec.Value(FromHsv(hue, x / (size - 1.0), 1 - y / (size - 1.0)));
        return Codec.Bitmap(size, size, data);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Point point = e.GetPosition(this);
        if (Inner.Contains(point)) dragging = 1;
        else if ((point - Center).Length >= Side * .36 && (point - Center).Length <= Side * .53) dragging = 2;
        if (dragging == 0) return;
        CaptureMouse();
        Pick(point);
        e.Handled = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) { if (dragging > 0 && IsMouseCaptured) Pick(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (dragging == 0) return;
        dragging = 0;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    private void Pick(Point point)
    {
        if (dragging == 1)
        {
            saturation = Math.Clamp((point.X - Inner.X) / Inner.Width, 0, 1);
            value = Math.Clamp((Inner.Bottom - point.Y) / Inner.Height, 0, 1);
        }
        else hue = (Math.Atan2(point.Y - Center.Y, point.X - Center.X) * 180 / Math.PI + 360) % 360;
        Changed?.Invoke(Codec.Value(FromHsv(hue, saturation, value, alpha)));
        InvalidateVisual();
    }
}
