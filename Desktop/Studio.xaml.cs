using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Raint.Core;
using Brushes = System.Windows.Media.Brushes;

namespace Raint.Desktop;

public partial class Studio : Window
{
    private sealed class Page(Document doc, string name, string? path = null)
    {
        private Document BaseDocument { get; } = doc;
        public AnimationProject? Animation { get; init; }
        public Document Doc => Animation?.Current.Document ?? BaseDocument;
        public string Extension => Animation == null ? ".raint" : ".raintanim";
        public string Name { get; set; } = name;
        public string? Path { get; set; } = path;
        public string? PhoneRevision { get; set; }
        public (DateTime Modified, long Size)? PhoneStamp { get; set; }
        public long PhoneEdit { get; set; }
        public DateTime PhoneEditedAt { get; set; }
        public Guid RecoveryId { get; set; } = Guid.NewGuid();
        public bool NeedsSave { get; set; }
        public RulerSettings Ruler { get; set; } = new();
        public bool Dirty => (Animation?.Modified ?? Doc.Modified) || NeedsSave;
    }

    private sealed record ToolItem(Tool Tool, string Label, Key Shortcut);
    private static readonly ToolItem[] Tools =
    {
        new(Tool.Brush, "Brush", Key.B), new(Tool.Eraser, "Eraser", Key.E), new(Tool.Smudge, "Smudge", Key.S),
        new(Tool.Mixer, "Wet mixer", Key.K), new(Tool.Liquify, "Liquify", Key.Q),
        new(Tool.Rectangle, "Rectangle selection", Key.M), new(Tool.Ellipse, "Ellipse selection", Key.None), new(Tool.Lasso, "Lasso", Key.L),
        new(Tool.Move, "Transform", Key.V), new(Tool.Wand, "Magic Wand", Key.W),
        new(Tool.Fill, "Bucket fill", Key.G), new(Tool.LassoFill, "Lasso fill", Key.None), new(Tool.Picker, "Eyedropper", Key.I),
        new(Tool.Hand, "Pan", Key.H), new(Tool.Line, "Line", Key.N), new(Tool.Oval, "Ellipse shape", Key.O),
        new(Tool.Box, "Rectangle shape", Key.U), new(Tool.Text, "Text", Key.T), new(Tool.Gradient, "Linear gradient", Key.D)
    };

    private readonly Preferences preferences = Preferences.Open();
    private readonly List<Page> pages = new();
    private readonly Dictionary<Tool, Button> toolButtons = new();
    private readonly DispatcherTimer recovery = new();
    private readonly DispatcherTimer thumbnailTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly Dictionary<Guid, (Layer Layer, Image Image)> thumbnails = new();
    private readonly Dictionary<Page, TextBlock> tabLabels = new();
    private Page? page;
    private string? startPath;
    private bool syncing;
    private bool writingRecovery;
    private bool applyingFilter;
    private bool closing;
    private int sequence = 1;
    private bool cleanView;
    private bool brushesReady;
    private GridLength dockWidth;
    private Button? fgButton;
    private Button? bgButton;
    private MenuItem? recentMenu;
    private Document Doc => page!.Doc;

