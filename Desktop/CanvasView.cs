using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Raint.Core;

namespace Raint.Desktop;

public enum Tool { Brush, Eraser, Smudge, Rectangle, Ellipse, Lasso, Move, Fill, Picker, Hand, Line, Oval, Box, Text, Gradient, Wand, LassoFill, Mixer, Liquify }

public sealed partial class CanvasView : FrameworkElement
{
    private readonly Dictionary<TileKey, BitmapSource> bitmaps = new();
    private readonly Brush checker;
    private readonly Brush desk = Solid("#202329");
    private readonly Pen canvasEdge = new(Solid("#40444D"), 1);
    private Document? document;
    private Point pan;
    private Point down;
    private Point current;
    private Point pointer;
    private Point dragOrigin;
    private Point panOrigin;
    private Point filtered;
    private Point lastDab;
    private Point lastSample;
    private double lastPressure;
    private double untilNext;
    private double strokeDistance;
    private bool painting;
    private bool dragging;
    private bool panning;
    private bool penStroke;
    private bool temporaryEraser;
    private bool space;
    private bool moved;
    private bool disposed;
    private Tool dragTool;
    private readonly List<Dot> lasso = new();
    private double cachedWidth, cachedHeight;
    private double viewRotation;

    public Tool Tool { get; set; }
    public BrushPreset Preset { get; set; } = BrushesDefault;
    private static readonly BrushPreset BrushesDefault = Core.Brushes.BuiltIn[0];
    public uint Color { get; set; } = 0xff302538;
    public uint Secondary { get; set; } = 0xffeee5d9;
    public double Size { get; set; } = 12;
    public double StrokeOpacity { get; set; } = 1;
    public int Stabilizer { get; set; } = 15;
    public int FillTolerance { get; set; } = 20;
    public double PressurePower { get; set; } = .8;
    public bool PressureSize { get; set; } = true;
    public bool PressureOpacity { get; set; } = true;
    public bool InvertZoom { get; set; }
    public bool SampleMerged { get; set; } = true;
    public bool Symmetry { get; set; }
    public bool MirrorView { get; private set; }
    public bool PixelGrid { get; set; }
    public double Zoom { get; private set; } = 1;
    public event Action? ViewChanged;
    public event Action<Point>? PositionChanged;
    public event Action<uint>? ColorPicked;
    public event Action<Point>? TextRequested;

    internal (double Zoom, Point Pan, double Rotation, bool Mirrored) CaptureViewport() => (Zoom, pan, viewRotation, MirrorView);

