using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private readonly Dictionary<BrushPreset, ImageSource> brushThumbnails = new();
    private int brushGeneration;
    private const string AllBrushes = "All brushes";
    private const string FavoriteBrushes = "Favorites";
    private const string RecentBrushes = "Recently used";
    private const string CustomBrushes = "My brushes";
    private static readonly HttpClient BrushClient = new(new HttpClientHandler { UseCookies = false, MaxAutomaticRedirections = 5 })
    { Timeout = TimeSpan.FromSeconds(25) };

    private IEnumerable<BrushPreset> Presets => Core.Brushes.BuiltIn.Concat(preferences.Custom).Where(BrushExchange.Valid);

    private void InitializeBrushBrowser()
    {
        BrushCategory.ItemsSource = new[] { AllBrushes, FavoriteBrushes, RecentBrushes, CustomBrushes }
            .Concat(Enum.GetNames<BrushFamily>()).ToArray();
        BrushCategory.SelectedIndex = 0;
        BrushCategory.SelectionChanged += (_, _) => { if (!syncing && brushesReady) RebuildBrushes(null); };
        BrushSearch.TextChanged += (_, _) => { if (!syncing && brushesReady) RebuildBrushes(null); };
        BrushList.MouseDoubleClick += (_, _) =>
        {
            if (BrushList.SelectedItem != null) EditBrush();
        };
    }

    private void RebuildBrushes(string? name)
    {
        var presets = Presets.ToArray();
        var selected = presets.FirstOrDefault(p => p.Name == (name ?? Surface.Preset.Name)) ?? presets[0];
        Surface.Preset = selected;
        UpdateStabilizerField();
        string category = BrushCategory.SelectedItem as string ?? AllBrushes;
        var visible = Filter(presets, category, BrushSearch.Text);
        syncing = true;
        BrushList.Items.Clear();
        var needed = new List<(BrushPreset Brush, Image Target)>();
        foreach (var preset in visible)
        {
            var line = new DockPanel { Height = 32, Margin = new(5, 1, 4, 1) };
            var preview = new Image { Source = brushThumbnails.GetValueOrDefault(preset), Width = 92,
                Margin = new(2, 0, 7, 0), Stretch = Stretch.Uniform };
            line.Children.Add(preview);
            if (preferences.FavoriteBrushes.Contains(preset.Name, StringComparer.Ordinal))
            {
                var star = new TextBlock { Text = "★", Foreground = C("Accent"), FontSize = 10,
                    Margin = new(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(star, Dock.Right);
                line.Children.Add(star);
            }
            line.Children.Add(new TextBlock { Text = preset.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var item = new ListBoxItem { Tag = preset, Content = line, IsSelected = preset.Name == selected.Name };
            AutomationProperties.SetName(item, preset.Name);
            BrushList.Items.Add(item);
            if (preview.Source == null) needed.Add((preset, preview));
        }
        syncing = false;
        int generation = ++brushGeneration;
        if (needed.Count != 0) GenerateBrushPreviews(needed, generation);
    }

    private IEnumerable<BrushPreset> Filter(BrushPreset[] presets, string category, string pattern)
    {
        IEnumerable<BrushPreset> visible = category switch
        {
            FavoriteBrushes => presets.Where(p => preferences.FavoriteBrushes.Contains(p.Name)),
            RecentBrushes => preferences.BrushHistory.Select(name => presets.FirstOrDefault(p => p.Name == name)).OfType<BrushPreset>(),
            CustomBrushes => presets.Where(preferences.Custom.Contains),
            _ when Enum.TryParse<BrushFamily>(category, out var group) => presets.Where(p => BrushCatalog.FamilyOf(p) == group),
            _ => presets
        };
        string query = pattern.Trim();
        return query.Length == 0 ? visible : visible.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || BrushCatalog.FamilyOf(p).ToString().Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private async void GenerateBrushPreviews(List<(BrushPreset Brush, Image Target)> needed, int generation)
    {
        try
        {
            for (int index = 0; index < needed.Count; index += 8)
            {
                var batch = needed.Skip(index).Take(8).ToArray();
                var source = await Task.Run(() => batch.Select(pair => BrushPreview(pair.Brush)).ToArray());
                bool current = await Dispatcher.InvokeAsync(() =>
                {
                    if (generation != brushGeneration || closing) return false;
                    for (int i = 0; i < batch.Length; i++)
                    {
                        if (brushThumbnails.Count >= 384) brushThumbnails.Remove(brushThumbnails.Keys.First());
                        brushThumbnails[batch[i].Brush] = source[i];
                        batch[i].Target.Source = source[i];
                    }
                    return true;
                });
                if (!current) return;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!Dispatcher.HasShutdownStarted)
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!closing && generation == brushGeneration) Report("Brush preview unavailable");
                });
        }
    }

    private static ImageSource BrushPreview(BrushPreset preset)
    {
        var doc = new Document(142, 34, 0);
        doc.BeginEdit();
        doc.ResetSmudge();
        bool wet = preset.Dynamics?.Wet == true;
        double step = Math.Max(1, preset.Spacing * 11);
        for (double x = 10; x < 132; x += step)
        {
            double t = (x - 10) / 122.0;
            double pressure = .21 + .79 * Math.Pow(Math.Sin(Math.PI * t), .74);
            double size = 1 + 18 * pressure * (1 - .24 * t);
            double tilt = Math.Atan(4.5 * 2 * Math.PI / 122 * Math.Cos(Math.PI * t * 2)) * 180 / Math.PI;
            doc.Stamp(x, 17 + 4.5 * Math.Sin(Math.PI * t * 2), size, preset, 0xffe1ccd2, .6 + .4 * pressure,
                false, false, mixer: wet, heading: tilt, penPressure: pressure);
        }
        doc.Commit();
        return Codec.Bitmap(142, 34, doc.ReadPixels(0, 0, 142, 34));
    }

    private void PickBrush(BrushPreset p)
    {
        Surface.Preset = p;
        preferences.BrushHistory.Remove(p.Name);
        preferences.BrushHistory.Insert(0, p.Name);
        if (preferences.BrushHistory.Count > 24) preferences.BrushHistory.RemoveRange(24, preferences.BrushHistory.Count - 24);
        UpdateStabilizerField();
        if (BrushCatalog.FamilyOf(p) == BrushFamily.Erasers) SetTool(Tool.Eraser);
        else if (Surface.Tool is not (Tool.Brush or Tool.Smudge or Tool.Mixer)) SetTool(Tool.Brush);
        FocusCanvas();
    }

    private void FavoriteSelectedBrush()
    {
        string name = Surface.Preset.Name;
        if (!preferences.FavoriteBrushes.Remove(name)) preferences.FavoriteBrushes.Add(name);
        RebuildBrushes(name);
    }

    private void EditBrushDynamics()
    {
        var original = Surface.Preset;
        var settings = original.Dynamics ?? new BrushDynamics(BrushCatalog.FamilyOf(original));
        var dialog = new Form(this, "Brush dynamics", 465);
        var family = dialog.Choice("Category", Enum.GetValues<BrushFamily>(), settings.Family);
        var grain = dialog.Choice("Grain", Enum.GetValues<Grain>().Where(g => g != Grain.Custom || settings.GrainPixels != null), settings.Grain);
        var grainScale = dialog.Numeric("Grain scale", settings.GrainScale.ToString("0.##"), .45, 32, .1);
        var texture = dialog.Numeric("Texture strength (%)", (original.Texture * 100).ToString("0.#"), 0, 100);
        var scatter = dialog.Numeric("Scatter (%)", (settings.Scatter * 100).ToString("0.#"), 0, 100);
        var sizeJitter = dialog.Numeric("Size jitter (%)", (settings.SizeJitter * 100).ToString("0.#"), 0, 100);
        var angleJitter = dialog.Numeric("Angle jitter (degrees)", settings.AngleJitter.ToString("0.#"), 0, 180);
        var flowJitter = dialog.Numeric("Flow jitter (%)", (settings.FlowJitter * 100).ToString("0.#"), 0, 100);
        var pressure = dialog.Numeric("Pressure to flow (%)", (settings.PressureFlow * 100).ToString("0.#"), 0, 100);
        var dual = dialog.Numeric("Secondary mask (%)", (settings.Dual * 100).ToString("0.#"), 0, 100);
        var follow = dialog.Check("Follow stroke angle", settings.FollowStroke);
        var wet = dialog.Check("Wet mixing", settings.Wet);
        dialog.Run(() =>
        {
            var adjusted = settings with
            {
                Family = (BrushFamily)family.SelectedItem,
                Grain = (Grain)grain.SelectedItem,
                GrainScale = Form.Number(grainScale, .45, 32),
                Scatter = Form.Number(scatter, 0, 100) / 100,
                SizeJitter = Form.Number(sizeJitter, 0, 100) / 100,
                AngleJitter = Form.Number(angleJitter, 0, 180),
                FlowJitter = Form.Number(flowJitter, 0, 100) / 100,
                PressureFlow = Form.Number(pressure, 0, 100) / 100,
                Dual = Form.Number(dual, 0, 100) / 100,
                FollowStroke = follow.IsChecked == true,
                Wet = wet.IsChecked == true
            };
            var version = original with { Texture = Form.Number(texture, 0, 100) / 100, Dynamics = adjusted };
            if (preferences.Custom.Contains(original))
            {
                int index = preferences.Custom.IndexOf(original);
                preferences.Custom[index] = version;
                brushThumbnails.Remove(original);
                RebuildBrushes(version.Name);
            }
            else AddBrushPreset(version with { Name = version.Name + " custom" });
        });
    }

    private void ImportPaperGrain()
    {
        var dialog = new OpenFileDialog { Filter = ImportFilter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 48L << 20) throw new InvalidDataException("Use an image below 48 MB.");
            var grain = ReadMaskImage(Codec.OpenBitmap(dialog.FileName), useAlpha: false);
            var brush = Surface.Preset;
            var formatted = (brush.Dynamics ?? new BrushDynamics(BrushCatalog.FamilyOf(brush))) with
            {
                Grain = Grain.Custom, GrainWidth = grain.Width, GrainHeight = grain.Height, GrainPixels = grain.Pixels
            };
            AddBrushPreset(brush with { Name = brush.Name + " paper", Texture = Math.Max(.42, brush.Texture), Dynamics = formatted });
        }
        catch (Exception ex) { Problem("Could not import paper grain", ex); }
    }

    private void ImportBrushAsset()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Brush files|*.raintbrush;*.gbr|Raint brush|*.raintbrush|GIMP raster brush|*.gbr",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;
        foreach (string path in dialog.FileNames)
        {
            try
            {
                if (new FileInfo(path).Length > BrushExchange.OnlineLimit)
                    throw new InvalidDataException("The brush file exceeds the import size limit.");
                AddBrushPreset(ReadBrush(File.ReadAllBytes(path), path));
            }
            catch (Exception ex) { Problem("Could not import brush", ex); }
        }
    }

    private static BrushPreset ReadBrush(byte[] bytes, string name)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
        {
            if (bytes.Length < 24 || System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16)) is < 1 or > 4096 ||
                System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20)) is < 1 or > 4096)
                throw new InvalidDataException("Online PNG tips must be 4,096 pixels per side or smaller.");
            using var input = new MemoryStream(bytes);
            return MakeImageTip(Codec.OpenBitmap(input), System.IO.Path.GetFileNameWithoutExtension(name));
        }
        if (bytes.Length >= 24 && bytes.AsSpan(20, 4).SequenceEqual("GIMP"u8) ||
            string.Equals(System.IO.Path.GetExtension(name), ".gbr", StringComparison.OrdinalIgnoreCase))
            return BrushExchange.ReadGimpBrush(bytes);
        return BrushExchange.ReadPreset(bytes);
    }

    internal static async Task<byte[]> DownloadBrushBytes(Uri address, CancellationToken token = default, HttpClient? client = null)
    {
        if (address.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(address.UserInfo))
            throw new InvalidDataException("Enter an HTTPS brush link.");
        using var response = await (client ?? BrushClient).GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps || response.Content.Headers.ContentLength > BrushExchange.OnlineLimit)
            throw new InvalidDataException("The brush URL or file size is unsupported.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        while (true)
        {
            int size = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (size == 0) break;
            if (output.Length + size > BrushExchange.OnlineLimit) throw new InvalidDataException("The brush download exceeds the size limit.");
            output.Write(buffer, 0, size);
        }
        return output.ToArray();
    }

    private async void DownloadBrush()
    {
        var dialog = new Form(this, "Download brush", 475);
        var url = dialog.Text("HTTPS file link", string.Empty);
        dialog.Note(".raintbrush, .gbr, or .png");
        Uri? address = null;
        if (!dialog.Run(() =>
            {
                if (!Uri.TryCreate(url.Text.Trim(), UriKind.Absolute, out var candidate) ||
                    candidate.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(candidate.UserInfo))
                    throw new ArgumentException("Enter a direct HTTPS link to a brush file.");
                address = candidate;
            })) return;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        try
        {
            Report("Downloading brush…");
            var data = await DownloadBrushBytes(address!, stop.Token);
            if (closing) return;
            AddBrushPreset(ReadBrush(data, address!.AbsolutePath));
        }
        catch (Exception ex) { if (!closing) Problem("Could not download brush", ex); }
    }

    private static BrushPreset MakeImageTip(BitmapSource source, string name)
    {
        var (w, h, mask) = ReadMaskImage(source, useAlpha: true);
        double ratio = Math.Min(w, h) / (double)Math.Max(w, h);
        double angle = 0;
        if (h > w)
        {
            byte[] rotated = new byte[mask.Length];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) rotated[(w - 1 - x) * h + y] = mask[y * w + x];
            mask = rotated;
            (w, h) = (h, w);
            angle = 90;
        }
        if (Array.TrueForAll(mask, a => a == 0)) throw new InvalidDataException("The brush tip contains no paintable pixels.");
        return new(string.IsNullOrWhiteSpace(name) ? "Image brush" : name.Trim(), Tip.Image, .99, 1, .16,
            Math.Clamp(ratio, .05, 1), angle, TipWidth: w, TipHeight: h, TipPixels: mask);
    }

    private static (int Width, int Height, byte[] Pixels) ReadMaskImage(BitmapSource source, bool useAlpha)
    {
        double scale = Math.Min(1, 128.0 / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var image = Codec.Decode(source);
        bool alpha = useAlpha && image.Pixels.Any(p => Pixels.A(p) < 250);
        byte[] mask = image.Pixels.Select(p => alpha ? Pixels.A(p) :
            (byte)(255 - (Pixels.R(p) * 54 + Pixels.G(p) * 183 + Pixels.B(p) * 19) / 256)).ToArray();
        return (image.Width, image.Height, mask);
    }

    private void TryBrush()
    {
        var tester = new Window
        {
            Title = "Brush test", Owner = this, Width = 680, Height = 518, MinWidth = 490, MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = C("Panel"), Foreground = C("Text"), FontFamily = FontFamily
        };
        if (TryFindResource(typeof(Button)) is Style buttons) tester.Resources[typeof(Button)] = buttons;
        var scratch = new CanvasView
        {
            Preset = Surface.Preset, Color = Surface.Color, Size = Surface.Size, StrokeOpacity = Surface.StrokeOpacity,
            PressureSize = Surface.PressureSize, PressureOpacity = Surface.PressureOpacity, PressurePower = Surface.PressurePower,
            Stabilizer = Surface.Stabilizer,
            Tool = BrushCatalog.FamilyOf(Surface.Preset) == BrushFamily.Erasers ? Tool.Eraser : Surface.Tool is Tool.Mixer ? Tool.Mixer : Tool.Brush
        };
        var panel = new DockPanel();
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(8) };
        commands.Children.Add(new TextBlock { Text = Surface.Preset.Name, VerticalAlignment = VerticalAlignment.Center, Foreground = C("Text"), Margin = new(2, 0, 12, 0) });
        var clear = new Button { Content = "Clear" };
        clear.Click += (_, _) => Reset();
        var undo = new Button { Content = "Undo", Margin = new(5, 0, 0, 0) };
        undo.Click += (_, _) => { scratch.Document?.Undo(); scratch.Focus(); };
        commands.Children.Add(clear); commands.Children.Add(undo);
        DockPanel.SetDock(commands, Dock.Top);
        panel.Children.Add(commands); panel.Children.Add(scratch);
        tester.Content = panel;
        tester.Loaded += (_, _) => Reset();
        tester.Closed += (_, _) => scratch.Detach();
        tester.ShowDialog();
        FocusCanvas();

        void Reset()
        {
            var sheet = new Document(540, 360, 0xfff1e8e4);
            if (scratch.Tool == Tool.Eraser)
                sheet.FillRegion(0xff66364b, new Selection(SelectionKind.Rectangle, 60, 65, 480, 295));
            scratch.Document = sheet;
            scratch.UpdateCursor();
            scratch.Focus();
        }
    }
}