    public Studio()
    {
        InitializeComponent();
        InitializeAnimation();
        InitializeBrushBrowser();
        InitializePalettes();
        SourceInitialized += (_, _) =>
        {
            int dark = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        };
        Closing += CloseWindow;
        Closed += (_, _) => Surface.Detach();
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) foreach (string file in files) OpenPath(file); };
        Welcome.NewRequested += NewCanvas;
        Welcome.OpenRequested += Open;
        Welcome.ResumeRequested += ShowEditor;
        Welcome.RecentRequested += path => OpenPath(path);
        Welcome.ProjectMenu = GalleryMenu;
        InitializeWelcomePhone();
        InitializePhoneHandoff();
        InitializeUpdates();
        HomeButton.Click += (_, _) => ShowWelcome();
        Loaded += (_, _) =>
        {
            ShowWelcome();
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (closing) return;
                if (startPath != null) OpenPath(startPath, true);
                else if (pages.Count == 0) PromptRecovery();
            }));
        };
        CreateMenus();
        CreateTools();
        LayerBlend.ItemsSource = Enum.GetValues<Blend>().Select(BlendName).ToArray();
        LayerBlend.SelectionChanged += (_, _) => { if (!syncing && page != null && LayerBlend.SelectedIndex >= 0) Doc.SetBlend((Blend)LayerBlend.SelectedIndex); };
        LayerList.SelectionChanged += (_, _) => { if (!syncing && page != null && LayerList.SelectedItem is ListBoxItem { Tag: Guid id }) Doc.Select(id); };
        InitializeLayerInteractions();
        LayerList.MouseDoubleClick += (_, e) =>
        {
            if (LayersFrom(e.OriginalSource as DependencyObject) == null || page == null) return;
            if (Doc.Active.Text != null) EditTextLayer();
            else RenameLayer();
        };
        LayerAdd.Click += (_, _) => { if (CanCommand()) Doc.AddLayer(); };
        LayerUp.Click += (_, _) => { if (CanCommand()) Doc.MoveLayer(1); };
        LayerDown.Click += (_, _) => { if (CanCommand()) Doc.MoveLayer(-1); };
        LayerMore.Click += (_, _) => { if (CanCommand()) ShowLayerMenu(); };
        LayerGroup.Content = Icons.Get("Folder", C("Text"), 16);
        LayerGroup.Click += (_, _) => { if (CanCommand()) Doc.GroupLayer(); };
        UndoButton.Click += (_, _) => Undo();
        RedoButton.Click += (_, _) => Redo();
        NewTab.Click += (_, _) => NewCanvas();
        FitButton.Click += (_, _) => Surface.Fit();
        ZoomButton.Click += (_, _) => Surface.SetZoom(1);
        NumberDrag.Attach(ZoomButton, () => new(Math.Log(.025) / .018, Math.Log(32) / .018),
            () => Math.Log(Surface.Zoom) / .018, value => Surface.SetZoom(Math.Exp(.018 * value)), () => Surface.SetZoom(1));
        BrushEdit.Click += (_, _) => EditBrush();
        ManageBrush.Click += (_, _) => ShowBrushMenu();
        ColorDetails.Click += (_, _) => EditColor();
        Wheel.Changed += value => SetColor(value, updateWheel: false);
        AddSwatch.Click += (_, _) => { if (!preferences.Swatches.Contains(Surface.Color)) { preferences.Swatches.Add(Surface.Color); RefreshSwatches(); } };
        Surface.ViewChanged += () => ZoomButton.Content = $"{Surface.Zoom:P0}";
        Surface.PositionChanged += p =>
        {
            string label = page != null && p.X >= 0 && p.Y >= 0 && p.X < Doc.Width && p.Y < Doc.Height ? $"{(int)p.X}, {(int)p.Y}" : "";
            if (Coordinates.Text != label) Coordinates.Text = label;
        };
        Surface.ColorPicked += value => SetColor(value);
        Surface.TextRequested += PlaceText;
        BrushList.SelectionChanged += (_, _) =>
        {
            if (syncing || BrushList.SelectedItem is not ListBoxItem { Tag: BrushPreset p }) return;
            PickBrush(p);
        };

        BindNumber(SizeBox, SizeLabel, () => (int)Surface.Size, 1, 600, v => { Surface.Size = v; Surface.InvalidateVisual(); },
            start: () => { Surface.PreviewBrushSize(true); return true; }, finish: () => Surface.PreviewBrushSize(false));
        BindNumber(OpacityBox, OpacityLabel, () => (int)(Surface.StrokeOpacity * 100 + .5), 1, 100, v => Surface.StrokeOpacity = v / 100.0);
        BindNumber(StabilizerBox, StabilizerLabel, () => Surface.Preset.Stabilizer < 0 ? Surface.Stabilizer : Surface.Preset.Stabilizer,
            0, 100, v => Surface.Stabilizer = v);
        BindNumber(ToleranceBox, ToleranceLabel, () => Surface.FillTolerance, 0, 255, v => Surface.FillTolerance = v);
        Document? adjustedLayer = null;
        byte originalLayerOpacity = 255;
        static byte OpacityByte(int percent) => (byte)(percent * 255 / 100.0 + .5);
        static int OpacityPercent(byte opacity) => (int)(opacity * 100 / 255.0 + .5);
        BindNumber(LayerOpacity, LayerOpacityLabel, () => page == null ? 100 : OpacityPercent(Doc.Active.Opacity), 0, 100,
            v => { if (CanCommand()) Doc.SetOpacity(OpacityByte(v)); },
            start: () =>
            {
                if (!CanCommand() || !Doc.BeginOpacityEdit()) return false;
                adjustedLayer = Doc;
                originalLayerOpacity = Doc.Active.Opacity;
                return true;
            },
            preview: v => adjustedLayer?.PreviewOpacity(v == OpacityPercent(originalLayerOpacity) ? originalLayerOpacity : OpacityByte(v)),
            finish: () => { adjustedLayer?.CommitOpacityEdit(); adjustedLayer = null; });
        MergedCheck.Click += (_, _) => { Surface.SampleMerged = MergedCheck.IsChecked == true; preferences.SampleMerged = Surface.SampleMerged; };
        BindField(HexBox, () =>
        {
            string word = HexBox.Text.Trim().TrimStart('#');
            if ((word.Length == 6 || word.Length == 8) && uint.TryParse(word, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
                SetColor(word.Length == 6 ? v | 0xff000000 : v);
            else SetColor(Surface.Color);
        });
        PreviewKeyDown += Keys;
        thumbnailTimer.Tick += (_, _) =>
        {
            thumbnailTimer.Stop();
            if (page != null) { RefreshThumbnails(); RefreshActiveFramePreview(); }
        };
        recovery.Tick += (_, _) => RecoverInBackground();
        ApplyPreferences();
        SetColor(preferences.Foreground);
        RefreshSwatches();
        SetTool(Tool.Brush);
        RefreshRecent();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public void LoadOnStart(string path) => startPath = path;
    private Brush C(string name) => (Brush)FindResource(name);
    private static Brush Paint(uint color) { var b = new SolidColorBrush(Codec.Color(color)); b.Freeze(); return b; }
    private static string BlendName(Blend mode) => System.Text.RegularExpressions.Regex.Replace(mode.ToString(), "([a-z])([A-Z])", "$1 $2");
    private static T? Up<T>(DependencyObject? origin) where T : DependencyObject
    {
        while (origin != null)
        {
            if (origin is T match) return match;
            origin = origin is Visual ? VisualTreeHelper.GetParent(origin) : LogicalTreeHelper.GetParent(origin);
        }
        return null;
    }

    private static ListBoxItem? LayersFrom(DependencyObject? origin) => Up<ListBoxItem>(origin);
    private bool CanCommand() => page != null && !Doc.InEdit && !applyingFilter && !animationClock.IsRunning;
    private void FocusCanvas() { if (EditorChrome.Visibility == Visibility.Visible) Surface.Focus(); }
    private void Report(string text) => Status.Text = text;

    private void BindNumber(TextBox box, FrameworkElement label, Func<int> get, int min, int max, Action<int> save,
        Func<bool>? start = null, Action? finish = null, Action<int>? preview = null)
    {
        BindField(box, () =>
        {
            if (!syncing && int.TryParse(box.Text, out int value) && value >= min && value <= max && value != get()) save(value);
            box.Text = get().ToString(CultureInfo.InvariantCulture);
        });
        bool Begin() => box.IsEnabled && (start?.Invoke() ?? true);
        void Change(double value)
        {
            (preview ?? save)((int)value);
            box.Text = get().ToString(CultureInfo.InvariantCulture);
        }
        void Edit() { if (box.IsEnabled) { box.Focus(); box.SelectAll(); } }
        NumberDrag.Attach(box, () => new(min, max), () => get(), Change, Edit, Begin, finish);
        NumberDrag.Attach(label, () => new(min, max), () => get(), Change, Edit, Begin, finish);
    }

    private void BindField(TextBox box, Action commit)
    {
        box.LostKeyboardFocus += (_, _) => commit();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            FocusCanvas();
            e.Handled = true;
        };
    }

    private void ApplyPreferences()
    {
        Surface.PressureSize = preferences.PressureSize;
        Surface.PressureOpacity = preferences.PressureOpacity;
        Surface.PressurePower = Math.Clamp(preferences.PressureCurve, .2, 4);
        Surface.InvertZoom = preferences.InvertZoom;
        Surface.SampleMerged = preferences.SampleMerged;
        Surface.Secondary = preferences.Background;
        Surface.Size = Math.Clamp(preferences.Size, 1, 600);
        Surface.StrokeOpacity = Math.Clamp(preferences.Opacity, 1, 100) / 100.0;
        Surface.Stabilizer = Math.Clamp(preferences.Stabilizer, 0, 100);
        SizeBox.Text = ((int)Surface.Size).ToString();
        OpacityBox.Text = ((int)Math.Round(Surface.StrokeOpacity * 100)).ToString();
        UpdateStabilizerField();
        MergedCheck.IsChecked = Surface.SampleMerged;
        recovery.Stop();
        if (preferences.AutosaveMinutes > 0)
        {
            recovery.Interval = TimeSpan.FromMinutes(Math.Clamp(preferences.AutosaveMinutes, 1, 30));
            recovery.Start();
        }
    }

    private void AddBlank(int w, int h, uint paper, string name, int dpi, bool animation = false, bool shareWithPhone = false)
    {
        var doc = new Document(w, h, paper, dpi);
        var item = new Page(doc, name) { Animation = animation ? new AnimationProject(doc) : null };
        if (shareWithPhone)
        {
            item.Path = Path.Combine(PhoneGallery, Guid.NewGuid().ToString("N") + item.Extension);
            item.NeedsSave = true;
        }
        AddPage(item);
    }

    private void AddPage(Page newPage)
    {
        pages.Add(newPage);
        Activate(newPage);
    }

    private void Activate(Page next)
    {
        if (page?.Doc.InEdit == true) return;
        if (page == next) { ShowEditor(); return; }
        StopPlayback();
        if (page != null) page.Doc.StructureChanged -= DocumentChanged;
        page = next;
        page.Doc.StructureChanged += DocumentChanged;
        Surface.Ruler = page.Ruler;
        Surface.Document = page.Doc;
        thumbnails.Clear();
        LayerList.Items.Clear();
        RefreshTimeline();
        RefreshTabs();
        DocumentChanged();
        ShowEditor();
    }

    internal void ShowWelcome()
    {
        if (applyingFilter || page?.Doc.InEdit == true) return;
        StopPlayback();
        EditorChrome.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        Welcome.Present(preferences.Recent, page != null);
        _ = RefreshWelcomePhone();
        Title = "Raint";
        Welcome.FocusStart();
    }

    internal void ShowEditor()
    {
        if (page == null || EditorChrome.Visibility == Visibility.Visible) return;
        if (!brushesReady)
        {
            RebuildBrushes(preferences.Brush);
            brushesReady = true;
        }
        Welcome.Visibility = Visibility.Collapsed;
        EditorChrome.Visibility = Visibility.Visible;
        DocumentChanged();
        if (Surface.ActualWidth == 0 || Surface.ActualHeight == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Surface.Fit));
        FocusCanvas();
    }

    private void RefreshTabs()
    {
        Tabs.Children.Clear();
        tabLabels.Clear();
        foreach (var tab in pages)
        {
            var cell = new DockPanel { Margin = new(0, 0, 6, 0) };
            var close = new Button { Content = "×", ToolTip = "Close canvas", Width = 24, Padding = new(2, 1, 2, 1), Focusable = false };
            close.Click += (_, _) => ClosePage(tab);
            var label = new TextBlock { Text = TabText(tab), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 168 };
            tabLabels[tab] = label;
            var button = new Button { Content = label, ToolTip = tab.Path ?? tab.Name, Margin = new(0, 0, 2, 0), MinWidth = 110,
                HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false };
            if (tab == page) { button.Background = C("Selected"); button.BorderBrush = C("Accent"); }
            button.Click += (_, _) =>
            {
                if (tab.Path is { } path && IsPhonePainting(path) && !tab.Dirty)
                    OpenPath(path);
                else Activate(tab);
            };
            DockPanel.SetDock(close, Dock.Right);
            cell.Children.Add(close);
            cell.Children.Add(button);
            Tabs.Children.Add(cell);
        }
    }

    private static string TabText(Page tab) => tab.Name + (tab.Dirty ? "  •" : "");

    private void DocumentChanged()
    {
        if (page == null) return;
        if (Surface.Document != Doc) return;
        if (page.Dirty && page.Path is { } path && IsPhonePainting(path))
        {
            page.PhoneEdit++;
            page.PhoneEditedAt = DateTime.UtcNow;
        }
        if (EditorChrome.Visibility == Visibility.Visible)
            Title = $"{page.Name}{(page.Dirty ? " •" : "")}  —  Raint";
        UndoButton.IsEnabled = Doc.CanUndo;
        RedoButton.IsEnabled = Doc.CanRedo;
        if (tabLabels.TryGetValue(page, out var label)) label.Text = TabText(page);
        Dimensions.Text = $"{Doc.Width} × {Doc.Height} px · {Doc.Dpi} DPI";
        ZoomButton.Content = $"{Surface.Zoom:P0}";
        syncing = true;
        LayerOpacity.Text = ((int)(Doc.Active.Opacity * 100 / 255.0 + .5)).ToString();
        LayerBlend.SelectedIndex = (int)Doc.Active.Blend;
        LayersHeading.Text = Doc.EditMask ? "Layers · editing mask" : "Layers";
        bool same = LayerList.Items.Count == Doc.Layers.Count;
        if (same)
        {
            for (int i = 0; i < Doc.Layers.Count && same; i++)
            {
                var now = Doc.Layers[Doc.Layers.Count - 1 - i];
                var row = (ListBoxItem)LayerList.Items[i];
                same = (Guid)row.Tag == now.Id && Equals(row.DataContext, RowState(now));
                row.IsSelected = now.Id == Doc.ActiveId;
            }
        }
        if (!same) RebuildLayers();
        syncing = false;
        thumbnailTimer.Stop();
        thumbnailTimer.Start();
    }

    private static object RowState(Layer l) => (l.Name, l.Visible, l.Locked, l.Clip, l.AlphaLock, l.HasMask, l.ParentId, l.IsGroup);

    private void RebuildLayers()
    {
        thumbnails.Clear();
        LayerList.Items.Clear();
        foreach (var l in Doc.Layers.Reverse())
        {
            Guid id = l.Id;
            int depth = Doc.LayerDepth(l);
            var row = new DockPanel { LastChildFill = true, Height = 35, Margin = new(2 + 9 * Math.Min(depth, 6), 1, 3, 1) };
            var eye = new Button { Content = Icons.Get(l.Visible ? "Eye" : "Hidden", C(l.Visible ? "Text" : "Muted"), 15),
                ToolTip = l.Visible ? "Hide layer" : "Show layer", Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                Width = 24, Padding = new(2), Focusable = false };
            AutomationProperties.SetName(eye, $"{eye.ToolTip} {l.Name}");
            eye.Click += (_, _) => { if (CanCommand()) Doc.SetVisibility(id, !l.Visible); };
            var image = new Image { Stretch = Stretch.Uniform };
            thumbnails[id] = (null!, image);
            var thumb = new Border { Child = l.IsGroup ? Icons.Get("Folder", C("Accent"), 17) : image, Background = C("Field"), BorderBrush = C("Edge"), BorderThickness = new(1),
                Width = 39, Height = 29, Margin = new(3, 0, 7, 0) };
            row.Children.Add(eye);
            row.Children.Add(thumb);
            if (l.Locked) AddMark(Icons.Get("Lock", C("Muted"), 14), "Locked");
            if (l.Clip) AddMark(Icons.Get("Clip", C("Muted"), 14), "Clipping");
            if (l.AlphaLock) AddMark(new TextBlock { Text = "α", VerticalAlignment = VerticalAlignment.Center }, "Alpha locked");
            if (l.HasMask)
            {
                var mask = new Button { Content = Icons.Get("Mask", C("Accent"), 14), ToolTip = "Paint on layer mask",
                    Width = 23, Padding = new(1), Focusable = false, Margin = new(2, 2, 2, 2) };
                DockPanel.SetDock(mask, Dock.Right);
                mask.Click += (_, _) =>
                {
                    if (!CanCommand()) return;
                    bool wasEditing = Doc.ActiveId == id && Doc.EditMask;
                    Doc.Select(id);
                    Doc.EditMask = !wasEditing;
                    Surface.InvalidateVisual();
                    DocumentChanged();
                    FocusCanvas();
                };
                row.Children.Add(mask);
            }
            row.Children.Add(new TextBlock { Text = l.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var item = CreateLayerRow(row, l);
            AutomationProperties.SetName(item, l.Name);
            LayerList.Items.Add(item);

            void AddMark(FrameworkElement marker, string hint)
            {
                marker.Margin = new(3, 0, 5, 0);
                marker.ToolTip = hint;
                DockPanel.SetDock(marker, Dock.Right);
                row.Children.Add(marker);
            }
        }
        RefreshThumbnails();
    }

    private void RefreshThumbnails()
    {
        foreach (var l in Doc.Layers)
        {
            if (l.IsGroup || !thumbnails.TryGetValue(l.Id, out var row) || ReferenceEquals(row.Layer, l)) continue;
            row.Image.Source = Codec.Thumbnail(Doc, l);
            thumbnails[l.Id] = (l, row.Image);
        }
    }

    private void CreateTools()
    {
        foreach (var tool in Tools)
        {
            var button = new Button { Content = Icons.Get(tool.Tool.ToString(), C("Text")),
                Height = 33, Padding = new(2), Margin = new(0, 0, 0, 2), Focusable = false };
            button.ToolTip = tool.Shortcut == Key.None ? tool.Label : $"{tool.Label} ({tool.Shortcut})";
            AutomationProperties.SetName(button, tool.Label);
            button.Click += (_, _) => { SetTool(tool.Tool); FocusCanvas(); };
            toolButtons[tool.Tool] = button;
            ToolList.Children.Add(button);
        }
        var divider = new Border { Height = 1, Background = C("Edge"), Margin = new(4, 5, 4, 6) };
        ToolList.Children.Add(divider);
        fgButton = new Button { Height = 24, Margin = new(4, 0, 4, 3), ToolTip = "Foreground color", Focusable = false };
        bgButton = new Button { Height = 24, Margin = new(4, 0, 4, 3), ToolTip = "Swap foreground and background (X)", Focusable = false };
        fgButton.Click += (_, _) => EditColor();
        bgButton.Click += (_, _) => SwapColors();
        ToolList.Children.Add(fgButton);
        ToolList.Children.Add(bgButton);
    }

    private void SetTool(Tool tool)
    {
        Surface.Tool = tool;
        foreach (var (k, b) in toolButtons)
        {
            b.Background = k == tool ? C("Selected") : Brushes.Transparent;
            b.BorderBrush = k == tool ? C("Accent") : Brushes.Transparent;
        }
        CurrentTool.Text = Tools.First(t => t.Tool == tool).Label;
        BrushOptions.Visibility = tool is Tool.Brush or Tool.Eraser or Tool.Smudge or Tool.Mixer or Tool.Liquify or Tool.Line or Tool.Box or Tool.Oval ? Visibility.Visible : Visibility.Collapsed;
        FillOptions.Visibility = tool is Tool.Fill or Tool.Picker or Tool.Wand ? Visibility.Visible : Visibility.Collapsed;
        ToolHint.Text = tool switch
        {
            Tool.Move => "Drag inside to move, corners to scale, or the top handle to rotate",
            Tool.Wand => "Click to select connected pixels of a similar color",
            Tool.LassoFill => "Draw an outline to fill it with the foreground color",
            Tool.Lasso => "Drag to trace a selection",
            Tool.Ellipse or Tool.Rectangle => "Drag to select",
            Tool.Gradient => "Drag from foreground to background color",
            Tool.Text => "Click the canvas to place text",
            Tool.Hand => "Drag to pan",
            _ => ""
        };
        Surface.UpdateCursor();
    }

    private void SetColor(uint color, bool updateWheel = true)
    {
        Surface.Color = color;
        ColorPreview.Background = Paint(color);
        if (fgButton != null) fgButton.Background = Paint(color);
        if (bgButton != null) bgButton.Background = Paint(Surface.Secondary);
        HexBox.Text = Pixels.A(color) == 255 ? $"#{color & 0xffffffu:X6}" : $"#{color:X8}";
        if (updateWheel) Wheel.Set(color);
    }

    private void SwapColors()
    {
        (uint foreground, Surface.Secondary) = (Surface.Secondary, Surface.Color);
        SetColor(foreground);
    }

    private void RefreshSwatches()
    {
        Swatches.Children.Clear();
        foreach (uint color in preferences.Swatches)
        {
            var button = new Button { Background = Paint(color), Width = 22, MinHeight = 24, Padding = new(0), Margin = new(0, 0, 4, 0),
                ToolTip = $"#{color:X8}", Focusable = false };
            button.Click += (_, _) => { SetColor(color); FocusCanvas(); };
            var remove = Item("Remove swatch", () => { preferences.Swatches.Remove(color); RefreshSwatches(); });
            button.ContextMenu = PopupMenu(button);
            button.ContextMenu.Items.Add(remove);
            Swatches.Children.Add(button);
        }
    }

    private void UpdateStabilizerField()
    {
        int brush = Surface.Preset.Stabilizer;
        StabilizerBox.IsEnabled = brush < 0;
        StabilizerBox.Text = (brush < 0 ? Surface.Stabilizer : brush).ToString();
    }

    private void Undo() { if (CanCommand()) Doc.Undo(); }
    private void Redo() { if (CanCommand()) Doc.Redo(); }

    private void Keys(object sender, KeyEventArgs e)
    {
        if (applyingFilter) return;
        if (Up<TextBox>(e.OriginalSource as DependencyObject) != null || Up<ComboBox>(e.OriginalSource as DependencyObject) != null) return;
        var modifiers = Keyboard.Modifiers;
        Key key = e.Key;
        if (Welcome.Visibility == Visibility.Visible)
        {
            if (modifiers == ModifierKeys.Control && key == Key.N) NewCanvas();
            else if (modifiers == ModifierKeys.Control && key == Key.O) Open();
            else if (modifiers == ModifierKeys.None && key == Key.Escape && page != null) ShowEditor();
            else return;
            e.Handled = true;
            return;
        }
        Action? cmd = modifiers switch
        {
            ModifierKeys.Control => key switch
            {
                Key.N => NewCanvas, Key.O => Open, Key.S => () => Save(), Key.W => () => { if (page != null) ClosePage(page); },
                Key.Z => Undo, Key.Y => Redo, Key.A => SelectAll, Key.D => Deselect, Key.C => () => Copy(false), Key.X => () => Copy(true),
                Key.V => Paste, Key.T => TransformLayer, Key.Home => ShowWelcome, _ => null
            },
            ModifierKeys.Control | ModifierKeys.Shift => key switch { Key.N => () => { if (CanCommand()) Doc.AddLayer(); }, Key.S => () => Save(true),
                Key.E => ExportImage, Key.F => OpenEffects, Key.Z => Redo, Key.I => InvertSelection, _ => null },
            ModifierKeys.None => key switch
            {
                Key.Tab => CleanView, Key.D0 => Surface.Fit, Key.D1 => () => Surface.SetZoom(1),
                Key.Delete => Up<ListBox>(e.OriginalSource as DependencyObject) == LayerList ? DeleteLayer : Clear,
                Key.F5 => TogglePlayback,
                Key.X => SwapColors, Key.OemOpenBrackets => () => ChangeSize(.8), Key.OemCloseBrackets => () => ChangeSize(1.25),
                _ => Tools.FirstOrDefault(t => t.Shortcut == key) is { } item ? () => SetTool(item.Tool) : null
            },
            _ => null
        };
        if (cmd == null || DocOrNull()?.InEdit == true) return;
        cmd();
        e.Handled = true;
    }

    private Document? DocOrNull() => page?.Doc;
    private void ChangeSize(double factor)
    {
        int old = (int)Surface.Size;
        int next = Math.Clamp((int)Math.Round(old * factor), 1, 600);
        if (old == next) next = Math.Clamp(old + (factor < 1 ? -1 : 1), 1, 600);
        Surface.Size = next;
        SizeBox.Text = next.ToString();
        Surface.InvalidateVisual();
    }

    private void CleanView()
    {
        cleanView = !cleanView;
        if (cleanView)
        {
            dockWidth = PanelsColumn.Width;
            PanelsColumn.MinWidth = 0;
            PanelsColumn.Width = new(0);
            DividerColumn.Width = new(0);
            RightPanels.Visibility = PanelDivider.Visibility = Visibility.Collapsed;
        }
        else
        {
            PanelsColumn.MinWidth = 255;
            PanelsColumn.Width = dockWidth;
            DividerColumn.Width = new(4);
            RightPanels.Visibility = PanelDivider.Visibility = Visibility.Visible;
        }
        Surface.Fit();
        FocusCanvas();
    }
}
