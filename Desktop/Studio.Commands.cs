using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private MenuItem MenuEntry(string header) => new()
    {
        Header = header,
        Style = (Style)FindResource(typeof(MenuItem))
    };

    private ContextMenu PopupMenu(FrameworkElement anchor) => new()
    {
        PlacementTarget = anchor,
        Style = (Style)FindResource(typeof(ContextMenu))
    };

    private MenuItem Item(string title, Action action, string? key = null)
    {
        var item = MenuEntry(title);
        item.InputGestureText = key ?? "";
        item.Click += (_, _) => action();
        return item;
    }

    private MenuItem Toggle(string title, Func<bool> status, Action change)
    {
        var item = Item(title, change);
        item.IsCheckable = true;
        item.IsChecked = status();
        return item;
    }

    private void CreateMenus()
    {
        recentMenu = MenuEntry("Open _recent");
        var phone = MenuEntry("Phone sync");
        phone.Items.Add(Item("Pair phone with QR code…", ShowPhonePairing));
        phone.Items.Add(Item("Start sync and copy pairing code", StartPhoneSync));
        phone.Items.Add(Item("Add current project to phone gallery…", ShareWithPhone));
        phone.Items.Add(Item("Open synced project…", OpenPhoneGallery));
        var exportAnimation = Item("Export _animation…", ExportAnimation);
        var file = AddMenu("_File", Item("_New canvas…", NewCanvas, "Ctrl+N"), Item("_Open…", Open, "Ctrl+O"), recentMenu, new Separator(),
            Item("_Save", () => Save(), "Ctrl+S"), Item("Save _as…", () => Save(true), "Ctrl+Shift+S"),
            phone,
            Item("_Import image as layer…", ImportLayer), Item("_Reference image…", Reference),
            Item("_Export image…", ExportImage, "Ctrl+Shift+E"), exportAnimation, Item("Export layered PSD…", ExportPsd), Item("Export OpenRaster…", ExportOra), new Separator(),
            Item("_Close canvas", () => { if (page != null) ClosePage(page); }, "Ctrl+W"), Item("_Welcome", ShowWelcome, "Ctrl+Home"), Item("E_xit", Close));
        file.SubmenuOpened += (_, args) => { if (ReferenceEquals(args.Source, file)) exportAnimation.IsEnabled = page?.Animation != null; };
        var undo = Item("_Undo", Undo, "Ctrl+Z");
        var redo = Item("_Redo", Redo, "Ctrl+Y");
        var edit = AddMenu("_Edit", undo, redo, new Separator(),
            Item("Cu_t", () => Copy(true), "Ctrl+X"), Item("_Copy", () => Copy(false), "Ctrl+C"), Item("_Paste", Paste, "Ctrl+V"),
            Item("Clear pixels", Clear, "Delete"), new Separator(), Item("_Preferences…", Settings));
        edit.SubmenuOpened += (_, _) =>
        {
            undo.IsEnabled = CanCommand() && Doc.CanUndo;
            redo.IsEnabled = CanCommand() && Doc.CanRedo;
        };
        var crop = Item("_Crop to selection", Crop);
        ToolTipService.SetShowOnDisabled(crop, true);
        var canvas = AddMenu("_Canvas", Item("Resize _canvas…", () => Resize(false)), Item("Resample _image…", () => Resize(true)),
            crop, Item("Paper _color…", Paper), Item("Print _resolution…", PrintResolution), new Separator(),
            Item("Flip canvas horizontally", () => Flip(true)), Item("Flip canvas vertically", () => Flip(false)),
            Item("Rotate canvas 90° clockwise", () => ChangeCanvas(d => d.ResizeCanvas(d.Height, d.Width, 0, 0, false, rotate: true))));
        canvas.SubmenuOpened += (_, _) =>
        {
            crop.IsEnabled = CanCommand() && Doc.Selection != null;
            crop.ToolTip = crop.IsEnabled ? null : "Select part of the canvas first";
        };
        var layers = AddMenu("_Layer");
        layers.SubmenuOpened += (_, _) =>
        {
            layers.Items.Clear();
            foreach (var i in LayerCommands()) layers.Items.Add(i);
        };
        layers.Items.Add(Item("Add layer", () => { if (CanCommand()) Doc.AddLayer(); }));
        AddMenu("_Select", Item("Select _all", SelectAll, "Ctrl+A"), Item("_Deselect", Deselect, "Ctrl+D"),
            Item("_Rectangle selection", () => SetTool(Tool.Rectangle), "M"), Item("_Ellipse selection", () => SetTool(Tool.Ellipse)),
            Item("_Lasso", () => SetTool(Tool.Lasso), "L"), Item("_Magic Wand", () => SetTool(Tool.Wand), "W"),
            Item("Lasso _fill", () => SetTool(Tool.LassoFill)), new Separator(),
            Item("_Fill with foreground", () => { if (CanCommand()) Doc.FillRegion(Surface.Color, null); }),
            Item("Select opaque pixels", SelectOpaque), Item("_Invert selection", InvertSelection, "Ctrl+Shift+I"),
            Item("_Expand selection…", () => ResizeSelection(true)), Item("_Contract selection…", () => ResizeSelection(false)));
        AddMenu("A_djust", Item("_Effects…", OpenEffects, "Ctrl+Shift+F"), new Separator(),
            Item("_Brightness / contrast…", Brightness), Item("_Hue / saturation…", Saturation),
            Item("_Grayscale", () => ApplyFilter((r, g, b) => { double gray = .2126 * r + .7152 * g + .0722 * b; return (gray, gray, gray); })),
            Item("_Invert colors", () => ApplyFilter((r, g, b) => (255 - r, 255 - g, 255 - b))),
            Item("_Threshold…", Threshold), Item("_Levels…", Levels), new Separator(), Item("Gaussian _blur…", BlurLayer));
        var view = AddMenu("_View", Item("_Fit canvas", Surface.Fit, "0"), Item("_Actual size", () => Surface.SetZoom(1), "1"),
            Item("Zoom in", () => Surface.SetZoom(Surface.Zoom * 1.2)), Item("Zoom out", () => Surface.SetZoom(Surface.Zoom / 1.2)), new Separator(),
            Item("_Flip preview horizontally", Surface.FlipView), Item("Rotate view left", () => Surface.RotateView(-15)),
            Item("Rotate view right", () => Surface.RotateView(15)), Item("_Reset view", Surface.ResetView),
            new Separator(), Item("Hide/show side dock", CleanView, "Tab"), Item("Drawing ruler…", ConfigureRuler));
        int fixedViewItems = view.Items.Count;
        view.SubmenuOpened += (_, _) =>
        {
            while (view.Items.Count > fixedViewItems) view.Items.RemoveAt(view.Items.Count - 1);
            view.Items.Add(Toggle("Vertical symmetry", () => Surface.Symmetry, () => { Surface.Symmetry = !Surface.Symmetry; Surface.InvalidateVisual(); }));
        };
        var animate = AddMenu("Ani_mation");
        animate.Items.Add(Item("_New animation…", NewAnimation));
        animate.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, animate)) return;
            while (animate.Items.Count > 1) animate.Items.RemoveAt(animate.Items.Count - 1);
            if (page?.Animation == null)
                animate.Items.Add(Item("_Animate a copy of this canvas", ConvertDrawingToAnimation));
            else
            {
                animate.Items.Add(Item("_Play / stop", TogglePlayback, "F5"));
                animate.Items.Add(Item("_Onion skin settings…", OnionDialog));
                animate.Items.Add(Item("_Timing…", FrameTimingDialog));
                animate.Items.Add(new Separator());
                var undoFrames = Item("Undo timeline edit", () => ChangeTimeline(a => a.Undo()));
                undoFrames.IsEnabled = page.Animation.CanUndo;
                animate.Items.Add(undoFrames);
                var redoFrames = Item("Redo timeline edit", () => ChangeTimeline(a => a.Redo()));
                redoFrames.IsEnabled = page.Animation.CanRedo;
                animate.Items.Add(redoFrames);
                animate.Items.Add(new Separator());
                animate.Items.Add(Item("_Export animation…", ExportAnimation));
            }
        };
        AddMenu("_Help", Item("_Keyboard shortcuts", Shortcuts), Item("Check for _updates…", CheckUpdatesFromMenu));
    }

    private MenuItem AddMenu(string name, params object[] items)
    {
        var menu = MenuEntry(name);
        foreach (var item in items) menu.Items.Add(item);
        Menus.Items.Add(menu);
        return menu;
    }

    private void RefreshRecent()
    {
        if (recentMenu == null) return;
        recentMenu.Items.Clear();
        foreach (string path in preferences.Recent.Where(File.Exists))
            recentMenu.Items.Add(Item(System.IO.Path.GetFileName(path), () => OpenPath(path)));
        if (recentMenu.Items.Count == 0)
        {
            var empty = MenuEntry("No recent files");
            empty.IsEnabled = false;
            recentMenu.Items.Add(empty);
        }
    }

    private void Remember(string path)
    {
        preferences.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        preferences.Recent.Insert(0, path);
        if (preferences.Recent.Count > 12) preferences.Recent.RemoveRange(12, preferences.Recent.Count - 12);
        RefreshRecent();
    }

    private void NewCanvas() => NewCanvas(animation: false);

    private void NewCanvas(bool animation)
    {
        if (applyingFilter || page?.Doc.InEdit == true) return;
        var form = new Form(this, animation ? "New animation" : "New canvas");
        var name = form.Text("Name", $"Untitled {sequence + 1}");
        var presets = form.Choice("Preset", new[] { "Custom", "Illustration · 1920 × 1440", "Square · 2048 × 2048", "Portrait · 2000 × 3000", "Landscape · 3000 × 2000", "A4 at 300 DPI · 2480 × 3508" }, "Illustration · 1920 × 1440");
        if (animation) presets.SelectedIndex = 0;
        var width = form.Numeric("Width (px)", animation ? "1280" : "1920", 1, Document.DimensionLimit);
        var height = form.Numeric("Height (px)", animation ? "720" : "1440", 1, Document.DimensionLimit);
        var dpi = form.Numeric("Print resolution (DPI)", "96", 1, 1200);
        presets.SelectionChanged += (_, _) =>
        {
            var sizes = new[] { (1920, 1440), (1920, 1440), (2048, 2048), (2000, 3000), (3000, 2000), (2480, 3508) };
            int index = presets.SelectedIndex;
            if (index <= 0) return;
            width.Text = sizes[index].Item1.ToString(); height.Text = sizes[index].Item2.ToString();
            dpi.Text = index == 5 ? "300" : "96";
        };
        foreach (var field in new[] { width, height })
            field.GotKeyboardFocus += (_, _) => presets.SelectedIndex = 0;
        var paper = form.Choice("Background", new[] { "Warm paper", "White", "Transparent", "Foreground color" }, "Warm paper");
        var share = File.Exists(Path.Combine(Path.GetDirectoryName(PhoneGallery)!, "pairing.json"))
            ? form.Check("Sync to phone", true) : null;
        form.Run(() =>
        {
            uint color = paper.SelectedIndex switch { 1 => 0xffffffff, 2 => 0, 3 => Surface.Color, _ => 0xfff0e9e2 };
            AddBlank(Form.Integer(width, 1, Document.DimensionLimit), Form.Integer(height, 1, Document.DimensionLimit), color,
                string.IsNullOrWhiteSpace(name.Text) ? $"Untitled {sequence + 1}" : name.Text.Trim(), Form.Integer(dpi, 1, 1200), animation,
                share?.IsChecked == true);
            sequence++;
        });
        FocusCanvas();
    }

    private static string ImportFilter => "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|All files|*.*";
    private void Open()
    {
        if (applyingFilter || page?.Doc.InEdit == true) return;
        var dialog = new OpenFileDialog
        {
            Filter = "Projects and images|*.raint;*.raintanim;*.psd;*.ora;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|Raint drawings|*.raint|Raint animations|*.raintanim|Photoshop PSD|*.psd|OpenRaster|*.ora|" + ImportFilter,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true) foreach (string path in dialog.FileNames) OpenPath(path);
    }

    private void OpenPath(string path, bool onStart = false)
    {
        if (applyingFilter || page?.Doc.InEdit == true) return;
        try
        {
            path = System.IO.Path.GetFullPath(path);
            if (IsPhonePainting(path)) { OpenPhonePainting(path); return; }
            var existing = pages.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            if (existing != null) { Activate(existing); return; }
            switch (System.IO.Path.GetExtension(path).ToLowerInvariant())
            {
                case ".raint":
                    var project = ProjectFile.Open(path);
                    AddPage(new(project.Document, project.Title, path));
                    break;
                case ".raintanim":
                    var movie = AnimationFile.Open(path);
                    AddPage(new Page(movie.Animation.Current.Document, movie.Title, path) { Animation = movie.Animation });
                    break;
                case ".ora":
                    var ora = Codec.OpenOra(path);
                    AddPage(new(ora.Document, ora.Title));
                    break;
                case ".psd":
                    using (var stream = File.OpenRead(path))
                        AddPage(new(PsdFile.Read(stream), System.IO.Path.GetFileNameWithoutExtension(path)));
                    break;
                default:
                    var bitmap = Codec.OpenBitmap(path);
                    var image = Codec.Decode(bitmap);
                    var doc = new Document(image.Width, image.Height, 0, Math.Clamp((int)Math.Round(bitmap.DpiX), 1, 1200));
                    doc.Rename("Image");
                    doc.ImportPixels(image.Width, image.Height, image.Pixels);
                    doc.ClearHistory();
                    doc.MarkSaved();
                    AddPage(new(doc, System.IO.Path.GetFileNameWithoutExtension(path)));
                    break;
            }
            Remember(path);
            Report("Opened " + System.IO.Path.GetFileName(path));
        }
        catch (Exception ex) { Problem(onStart ? "Could not open the startup file" : "Could not open the file", ex); }
    }

    private void ImportLayer()
    {
        if (!CanCommand()) return;
        if (Doc.Layers.Count >= Document.LayerLimit) { Report("Layer limit reached"); return; }
        var dialog = new OpenFileDialog { Filter = ImportFilter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            ImportImageLayer(Codec.OpenBitmap(dialog.FileName), Path.GetFileNameWithoutExtension(dialog.FileName), 255);
        }
        catch (Exception ex) { Problem("Could not import the image", ex); }
    }

    private bool Save(bool saveAs = false, Page? target = null)
    {
        StopPlayback();
        var item = target ?? page;
        if (item == null || item.Doc.InEdit) return false;
        var destination = item.Path;
        if (destination == null || saveAs)
        {
            var dialog = new SaveFileDialog { Filter = item.Animation == null ? "Raint drawing|*.raint" : "Raint animation|*.raintanim",
                DefaultExt = item.Extension, AddExtension = true,
                FileName = SafeName(item.Name), OverwritePrompt = true };
            if (dialog.ShowDialog(this) != true) return false;
            destination = dialog.FileName;
        }
        try
        {
            var linked = pages.FirstOrDefault(p => p != item && string.Equals(p.Path, destination, StringComparison.OrdinalIgnoreCase));
            if (linked != null) throw new IOException("This project is already open in a different tab.");
            string title = saveAs || item.Path == null ? System.IO.Path.GetFileNameWithoutExtension(destination) : item.Name;
            if (!destination.EndsWith(item.Extension, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Use the {item.Extension} file extension.");
            if (IsPhonePainting(destination))
            {
                SavePhonePainting(item, destination, title);
                return true;
            }
            else if (item.Animation is { } animation) AnimationFile.Save(animation, destination, title);
            else ProjectFile.Save(item.Doc, destination, title);
            item.PhoneRevision = null;
            item.PhoneStamp = null;
            item.Name = title;
            item.Path = destination;
            if (item.Animation is { } savedAnimation) savedAnimation.MarkSaved();
            else item.Doc.MarkSaved();
            item.NeedsSave = false;
            RemoveRecovery(item);
            Remember(destination);
            RefreshTabs();
            DocumentChanged();
            Report("Saved " + System.IO.Path.GetFileName(destination));
            return true;
        }
        catch (Exception ex) { Problem("Could not save the project", ex); return false; }
    }

    private void ExportImage()
    {
        if (!CanCommand()) return;
        var form = new Form(this, "Export image");
        var format = form.Choice("Format", new[] { "PNG", "JPEG", "TIFF", "BMP" }, "PNG");
        var paper = form.Check("Include paper", true);
        var quality = form.Numeric("JPEG quality", preferences.JpegQuality.ToString(), 10, 100);
        quality.IsEnabled = false;
        format.SelectionChanged += (_, _) => quality.IsEnabled = format.SelectedIndex == 1;
        int index = 0, jpeg = preferences.JpegQuality;
        if (!form.Run(() => { index = format.SelectedIndex; if (index == 1) jpeg = Form.Integer(quality, 10, 100); })) return;
        var types = new[] { ("PNG image", "png"), ("JPEG image", "jpg"), ("TIFF image", "tiff"), ("Bitmap image", "bmp") };
        var type = types[index];
        var dialog = new SaveFileDialog { Filter = $"{type.Item1}|*.{type.Item2}", DefaultExt = "." + type.Item2,
            AddExtension = true, FileName = SafeName(page!.Name), OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Codec.Export(Doc, dialog.FileName, paper.IsChecked == true, jpeg);
            Report("Exported " + System.IO.Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex) { Problem("Could not export the image", ex); }
    }

    private void ExportOra()
    {
        if (!CanCommand()) return;
        if (!Codec.CanExportOra(Doc)) { Problem("OpenRaster export", new InvalidOperationException("This project uses masks, clipping, or a blend mode that requires the .raint format.")); return; }
        var dialog = new SaveFileDialog { Filter = "OpenRaster file|*.ora", DefaultExt = ".ora", AddExtension = true, FileName = SafeName(page!.Name) };
        if (dialog.ShowDialog(this) != true) return;
        try { Codec.ExportOra(Doc, dialog.FileName, page.Name); Report("Exported editable OpenRaster"); }
        catch (Exception ex) { Problem("Could not export OpenRaster", ex); }
    }

    private void ExportPsd()
    {
        if (!CanCommand()) return;
        var dialog = new SaveFileDialog { Filter = "Photoshop PSD|*.psd", DefaultExt = ".psd", AddExtension = true, FileName = SafeName(page!.Name) };
        if (dialog.ShowDialog(this) != true) return;
        try { Codec.ExportPsd(Doc, dialog.FileName); Report("Exported layered PSD"); }
        catch (Exception ex) { Problem("Could not export the PSD", ex); }
    }

    private static string SafeName(string title)
    {
        var valid = new string(title.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(valid) ? "Untitled" : valid;
    }

    private void Problem(string title, Exception error)
    {
        Report(title);
        MessageBox.Show(this, error.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Resize(bool resample)
    {
        if (!CanCommand()) return;
        var f = new Form(this, resample ? "Resample image" : "Resize canvas");
        var width = f.Numeric("Width (px)", Doc.Width.ToString(), 1, Document.DimensionLimit);
        var height = f.Numeric("Height (px)", Doc.Height.ToString(), 1, Document.DimensionLimit);
        var anchor = f.Choice("Anchor", new[] { "Center", "Top-left", "Bottom-right" }, "Center");
        anchor.IsEnabled = !resample;
        f.Run(() =>
        {
            int w = Form.Integer(width, 1, Document.DimensionLimit), h = Form.Integer(height, 1, Document.DimensionLimit);
            if (w == Doc.Width && h == Doc.Height) return;
            int divisor = anchor.SelectedIndex == 0 ? 2 : 1;
            ChangeCanvas(d => d.ResizeCanvas(w, h, anchor.SelectedIndex == 1 ? 0 : (w - d.Width) / divisor,
                anchor.SelectedIndex == 1 ? 0 : (h - d.Height) / divisor, resample));
        });
        FocusCanvas();
    }

    private void Crop()
    {
        if (!CanCommand() || Doc.Selection is not { } selection) { Report("Make a selection to crop"); return; }
        int left = Math.Clamp(selection.Left, 0, Doc.Width - 1), top = Math.Clamp(selection.Top, 0, Doc.Height - 1);
        int right = Math.Clamp(selection.Right, left + 1, Doc.Width), bottom = Math.Clamp(selection.Bottom, top + 1, Doc.Height);
        ChangeCanvas(d => d.ResizeCanvas(right - left, bottom - top, -left, -top, false));
    }

    private void Paper()
    {
        if (!CanCommand()) return;
        var f = new Form(this, "Paper color");
        var input = f.Text("RGB / ARGB hex", Doc.Paper == 0 ? "#00000000" : $"#{Doc.Paper:X8}");
        var transparent = f.Check("Transparent", Doc.Paper == 0);
        f.Run(() =>
        {
            if (transparent.IsChecked == true) { ChangeCanvas(d => d.SetPaper(0)); return; }
            string hex = input.Text.Trim().TrimStart('#');
            if ((hex.Length != 6 && hex.Length != 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color))
                throw new ArgumentException("Enter six RGB or eight ARGB hexadecimal digits.");
            ChangeCanvas(d => d.SetPaper(hex.Length == 6 ? color | 0xff000000u : color));
        });
    }

    private void ConfigureRuler()
    {
        if (!CanCommand()) return;
        var ruler = Surface.Ruler;
        var f = new Form(this, "Drawing ruler");
        string[] names = { "Off", "Parallel", "One-point perspective", "Two-point perspective" };
        var mode = f.Choice("Guide", names, names[(int)ruler.Mode]);
        var angle = f.Numeric("Angle (degrees)", ruler.Angle.ToString("0.#"), -180, 180);
        var horizon = f.Numeric("Horizon (% from top)", (ruler.Horizon * 100).ToString("0.#"), -100, 200);
        var left = f.Numeric("Left vanishing point (%)", (ruler.Left * 100).ToString("0.#"), -300, 99);
        var right = f.Numeric("Right vanishing point (%)", (ruler.Right * 100).ToString("0.#"), 1, 400);
        f.Note("Start a stroke in the direction you want. Raint locks it to the nearest guide for the rest of the stroke.");
        mode.SelectionChanged += (_, _) => Refresh();
        Refresh();
        f.Run(() =>
        {
            var selected = (RulerMode)mode.SelectedIndex;
            var next = ruler with { Mode = selected };
            if (selected == RulerMode.Parallel) next = next with { Angle = Form.Number(angle, -180, 180) };
            if (selected is RulerMode.OnePoint or RulerMode.TwoPoint)
                next = next with { Horizon = Form.Number(horizon, -100, 200) / 100 };
            if (selected == RulerMode.TwoPoint)
            {
                double l = Form.Number(left, -300, 99) / 100, r = Form.Number(right, 1, 400) / 100;
                if (l >= r) throw new ArgumentException("Place the left vanishing point to the left of the right one.");
                next = next with { Left = l, Right = r };
            }
            page!.Ruler = Surface.Ruler = next;
            Surface.InvalidateVisual();
        });

        void Refresh()
        {
            angle.IsEnabled = mode.SelectedIndex == 1;
            horizon.IsEnabled = mode.SelectedIndex is 2 or 3;
            left.IsEnabled = right.IsEnabled = mode.SelectedIndex == 3;
        }
    }

    private void Flip(bool horizontal)
    {
        ChangeCanvas(d => d.ResizeCanvas(d.Width, d.Height, 0, 0, false, flipX: horizontal, flipY: !horizontal));
    }

    private IEnumerable<object> LayerCommands()
    {
        yield return Item("_Add layer", () => { if (CanCommand()) Doc.AddLayer(); }, "Ctrl+Shift+N");
        yield return Item("_Rename…", RenameLayer);
        yield return Item("_Duplicate", () => { if (CanCommand()) Doc.Duplicate(); });
        yield return Item("_Delete layer", DeleteLayer, "Delete");
        var merge = Item("_Merge down", () => { if (CanCommand()) Doc.MergeDown(); });
        merge.IsEnabled = page?.Doc.CanMergeDown == true;
        yield return merge;
        yield return Item("Group selected layer", () => { if (CanCommand()) Doc.GroupLayer(); });
        if (page?.Doc.Active.IsGroup == true) yield return Item("Ungroup", () => { if (CanCommand()) Doc.Ungroup(); });
        yield return new Separator();
        if (page != null)
        {
            if (Doc.Active.Text != null)
            {
                yield return Item("_Edit text…", EditTextLayer);
                yield return Item("_Rasterize text", () => { if (CanCommand()) Doc.RasterizeText(); });
            }
            yield return Toggle("_Visible", () => Doc.Active.Visible, () => { if (CanCommand()) Doc.SetVisibility(!Doc.Active.Visible); });
            yield return Toggle("_Lock", () => Doc.Active.Locked, () => { if (CanCommand()) Doc.SetLock(!Doc.Active.Locked); });
            if (!Doc.Active.IsGroup)
                yield return Toggle("_Alpha lock", () => Doc.Active.AlphaLock, () => { if (CanCommand()) Doc.SetAlphaLock(!Doc.Active.AlphaLock); });
            yield return Toggle("_Clipping", () => Doc.Active.Clip, () => { if (CanCommand()) Doc.SetClip(!Doc.Active.Clip); });
            if (!Doc.Active.IsGroup)
                yield return Item(Doc.Active.HasMask ? "Remove mas_k" : "Add mas_k", () => { if (CanCommand()) { if (Doc.Active.HasMask) Doc.RemoveMask(); else Doc.AddMask(); } });
        }
        yield return new Separator();
        yield return Item("_Transform…", TransformLayer, "Ctrl+T");
        yield return Item("Move layer up", () => { if (CanCommand()) Doc.MoveLayer(1); });
        yield return Item("Move layer down", () => { if (CanCommand()) Doc.MoveLayer(-1); });
    }

    private void ShowLayerMenu()
    {
        var menu = PopupMenu(LayerMore);
        foreach (var item in LayerCommands()) menu.Items.Add(item);
        menu.IsOpen = true;
    }

    private void RenameLayer()
    {
        if (!CanCommand()) return;
        var f = new Form(this, "Rename layer");
        var name = f.Text("Name", Doc.Active.Name);
        f.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("Enter a layer name.");
            Doc.Rename(name.Text);
        });
    }

    private void SelectAll()
    {
        if (!CanCommand()) return;
        Doc.Selection = new(SelectionKind.Rectangle, 0, 0, Doc.Width, Doc.Height);
        Surface.InvalidateVisual();
    }

    private void Deselect()
    {
        if (!CanCommand()) return;
        Doc.Selection = null;
        Surface.InvalidateVisual();
    }

    private void SelectOpaque()
    {
        if (!CanCommand()) return;
        Doc.Selection = Doc.SelectLayerPixels();
        Surface.InvalidateVisual();
    }

    private void InvertSelection()
    {
        if (!CanCommand()) return;
        Doc.Selection = Doc.InvertSelection();
        Surface.InvalidateVisual();
    }

    private void ResizeSelection(bool grow)
    {
        if (!CanCommand() || Doc.Selection == null) { Report("Make a selection first"); return; }
        var form = new Form(this, grow ? "Expand selection" : "Contract selection");
        var distance = form.Numeric("Radius (px)", "2", 1, 128);
        form.Run(() => Doc.Selection = Doc.ResizeSelection((grow ? 1 : -1) * Form.Integer(distance, 1, 128)));
        Surface.InvalidateVisual();
    }

    private void PrintResolution()
    {
        if (!CanCommand()) return;
        var form = new Form(this, "Print resolution");
        var dpi = form.Numeric("DPI", Doc.Dpi.ToString(), 1, 1200);
        form.Note("Changes the printed size. Canvas pixels stay the same.");
        form.Run(() => { int value = Form.Integer(dpi, 1, 1200); ChangeCanvas(d => d.SetDpi(value)); });
    }

    private void Clear() { if (CanCommand()) Doc.ClearSelection(); }

    private void TransformLayer()
    {
        if (!CanCommand() || !Doc.CanPaint) return;
        var f = new Form(this, "Transform pixels");
        var x = f.Numeric("Horizontal move (px)", "0", -Document.DimensionLimit, Document.DimensionLimit);
        var y = f.Numeric("Vertical move (px)", "0", -Document.DimensionLimit, Document.DimensionLimit);
        var scale = f.Numeric("Scale (%)", "100", 1, 400);
        var angle = f.Numeric("Rotation (degrees)", "0", -360, 360);
        var flip = f.Check("Mirror horizontally", false);
        f.Run(() =>
        {
            int dx = Form.Integer(x, -Document.DimensionLimit, Document.DimensionLimit), dy = Form.Integer(y, -Document.DimensionLimit, Document.DimensionLimit);
            double factor = Form.Number(scale, 1, 400) / 100, degrees = Form.Number(angle, -360, 360);
            bool mirror = flip.IsChecked == true;
            if (dx != 0 || dy != 0 || factor != 1 || degrees != 0 || mirror) Doc.Transform(dx, dy, factor, degrees, mirror);
        });
        Surface.InvalidateVisual();
    }

    private void Copy(bool cut)
    {
        if (!CanCommand()) return;
        var s = Doc.Selection;
        int l = Math.Clamp(s?.Left ?? 0, 0, Doc.Width), t = Math.Clamp(s?.Top ?? 0, 0, Doc.Height);
        int r = Math.Clamp(s?.Right ?? Doc.Width, l, Doc.Width), b = Math.Clamp(s?.Bottom ?? Doc.Height, t, Doc.Height);
        if (r == l || b == t) return;
        try
        {
            var bitmap = Codec.Bitmap(r - l, b - t, Doc.ReadPixels(l, t, r - l, b - t));
            var data = new DataObject();
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(stream);
            data.SetData("PNG", new MemoryStream(stream.ToArray()));
            data.SetImage(bitmap);
            Clipboard.SetDataObject(data, true);
            if (cut) Doc.ClearSelection();
        }
        catch (Exception ex) { Problem("Clipboard unavailable", ex); }
    }

    private void Paste()
    {
        if (!CanCommand() || Doc.Layers.Count >= Document.LayerLimit) return;
        try
        {
            BitmapSource? bitmap = null;
            if (Clipboard.GetDataObject()?.GetData("PNG") is Stream stream)
            {
                using (stream) { if (stream.CanSeek) stream.Position = 0; bitmap = Codec.OpenBitmap(stream); }
            }
            else if (Clipboard.ContainsImage()) bitmap = Clipboard.GetImage();
            if (bitmap == null) { Report("Clipboard contains no image"); return; }
            var image = Codec.Decode(bitmap);
            Doc.AddLayer("Pasted image");
            Doc.ImportPixels(image.Width, image.Height, image.Pixels, Doc.Selection?.Left ?? (Doc.Width - image.Width) / 2,
                Doc.Selection?.Top ?? (Doc.Height - image.Height) / 2);
            Deselect();
        }
        catch (Exception ex) { Problem("Could not paste the image", ex); }
    }

    private void PlaceText(Point point)
    {
        if (!CanCommand() || Doc.Layers.Count >= Document.LayerLimit || point.X < 0 || point.Y < 0 || point.X >= Doc.Width || point.Y >= Doc.Height) return;
        TextDialog(new TextLayer("", "Segoe UI", 48, Surface.Color, (int)point.X, (int)point.Y), false);
    }

    private void EditTextLayer()
    {
        if (CanCommand() && !Doc.Active.Locked && Doc.Active.Text is { } text) TextDialog(text, true);
    }

    private void TextDialog(TextLayer original, bool editing)
    {
        var f = new Form(this, editing ? "Edit text" : "Place text", 435);
        var text = f.Text("Text", original.Content);
        text.AcceptsReturn = true;
        text.TextWrapping = TextWrapping.Wrap;
        text.MinHeight = 83;
        text.VerticalContentAlignment = VerticalAlignment.Top;
        var families = Fonts.SystemFontFamilies.Select(f => f.Source).Append(original.Font).Distinct().OrderBy(s => s).ToArray();
        var font = f.Choice("Font", families, original.Font);
        var size = f.Numeric("Size (px)", original.Size.ToString(), 4, 600);
        var color = f.Text("ARGB hex", $"#{original.Color:X8}");
        var x = f.Numeric("X position (px)", original.X.ToString(), -8192, 16384);
        var y = f.Numeric("Y position (px)", original.Y.ToString(), -8192, 16384);
        var bold = f.Check("Bold", original.Bold);
        var italic = f.Check("Italic", original.Italic);
        var rtl = f.Check("Right to left", original.RightToLeft);
        f.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(text.Text)) throw new ArgumentException("Enter text to place on the canvas.");
            if (text.Text.Length > 500) throw new ArgumentException("Enter 500 characters or fewer.");
            string hex = color.Text.Trim().TrimStart('#');
            if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint ink))
                throw new ArgumentException("Enter six RGB or eight ARGB hexadecimal digits.");
            if (hex.Length == 6) ink |= 0xff000000;
            var info = new TextLayer(text.Text, font.SelectedItem as string ?? original.Font, Form.Integer(size, 4, 600), ink,
                Form.Integer(x, -8192, 16384), Form.Integer(y, -8192, 16384),
                bold.IsChecked == true, italic.IsChecked == true, rtl.IsChecked == true);
            var type = new Typeface(new FontFamily(info.Font), info.Italic ? FontStyles.Italic : FontStyles.Normal,
                info.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(info.Content, CultureInfo.CurrentCulture,
                info.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, type, info.Size, Paint(info.Color), 1);
            formatted.MaxTextWidth = Math.Clamp(Doc.Width - info.X, 1, Document.DimensionLimit);
            formatted.MaxTextHeight = Math.Clamp(Doc.Height - info.Y, 1, Document.DimensionLimit);
            int width = Math.Min(Document.DimensionLimit, Math.Max(1, (int)Math.Ceiling(formatted.WidthIncludingTrailingWhitespace + 12)));
            int height = Math.Min(Document.DimensionLimit, Math.Max(1, (int)Math.Ceiling(formatted.Height + 10)));
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen()) context.DrawText(formatted, info.RightToLeft ? new(width - 3, 1) : new(3, 1));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            uint[] data = new uint[width * height];
            bitmap.CopyPixels(data, width * 4, 0);
            if (!Doc.SetEditableText(info, width, height, data, editing))
                throw new ArgumentException("The selected layer or group cannot accept editable text.");
        });
        FocusCanvas();
    }

    private void ApplyFilter(Func<double, double, double, (double R, double G, double B)> filter)
    {
        if (!CanCommand()) return;
        Doc.AdjustPixels(p =>
        {
            var (r, g, b) = filter(Pixels.R(p), Pixels.G(p), Pixels.B(p));
            return (p & 0xff000000u) | Channel(r) << 16 | Channel(g) << 8 | Channel(b);
        });
        static uint Channel(double v) => (uint)Math.Clamp(Math.Round(v), 0, 255);
    }

    private void OpenEffects()
    {
        if (!CanCommand() || !Doc.CanPaint || Doc.EditMask) { Report("Select an editable paint layer"); return; }
        var target = Doc;
        var shelf = new EffectShelf(this, target, Surface);
        if (shelf.ShowDialog() == true && shelf.Result is { } result)
        {
            bool applied = target.ApplyRasterEffect(result, shelf.ApplyToCopy);
            Report(applied ? "Effect applied" : "No pixels changed");
        }
        FocusCanvas();
    }

    private void Brightness()
    {
        if (!CanCommand()) return;
        var f = new Form(this, "Brightness and contrast");
        var b = f.Numeric("Brightness (−100 to 100)", "0", -100, 100);
        var c = f.Numeric("Contrast (−100 to 100)", "0", -100, 100);
        f.Run(() =>
        {
            double shift = Form.Integer(b, -100, 100) * 2.55, contrast = (Form.Integer(c, -100, 100) + 100) / 100.0;
            if (shift != 0 || contrast != 1) ApplyFilter((r, g, b) => (Adjust(r), Adjust(g), Adjust(b)));
            double Adjust(double v) => (v - 127.5) * contrast + 127.5 + shift;
        });
    }

    private void Saturation()
    {
        if (!CanCommand()) return;
        var f = new Form(this, "Hue and saturation");
        var hue = f.Numeric("Hue shift (degrees)", "0", -360, 360);
        var sat = f.Numeric("Saturation (%)", "100", 0, 250);
        f.Run(() =>
        {
            double degrees = Form.Number(hue, -360, 360), factor = Form.Number(sat, 0, 250) / 100;
            if (degrees == 0 && factor == 1) return;
            ApplyFilter((r, g, b) =>
            {
                var hsv = ColorWheel.ToHsv(System.Windows.Media.Color.FromRgb((byte)r, (byte)g, (byte)b));
                var rgb = ColorWheel.FromHsv(hsv.H + degrees, Math.Clamp(hsv.S * factor, 0, 1), hsv.V);
                return (rgb.R, rgb.G, rgb.B);
            });
        });
    }

    private void Threshold()
    {
        if (!CanCommand()) return;
        var f = new Form(this, "Threshold");
        var level = f.Numeric("Level (0–255)", "128", 0, 255);
        f.Run(() =>
        {
            int value = Form.Integer(level, 0, 255);
            ApplyFilter((r, g, b) => { double gray = .2126 * r + .7152 * g + .0722 * b >= value ? 255 : 0; return (gray, gray, gray); });
        });
    }

    private void Levels()
    {
        if (!CanCommand()) return;
        var form = new Form(this, "Levels");
        var black = form.Numeric("Input black", "0", 0, 254);
        var white = form.Numeric("Input white", "255", 1, 255);
        var gamma = form.Numeric("Midtone gamma", "1", .1, 10, .05);
        var darkest = form.Numeric("Output black", "0", 0, 255);
        var lightest = form.Numeric("Output white", "255", 0, 255);
        form.Run(() =>
        {
            int low = Form.Integer(black, 0, 254), high = Form.Integer(white, 1, 255);
            if (low >= high) throw new ArgumentException("Input black must be below input white.");
            double exponent = 1 / Form.Number(gamma, .1, 10);
            int outputLow = Form.Integer(darkest, 0, 255), outputHigh = Form.Integer(lightest, 0, 255);
            if (outputLow > outputHigh) throw new ArgumentException("Output black must be below or equal to output white.");
            var values = Enumerable.Range(0, 256).Select(v =>
                outputLow + (outputHigh - outputLow) * Math.Pow(Math.Clamp((v - low) / (double)(high - low), 0, 1), exponent)).ToArray();
            ApplyFilter((r, g, b) => (values[(int)r], values[(int)g], values[(int)b]));
        });
    }

    private async void BlurLayer()
    {
        if (!CanCommand() || !Doc.CanPaint) return;
        if (Doc.EditMask) { Report("Select the layer thumbnail to blur its paint"); return; }
        var form = new Form(this, "Gaussian blur");
        var radiusField = form.Numeric("Radius (px)", "8", 1, 32);
        int radius = 8;
        if (!form.Run(() => radius = Form.Integer(radiusField, 1, 32))) return;
        var document = Doc;
        var snapshot = document.Snapshot();
        snapshot.Selection = document.Selection;
        applyingFilter = true;
        EditorChrome.IsEnabled = false;
        Cursor = System.Windows.Input.Cursors.Wait;
        Report("Applying Gaussian blur…");
        try
        {
            var result = await Task.Run(() => snapshot.CalculateGaussianBlur(radius));
            Report(document.ApplyGaussianBlur(result) ? "Gaussian blur applied" : "No pixels changed");
        }
        catch (Exception ex) { Problem("Could not apply Gaussian blur", ex); }
        finally
        {
            applyingFilter = false;
            Cursor = null;
            EditorChrome.IsEnabled = true;
            FocusCanvas();
        }
    }

    private void EditColor()
    {
        var f = new Form(this, "Color");
        var color = Codec.Color(Surface.Color);
        var hsv = ColorWheel.ToHsv(color);
        var mode = f.Choice("Model", new[] { "RGB", "HSV" }, "RGB");
        var c1 = f.Numeric("Red / Hue", color.R.ToString(), () => new NumberDrag.Range(0, mode.SelectedIndex == 0 ? 255 : 360));
        NumberDrag.Range ChannelRange() => new(0, mode.SelectedIndex == 0 ? 255 : 100);
        var c2 = f.Numeric("Green / Saturation", color.G.ToString(), ChannelRange);
        var c3 = f.Numeric("Blue / Value", color.B.ToString(), ChannelRange);
        var alpha = f.Numeric("Alpha (%)", Math.Round(color.A * 100 / 255.0).ToString(), 0, 100);
        mode.SelectionChanged += (_, _) =>
        {
            c1.Text = mode.SelectedIndex == 0 ? color.R.ToString() : hsv.H.ToString("F1");
            c2.Text = mode.SelectedIndex == 0 ? color.G.ToString() : (hsv.S * 100).ToString("F1");
            c3.Text = mode.SelectedIndex == 0 ? color.B.ToString() : (hsv.V * 100).ToString("F1");
        };
        f.Run(() =>
        {
            byte a = (byte)Math.Round(Form.Number(alpha, 0, 100) * 255 / 100);
            SetColor(Codec.Value(mode.SelectedIndex == 0
                ? System.Windows.Media.Color.FromArgb(a, (byte)Form.Integer(c1, 0, 255), (byte)Form.Integer(c2, 0, 255), (byte)Form.Integer(c3, 0, 255))
                : ColorWheel.FromHsv(Form.Number(c1, 0, 360), Form.Number(c2, 0, 100) / 100, Form.Number(c3, 0, 100) / 100, a)));
        });
    }

    private void EditBrush()
    {
        var preset = Surface.Preset;
        bool custom = preferences.Custom.Contains(preset);
        var f = new Form(this, "Brush settings", 455);
        var name = f.Text("Preset name", custom ? preset.Name : preset.Name + " custom");
        var tip = f.Choice("Tip", Enum.GetValues<Tip>().Where(t => t != Tip.Image || preset.TipPixels != null), preset.Tip);
        var hard = f.Numeric("Hardness (%)", (preset.Hardness * 100).ToString("0.#"), 0, 100);
        var flow = f.Numeric("Flow (%)", (preset.Flow * 100).ToString("0.#"), 1, 100);
        var spacing = f.Numeric("Spacing (%)", (preset.Spacing * 100).ToString("0.#"), 2, 150);
        var aspect = f.Numeric("Tip roundness (%)", (preset.Aspect * 100).ToString("0.#"), 5, 100);
        var angle = f.Numeric("Tip angle (degrees)", preset.Angle.ToString("0.#"), -180, 180);
        var texture = f.Numeric("Texture (%)", (preset.Texture * 100).ToString("0.#"), 0, 100);
        var stabilizer = f.Numeric("Stabilizer (−1 = global)", preset.Stabilizer.ToString(), -1, 100);
        var taper = f.Numeric("Start taper (px)", preset.StartTaper.ToString("0.#"), 0, 300);
        var minimum = f.Numeric("Minimum pressure size (%)", (preset.MinimumPressureSize * 100).ToString("0.#"), 0, 100);
        var load = f.Numeric("Mixer color load (%)", (preset.ColorLoad * 100).ToString("0.#"), 0, 100);
        var pickup = f.Numeric("Mixer pickup (%)", (preset.Pickup * 100).ToString("0.#"), 0, 100);
        var sample = f.Numeric("Mixer sample radius (%)", (preset.SampleRadius * 100).ToString("0.#"), 0, 100);
        f.Run(() =>
        {
            string label = name.Text.Trim();
            if (label.Length > 64 || label.Length == 0) throw new ArgumentException("Use a preset name between 1 and 64 characters.");
            if (Core.Brushes.BuiltIn.Any(p => p.Name == label) || preferences.Custom.Any(p => p.Name == label && p != preset))
                throw new ArgumentException("That preset name is already in use.");
            var updated = new BrushPreset(label, (Tip)tip.SelectedItem, Form.Number(hard, 0, 100) / 100,
                Form.Number(flow, 1, 100) / 100, Form.Number(spacing, 2, 150) / 100,
                Form.Number(aspect, 5, 100) / 100, Form.Number(angle, -180, 180), Form.Number(texture, 0, 100) / 100,
                preset.TipWidth, preset.TipHeight, preset.TipPixels,
                Form.Number(load, 0, 100) / 100, Form.Number(pickup, 0, 100) / 100, Form.Number(sample, 0, 100) / 100,
                Form.Integer(stabilizer, -1, 100), Form.Number(taper, 0, 300), Form.Number(minimum, 0, 100) / 100, preset.Dynamics);
            if (custom) preferences.Custom.Remove(preset);
            preferences.Custom.Add(updated);
            RebuildBrushes(updated.Name);
            Report("Saved brush preset " + updated.Name);
        });
    }

    private void ShowBrushMenu()
    {
        var menu = PopupMenu(ManageBrush);
        menu.Items.Add(Item("Edit or make a custom brush…", EditBrush));
        menu.Items.Add(Item("Brush dynamics…", EditBrushDynamics));
        menu.Items.Add(Item("Test selected brush…", TryBrush));
        menu.Items.Add(Item(preferences.FavoriteBrushes.Contains(Surface.Preset.Name) ? "Remove from favorites" : "Add to favorites", FavoriteSelectedBrush));
        menu.Items.Add(Item("Duplicate brush", () => AddBrushPreset(Surface.Preset with { Name = Surface.Preset.Name + " copy" })));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Import brush file…", ImportBrushAsset));
        menu.Items.Add(Item("Download brush…", DownloadBrush));
        menu.Items.Add(Item("Create brush from image…", ImportBrushTip));
        menu.Items.Add(Item("Import paper grain image…", ImportPaperGrain));
        menu.Items.Add(Item("Export selected brush…", ExportBrush));
        if (preferences.Custom.Contains(Surface.Preset))
            menu.Items.Add(Item("Delete selected custom brush", () => { preferences.Custom.Remove(Surface.Preset); RebuildBrushes(null); }));
        menu.IsOpen = true;
    }

    private void AddBrushPreset(BrushPreset preset)
    {
        string name = preset.Name[..Math.Min(60, preset.Name.Length)];
        int index = 2;
        while (Core.Brushes.BuiltIn.Concat(preferences.Custom).Any(p => p.Name == name))
            name = $"{preset.Name[..Math.Min(56, preset.Name.Length)]} {index++}";
        var imported = preset with { Name = name };
        preferences.Custom.Add(imported);
        syncing = true;
        BrushSearch.Clear();
        BrushCategory.SelectedItem = CustomBrushes;
        syncing = false;
        RebuildBrushes(name);
        PickBrush(imported);
        Report("Selected brush " + name);
    }

    private void ImportBrushTip()
    {
        var dialog = new OpenFileDialog { Filter = ImportFilter, Title = "Choose a transparent shape or dark mark on light paper" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 48 * 1024 * 1024) throw new InvalidDataException("Use an image under 48 MB.");
            AddBrushPreset(MakeImageTip(Codec.OpenBitmap(dialog.FileName), System.IO.Path.GetFileNameWithoutExtension(dialog.FileName)));
        }
        catch (Exception ex) { Problem("Could not create the brush tip", ex); }
    }

    private void ExportBrush()
    {
        var dialog = new SaveFileDialog { Filter = "Raint brush|*.raintbrush", DefaultExt = ".raintbrush", AddExtension = true, FileName = SafeName(Surface.Preset.Name) };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(Surface.Preset, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { Problem("Could not export the brush", ex); }
    }

    private void Settings()
    {
        var f = new Form(this, "Preferences", 410);
        var size = f.Check("Pen controls size", preferences.PressureSize);
        var opacity = f.Check("Pen controls opacity", preferences.PressureOpacity);
        var curve = f.Numeric("Pressure exponent", preferences.PressureCurve.ToString("0.##"), .2, 4, .02);
        f.Note("Lower exponents make light pen pressure stronger.");
        var zoom = f.Check("Reverse wheel zoom", preferences.InvertZoom);
        var merged = f.Check("Sample all layers", Surface.SampleMerged);
        var minutes = f.Numeric("Recovery interval (min)", preferences.AutosaveMinutes.ToString(), 0, 30);
        var quality = f.Numeric("Default JPEG quality", preferences.JpegQuality.ToString(), 10, 100);
        f.Note("Set the recovery interval to 0 to turn off recovery copies.");
        f.Run(() =>
        {
            double pressure = Form.Number(curve, .2, 4);
            int autosave = Form.Integer(minutes, 0, 30), jpeg = Form.Integer(quality, 10, 100);
            CapturePreferences();
            preferences.PressureSize = size.IsChecked == true; preferences.PressureOpacity = opacity.IsChecked == true;
            preferences.PressureCurve = pressure; preferences.InvertZoom = zoom.IsChecked == true;
            preferences.SampleMerged = merged.IsChecked == true;
            preferences.AutosaveMinutes = autosave; preferences.JpegQuality = jpeg;
            ApplyPreferences();
            PersistPreferences();
            Surface.InvalidateVisual();
        });
    }

    private void Shortcuts()
    {
        var f = new Form(this, "Keyboard shortcuts", 430);
        f.Note("B Brush     E Eraser     S Smudge     G Bucket fill\nI Eyedropper     X Swap colors     [ / ] Brush size\nM Rectangle selection     L Lasso     V Move pixels\nN Line     O Ellipse     U Rectangle     D Gradient\nSpace or middle mouse Pan     Scroll Zoom to pointer\n0 Fit     1 100%     Tab Show or hide side dock\nCtrl+Z Undo     Ctrl+Y Redo     Ctrl+T Transform\nCtrl+N New     Ctrl+O Open     Ctrl+S Save\nCtrl+Shift+N Layer     Ctrl+Shift+E Export image");
        f.Run(() => { });
    }
}
