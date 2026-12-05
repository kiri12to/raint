using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Raint.Core;

namespace Raint.Desktop;

internal sealed class EffectShelf : Window
{
    internal sealed record Parameter(string Name, double Min, double Max, double Value, double Step = 1);
    internal sealed record Spec(EffectKind Kind, string Label, string Group, Parameter[] Values, string? First = null, string? Second = null,
        uint Color1 = 0xff29151c, uint Color2 = 0xffffdec6);
    internal static readonly Spec[] Catalog =
    {
        new(EffectKind.Brightness, "Brightness & contrast", "Color", new[] { P("Brightness", -100, 100, 10), P("Contrast", -100, 100, 18) }),
        new(EffectKind.Curve, "Tone curve", "Color", new[] { P("Shadows", 0, 255, 55), P("Midtones", 0, 255, 128), P("Highlights", 0, 255, 207) }),
        new(EffectKind.Hsl, "Hue / saturation / lightness", "Color", new[] { P("Hue", -180, 180, 0), P("Saturation", -100, 100, 20), P("Lightness", -100, 100, 0) }),
        new(EffectKind.Balance, "Color balance", "Color", new[] { P("Cyan–red", -100, 100, 15), P("Magenta–green", -100, 100, 0), P("Yellow–blue", -100, 100, -5) }),
        new(EffectKind.ExtractLines, "Extract line drawing", "Detail", new[] { P("Paper cutoff", 60, 255, 240), P("Ink cutoff", 0, 175, 28) }, "Ink"),
        new(EffectKind.Handwriting, "Find handwriting edges", "Detail", new[] { P("Strength", 1, 200, 105), P("Noise floor", 0, 100, 18) }, "Ink"),
        new(EffectKind.Edges, "Find edges", "Detail", new[] { P("Strength", 1, 200, 120), P("Noise floor", 0, 100, 12) }, "Ink"),
        new(EffectKind.InkColor, "Change drawing color", "Color", new[] { P("Opacity", 1, 100, 100) }, "Ink", Color1: 0xffc42643),
        new(EffectKind.MonoColor, "Mono color", "Color", Array.Empty<Parameter>(), "Tint", Color1: 0xffd37971),
        new(EffectKind.Gray, "Grayscale", "Color", Array.Empty<Parameter>()),
        new(EffectKind.Threshold, "Black & white", "Color", new[] { P("Threshold", 0, 255, 135) }),
        new(EffectKind.Posterize, "Posterize", "Color", new[] { P("Levels", 2, 32, 5) }),
        new(EffectKind.Invert, "Invert color", "Color", Array.Empty<Parameter>()),
        new(EffectKind.GradientMap, "Gradient map", "Color", new[] { P("Strength", 0, 100, 100), P("Midtone bias", .25, 4, 1, .05) }, "Shadows", "Highlights", 0xff3a0f20, 0xffffd8bc),
        new(EffectKind.Levels, "Levels", "Color", new[] { P("Input black", 0, 254, 20), P("Input white", 1, 255, 239), P("Gamma", .1, 5, 1, .05) }),
        new(EffectKind.ReplaceColor, "Replace color", "Color", new[] { P("Tolerance", 0, 442, 45), P("Soft range", 0, 220, 30) }, "From", "To", 0xffab4b5b, 0xff62345a),
        new(EffectKind.Gaussian, "Gaussian blur", "Blur", new[] { P("Radius", 1, 32, 7) }),
        new(EffectKind.Zoom, "Zooming blur", "Blur", new[] { P("Strength", 1, 75, 14), P("Center X %", 0, 100, 50), P("Center Y %", 0, 100, 50) }),
        new(EffectKind.Motion, "Motion blur", "Blur", new[] { P("Length", 1, 180, 24), P("Angle", -180, 180, 20) }),
        new(EffectKind.Spin, "Spin blur", "Blur", new[] { P("Angle", 1, 90, 16), P("Center X %", 0, 100, 50), P("Center Y %", 0, 100, 50) }),
        new(EffectKind.Lens, "Lens blur", "Blur", new[] { P("Radius", 1, 50, 11) }),
        new(EffectKind.Sharpen, "Sharpen", "Detail", new[] { P("Strength", 0, 240, 48) }),
        new(EffectKind.Grain, "Film grain", "Style", new[] { P("Strength", 0, 75, 15) }),
        new(EffectKind.Vignette, "Vignette", "Style", new[] { P("Strength", 0, 100, 46), P("Center reach", 0, 95, 49) }),
        new(EffectKind.Mosaic, "Mosaic", "Style", new[] { P("Cell size", 1, 96, 12) }),
        new(EffectKind.Emboss, "Emboss", "Style", new[] { P("Depth", 0, 170, 76) }),
        new(EffectKind.Halftone, "Halftone", "Style", new[] { P("Size", 2, 40, 7), P("Angle", -180, 180, 30) }, "Ink"),
        new(EffectKind.Exposure, "Exposure", "Color", new[] { P("Stops", -4, 4, .45, .05) }),
        new(EffectKind.Vibrance, "Vibrance", "Color", new[] { P("Strength", -100, 100, 25) }),
        new(EffectKind.Temperature, "Temperature & tint", "Color", new[] { P("Warmth", -100, 100, 16), P("Tint", -100, 100, 0) })
    };

