using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private readonly Stopwatch animationClock = new();
    private readonly DispatcherTimer playback = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(14) };
    private readonly Dictionary<Guid, (Button Button, Image Image)> frameCards = new();
    private readonly Dictionary<Guid, BitmapSource> framePreviews = new();
    private int previewFrame = -1;

    private void InitializeAnimation()
    {
        playback.Tick += (_, _) => PlayAnimationTick();
        Welcome.NewAnimationRequested += NewAnimation;
        FramePrevious.Click += (_, _) => MoveToFrame(-1);
        FrameNext.Click += (_, _) => MoveToFrame(1);
        FrameAdd.Click += (_, _) => ChangeTimeline(a => a.Add(false));
        FrameDuplicate.Click += (_, _) => ChangeTimeline(a => a.Add(true));
        FrameDelete.Click += (_, _) => ChangeTimeline(a => a.Remove());
        FrameLeft.Click += (_, _) => ChangeTimeline(a => a.Move(-1));
        FrameRight.Click += (_, _) => ChangeTimeline(a => a.Move(1));
        FramePlay.Click += (_, _) => TogglePlayback();
        FrameOnion.Click += (_, _) => ToggleOnion();
        FrameTiming.Click += (_, _) => FrameTimingDialog();
    }

    private void NewAnimation() => NewCanvas(animation: true);

    private void ConvertDrawingToAnimation()
    {
        if (!CanCommand() || page?.Animation != null) return;
        var copy = Doc.Snapshot();
        AddPage(new Page(copy, page!.Name + " animation")
        {
            Animation = new AnimationProject(copy),
            NeedsSave = true,
            Ruler = page.Ruler
        });
    }

    private void ChangeTimeline(Action<AnimationProject> change, bool rebuild = true)
    {
        if (!CanCommand() || page?.Animation is not { } animation) return;
        var old = Doc;
        change(animation);
        if (!ReferenceEquals(old, Doc))
        {
            old.StructureChanged -= DocumentChanged;
            Doc.StructureChanged += DocumentChanged;
            if (old.Width == Doc.Width && old.Height == Doc.Height) Surface.SetFrame(Doc);
            else Surface.Document = Doc;
            syncing = true;
            LayerList.Items.Clear();
            thumbnails.Clear();
            syncing = false;
        }
        RefreshTimeline(rebuild);
        DocumentChanged();
        FocusCanvas();
    }

    private void ChangeCanvas(Action<Document> change)
    {
        if (!CanCommand()) return;
        if (page?.Animation == null) change(Doc);
        else
        {
            framePreviews.Clear();
            ChangeTimeline(a => a.ChangeCanvases(change));
        }
    }

    private void MoveToFrame(int delta)
    {
        if (page?.Animation is not { } animation) return;
        ChangeTimeline(a => a.Select(animation.Index + delta), rebuild: false);
    }

    private void RefreshTimeline(bool rebuild = true)
    {
        var animation = page?.Animation;
        TimelinePanel.Visibility = animation == null ? Visibility.Collapsed : Visibility.Visible;
        if (animation == null)
        {
            frameCards.Clear();
            framePreviews.Clear();
            FrameCards.Children.Clear();
            Surface.SetOnions(Array.Empty<CanvasView.OnionPreview>());
            return;
        }
        if (rebuild)
        {
            frameCards.Clear();
            FrameCards.Children.Clear();
            foreach (Guid stale in framePreviews.Keys.Where(id => !animation.Frames.Any(f => f.Id == id)).ToArray())
                framePreviews.Remove(stale);
            for (int i = 0; i < animation.Frames.Count; i++)
            {
                int index = i;
                var frame = animation.Frames[i];
                var image = new Image { Width = 66, Height = 41, Stretch = Stretch.Uniform, Source = framePreviews.GetValueOrDefault(frame.Id) };
                var title = new TextBlock { Text = frame.Exposure == 1 ? $"{i + 1}" : $"{i + 1}  ·  {frame.Exposure}", FontSize = 11,
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 3, 0, 0) };
                var body = new StackPanel();
                body.Children.Add(image);
                body.Children.Add(title);
                var button = new Button
                {
                    Content = body, Width = 78, Height = 62, Padding = new(4, 2, 4, 1), Margin = new(0, 0, 5, 0),
                    Focusable = false, ToolTip = $"Frame {i + 1}"
                };
                AutomationProperties.SetName(button, $"Frame {i + 1}");
                button.Click += (_, _) => ChangeTimeline(a => a.Select(index), rebuild: false);
                FrameCards.Children.Add(button);
                frameCards[frame.Id] = (button, image);
            }
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => FillFramePreviews(animation)));
        }
        MarkFrame(animation, animation.Index);
        if (frameCards.TryGetValue(animation.ActiveId, out var selected)) selected.Button.BringIntoView();
        FramePrevious.IsEnabled = animation.Index > 0;
        FrameNext.IsEnabled = animation.Index + 1 < animation.Frames.Count;
        FrameLeft.IsEnabled = FramePrevious.IsEnabled;
        FrameRight.IsEnabled = FrameNext.IsEnabled;
        FrameAdd.IsEnabled = FrameDuplicate.IsEnabled = animation.Frames.Count < AnimationProject.FrameLimit;
        FrameDelete.IsEnabled = FramePlay.IsEnabled = animation.Frames.Count > 1;
        FrameOnion.IsEnabled = animation.Frames.Count > 1;
        FrameOnion.Background = C(preferences.OnionEnabled ? "Selected" : "Field");
        Surface.SetOnions(NeighborPreviews(animation));
    }

    private CanvasView.OnionPreview[] NeighborPreviews(AnimationProject animation)
    {
        if (!preferences.OnionEnabled || animationClock.IsRunning) return Array.Empty<CanvasView.OnionPreview>();
        var result = new List<CanvasView.OnionPreview>();
        double opacity = Math.Clamp(preferences.OnionOpacity, 5, 80) / 100.0;
        int index = animation.Index;
        for (int distance = 3; distance > 0; distance--)
        {
            if (distance <= preferences.OnionPrevious && index >= distance)
                result.Add(new(animation.Frames[index - distance].Document, 0xffef718d, opacity / distance));
            if (distance <= preferences.OnionNext && index + distance < animation.Frames.Count)
                result.Add(new(animation.Frames[index + distance].Document, 0xff59b4dd, opacity / distance));
        }
        return result.ToArray();
    }

    private void FillFramePreviews(AnimationProject animation)
    {
        if (page?.Animation != animation || animationClock.IsRunning) return;
        int remaining = 6;
        foreach (var frame in animation.Frames)
        {
            if (framePreviews.ContainsKey(frame.Id)) continue;
            PutFramePreview(frame);
            if (--remaining != 0) continue;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => FillFramePreviews(animation)));
            return;
        }
    }

    private void RefreshActiveFramePreview()
    {
        if (page?.Animation is { } animation && !animationClock.IsRunning && !Doc.InEdit)
            PutFramePreview(animation.Current);
    }

    private void PutFramePreview(AnimationFrame frame)
    {
        var doc = frame.Document;
        double scale = Math.Min(67.0 / doc.Width, 41.0 / doc.Height);
        int width = Math.Max(1, (int)(doc.Width * scale)), height = Math.Max(1, (int)(doc.Height * scale));
        var pixels = new uint[width * height];
        bool empty = doc.Layers.All(layer => layer.Tiles.Count == 0);
        uint paper = Pixels.FromStraight(doc.Paper == 0 ? 0xffc5c4cb : doc.Paper);
        if (empty) Array.Fill(pixels, paper);
        else
        {
            var tiles = new Dictionary<TileKey, uint[]?>();
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int sx = Math.Min(doc.Width - 1, (int)((x + .5) / scale)), sy = Math.Min(doc.Height - 1, (int)((y + .5) / scale));
                var key = TileKey.At(sx, sy);
                if (!tiles.TryGetValue(key, out var tile))
                {
                    tile = doc.HasVisiblePaint(key) ? doc.Composite(key, includePaper: false, cache: false) : null;
                    tiles[key] = tile;
                }
                pixels[y * width + x] = tile == null ? paper : Pixels.Over(paper, tile[TileKey.Index(sx, sy)]);
            }
        }
        var bitmap = Codec.Bitmap(width, height, pixels);
        framePreviews[frame.Id] = bitmap;
        if (frameCards.TryGetValue(frame.Id, out var card)) card.Image.Source = bitmap;
    }

    private void MarkFrame(AnimationProject animation, int selected)
    {
        Guid id = animation.Frames[selected].Id;
        foreach (var entry in frameCards)
        {
            entry.Value.Button.Background = C(entry.Key == id ? "Selected" : "Chrome");
            entry.Value.Button.BorderBrush = C(entry.Key == id ? "Accent" : "Edge");
        }
        FramePosition.Text = $"Frame {selected + 1} / {animation.Frames.Count}  ·  {animation.Fps} fps";
    }

    private void FrameTimingDialog()
    {
        if (!CanCommand() || page?.Animation is not { } animation) return;
        var form = new Form(this, "Animation timing");
        var fps = form.Numeric("Frames per second", animation.Fps.ToString(), 1, 60);
        var exposure = form.Numeric("Frame exposure", animation.Current.Exposure.ToString(), 1, AnimationProject.ExposureLimit);
        var loop = form.Check("Loop playback", animation.Loop);
        form.Run(() =>
        {
            int rate = Form.Integer(fps, 1, 60), hold = Form.Integer(exposure, 1, AnimationProject.ExposureLimit);
            ChangeTimeline(a =>
            {
                a.SetTiming(rate, loop.IsChecked == true);
                a.SetExposure(hold);
            });
        });
    }

    private void ToggleOnion()
    {
        if (page?.Animation == null || animationClock.IsRunning) return;
        preferences.OnionEnabled = !preferences.OnionEnabled;
        RefreshTimeline(rebuild: false);
        FocusCanvas();
    }

    private void OnionDialog()
    {
        if (!CanCommand() || page?.Animation == null) return;
        var form = new Form(this, "Onion skin");
        var enabled = form.Check("Show onion skin", preferences.OnionEnabled);
        var previous = form.Numeric("Previous frames", preferences.OnionPrevious.ToString(), 0, 3);
        var next = form.Numeric("Next frames", preferences.OnionNext.ToString(), 0, 3);
        var opacity = form.Numeric("Opacity (%)", preferences.OnionOpacity.ToString(), 5, 80);
        form.Run(() =>
        {
            int p = Form.Integer(previous, 0, 3), n = Form.Integer(next, 0, 3), alpha = Form.Integer(opacity, 5, 80);
            preferences.OnionPrevious = p;
            preferences.OnionNext = n;
            preferences.OnionOpacity = alpha;
            preferences.OnionEnabled = enabled.IsChecked == true;
            RefreshTimeline(rebuild: false);
        });
    }

    private void TogglePlayback()
    {
        if (animationClock.IsRunning) { StopPlayback(); return; }
        if (!CanCommand() || page?.Animation is not { Frames.Count: > 1 }) return;
        animationClock.Restart();
        previewFrame = -1;
        Surface.Playing = true;
        Surface.SetOnions(Array.Empty<CanvasView.OnionPreview>());
        FramePlay.Content = "Stop";
        foreach (var control in new Control[] { FramePrevious, FrameNext, FrameAdd, FrameDuplicate, FrameDelete,
                     FrameLeft, FrameRight, FrameOnion, FrameTiming }) control.IsEnabled = false;
        FrameCards.IsEnabled = false;
        RightPanels.IsEnabled = false;
        PlayAnimationTick();
        playback.Start();
    }

    private void PlayAnimationTick()
    {
        if (page?.Animation is not { } animation) { StopPlayback(); return; }
        int tick = (int)(animationClock.Elapsed.TotalSeconds * animation.Fps);
        if (!animation.Loop && tick >= animation.Ticks) { StopPlayback(); return; }
        int index = animation.AtTick(tick);
        if (index == previewFrame) return;
        previewFrame = index;
        Surface.SetFrame(animation.Frames[index].Document);
        Surface.InvalidateVisual();
        MarkFrame(animation, index);
    }

    private void StopPlayback()
    {
        if (!animationClock.IsRunning) return;
        playback.Stop();
        animationClock.Reset();
        Surface.Playing = false;
        FramePlay.Content = "Play";
        FrameTiming.IsEnabled = FrameCards.IsEnabled = RightPanels.IsEnabled = true;
        if (page?.Animation != null)
        {
            Surface.SetFrame(Doc);
            RefreshTimeline(rebuild: false);
            Surface.InvalidateVisual();
        }
    }

    private async void ExportAnimation()
    {
        if (!CanCommand() || page?.Animation is not { } animation) return;
        var form = new Form(this, "Export animation");
        var format = form.Choice("Format", new[] { "Animated GIF", "PNG frame sequence" }, "Animated GIF");
        var include = form.Check("Include paper", true);
        form.Note("GIF uses a solid background. PNG frames preserve full color and transparency.");
        if (!form.Run(() => { })) return;
        bool sequence = format.SelectedIndex == 1;
        string name = SafeName(page!.Name).TrimEnd(' ', '.');
        if (name.Length == 0) name = "Untitled";
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)) name = "_" + name;
        string location;
        if (sequence)
        {
            var dialog = new OpenFolderDialog { Title = "Choose where to create the project’s PNG folder" };
            if (dialog.ShowDialog(this) != true) return;
            location = dialog.FolderName;
        }
        else
        {
            var dialog = new SaveFileDialog { Filter = "Animated GIF|*.gif", DefaultExt = ".gif", AddExtension = true, FileName = name };
            if (dialog.ShowDialog(this) != true) return;
            location = dialog.FileName;
        }
        var snapshot = animation.Snapshot();
        bool paper = include.IsChecked == true;
        applyingFilter = true;
        EditorChrome.IsEnabled = false;
        try
        {
            Report("Exporting animation…");
            string exported = await Task.Run(() =>
            {
                if (sequence) return AnimationExport.ExportSequence(snapshot, location, name, paper);
                GifAnimationExport.Write(snapshot, location, paper);
                return location;
            });
            Report($"Exported {snapshot.Frames.Count} frame(s) to {Path.GetFileName(exported)}");
        }
        catch (Exception ex) { Problem("Could not export animation", ex); }
        finally
        {
            applyingFilter = false;
            EditorChrome.IsEnabled = true;
            FocusCanvas();
        }
    }
}