    internal void RestoreViewport((double Zoom, Point Pan, double Rotation, bool Mirrored) view)
    {
        (Zoom, pan, viewRotation, MirrorView) = view;
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    public Document? Document
    {
        get => document;
        set => AssignDocument(value, preserveView: false);
    }

    private void AssignDocument(Document? value, bool preserveView)
    {
        if (ReferenceEquals(document, value)) return;
        if (document != null) document.PixelsChanged -= Changed;
        document = value;
        if (document != null) document.PixelsChanged += Changed;
        bitmaps.Clear();
        UpdateSize();
        if (!preserveView)
        {
            MirrorView = false;
            viewRotation = 0;
            Fit();
        }
        InvalidateVisual();
    }

    public CanvasView()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        var tile = new DrawingGroup();
        using (var drawing = tile.Open())
        {
            drawing.DrawRectangle(Solid("#D4D3D8"), null, new Rect(0, 0, 20, 20));
            var dark = Solid("#B3B1BA");
            drawing.DrawRectangle(dark, null, new Rect(10, 0, 10, 10));
            drawing.DrawRectangle(dark, null, new Rect(0, 10, 10, 10));
        }
        checker = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 20, 20),
            ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill
        };
        checker.Freeze();
        SizeChanged += (_, _) =>
        {
            if (pan == default || eFirstLayout) { Fit(); eFirstLayout = false; }
            InvalidateVisual();
        };
        LostMouseCapture += (_, _) => { if (!penStroke && (painting || dragging || panning)) End(current, lastPressure); };
        LostStylusCapture += (_, _) => { if (penStroke && (painting || dragging || panning)) { End(current, lastPressure); penStroke = false; } };
    }

    private bool eFirstLayout = true;

    public void Detach()
    {
        if (disposed) return;
        disposed = true;
        if (document != null) document.PixelsChanged -= Changed;
    }

    private static SolidColorBrush Solid(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void UpdateSize()
    {
        cachedWidth = Document?.Width ?? 0;
        cachedHeight = Document?.Height ?? 0;
    }

    private void Changed(IReadOnlyCollection<TileKey>? dirty)
    {
        if (dirty == null) bitmaps.Clear();
        else foreach (var key in dirty) bitmaps.Remove(key);
        if (cachedWidth != Document?.Width || cachedHeight != Document?.Height)
        {
            UpdateSize();
            Fit();
        }
        InvalidateVisual();
    }

    private Matrix ViewMatrix()
    {
        var m = Matrix.Identity;
        m.Translate(-cachedWidth / 2, -cachedHeight / 2);
        m.Scale(MirrorView ? -Zoom : Zoom, Zoom);
        m.Rotate(viewRotation);
        m.Translate(pan.X, pan.Y);
        return m;
    }

    private Point OnCanvas(Point position)
    {
        var m = ViewMatrix();
        m.Invert();
        return m.Transform(position);
    }

    public PixelArea? VisibleArea()
    {
        if (Document is not { } active || ActualWidth < 1 || ActualHeight < 1) return null;
        var inverse = ViewMatrix();
        if (!inverse.HasInverse) return null;
        inverse.Invert();
        var view = new MatrixTransform(inverse).TransformBounds(new Rect(RenderSize));
        int x = Math.Clamp((int)Math.Floor(view.Left), 0, active.Width),
            y = Math.Clamp((int)Math.Floor(view.Top), 0, active.Height);
        int right = Math.Clamp((int)Math.Ceiling(view.Right), x, active.Width),
            bottom = Math.Clamp((int)Math.Ceiling(view.Bottom), y, active.Height);
        return right > x && bottom > y ? new PixelArea(x, y, right, bottom) : null;
    }

    public void Fit()
    {
        if (Document == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        double angle = viewRotation * Math.PI / 180;
        double width = cachedWidth * Math.Abs(Math.Cos(angle)) + cachedHeight * Math.Abs(Math.Sin(angle));
        double height = cachedWidth * Math.Abs(Math.Sin(angle)) + cachedHeight * Math.Abs(Math.Cos(angle));
        Zoom = Math.Max(.025, Math.Min(1, Math.Min((ActualWidth - 56) / width, (ActualHeight - 56) / height)));
        pan = new(ActualWidth / 2, ActualHeight / 2);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void SetZoom(double value, Point? point = null)
    {
        var anchor = point ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var docPoint = OnCanvas(anchor);
        Zoom = Math.Clamp(value, .025, 32);
        pan += anchor - ViewMatrix().Transform(docPoint);
        ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void FlipView() { MirrorView = !MirrorView; InvalidateVisual(); }
    public void RotateView(double degrees) { viewRotation = (viewRotation + degrees) % 360; InvalidateVisual(); }
    public void ResetView() { MirrorView = false; viewRotation = 0; Fit(); }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawRectangle(desk, null, new Rect(RenderSize));
        var doc = Document;
        if (doc == null || ActualWidth == 0 || ActualHeight == 0) return;
        var matrix = ViewMatrix();
        var canvas = new Rect(0, 0, doc.Width, doc.Height);
        var inverse = matrix;
        inverse.Invert();
        var view = new MatrixTransform(inverse).TransformBounds(new Rect(RenderSize));
        var bounds = Rect.Intersect(view, canvas);
        drawing.PushTransform(new MatrixTransform(matrix));
        drawing.DrawRectangle(null, new Pen(canvasEdge.Brush, 1 / Zoom), canvas);
        drawing.PushClip(new RectangleGeometry(canvas));
        if (doc.Paper == 0) drawing.DrawRectangle(checker, null, canvas);
        else drawing.DrawRectangle(new SolidColorBrush(Codec.Color(doc.Paper)), null, canvas);

        DrawOnions(drawing, bounds);
        if (!bounds.IsEmpty)
        {
            int x0 = Math.Max(0, (int)bounds.Left / TileKey.Edge), y0 = Math.Max(0, (int)bounds.Top / TileKey.Edge);
            int x1 = Math.Min((doc.Width - 1) / TileKey.Edge, (int)bounds.Right / TileKey.Edge);
            int y1 = Math.Min((doc.Height - 1) / TileKey.Edge, (int)bounds.Bottom / TileKey.Edge);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var key = new TileKey(x, y);
                var bitmap = DisplayTile(doc, key);
                if (bitmap != null) drawing.DrawImage(bitmap, new Rect(key.Left, key.Top, TileKey.Edge, TileKey.Edge));
            }
            if (PixelGrid && Zoom >= 8)
            {
                var grid = new Pen(Solid("#35525665"), .7 / Zoom);
                for (int x = (int)bounds.Left; x < bounds.Right; x++) drawing.DrawLine(grid, new(x, bounds.Top), new(x, bounds.Bottom));
                for (int y = (int)bounds.Top; y < bounds.Bottom; y++) drawing.DrawLine(grid, new(bounds.Left, y), new(bounds.Right, y));
            }
        }

        if (!Playing)
        {
            DrawRuler(drawing, doc);
            if (Symmetry) drawing.DrawLine(new Pen(Solid("#C07A8B"), 1 / Zoom) { DashStyle = DashStyles.Dash }, new(doc.Width / 2.0, 0), new(doc.Width / 2.0, doc.Height));
            if (doc.Selection is { } selection && !(dragging && IsSelection(dragTool))) DrawSelection(drawing, selection);
            if (dragging && (IsSelection(dragTool) || IsShape(dragTool) || dragTool is Tool.LassoFill or Tool.Gradient))
                DrawPreview(drawing, doc);
        }
        drawing.Pop();
        if (!Playing) DrawTransform(drawing, doc);
        drawing.Pop();
        if (!Playing && IsMouseOver && !panning && !dragging && HasBrushCursor(Tool))
        {
            double r = Math.Max(3, (Tool == Tool.Liquify ? Math.Min(440, Size) : Size) * Zoom / 2);
            drawing.DrawEllipse(null, new Pen(System.Windows.Media.Brushes.Black, 2), pointer, r, r);
            drawing.DrawEllipse(null, new Pen(System.Windows.Media.Brushes.White, .75), pointer, r, r);
        }
    }

    private Pen Outline() => new(System.Windows.Media.Brushes.White, 1 / Zoom) { DashStyle = DashStyles.Dash };

    private void DrawSelection(DrawingContext drawing, Selection s)
    {
        var rect = new Rect(new Point(s.Left, s.Top), new Point(s.Right, s.Bottom));
        var dark = new Pen(System.Windows.Media.Brushes.Black, 1.25 / Zoom);
        var light = Outline();
        if (s.Kind == SelectionKind.Mask)
        {
            var boundary = MaskContour(s);
            drawing.DrawGeometry(null, dark, boundary);
            drawing.DrawGeometry(null, light, boundary);
        }
        else if (s.Kind == SelectionKind.Ellipse)
        {
            var c = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            drawing.DrawEllipse(null, dark, c, rect.Width / 2, rect.Height / 2);
            drawing.DrawEllipse(null, light, c, rect.Width / 2, rect.Height / 2);
        }
        else if (s.Outline is { Length: > 2 } points)
        {
            DrawPolygon(drawing, points, dark);
            DrawPolygon(drawing, points, light);
        }
        else
        {
            drawing.DrawRectangle(null, dark, rect);
            drawing.DrawRectangle(null, light, rect);
        }
    }

    private static void DrawPolygon(DrawingContext drawing, Dot[] points, Pen pen)
    {
        if (points.Length < 2) return;
        var path = new StreamGeometry();
        using (var context = path.Open())
        {
            context.BeginFigure(new(points[0].X, points[0].Y), false, true);
            context.PolyLineTo(points.Skip(1).Select(p => new Point(p.X, p.Y)).ToArray(), true, true);
        }
        drawing.DrawGeometry(null, pen, path);
    }

    private void DrawPreview(DrawingContext drawing, Document doc)
    {
        var light = Outline();
        var rect = new Rect(down, current);
        switch (dragTool)
        {
            case Tool.Lasso:
            case Tool.LassoFill:
                DrawPolygon(drawing, lasso.ToArray(), light);
                break;
            case Tool.Ellipse:
            case Tool.Oval:
                drawing.DrawEllipse(null, light, new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2), rect.Width / 2, rect.Height / 2);
                break;
            case Tool.Rectangle:
            case Tool.Box:
                drawing.DrawRectangle(null, light, rect);
                break;
            default:
                drawing.DrawLine(light, down, current);
                break;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!painting && !dragging)
        {
            SetZoom(Zoom * Math.Pow(1.2, (InvertZoom ? -1 : 1) * e.Delta / 120.0), e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null || penStroke) return;
        Focus();
        if (e.ChangedButton == MouseButton.Middle || e.ChangedButton == MouseButton.Left)
        {
            Start(e.GetPosition(this), 1, e.ChangedButton == MouseButton.Middle);
            if (panning || painting || dragging) CaptureMouse();
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Right)
        {
            var point = OnCanvas(e.GetPosition(this));
            Pick(point);
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.StylusDevice != null || penStroke) return;
        Track(e.GetPosition(this), 1);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.StylusDevice != null || penStroke) return;
        if ((e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Middle) && (painting || dragging || panning))
        {
            End(OnCanvas(e.GetPosition(this)), 1);
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnStylusDown(StylusDownEventArgs e)
    {
        if (e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus) return;
        Focus();
        penStroke = true;
        temporaryEraser = e.Inverted;
        var p = e.GetStylusPoints(this)[^1];
        Start(new Point(p.X, p.Y), p.PressureFactor, false);
        if (painting || dragging || panning) CaptureStylus();
        e.Handled = true;
    }

    protected override void OnStylusMove(StylusEventArgs e)
    {
        if (!penStroke) return;
        foreach (var p in e.GetStylusPoints(this)) Track(new Point(p.X, p.Y), p.PressureFactor, defer: true);
        Document?.Flush();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnStylusUp(StylusEventArgs e)
    {
        if (!penStroke) return;
        End(OnCanvas(e.GetPosition(this)), lastPressure);
        penStroke = false;
        temporaryEraser = false;
        ReleaseStylusCapture();
        e.Handled = true;
    }

    protected override void OnStylusInAirMove(StylusEventArgs e)
    {
        if (!penStroke) Track(e.GetPosition(this), 1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space) { space = true; Cursor = Cursors.Hand; e.Handled = true; }
        else if (e.Key == Key.Escape && Document is { } doc)
        {
            if (painting) doc.Cancel();
            else if (!dragging) doc.Selection = null;
            transformImage = null;
            painting = dragging = panning = false;
            ReleaseMouseCapture();
            ReleaseStylusCapture();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space) { space = false; UpdateCursor(); e.Handled = true; }
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { space = false; UpdateCursor(); }

    public void UpdateCursor()
    {
        Cursor = space || Tool == Tool.Hand ? Cursors.Hand : HasBrushCursor(Tool) ? Cursors.None : Cursors.Cross;
        InvalidateVisual();
    }

    private static bool IsSelection(Tool tool) => tool is Tool.Rectangle or Tool.Ellipse or Tool.Lasso;
    private static bool IsShape(Tool tool) => tool is Tool.Line or Tool.Oval or Tool.Box;
    private static bool HasBrushCursor(Tool tool) => tool is Tool.Brush or Tool.Eraser or Tool.Smudge or Tool.Mixer or Tool.Liquify;

    private void Start(Point position, double pressure, bool middle)
    {
        var doc = Document;
        if (doc == null || Playing) return;
        pointer = position;
        current = down = OnCanvas(position);
        if (middle || space || Tool == Tool.Hand)
        {
            panning = true;
            dragOrigin = position;
            panOrigin = pan;
            Cursor = Cursors.Hand;
            return;
        }
        dragTool = temporaryEraser ? Tool.Eraser : Tool;
        strokeAxis = null;
        switch (dragTool)
        {
            case Tool.Picker: Pick(current); break;
            case Tool.Fill:
                doc.Bucket((int)Math.Floor(current.X), (int)Math.Floor(current.Y), ApplyOpacity(Color), FillTolerance, SampleMerged);
                break;
            case Tool.Wand:
                if (current.X >= 0 && current.X < doc.Width && current.Y >= 0 && current.Y < doc.Height)
                    doc.Selection = doc.SelectContiguous((int)current.X, (int)current.Y, FillTolerance, SampleMerged);
                break;
            case Tool.Move:
                dragging = true;
                StartTransform(doc);
                break;
            case Tool.Text: TextRequested?.Invoke(current); break;
            case Tool.Brush:
            case Tool.Eraser:
            case Tool.Smudge:
            case Tool.Mixer:
            case Tool.Liquify:
                if (dragTool == Tool.Liquify && doc.EditMask) break;
                if (!doc.BeginEdit(allowMask: dragTool != Tool.Liquify)) break;
                doc.ResetSmudge();
                painting = true;
                moved = false;
                filtered = lastSample = lastDab = current;
                strokeDistance = 0;
                lastPressure = Math.Max(.05, pressure);
                if (dragTool != Tool.Liquify) Dab(current, lastPressure);
                untilNext = Spacing(lastPressure);
                doc.Flush();
                break;
            default:
                dragging = true;
                lasso.Clear();
                lasso.Add(new(current.X, current.Y));
                break;
        }
        InvalidateVisual();
    }

    private void Pick(Point point)
    {
        if (Document is not { } doc) return;
        int x = (int)Math.Floor(point.X), y = (int)Math.Floor(point.Y);
        if ((uint)x < doc.Width && (uint)y < doc.Height)
            ColorPicked?.Invoke(Pixels.Straight(doc.Pixel(x, y, SampleMerged)));
    }

    private void Track(Point position, double pressure, bool defer = false)
    {
        pointer = position;
        if (panning)
        {
            pan = panOrigin + (position - dragOrigin);
            InvalidateVisual();
            return;
        }
        current = OnCanvas(position);
        PositionChanged?.Invoke(current);
        if (painting || dragging && dragTool == Tool.Line) current = ProjectStroke(current);
        if (painting)
        {
            moved |= (current - down).Length > 1;
            int strength = Preset.Stabilizer < 0 ? Stabilizer : Preset.Stabilizer;
            double gain = 1 - strength / 130.0 * (1 - .82 * Math.Clamp((current - filtered).Length * Zoom / 32, 0, 1));
            filtered += (current - filtered) * gain;
            if (dragTool == Tool.Liquify) WarpTo(filtered, pressure);
            else StrokeTo(filtered, Math.Max(.01, pressure));
            if (!defer) Document?.Flush();
        }
        if (dragging && dragTool is Tool.Lasso or Tool.LassoFill && (current - new Point(lasso[^1].X, lasso[^1].Y)).Length > Math.Max(1, 2 / Zoom))
            lasso.Add(new(current.X, current.Y));
        if (!defer) InvalidateVisual();
    }

    private double Pressure(double p) => penStroke ? Math.Pow(Math.Clamp(p, 0, 1), PressurePower) : 1;
    private double Diameter(double p)
    {
        double minimum = Math.Clamp(Preset.MinimumPressureSize, 0, 1);
        return Size * (PressureSize && penStroke ? minimum + (1 - minimum) * Pressure(p) : 1);
    }
    private double Spacing(double p) => Math.Max(.5, Diameter(p) * Preset.Spacing);

    private void Dab(Point point, double pressure)
    {
        var brush = dragTool == Tool.Eraser && BrushCatalog.FamilyOf(Preset) != BrushFamily.Erasers
            ? Core.Brushes.BuiltIn[3] : Preset;
        var doc = Document!;
        bool erase = dragTool == Tool.Eraser, smudge = dragTool == Tool.Smudge,
            mixer = dragTool == Tool.Mixer || dragTool == Tool.Brush && brush.Dynamics?.Wet == true;
        double alpha = (smudge || mixer ? StrokeOpacity : 1) * (PressureOpacity && penStroke ? .18 + .82 * Pressure(pressure) : 1);
        strokeDistance += (point - lastDab).Length;
        double taper = dragTool == Tool.Brush && brush.StartTaper > 0
            ? .14 + .86 * Math.Clamp(strokeDistance / brush.StartTaper, 0, 1) : 1;
        double size = Math.Max(.5, Diameter(pressure) * taper);
        var vector = point - lastDab;
        double heading = Math.Atan2(vector.Y, vector.X) * 180 / Math.PI;
        double physical = Pressure(pressure);
        doc.Stamp(point.X, point.Y, size, brush, Color, alpha, erase, smudge, StrokeOpacity, mixer, heading, physical);
        if (Symmetry && !smudge && !mixer && Math.Abs(doc.Width - 2 * point.X) > .5)
            doc.Stamp(doc.Width - point.X, point.Y, size, brush with { Angle = -brush.Angle }, Color, alpha,
                erase, false, StrokeOpacity, heading: 180 - heading, penPressure: physical);
        lastDab = point;
    }

    private void WarpTo(Point target, double pressure)
    {
        var delta = target - lastSample;
        double length = delta.Length;
        if (length < .18) return;
        double size = Math.Max(4, Diameter(pressure));
        int count = (int)Math.Clamp(Math.Ceiling(length / Math.Max(2, size * .20)), 1, 18);
        var step = delta / count;
        for (int i = 1; i <= count; i++)
        {
            var current = lastSample + step * i;
            Document!.WarpPush(current.X, current.Y, step.X, step.Y, size, StrokeOpacity);
        }
        lastSample = target;
        lastPressure = pressure;
    }

    private void StrokeTo(Point target, double pressure)
    {
        Vector vector = target - lastSample;
        double length = vector.Length;
        if (length < .001) return;
        double offset = untilNext;
        while (offset <= length)
        {
            double t = offset / length;
            double p = lastPressure + (pressure - lastPressure) * t;
            Dab(lastSample + vector * t, p);
            offset += Spacing(p);
        }
        untilNext = offset - length;
        lastSample = target;
        lastPressure = pressure;
    }

    private uint ApplyOpacity(uint color) => (color & 0x00ffffffu) | ((uint)(Pixels.A(color) * StrokeOpacity + .5) << 24);

    private void End(Point pos, double pressure)
    {
        var doc = Document;
        if (doc == null) return;
        if (panning) { panning = false; UpdateCursor(); return; }
        if (painting || dragging && dragTool == Tool.Line) pos = ProjectStroke(pos, final: true);
        current = pos;
        if (painting)
        {
            painting = false;
            if (moved || (pos - down).Length > 1)
            {
                if (dragTool == Tool.Liquify) WarpTo(pos, pressure);
                else
                {
                    StrokeTo(pos, Math.Max(.01, pressure));
                    if ((pos - lastDab).Length > .3) Dab(pos, pressure);
                }
            }
            doc.Commit();
        }
        if (dragging)
        {
            dragging = false;
            var rect = new Rect(down, pos);
            if (IsSelection(dragTool) || dragTool == Tool.LassoFill)
            {
                if (dragTool is Tool.Lasso or Tool.LassoFill && lasso.Count > 2)
                {
                    var region = doc.MakeLasso(lasso.ToArray());
                    if (dragTool == Tool.LassoFill) doc.FillRegion(ApplyOpacity(Color), region);
                    else doc.Selection = region;
                }
                else if (dragTool is Tool.Rectangle or Tool.Ellipse && rect.Width > 1 && rect.Height > 1)
                    doc.Selection = new(dragTool == Tool.Ellipse ? SelectionKind.Ellipse : SelectionKind.Rectangle,
                        (int)Math.Floor(rect.Left), (int)Math.Floor(rect.Top), (int)Math.Ceiling(rect.Right), (int)Math.Ceiling(rect.Bottom));
                else if (dragTool != Tool.LassoFill) doc.Selection = null;
            }
            else if (dragTool == Tool.Move)
            {
                EndTransform(doc, pos);
            }
            else if (dragTool == Tool.Gradient && (pos - down).Length >= 1)
                doc.Gradient(new(down.X, down.Y), new(pos.X, pos.Y), ApplyOpacity(Color), ApplyOpacity(Secondary));
            else if (IsShape(dragTool) && doc.BeginEdit())
            {
                double rx = rect.Width / 2, ry = rect.Height / 2;
                Point center = new(rect.Left + rx, rect.Top + ry);
                if (dragTool == Tool.Line) Segment(down, pos);
                else if (dragTool == Tool.Box)
                {
                    Segment(rect.TopLeft, rect.TopRight); Segment(rect.TopRight, rect.BottomRight);
                    Segment(rect.BottomRight, rect.BottomLeft); Segment(rect.BottomLeft, rect.TopLeft);
                }
                else
                {
                    int count = Math.Max(12, (int)(2 * Math.PI * Math.Max(rx, ry) / Spacing(1)));
                    for (int i = 0; i < count; i++)
                    {
                        double angle = 2 * Math.PI * i / count;
                        Dab(new(center.X + rx * Math.Cos(angle), center.Y + ry * Math.Sin(angle)), 1);
                    }
                }
                doc.Commit();
            }
        }
        InvalidateVisual();

        void Segment(Point a, Point b)
        {
            var v = b - a;
            int count = Math.Max(1, (int)Math.Ceiling(v.Length / Spacing(1)));
            for (int i = 0; i <= count; i++) Dab(a + v * (i / (double)count), 1);
        }
    }
}