    private readonly Document original;
    private readonly Document source;
    private readonly CanvasView canvas;
    private readonly ListBox cards;
    private readonly ComboBox category;
    private readonly StackPanel controls;
    private readonly Button apply;
    private readonly CheckBox preview;
    private readonly CheckBox duplicate;
    private readonly TextBlock stateText;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(145) };
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? queued;
    private readonly Dictionary<EffectKind, ImageSource> images = new();
    private ImageSource? baseImage;
    private Spec? active;
    private readonly List<Slider> values = new();
    private TextBox? first, second;
    private PolylineCurve? curve;
    private bool applying, closed;
    internal Document.RasterPatch? Result { get; private set; }
    internal bool ApplyToCopy => duplicate.IsChecked == true;
    private static Parameter P(string text, double min, double max, double value, double step = 1) => new(text, min, max, value, step);

    internal EffectShelf(Window owner, Document original, CanvasView canvas)
    {
        this.original = original;
        this.canvas = canvas;
        source = original.Snapshot();
        source.Selection = original.Selection;
        Owner = owner;
        Title = "Effects";
        Width = 432; Height = 686; MinHeight = 520; MinWidth = 400;
        MaxHeight = Math.Max(520, SystemParameters.WorkArea.Height - 55);
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(SystemParameters.WorkArea.Left, Math.Min(owner.Left + owner.ActualWidth - Width - 28, SystemParameters.WorkArea.Right - Width));
        Top = Math.Min(Math.Max(SystemParameters.WorkArea.Top, owner.Top + 85), Math.Max(0, SystemParameters.WorkArea.Bottom - Math.Min(Height, MaxHeight)));
        FontFamily = owner.FontFamily; FontSize = 13;
        Background = Get("Panel"); Foreground = Get("Text");
        UseLayoutRounding = true;
        foreach (Type type in new[] { typeof(Button), typeof(TextBox), typeof(ListBox), typeof(ListBoxItem), typeof(ComboBox), typeof(ComboBoxItem), typeof(CheckBox), typeof(ScrollBar) })
            if (owner.TryFindResource(type) is Style style) Resources[type] = style;

        var layout = new Grid { Margin = new(13) };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star), MinHeight = 135 });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        Content = layout;

        category = new ComboBox { ItemsSource = new[] { "All effects", "Color", "Blur", "Detail", "Style" }, SelectedIndex = 0, Margin = new(0, 0, 0, 8) };
        layout.Children.Add(category);
        cards = new ListBox { Margin = new(0, 0, 0, 9) };
        var wrap = new FrameworkElementFactory(typeof(WrapPanel));
        wrap.SetValue(WrapPanel.ItemWidthProperty, 118d);
        cards.ItemsPanel = new ItemsPanelTemplate(wrap);
        ScrollViewer.SetCanContentScroll(cards, false);
        ScrollViewer.SetHorizontalScrollBarVisibility(cards, ScrollBarVisibility.Disabled);
        Grid.SetRow(cards, 1); layout.Children.Add(cards);

        controls = new StackPanel();
        var options = new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 240 };
        Grid.SetRow(options, 2); layout.Children.Add(options);
        var settings = new DockPanel { Margin = new(0, 9, 0, 5) };
        preview = new CheckBox { Content = "Preview", IsChecked = true, VerticalContentAlignment = VerticalAlignment.Center };
        duplicate = new CheckBox { Content = "Apply to a copy", Margin = new(14, 0, 0, 0),
            ToolTip = "Keep the original layer hidden underneath the filtered copy.", IsEnabled = original.Layers.Count < Document.LayerLimit };
        settings.Children.Add(preview); settings.Children.Add(duplicate);
        Grid.SetRow(settings, 3); layout.Children.Add(settings);

        var footer = new DockPanel { LastChildFill = true };
        apply = new Button { Content = "Apply", MinWidth = 72, Margin = new(5, 0, 0, 0), IsEnabled = false };
        var cancel = new Button { Content = "Cancel", MinWidth = 70, IsCancel = true };
        DockPanel.SetDock(apply, Dock.Right); DockPanel.SetDock(cancel, Dock.Right);
        footer.Children.Add(apply); footer.Children.Add(cancel);
        stateText = new TextBlock { Foreground = Get("Muted"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        footer.Children.Add(stateText);
        Grid.SetRow(footer, 4); layout.Children.Add(footer);

        category.SelectionChanged += (_, _) => Rebuild();
        cards.SelectionChanged += (_, _) => SelectEffect();
        preview.Click += (_, _) => Schedule();
        apply.Click += (_, _) => Apply();
        timer.Tick += (_, _) => { timer.Stop(); RenderPreview(); };
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            queued?.Cancel();
            lifetime.Cancel();
            lifetime.Dispose();
            canvas.SetFrame(original);
        };
        Rebuild();
        Loaded += (_, _) => LoadThumbnails();
    }

    private Brush Get(string name) => (Brush)Owner.FindResource(name);

    private void Rebuild()
    {
        var previous = active;
        var group = category.SelectedItem as string;
        cards.Items.Clear();
        AddCard(null, "Original", baseImage);
        foreach (var item in Catalog.Where(p => group == "All effects" || p.Group == group))
            AddCard(item, item.Label, images.GetValueOrDefault(item.Kind));
        cards.SelectedItem = cards.Items.OfType<ListBoxItem>().FirstOrDefault(x => Equals(x.Tag, previous)) ?? cards.Items[0];
    }

    private void AddCard(Spec? spec, string label, ImageSource? bitmap)
    {
        var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, Height = 43, Margin = new(2), SnapsToDevicePixels = true };
        var tile = new Border { Child = image, Background = Get("Chrome"), BorderBrush = Get("Edge"), BorderThickness = new(1), CornerRadius = new(3) };
        var text = new TextBlock { Text = label, Foreground = Get("Text"), FontSize = 11,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Height = 29, Margin = new(0, 4, 0, 0) };
        var body = new StackPanel { Margin = new(3) };
        body.Children.Add(tile); body.Children.Add(text);
        cards.Items.Add(new ListBoxItem { Content = body, Tag = spec, Margin = new(0, 0, 4, 3), ToolTip = label });
    }

    private void SelectEffect()
    {
        active = (cards.SelectedItem as ListBoxItem)?.Tag as Spec;
        controls.Children.Clear();
        values.Clear();
        first = second = null; curve = null;
        apply.IsEnabled = active != null && !applying;
        if (active != null)
        {
            controls.Children.Add(new TextBlock { Text = active.Label, FontWeight = FontWeights.SemiBold,
                Foreground = Get("Text"), Margin = new(0, 0, 0, 5) });
            if (active.Kind == EffectKind.Curve)
            {
                curve = new PolylineCurve { Height = 78, Margin = new(0, 0, 0, 5) };
                controls.Children.Add(curve);
            }
            foreach (var param in active.Values)
            {
                var slider = new Slider { Minimum = param.Min, Maximum = param.Max, Value = param.Value,
                    TickFrequency = param.Step, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
                var number = new TextBlock { Text = param.Value.ToString("0.##"), Foreground = Get("Muted"), Width = 42,
                    VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };
                var row = MakeRow(param.Name, slider, number);
                NumberDrag.Range Range() => new(param.Min, param.Max, param.Step);
                NumberDrag.Attach(number, Range, () => slider.Value, v => slider.Value = v);
                NumberDrag.Attach((FrameworkElement)row.Children[0], Range, () => slider.Value, v => slider.Value = v);
                values.Add(slider);
                controls.Children.Add(row);
                slider.ValueChanged += (_, _) =>
                {
                    number.Text = slider.Value.ToString("0.##");
                    UpdateCurve();
                    Schedule();
                };
            }
            if (active.First != null) first = ColorField(active.First, active.Color1);
            if (active.Second != null) second = ColorField(active.Second, active.Color2);
            UpdateCurve();
        }
        Schedule();
    }

    private TextBox ColorField(string label, uint initial)
    {
        var box = new TextBox { Text = $"#{initial & 0xffffff:X6}", MaxLength = 7, Width = 86, HorizontalAlignment = HorizontalAlignment.Right };
        controls.Children.Add(MakeRow(label, box));
        box.TextChanged += (_, _) => Schedule();
        return box;
    }

    private Grid MakeRow(string label, FrameworkElement field, FrameworkElement? value = null)
    {
        var row = new Grid { Margin = new(0, 0, 0, 4), MinHeight = 21 };
        row.ColumnDefinitions.Add(new() { Width = new(122) });
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = label, Foreground = Get("Text"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1); row.Children.Add(field);
        if (value != null) { Grid.SetColumn(value, 2); row.Children.Add(value); }
        return row;
    }

    private EffectRecipe? Recipe()
    {
        if (active == null) return null;
        uint? one = Read(first, active.Color1), two = Read(second, active.Color2);
        if (one == null || two == null) return null;
        var recipe = new EffectRecipe(active.Kind, At(0), At(1), At(2), one.Value, two.Value);
        if (active.Kind == EffectKind.Levels && recipe.A >= recipe.B) return null;
        return recipe;

        double At(int index) => index < values.Count ? values[index].Value : 0;
        static uint? Read(TextBox? field, uint fallback)
        {
            if (field == null) return fallback;
            string text = field.Text.Trim().TrimStart('#');
            return text.Length == 6 && uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color)
                ? color | 0xff000000u : null;
        }
    }

    private void UpdateCurve()
    {
        if (curve == null || values.Count != 3) return;
        curve.Points = new[] { 0d, values[0].Value, values[1].Value, values[2].Value, 255d };
        curve.InvalidateVisual();
    }

    private void Schedule()
    {
        if (closed || applying) return;
        timer.Stop();
        queued?.Cancel();
        var recipe = Recipe();
        apply.IsEnabled = recipe != null;
        if (recipe == null || preview.IsChecked != true)
        {
            canvas.SetFrame(original);
            stateText.Text = recipe == null && active != null ? "Check the values" : "";
            return;
        }
        timer.Start();
    }

    private async void RenderPreview()
    {
        if (closed || applying || Recipe() is not { } recipe) return;
        var request = new CancellationTokenSource();
        queued = request;
        var bounds = canvas.VisibleArea();
        stateText.Text = "Previewing…";
        try
        {
            var document = await Task.Run(() =>
            {
                var patch = source.CalculateEffect(recipe, bounds, request.Token);
                request.Token.ThrowIfCancellationRequested();
                var view = source.Snapshot();
                view.Selection = source.Selection;
                view.ApplyRasterEffect(patch);
                return view;
            }, request.Token);
            if (!closed && !request.IsCancellationRequested)
            {
                canvas.SetFrame(document);
                stateText.Text = "";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!closed && !request.IsCancellationRequested) stateText.Text = "Preview failed"; }
        finally
        {
            if (ReferenceEquals(queued, request)) queued = null;
            request.Dispose();
        }
    }

    private async void Apply()
    {
        if (closed || applying || Recipe() is not { } recipe) return;
        applying = true;
        timer.Stop(); queued?.Cancel();
        apply.IsEnabled = controls.IsEnabled = cards.IsEnabled = category.IsEnabled = preview.IsEnabled = duplicate.IsEnabled = false;
        stateText.Text = "Applying…";
        var token = lifetime.Token;
        try
        {
            var patch = await Task.Run(() => source.CalculateEffect(recipe, token: token), token);
            if (closed || token.IsCancellationRequested) return;
            Result = patch;
            DialogResult = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (closed) return;
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            applying = false;
            apply.IsEnabled = controls.IsEnabled = cards.IsEnabled = category.IsEnabled = preview.IsEnabled = true;
            duplicate.IsEnabled = original.Layers.Count < Document.LayerLimit;
            stateText.Text = "";
        }
    }

    private async void LoadThumbnails()
    {
        var token = lifetime.Token;
        try
        {
            var thumb = await Task.Run(() => SampleThumbnail(source), token);
            if (closed) return;
            baseImage = thumb.Base;
            Put(null, thumb.Base);
            foreach (var item in Catalog)
            {
                var image = await Task.Run(() => EffectThumbnail(thumb.Document, item), token);
                if (closed) return;
                images[item.Kind] = image;
                Put(item.Kind, image);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }
    }

    private void Put(EffectKind? kind, ImageSource image)
    {
        foreach (ListBoxItem item in cards.Items)
            if ((item.Tag as Spec)?.Kind == kind && item.Content is StackPanel panel &&
                panel.Children[0] is Border { Child: Image target })
            { target.Source = image; break; }
    }

    private static (Document Document, ImageSource Base) SampleThumbnail(Document doc)
    {
        const int w = 104, h = 49;
        uint[] pixels = new uint[w * h];
        var tiles = doc.Active.Tiles;
        if (tiles.Count != 0)
        {
            int left = tiles.Keys.Min(t => t.Left), top = tiles.Keys.Min(t => t.Top);
            int right = Math.Min(doc.Width, tiles.Keys.Max(t => t.Left) + TileKey.Edge),
                bottom = Math.Min(doc.Height, tiles.Keys.Max(t => t.Top) + TileKey.Edge);
            double scale = Math.Min(w / (double)(right - left), h / (double)(bottom - top));
            double dx = (w - (right - left) * scale) / 2, dy = (h - (bottom - top) * scale) / 2;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int px = (int)Math.Floor(left + (x + .5 - dx) / scale), py = (int)Math.Floor(top + (y + .5 - dy) / scale);
                if (px >= left && px < right && py >= top && py < bottom) pixels[y * w + x] = doc.Pixel(px, py);
            }
        }
        else
        {
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double k = Math.Clamp(.05 + .72 * x / w + .2 * Math.Sin(y * .18), 0, 1);
                uint background = Pixels.Mix(0xff201420, 0xffdec3a7, (int)(k * 255));
                double wave = 23 + 10 * Math.Sin(x * .074);
                pixels[y * w + x] = Math.Abs(y - wave) < 2 ? 0xffb43c56 : background;
            }
        }
        var tiny = new Document(w, h, 0);
        tiny.ImportPixels(w, h, pixels);
        return (tiny, ShowThumbnail(tiny));
    }

    private static ImageSource EffectThumbnail(Document baseDoc, Spec spec)
    {
        var tiny = baseDoc.Snapshot();
        double a = spec.Values.ElementAtOrDefault(0)?.Value ?? 0;
        if (spec.Kind is EffectKind.Gaussian or EffectKind.Lens or EffectKind.Motion) a *= .48;
        double b = spec.Values.ElementAtOrDefault(1)?.Value ?? 0, c = spec.Values.ElementAtOrDefault(2)?.Value ?? 0;
        tiny.ApplyRasterEffect(tiny.CalculateEffect(new(spec.Kind, a, b, c, spec.Color1, spec.Color2)));
        return ShowThumbnail(tiny);
    }

    private static ImageSource ShowThumbnail(Document doc)
    {
        int w = doc.Width, h = doc.Height;
        uint[] data = new uint[w * h];
        for (int i = 0; i < data.Length; i++)
            data[i] = Pixels.Over(0xffe4dbd6, doc.Pixel(i % w, i / w));
        return Codec.Bitmap(w, h, data);
    }

    private sealed class PolylineCurve : FrameworkElement
    {
        public double[] Points { get; set; } = Array.Empty<double>();

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(30, 26, 32)), null, new Rect(0, 0, w, h));
            var grid = new Pen(new SolidColorBrush(Color.FromRgb(57, 48, 56)), 1);
            for (int i = 1; i < 4; i++)
            {
                dc.DrawLine(grid, new(i * w / 4, 0), new(i * w / 4, h));
                dc.DrawLine(grid, new(0, i * h / 4), new(w, i * h / 4));
            }
            if (Points.Length != 5) return;
            var curve = new Pen(new SolidColorBrush(Color.FromRgb(231, 127, 145)), 1.5);
            var recipe = new EffectRecipe(EffectKind.Curve, Points[1], Points[2], Points[3], 0, 0);
            var points = Enumerable.Range(0, 256).Select(i => new Point(w * i / 255, h * (1 - Document.EffectCurve(recipe, i) / 255))).ToArray();
            for (int i = 1; i < points.Length; i++) dc.DrawLine(curve, points[i - 1], points[i]);
        }
    }
}
