using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Raint.Desktop;

public partial class Studio
{
    private void Reference()
    {
        var dialog = new OpenFileDialog { Filter = ImportFilter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var bitmap = Codec.OpenBitmap(dialog.FileName);
            string name = Path.GetFileNameWithoutExtension(dialog.FileName);
            OpenReferenceWindow(bitmap, name).Show();
        }
        catch (Exception error) { Problem("Could not load the reference", error); }
    }

    private Window OpenReferenceWindow(BitmapSource source, string name)
    {
        var view = new ReferenceViewport(source, C("Field"));
        var reference = new Window
        {
            Title = "Reference · " + name, Owner = this, ShowInTaskbar = false,
            Width = 380, Height = 410, MinWidth = 310, MinHeight = 200,
            Background = C("Chrome"), Foreground = C("Text"), WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var root = new DockPanel();
        var bar = new DockPanel { Margin = new(7), LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        Button AddButton(string label, string hint, Action action, Dock dock)
        {
            var button = new Button { Content = label, ToolTip = hint, Style = (Style)FindResource(typeof(Button)), Margin = new(0, 0, 4, 0) };
            button.Click += (_, _) => action();
            DockPanel.SetDock(button, dock);
            bar.Children.Add(button);
            return button;
        }
        AddButton("−", "Zoom out", () => view.ZoomBy(1 / 1.25), Dock.Left);
        AddButton("+", "Zoom in", () => view.ZoomBy(1.25), Dock.Left);
        AddButton("Fit", "Reset image position and fit it in the window", view.Fit, Dock.Left);
        AddButton("Use as layer", "Add this image to the current canvas at 40% opacity", () =>
        {
            try
            {
                ImportImageLayer(source, name, 102);
                Activate();
                FocusCanvas();
            }
            catch (Exception error) { Problem("Could not import the reference as a layer", error); }
        }, Dock.Right);
        var opacity = new Slider { Minimum = 10, Maximum = 100, Value = 100, MinWidth = 42,
            VerticalAlignment = VerticalAlignment.Center, Margin = new(5, 0, 8, 0), ToolTip = "Reference opacity" };
        System.Windows.Automation.AutomationProperties.SetName(opacity, "Reference opacity");
        opacity.ValueChanged += (_, _) => view.Fade = opacity.Value / 100;
        bar.Children.Add(opacity);
        root.Children.Add(view);
        reference.Content = root;
        return reference;
    }

    private bool ImportImageLayer(BitmapSource source, string name, byte opacity)
    {
        if (!CanCommand()) { Report("Open an editable canvas to import an image layer"); return false; }
        var fitted = FitLayerImage(source, Doc.Width, Doc.Height);
        var image = Codec.Decode(fitted);
        if (!Doc.ImportLayer(name, image.Width, image.Height, image.Pixels, opacity))
        {
            Report("There is no room to add a layer here");
            return false;
        }
        Report("Imported as a layer");
        return true;
    }

    internal static BitmapSource FitLayerImage(BitmapSource source, int width, int height)
    {
        double scale = Math.Min(width / (double)source.PixelWidth, height / (double)source.PixelHeight);
        if (scale >= 1) return source;
        double x = Math.Max(1, Math.Floor(source.PixelWidth * scale)) / source.PixelWidth;
        double y = Math.Max(1, Math.Floor(source.PixelHeight * scale)) / source.PixelHeight;
        var fitted = new TransformedBitmap(source, new ScaleTransform(x, y));
        fitted.Freeze();
        return fitted;
    }
}

internal sealed class ReferenceViewport : FrameworkElement
{
    private readonly BitmapSource source;
    private readonly Brush background;
    private Point origin, dragStart;
    private double scale = 1, opacity = 1;
    private bool fit = true;

    internal ReferenceViewport(BitmapSource source, Brush background)
    {
        this.source = source;
        this.background = background;
        ClipToBounds = true;
        Cursor = Cursors.Hand;
        ToolTip = "Drag to move the image. Scroll to zoom.";
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => { if (fit) Fit(); };
    }

    internal Rect ImageBounds => new(origin, new Size(source.PixelWidth * scale, source.PixelHeight * scale));
    internal double Fade { set { opacity = value; InvalidateVisual(); } }

    internal void Fit()
    {
        fit = true;
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        scale = Math.Min(Math.Max(1, ActualWidth - 14) / source.PixelWidth, Math.Max(1, ActualHeight - 14) / source.PixelHeight);
        origin = new((ActualWidth - source.PixelWidth * scale) / 2, (ActualHeight - source.PixelHeight * scale) / 2);
        InvalidateVisual();
    }

    internal void ZoomBy(double factor) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), factor);

    private void ZoomAt(Point anchor, double factor)
    {
        fit = false;
        double wholeImage = Math.Min(Math.Max(1, ActualWidth) / source.PixelWidth, Math.Max(1, ActualHeight) / source.PixelHeight);
        double next = Math.Clamp(scale * factor, wholeImage / 10, Math.Max(16, wholeImage * 4));
        origin = anchor - (anchor - origin) * (next / scale);
        scale = next;
        InvalidateVisual();
    }

    internal void PanBy(Vector offset)
    {
        fit = false;
        origin += offset;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(background, null, new Rect(RenderSize));
        drawing.PushOpacity(opacity);
        drawing.DrawImage(source, ImageBounds);
        drawing.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs args)
    {
        dragStart = args.GetPosition(this);
        args.Handled = CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        if (!IsMouseCaptured) return;
        var next = args.GetPosition(this);
        PanBy(next - dragStart);
        dragStart = next;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs args)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs args)
    {
        ZoomAt(args.GetPosition(this), Math.Pow(1.12, args.Delta / 120.0));
        args.Handled = true;
    }
}
