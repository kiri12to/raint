using System.Diagnostics;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Raint.Core;

namespace Raint.Desktop;

internal static class DesktopChecks
{
    private static void CheckCanvasTileSeams(Action<bool, string> expect)
    {
        const uint blue = 0xff1413ff;
        var paint = new Document(512, 512, 0xfff1e9e3);
        paint.FillRegion(blue, null);
        var view = new CanvasView { Document = paint };
        view.Measure(new Size(430, 380));
        view.Arrange(new Rect(0, 0, 430, 380));
        view.UpdateLayout();
        view.SetZoom(.64);

        uint[] Render()
        {
            view.UpdateLayout();
            var image = new RenderTargetBitmap(430, 380, 96, 96, PixelFormats.Pbgra32);
            image.Render(view);
            return Codec.Decode(image).Pixels;
        }

        static bool CenterIsUniform(uint[] pixels, uint color)
        {
            for (int y = 100; y <= 270; y++)
            for (int x = 125; x <= 300; x++)
                if (pixels[y * 430 + x] != color) return false;
            return true;
        }

        expect(CenterIsUniform(Render(), blue), "Paint tiles meet without seams at fractional zoom");
        view.RotateView(17);
        expect(CenterIsUniform(Render(), blue), "Canvas rotation keeps tile boundaries seamless");
        view.FlipView();
        view.Playing = true;
        expect(CenterIsUniform(Render(), blue), "Animation playback and mirrored views stay seamless");
        view.Playing = false;
        paint.FillRegion(0xffa7213e, null);
        expect(CenterIsUniform(Render(), 0xffa7213e), "New strokes replace the visible tiles without stale seams");

        view.Document = new Document(512, 512, 0);
        view.SetZoom(.64);
        view.SetOnions(new[] { new CanvasView.OnionPreview(paint, blue, .45) });
        var ghost = Render();
        uint ghostColor = ghost[190 * 430 + 215];
        expect(ghostColor != 0xffd4d3d8 && CenterIsUniform(ghost, ghostColor), "Translucent onion-skin tiles show no seams");
        view.Detach();
    }

    private static void CheckNumericDragAndCanvas(Action<bool, string> expect)
    {
        var bounds = new NumberDrag.Range(1, 600);
        expect(NumberDrag.Adjust(20, 39, bounds, false) == 32 && NumberDrag.Adjust(20, -39, bounds, false) == 8 &&
            NumberDrag.Adjust(20, 39, bounds, true) == 22 && NumberDrag.Adjust(20, 999, bounds, false) == 600,
            "Numeric drag moves both ways, supports precision and stays within range");

        var doc = new Document(32, 32, 0);
        doc.FillRegion(0xffad2349, null);
        doc.MarkSaved();
        doc.ClearHistory();
        expect(doc.BeginOpacityEdit(), "Layer opacity enters a single edit");
        doc.PreviewOpacity(192);
        byte first = Pixels.A(doc.Pixel(1, 1, merged: true));
        doc.PreviewOpacity(96);
        expect(doc.InEdit && first == 192 && Pixels.A(doc.Pixel(1, 1, merged: true)) == 96 && !doc.CanUndo,
            "Dragging layer opacity updates the canvas before adding history");
        doc.CommitOpacityEdit();
        doc.Undo();
        expect(doc.Active.Opacity == 255 && !doc.Modified && !doc.CanUndo, "One undo restores the entire opacity drag");
        doc.Redo();
        expect(!doc.InEdit && doc.Active.Opacity == 96, "Opacity drag redo restores the final preview value");

        var transparent = new Document(32, 32, 0);
        var view = new CanvasView { Document = transparent };
        view.Measure(new Size(160, 160));
        view.Arrange(new Rect(0, 0, 160, 160));
        view.UpdateLayout();
        view.Fit();
        view.SetZoom(16);
        uint[] RenderView()
        {
            view.UpdateLayout();
            var rendered = new RenderTargetBitmap(160, 160, 96, 96, PixelFormats.Pbgra32);
            rendered.Render(view);
            return Codec.Decode(rendered).Pixels;
        }
        var data = RenderView();
        expect(data[20 * 160 + 20] == 0xffd4d3d8 && data.Distinct().Count() == 1 && transparent.Pixel(1, 1, merged: true) == 0,
            "High zoom shows a flat canvas background while the artwork remains transparent");
        view.SetZoom(1);
        view.Size = 12;
        view.PreviewBrushSize(true);
        uint smallBrush = RenderView()[80 * 160 + 93];
        view.Size = 26;
        view.PreviewBrushSize(true);
        expect(smallBrush != RenderView()[80 * 160 + 93], "The live brush-size circle changes diameter without painting");
    }

    private static void CheckReferenceAndLayerOrder(Action<bool, string> expect)
    {
        var bitmap = Codec.Bitmap(120, 60, Enumerable.Repeat(0xffa43652u, 120 * 60).ToArray());
        var reference = new ReferenceViewport(bitmap, System.Windows.Media.Brushes.Black);
        reference.Measure(new(250, 200));
        reference.Arrange(new Rect(0, 0, 250, 200));
        reference.Fit();
        var original = reference.ImageBounds;
        reference.PanBy(new(-300, 0));
        expect(reference.ImageBounds.Right < 0, "The reference image can pan completely outside the view");
        reference.PanBy(new(300, 0));
        expect(reference.ImageBounds == original, "Returning the reference restores the full uncropped image");
        reference.ZoomBy(1.25);
        expect(reference.ImageBounds.Width > original.Width && reference.ImageBounds.Width / reference.ImageBounds.Height == 2,
            "Reference zoom keeps aspect ratio");

        var painting = new Document(40, 40, 0);
        Guid sketch = painting.ActiveId;
        var fitted = Codec.Decode(Studio.FitLayerImage(bitmap, painting.Width, painting.Height));
        expect(fitted.Width == 40 && fitted.Height == 20 && painting.ImportLayer("Tracing reference", fitted.Width, fitted.Height, fitted.Pixels, 102) &&
            painting.Active.Opacity == 102 && painting.Pixel(0, 10) != 0 && painting.Pixel(39, 29) != 0,
            "A wide reference imports at 40% opacity with the entire source image inside the canvas");
        Guid photo = painting.ActiveId;
        painting.Select(sketch);
        painting.GroupLayer("Sketch group");
        Guid group = painting.ActiveId;
        expect(painting.MoveLayer(photo, group, LayerPlacement.Inside) && painting.Active.ParentId == group,
            "Dragging can place an image layer inside a group");
        expect(!painting.MoveLayer(group, photo, LayerPlacement.Below), "Layer drag prevents a group from becoming its own descendant");
        painting.AddLayer("Top detail");
        Guid detail = painting.ActiveId;
        expect(painting.MoveLayer(photo, group, LayerPlacement.Above) && painting.Active.ParentId == null &&
            painting.MoveLayer(group, photo, LayerPlacement.Above) && painting.Layers.Select(layer => layer.Id).SequenceEqual(new[] { photo, sketch, detail, group }),
            "Dragging can move layers out of groups and reorder whole groups without separating children");
        painting.Undo();
        expect(painting.Layers.Last().Id == photo, "A layer drag is one undo step");
        painting.Select(photo);
        painting.RemoveLayer();
        expect(painting.Layers.All(layer => layer.Id != photo), "Deleting the image removes its layer");
        painting.Undo();
        expect(painting.Layers.Any(layer => layer.Id == photo && layer.Opacity == 102), "Undo restores the deleted tracing layer");
    }

    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var lines = new List<string>();
        string Log(string message) { lines.Add(message); return message; }
        void Expect(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); Log("PASS " + label); }
        try
        {
            RunBrushCatalogChecks(Expect);
            RunEffectsChecks(Expect);
            Studio.RunPhoneHandoffChecks(Path.Combine(directory, "phone-handoff"), Expect);
            CheckReferenceAndLayerOrder(Expect);
            CheckNumericDragAndCanvas(Expect);
            CheckCanvasTileSeams(Expect);
            var doc = new Document(321, 197, 0);
            doc.MarkSaved();
            doc.BeginEdit();
            doc.Stamp(127.5, 45.5, 22, Core.Brushes.BuiltIn[0], 0xff6b367b, 1, false, false);
            doc.Commit();
            uint first = doc.Pixel(127, 45);
            Expect(first == 0xff6b367b && doc.Pixel(133, 45) != 0 && doc.Active.Tiles.Count == 2, "Brush stroke spans tile boundary");
            Expect(doc.Modified && doc.CanUndo, "Stroke changes saved state and enables undo");
            doc.Undo();
            Expect(doc.Pixel(127, 45) == 0 && !doc.Modified, "Undo restores saved state");
            doc.Redo();
            Expect(doc.Pixel(127, 45) == first, "Redo restores stroke");
            doc.Selection = new Selection(SelectionKind.Rectangle, 126, 43, 131, 47);
            doc.FillSelection(0xff99aabb);
            Expect(doc.Pixel(128, 45) == 0xff99aabb && doc.Pixel(133, 45) != 0xff99aabb, "Selection limits edits");
            doc.Selection = null;
            doc.SetAlphaLock(true);
            doc.BeginEdit();
            doc.Stamp(150, 80, 20, Core.Brushes.BuiltIn[0], 0xffffffff, 1, false, false);
            doc.Commit();
            Expect(doc.Pixel(150, 80) == 0, "Alpha lock preserves empty pixels");
            doc.SetAlphaLock(false);
            doc.AddLayer("Clipped shape");
            doc.SetClip(true);
            doc.BeginEdit();
            doc.Stamp(131.5, 45.5, 60, Core.Brushes.BuiltIn[0], 0xffe0a050, 1, false, false);
            doc.Commit();
            uint clipped = doc.Pixel(128, 45, true);
            Expect(clipped != first && doc.Pixel(152, 45, true) == 0 && doc.Pixel(152, 45) != 0, "Clipping follows layer alpha");
            doc.AddMask();
            doc.EditMask = true;
            doc.BeginEdit();
            doc.Stamp(128.5, 45.5, 8, Core.Brushes.BuiltIn[0], 0xff000000, 1, false, false);
            doc.Commit();
            uint masked = doc.Pixel(128, 45, true);
            Expect(masked == 0xff99aabb, "Layer mask hides paint non-destructively");
            doc.EditMask = false;
            string file = Path.Combine(directory, "test-project.raint");
            ProjectFile.Save(doc, file, "Test project");
            var opened = ProjectFile.Open(file);
            Expect(opened.Title == "Test project" && opened.Document.Layers.Count == 2 &&
                opened.Document.Active.HasMask && opened.Document.Active.Clip &&
                opened.Document.Pixel(128, 45, true) == masked, "Raint round trip preserves canvas, paint, masks, and clipping");
            string png = Path.Combine(directory, "test-image.png");
            Codec.Export(opened.Document, png, false, 95);
            var decoded = Codec.Decode(Codec.OpenBitmap(png));
            Expect(decoded.Width == 321 && decoded.Height == 197 && decoded.Pixels[45 * 321 + 128] == masked && decoded.Pixels[0] == 0,
                "PNG export preserves dimensions, composite and transparency");
            var original = opened.Document.Pixel(130, 45);
            opened.Document.Transform(0, 40, 1, 0);
            Expect(original != 0 && opened.Document.Pixel(130, 85) == original && opened.Document.Pixel(130, 45) == 0, "Transform translates active pixels");
            opened.Document.ResizeCanvas(250, 185, -10, 0, false);
            Expect(opened.Document.Width == 250 && opened.Document.Pixel(120, 85) != 0, "Crop and canvas resize preserve offsets");
            opened.Document.GroupLayer("New folder");
            var group = opened.Document.Active;
            opened.Document.AddLayer("Inside folder");
            Expect(group.IsGroup && opened.Document.Active.ParentId == group.Id, "New paint layer enters the selected group");
            opened.Document.FillSelection(0xff442255);
            opened.Document.Select(group.Id);
            opened.Document.SetOpacity(127);
            Expect(Pixels.A(opened.Document.Pixel(240, 175, true)) == 127, "Group opacity applies to its composite");
            var groupedProject = Path.Combine(directory, "groups.raint");
            ProjectFile.Save(opened.Document, groupedProject, "Groups");
            var reopenedGroup = ProjectFile.Open(groupedProject).Document;
            Expect(reopenedGroup.Active.IsGroup && reopenedGroup.Layers.Any(l => l.ParentId == reopenedGroup.ActiveId),
                "Raint round trip preserves group hierarchy");
            var fill = new Document(257, 65, 0);
            fill.Selection = new(SelectionKind.Rectangle, 0, 0, 180, 65);
            fill.Bucket(2, 2, 0xffaa5500, 0, true);
            Expect(fill.Pixel(179, 64) == 0xffaa5500 && fill.Pixel(180, 64) == 0, "Flood fill respects selection across tiles");
            fill.Selection = null;
            fill.AddLayer("Gradient");
            fill.Gradient(new Dot(0, 0), new Dot(256, 0), 0xff000000, 0xffffffff);
            fill.SetBlend(Blend.Multiply);
            fill.SetOpacity(110);
            string ora = Path.Combine(directory, "test-stack.ora");
            Codec.ExportOra(fill, ora, "Exchange");
            var returned = Codec.OpenOra(ora);
            Expect(returned.Title == "Exchange" && returned.Document.Layers.Count == 2 &&
                returned.Document.Active.Opacity == 110 && returned.Document.Active.Blend == Blend.Multiply &&
                returned.Document.Pixel(12, 11, true) == fill.Pixel(12, 11, true), "OpenRaster round trip preserves supported layers");
            fill.SetDpi(300);
            fill.Rename("خط Ink");
            var psdPath = Path.Combine(directory, "layered-interop.psd");
            Codec.ExportPsd(fill, psdPath);
            using (var stream = File.OpenRead(psdPath))
            {
                var psd = PsdFile.Read(stream);
                Expect(psd.Dpi == 300 && psd.Layers.Count == 2 && psd.Active.Name == "خط Ink" &&
                    psd.Active.Blend == Blend.Multiply && psd.Active.Opacity == 110 &&
                    psd.Pixel(12, 11, true) == fill.Pixel(12, 11, true),
                    "Layered PSD round trip preserves Unicode names, dimensions, resolution, color, opacity and blend");
            }
            var printProject = Path.Combine(directory, "print.raint");
            ProjectFile.Save(fill, printProject, "Print");
            Expect(ProjectFile.Open(printProject).Document.Dpi == 300, "Project preserves 300 DPI");
            var printPng = Path.Combine(directory, "print.png");
            Codec.Export(fill, printPng, true, 95);
            Expect(Math.Abs(Codec.OpenBitmap(printPng).DpiX - 300) < 1, "PNG export writes print resolution metadata");
            var textDoc = new Document(80, 60, 0);
            var label = new TextLayer("رسم", "Segoe UI", 12, 0xff442266, 2, 5, RightToLeft: true);
            Expect(textDoc.SetEditableText(label, 1, 1, new uint[] { 0xff442266 }, false) && !textDoc.CanPaint &&
                textDoc.Active.Text == label && textDoc.Pixel(2, 5) == 0xff442266, "Text layer keeps its layout and rendered pixels");
            var newLabel = label with { Content = "Raint", X = 11, Y = 10 };
            Expect(textDoc.SetEditableText(newLabel, 1, 1, new uint[] { 0xff111222 }, true) &&
                textDoc.Pixel(2, 5) == 0 && textDoc.Pixel(11, 10) == 0xff111222, "Editing text replaces its layout and raster");
            var textProject = Path.Combine(directory, "text.raint");
            ProjectFile.Save(textDoc, textProject, "Editable text");
            var restoredText = ProjectFile.Open(textProject).Document;
            Expect(restoredText.Active.Text == newLabel && restoredText.Pixel(11, 10) == 0xff111222,
                "Editable text survives a .raint save and reopen");
            restoredText.RasterizeText();
            Expect(restoredText.CanPaint && restoredText.Pixel(11, 10) == 0xff111222, "Rasterizing text preserves paint and enables the brush");

            var brushDoc = new Document(100, 100, 0);
            brushDoc.BeginEdit();
            for (int i = 0; i < 36; i++)
                brushDoc.Stamp(50.5, 49.5, 40, Core.Brushes.BuiltIn[0], 0xff6c3145, 1, false, false, .20);
            brushDoc.Commit();
            Expect(Pixels.A(brushDoc.Pixel(50, 49)) == 51, "Overlapping dabs stay at the 20% stroke opacity ceiling");
            brushDoc.BeginEdit();
            brushDoc.Stamp(50.5, 49.5, 40, Core.Brushes.BuiltIn[0], 0xff6c3145, 1, false, false, .20);
            brushDoc.Commit();
            Expect(Pixels.A(brushDoc.Pixel(50, 49)) > 51, "A separate stroke can build over existing paint");
            var imageBrush = new BrushPreset("Half stamp", Tip.Image, 1, 1, .2,
                TipWidth: 2, TipHeight: 1, TipPixels: new byte[] { 255, 0 });
            brushDoc.BeginEdit();
            brushDoc.Stamp(80, 70, 16, imageBrush, 0xffffffff, 1, false, false);
            brushDoc.Commit();
            Expect(brushDoc.Pixel(76, 70) != 0 && brushDoc.Pixel(84, 70) == 0, "Image brush follows the imported mask");
            var wet = new Document(48, 48, 0);
            wet.FillRegion(0xff153aae, new Selection(SelectionKind.Rectangle, 9, 9, 40, 40));
            var wetBrush = Core.Brushes.BuiltIn[0] with { ColorLoad = .50, SampleRadius = .4 };
            wet.BeginEdit();
            wet.ResetSmudge();
            wet.Stamp(24.5, 24.5, 12, wetBrush, 0xffe9201a, 1, false, false, mixer: true);
            wet.Commit();
            uint mixed = wet.Pixel(24, 24);
            Expect(Pixels.R(mixed) > 70 && Pixels.B(mixed) > 65 && Pixels.A(mixed) == 255,
                "Wet mixer combines loaded pigment with the active layer color");
            uint colored = Pixels.Over(0xff787878, 0xffdb2468, Blend.Color);
            double value = .30 * Pixels.R(colored) + .59 * Pixels.G(colored) + .11 * Pixels.B(colored);
            Expect(Pixels.R(colored) > Pixels.G(colored) && Math.Abs(value - 120) < 1,
                "Color blend adds chroma while preserving the underlying light value");
            var warp = new Document(100, 100, 0);
            warp.FillRegion(0xff190d24, new Selection(SelectionKind.Rectangle, 40, 40, 51, 61));
            warp.BeginEdit();
            warp.WarpPush(50.5, 50.5, 14, 0, 70, 1);
            warp.Commit();
            Expect(warp.Pixel(56, 50) != 0 && warp.Pixel(56, 80) == 0, "Liquify pushes a local area without changing distant pixels");
            warp.Undo();
            Expect(warp.Pixel(56, 50) == 0 && warp.Pixel(45, 50) == 0xff190d24, "Liquify uses a single undoable edit");

            var firstFrame = new Document(120, 72, 0);
            firstFrame.FillRegion(0xffb72856, new Selection(SelectionKind.Rectangle, 11, 15, 30, 43));
            var animation = new AnimationProject(firstFrame);
            animation.Add(duplicate: true);
            animation.Current.Document.FillRegion(0xff245dd8, new Selection(SelectionKind.Rectangle, 60, 15, 85, 43));
            animation.SetTiming(10, true);
            animation.SetExposure(3);
            Expect(animation.Frames.Count == 2 && firstFrame.Pixel(73, 21) == 0 && animation.Current.Document.Pixel(73, 21) == 0xff245dd8,
                "Duplicated frames share existing art safely and can be edited independently");
            Expect(animation.AtTick(0) == 0 && animation.AtTick(2) == 1 && animation.AtTick(4) == 0, "Playback respects exposure and looping");
            animation.Move(-1);
            Expect(animation.Index == 0, "Frame moves in the timeline");
            animation.Undo();
            Expect(animation.Index == 1 && animation.Current.Exposure == 3, "Timeline undo restores frame order");
            animation.MarkSaved();
            Expect(!animation.Modified, "Saving clears animation and frame dirty flags");
            var animationPath = Path.Combine(directory, "motion.raintanim");
            AnimationFile.Save(animation, animationPath, "Motion");
            var motion = AnimationFile.Open(animationPath);
            Expect(motion.Title == "Motion" && motion.Animation.Frames.Count == 2 && motion.Animation.Fps == 10 &&
                motion.Animation.Current.Exposure == 3 && motion.Animation.Current.Document.Pixel(73, 21) == 0xff245dd8,
                "Editable animation round trip preserves frames, pixels, timing and current frame");
            AnimationExport.ExportApng(motion.Animation, Path.Combine(directory, "motion.png"), paper: false);
            string sequencePath = AnimationExport.ExportSequence(motion.Animation, directory, motion.Title, paper: false);
            string repeatedPath = AnimationExport.ExportSequence(motion.Animation, directory, motion.Title, paper: false);
            var frameFiles = Directory.GetFiles(sequencePath, "*.png").Order().ToArray();
            Expect(Path.GetFileName(sequencePath) == motion.Title && Path.GetFileName(repeatedPath) == "Motion (2)" &&
                frameFiles.Length == motion.Animation.Frames.Count && File.Exists(Path.Combine(sequencePath, "timing.json")),
                "PNG sequence makes a project folder with an image per frame and keeps existing exports safe");
            var pngFirst = Codec.Decode(Codec.OpenBitmap(frameFiles[0]));
            var pngSecond = Codec.Decode(Codec.OpenBitmap(frameFiles[1]));
            Expect(pngFirst.Width == 120 && pngFirst.Height == 72 && pngFirst.Pixels[21 * pngFirst.Width + 73] == 0 &&
                pngSecond.Pixels[21 * pngSecond.Width + 73] == 0xff245dd8,
                "PNG sequence preserves full dimensions, transparent pixels and distinct artwork in every frame");
            string gifPath = Path.Combine(directory, "motion.gif");
            GifAnimationExport.Write(motion.Animation, gifPath, paper: false);
            using (var stream = File.OpenRead(gifPath))
            {
                var gif = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                Expect(gif.Frames.Count == motion.Animation.Frames.Count && gif.Frames[0].PixelWidth == motion.Animation.Current.Document.Width &&
                    gif.Frames[0].Metadata is BitmapMetadata firstTiming && firstTiming.GetQuery("/grctlext/Delay") is ushort firstDelay && firstDelay == 10 &&
                    gif.Frames[1].Metadata is BitmapMetadata timing && timing.GetQuery("/grctlext/Delay") is ushort delay && delay == 30,
                    "GIF export is playable and encodes every animation frame with a delay");
            }

            var selectDoc = new Document(260, 160, 0);
            selectDoc.FillRegion(0xffee4422, new Selection(SelectionKind.Rectangle, 115, 25, 145, 45));
            selectDoc.FillRegion(0xffee4422, new Selection(SelectionKind.Rectangle, 175, 25, 195, 45));
            var opaque = selectDoc.SelectLayerPixels();
            Expect(opaque.Contains(120, 30) && opaque.Contains(180, 30) && !opaque.Contains(155, 30),
                "Alpha selection follows both painted islands and excludes their gap");
            var magic = selectDoc.SelectContiguous(120, 30, 0, false);
            Expect(magic.Contains(140, 38) && !magic.Contains(180, 30), "Magic Wand follows connected color across tile seams");
            selectDoc.Selection = magic;
            var bigger = selectDoc.ResizeSelection(2);
            var smaller = selectDoc.ResizeSelection(-2);
            Expect(bigger!.Contains(113, 30) && !smaller!.Contains(116, 30) && smaller.Contains(120, 30) &&
                selectDoc.InvertSelection().Contains(180, 30), "Selection grow, shrink and invert respect the pixel mask");
            selectDoc.Selection = null;
            var lasso = selectDoc.MakeLasso(new Dot[] { new(10, 5), new(75, 5), new(10, 55) });
            selectDoc.FillRegion(0xff2277ff, lasso);
            Expect(selectDoc.Pixel(20, 13) == 0xff2277ff && selectDoc.Pixel(65, 45) == 0,
                "Lasso Fill paints only within its freehand outline");

            var blur = new Document(260, 120, 0);
            blur.Selection = new(SelectionKind.Rectangle, 118, 48, 128, 62);
            blur.FillSelection(0xffff2020);
            blur.Selection = null;
            var blurred = blur.Snapshot().CalculateGaussianBlur(8);
            Expect(blur.ApplyGaussianBlur(blurred) && Pixels.A(blur.Pixel(128, 55)) > 0 &&
                Pixels.A(blur.Pixel(127, 55)) < 255, "Gaussian blur crosses tile seams and softens edges");
            blur.Undo();
            Expect(blur.Pixel(127, 55) == 0xffff2020 && blur.Pixel(128, 55) == 0 && blur.ApplyGaussianBlur(blurred),
                "Undo restores the unfiltered layer and the same patch can be applied to it again");
            var stale = blur.Snapshot().CalculateGaussianBlur(4);
            blur.AddLayer("Changed after filter capture");
            Expect(!blur.ApplyGaussianBlur(stale), "A filter result cannot overwrite a changed layer stack");
            var ruler = new RulerSettings(RulerMode.Parallel, 0);
            var axis = ruler.Choose(new(100, 100), new(140, 117), 500, 400);
            Expect(axis is not null && RulerSettings.Project(new(100, 100), new(140, 117), axis.Value) == new Dot(140, 100),
                "Parallel ruler constrains strokes to its angle");
            var perspective = new RulerSettings(RulerMode.OnePoint, Horizon: .25);
            Dot origin = new(120, 200);
            Dot target = new(155, 173);
            var vanishingAxis = perspective.Choose(origin, target, 500, 400);
            var snapped = RulerSettings.Project(origin, target, vanishingAxis!.Value);
            Expect(Math.Abs((snapped.X - origin.X) * (100 - origin.Y) - (snapped.Y - origin.Y) * (250 - origin.X)) < .001,
                "Perspective ruler snaps a stroke toward the vanishing point");

            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var window = new Studio { Width = 1320, Height = 840, ShowActivated = false };
            Expect(window.Welcome.Visibility == Visibility.Visible && window.EditorChrome.Visibility == Visibility.Collapsed,
                "Welcome is the initial screen before a project is opened");
            window.LoadOnStart(file);
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            int w = (int)window.ActualWidth, h = (int)window.ActualHeight;
            Capture(window, "studio.png", w, h);
            Expect(w > 900 && h > 600 && window.Welcome.Visibility == Visibility.Collapsed && window.Surface.Document != null,
                "Desktop window loads an editable project and renders");
            window.Surface.Tool = Tool.Move;
            window.Surface.InvalidateVisual();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Capture(window, "transform-handles.png", w, h);
            window.Surface.Tool = Tool.Brush;
            var canvasMenu = (MenuItem)window.Menus.Items[2];
            canvasMenu.IsSubmenuOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var popup = (Popup)canvasMenu.Template.FindName("PART_Popup", canvasMenu);
            var backdrop = (Border)popup.Child;
            var resizeItem = (MenuItem)canvasMenu.Items[0];
            var cropItem = (MenuItem)canvasMenu.Items[2];
            Expect(popup.IsOpen && popup.Placement == PlacementMode.Bottom && Contrast(resizeItem.Foreground, backdrop.Background) >= 4.5
                   && resizeItem.IsEnabled && !cropItem.IsEnabled,
                "Canvas dropdown uses a readable dark surface and disables Crop without a selection");
            Capture(backdrop, "canvas-menu.png", (int)backdrop.ActualWidth, (int)backdrop.ActualHeight);
            canvasMenu.IsSubmenuOpen = false;
            window.Surface.Document!.Selection = new Selection(SelectionKind.Rectangle, 4, 4, 12, 12);
            canvasMenu.IsSubmenuOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Expect(cropItem.IsEnabled, "Crop becomes available when a selection exists");
            canvasMenu.IsSubmenuOpen = false;
            window.Surface.Document.Selection = null;

            var fileMenu = (MenuItem)window.Menus.Items[0];
            fileMenu.IsSubmenuOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var recent = (MenuItem)fileMenu.Items[2];
            recent.IsSubmenuOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var recentPopup = (Popup)recent.Template.FindName("PART_Popup", recent);
            Expect(recentPopup.IsOpen && recentPopup.Placement == PlacementMode.Right &&
                   Contrast(((MenuItem)recent.Items[0]).Foreground, ((Border)recentPopup.Child).Background) >= 4.5,
                "Recent Projects submenu opens sideways with the dark theme");
            recent.IsSubmenuOpen = false;
            fileMenu.IsSubmenuOpen = false;

            var swatch = window.Swatches.Children.OfType<Button>().First();
            var context = swatch.ContextMenu;
            context.IsOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var contextSurface = (Border)VisualTreeHelper.GetChild(context, 0);
            Expect(context.IsOpen && Contrast(((MenuItem)context.Items[0]).Foreground, contextSurface.Background) >= 4.5,
                "Swatch context menu uses the same readable dark theme");
            context.IsOpen = false;

            var retained = window.Surface.Document;
            window.ShowWelcome();
            window.UpdateLayout();
            string phoneFixture = Path.Combine(directory, "phone-gallery");
            Directory.CreateDirectory(phoneFixture);
            string phonePainting = Path.Combine(phoneFixture, "device-5b9301d2.raint");
            ProjectFile.Save(retained!, phonePainting, "Phone sketch");
            File.WriteAllText(Path.Combine(phoneFixture, "incomplete.raint"), "partial data");
            var received = Studio.ScanPhoneGallery(phoneFixture);
            Expect(received.Length == 1 && received[0].Path == phonePainting && received[0].Title == "Phone sketch",
                "Phone gallery shows the artwork title and skips an unreadable archive");
            window.Welcome.PresentSynced(received, true);
            window.UpdateLayout();
            var signature = window.Welcome.WelcomeSignature;
            Expect(signature.IsVisible && signature.Text == "From your biggest fan" && signature.FontSize == 24 &&
                signature.Foreground is SolidColorBrush { Color: var signatureColor } && signatureColor == Colors.White &&
                signature.FontFamily.GetTypefaces().Any(face => face.TryGetGlyphTypeface(out var glyphs) &&
                    glyphs.FamilyNames.Values.Any(name => name is "Dancing Script" or WelcomePage.SignatureFontFamily)),
                "Welcome uses the handwritten signature in white at a smaller readable size");
            Expect(window.Welcome.SyncedItems.Children.Count == 1 && window.Welcome.PhoneButton.IsVisible,
                "Welcome exposes the phone pairing button and the received painting");
            var sharedProject = (Button)window.Welcome.SyncedItems.Children[0];
            var recentProject = (Button)window.Welcome.RecentItems.Children[0];
            Expect(new[] { sharedProject, recentProject }.All(button => button.ContextMenu?.Items
                .OfType<MenuItem>().Select(item => item.Header.ToString()).SequenceEqual(new[] { "_Open", "_Rename…", "_Delete…" }) == true),
                "Recent and synced projects expose their context actions");
            Studio.RenameArchive(phonePainting, phonePainting, "Renamed on PC", "manifest.json", "title");
            var renamedPhone = ProjectFile.Open(phonePainting);
            Expect(Studio.ScanPhoneGallery(phoneFixture).Single().Title == "Renamed on PC" &&
                renamedPhone.Document.Active.HasMask == retained!.Active.HasMask &&
                renamedPhone.Document.Pixel(128, 45, true) == retained.Pixel(128, 45, true),
                "Renaming a synced painting preserves its stable file and artwork");
            Capture(window, "welcome.png", w, h);
            var art = window.Welcome.WelcomeArtwork.Source as BitmapSource;
            Expect(window.Welcome.ResumeButton.IsVisible && window.Welcome.RecentItems.Children.Count > 0 &&
                art?.PixelWidth == 2048 && art.PixelHeight == 1563 && window.Icon != null,
                "Welcome uses the supplied full-resolution artwork and cat icon, and shows the recent project");
            Expect(ArtworkFillsPanel(window.Welcome.WelcomeArtwork), "Welcome image fills the artwork panel at the default size");
            window.Width = 900;
            window.Height = 615;
            window.UpdateLayout();
            Expect(ArtworkFillsPanel(window.Welcome.WelcomeArtwork), "Welcome image fills the artwork panel at a compact size");
            window.Width = w;
            window.Height = h;
            window.UpdateLayout();
            window.ShowEditor();
            Expect(window.Welcome.Visibility == Visibility.Collapsed && ReferenceEquals(window.Surface.Document, retained),
                "Back to canvas keeps the open project");
            var originalLayer = window.Surface.Document!;
            window.BrushSearch.Text = "Skin Half";
            Expect(window.BrushList.Items.Count == 1 &&
                ((ListBoxItem)window.BrushList.Items[0]).Tag is BrushPreset { Name: "Skin Half Tone" },
                "Brush search finds a rendering preset without switching the active brush");
            window.BrushSearch.Clear();
            window.BrushCategory.SelectedItem = "Watercolor";
            Expect(window.BrushList.Items.Count > 4 && window.BrushList.Items.OfType<ListBoxItem>()
                .All(i => i.Tag is BrushPreset candidate && BrushCatalog.FamilyOf(candidate) == BrushFamily.Watercolor),
                "Brush categories filter the original preset collection");
            window.BrushCategory.SelectedIndex = 0;
            var brush = (ListBoxItem)window.BrushList.Items[0];
            Expect(WaitFor(() => ((Image)((DockPanel)brush.Content).Children[0]).Source != null),
                "Brush thumbnails reach the desktop panel after search and category changes");
            var effects = new EffectShelf(window, originalLayer, window.Surface);
            effects.Show();
            var list = Find<ListBox>(effects)!;
            Expect(list.Items.Count == EffectShelf.Catalog.Length + 1, "Effects shelf exposes Original and every implemented filter");
            var gradient = list.Items.OfType<ListBoxItem>().First(i => Equals(i.ToolTip, "Gradient map"));
            list.SelectedItem = gradient;
            Expect(WaitFor(() => !ReferenceEquals(window.Surface.Document, originalLayer)),
                "Changing an effect previews it directly on the canvas");
            effects.UpdateLayout();
            Capture(effects, "effects.png", (int)effects.ActualWidth, (int)effects.ActualHeight);
            effects.Close();
            Expect(ReferenceEquals(window.Surface.Document, originalLayer), "Closing Effects restores the untouched editing document");
            window.Close();
            var motionWindow = new Studio { Width = 1320, Height = 840, ShowActivated = false };
            motionWindow.LoadOnStart(animationPath);
            motionWindow.Show();
            motionWindow.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            motionWindow.UpdateLayout();
            Expect(motionWindow.TimelinePanel.IsVisible && motionWindow.FrameCards.Children.Count == 2,
                "Opening an animation shows its timeline and frames");
            motionWindow.FramePrevious.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            motionWindow.UpdateLayout();
            Expect(motionWindow.Surface.Document!.Pixel(73, 21) == 0, "Timeline selection opens the corresponding paint frame");
            byte[] a = ReadCanvas(motionWindow);
            motionWindow.FrameOnion.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            motionWindow.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            byte[] b = ReadCanvas(motionWindow);
            Expect(!a.SequenceEqual(b), "Onion skin toggle changes the rendered canvas");
            motionWindow.FrameOnion.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            motionWindow.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Capture(motionWindow, "animation-editor.png", (int)motionWindow.ActualWidth, (int)motionWindow.ActualHeight);
            motionWindow.FramePlay.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Expect(motionWindow.Surface.Playing, "Timeline play starts a preview without entering an edit");
            motionWindow.FramePlay.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Expect(!motionWindow.Surface.Playing && motionWindow.Surface.Document!.Pixel(73, 21) == 0,
                "Stopping playback restores the editable frame");
            motionWindow.Close();
            app.Shutdown();
            RunBenchmark(Log, Expect);
            RunOverlappingLayersBenchmark(Log, Expect);
            File.WriteAllLines(Path.Combine(directory, "results.txt"), lines);
        }
        catch (Exception ex)
        {
            lines.Add(ex.ToString());
            File.WriteAllLines(Path.Combine(directory, "results.txt"), lines);
            Environment.ExitCode = 1;
        }

        void Capture(Visual visual, string name, int width, int height)
        {
            var screenshot = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            screenshot.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(screenshot));
            using var output = File.Create(Path.Combine(directory, name));
            encoder.Save(output);
        }

        byte[] ReadCanvas(Studio owner)
        {
            int width = (int)owner.Surface.ActualWidth, height = (int)owner.Surface.ActualHeight;
            var screen = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            screen.Render(owner.Surface);
            var bytes = new byte[width * height * 4];
            screen.CopyPixels(bytes, width * 4, 0);
            return bytes;
        }

        static T? Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T item) return item;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (Find<T>(VisualTreeHelper.GetChild(root, i)) is { } child) return child;
            return null;
        }

        bool WaitFor(Func<bool> test)
        {
            var until = Stopwatch.StartNew();
            while (!test() && until.Elapsed < TimeSpan.FromSeconds(5))
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(18);
            }
            return test();
        }
    }

    private static void RunEffectsChecks(Action<bool, string> expect)
    {
        var doc = new Document(212, 148, 0);
        const uint mauve = 0xffab4b5b;
        var image = new uint[doc.Width * doc.Height];
        for (int y = 5; y < doc.Height - 9; y++)
        for (int x = 6; x < doc.Width - 10; x++)
        {
            uint pixel = x is > 33 and < 73 && y is > 27 and < 67 ? mauve :
                0xff000000 | ((uint)(x + 13) << 16) | ((uint)(25 + y) << 8) | (uint)((3 * x + y) % 245);
            image[y * doc.Width + x] = pixel;
        }
        doc.ImportPixels(doc.Width, doc.Height, image);
        doc.MarkSaved();
        foreach (var spec in EffectShelf.Catalog)
        {
            var view = doc.Snapshot();
            var recipe = new EffectRecipe(spec.Kind, spec.Values.ElementAtOrDefault(0)?.Value ?? 0,
                spec.Values.ElementAtOrDefault(1)?.Value ?? 0, spec.Values.ElementAtOrDefault(2)?.Value ?? 0, spec.Color1, spec.Color2);
            expect(view.ApplyRasterEffect(view.CalculateEffect(recipe)) && !image.SequenceEqual(view.ReadPixels(0, 0, doc.Width, doc.Height)),
                spec.Label + " changes the test illustration");
        }
        var selection = new Selection(SelectionKind.Rectangle, 20, 15, 60, 60);
        doc.Selection = selection;
        var invert = new EffectRecipe(EffectKind.Invert, 0, 0, 0, 0, 0);
        uint untouched = doc.Pixel(83, 53), inside = doc.Pixel(47, 35);
        var patch = doc.CalculateEffect(invert);
        expect(doc.Pixel(47, 35) == inside, "Computing an effect leaves the original pixels untouched");
        expect(doc.ApplyRasterEffect(patch, duplicate: true) && doc.Pixel(83, 53) == untouched &&
            doc.Pixel(47, 35) != inside && doc.Layers.Count == 2 && !doc.Layers[0].Visible,
            "Applying to a copy preserves and hides the original layer and respects the selection");
        doc.Undo();
        expect(doc.Layers.Count == 1 && doc.Layers[0].Visible && doc.Pixel(47, 35) == inside, "A copied effect is one undoable edit");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool stopped = false;
        try { doc.CalculateEffect(invert, token: cancelled.Token); }
        catch (OperationCanceledException) { stopped = true; }
        expect(stopped && doc.Pixel(47, 35) == inside, "Cancelled effect work cannot alter an artwork");
    }

    private static void RunBrushCatalogChecks(Action<bool, string> expect)
    {
        var brushes = Core.Brushes.BuiltIn;
        expect(brushes.Count == 114 && brushes.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() == 114 &&
            brushes.All(BrushExchange.Valid) && brushes.Select(BrushCatalog.FamilyOf).Distinct().Count() == 14,
            "114 valid original presets across 14 families");
        var fingerprints = new HashSet<int>();
        foreach (var brush in brushes)
        {
            var paint = new Document(74, 56, 0);
            paint.BeginEdit();
            paint.ResetSmudge();
            for (int i = 0; i < 21; i++)
                paint.Stamp(10 + i * 2.6, 28 + 4 * Math.Sin(i / 4.0), 12 + i * .7,
                    brush, 0xffc64d67, .86, false, false, mixer: brush.Dynamics?.Wet == true, heading: 21, penPressure: .63);
            paint.Commit();
            var hash = new HashCode();
            foreach (uint p in paint.ReadPixels(0, 0, 74, 56)) hash.Add(p);
            fingerprints.Add(hash.ToHashCode());
        }
        expect(fingerprints.Count >= 108, "The original presets produce measurably different test strokes");
        byte[] native = JsonSerializer.SerializeToUtf8Bytes(brushes.Single(p => p.Name == "Hog Bristle"));
        expect(BrushExchange.ReadPreset(native).Dynamics is { FollowStroke: true, Dual: > .4, Grain: Grain.Fibers },
            "Brush export preserves grain and direction settings");
        var legacy = BrushExchange.ReadPreset("""{"Name":"Old ink","Tip":0,"Hardness":0.9,"Flow":1.0,"Spacing":0.15}"""u8);
        expect(legacy.Name == "Old ink" && legacy.Dynamics == null, "Existing Raint brushes still import");
        byte[] gbr = new byte[35];
        BinaryPrimitives.WriteUInt32BigEndian(gbr, 31);
        BinaryPrimitives.WriteUInt32BigEndian(gbr.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(gbr.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32BigEndian(gbr.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt32BigEndian(gbr.AsSpan(16), 1);
        "GIMP"u8.CopyTo(gbr.AsSpan(20));
        BinaryPrimitives.WriteUInt32BigEndian(gbr.AsSpan(24), 20);
        gbr[28] = (byte)'G'; gbr[29] = (byte)'B';
        gbr[31] = 255; gbr[32] = 100; gbr[33] = 5;
        var imported = BrushExchange.ReadGimpBrush(gbr);
        expect(imported.TipWidth == 2 && imported.TipPixels!.SequenceEqual(new byte[] { 255, 100, 5, 0 }),
            "GIMP raster brush imports its alpha and dimensions");
        using var transport = new HttpClient(new BrushFixture(native));
        byte[] bytes = Studio.DownloadBrushBytes(new Uri("https://example.invalid/bristles.raintbrush"), client: transport).GetAwaiter().GetResult();
        expect(BrushExchange.ReadPreset(bytes).Name == "Hog Bristle", "The HTTPS importer validates a downloaded Raint brush end to end using a test transport");
        bool blocked = false;
        try { Studio.DownloadBrushBytes(new Uri("file:///brush.gbr"), client: transport).GetAwaiter().GetResult(); }
        catch (InvalidDataException) { blocked = true; }
        expect(blocked, "Online brush import rejects non-HTTPS links");
    }

    private sealed class BrushFixture(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new ByteArrayContent(bytes) });
    }

    private static bool ArtworkFillsPanel(Image artwork)
    {
        var panel = (Border)VisualTreeHelper.GetParent(artwork);
        var mapped = artwork.TransformToAncestor(panel).TransformBounds(new Rect(artwork.RenderSize));
        return panel.ActualWidth > 0 && panel.ActualHeight > 0 && mapped.Left <= 1 && mapped.Top <= 1 &&
            mapped.Right >= panel.ActualWidth - 1 && mapped.Bottom >= panel.ActualHeight - 1;
    }

    private static double Contrast(Brush foreground, Brush background)
    {
        double light = Luminance(((SolidColorBrush)foreground).Color);
        double dark = Luminance(((SolidColorBrush)background).Color);
        return (Math.Max(light, dark) + .05) / (Math.Min(light, dark) + .05);

        static double Luminance(Color c) => .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4);
        }
    }

    private static void RunBenchmark(Func<string, string> log, Action<bool, string> expect)
    {
        var doc = new Document(3000, 3000, 0xfff0e9e2);
        var brush = Core.Brushes.BuiltIn[0];
        for (int i = 0; i < 50; i++)
        {
            if (i > 0) doc.AddLayer();
            doc.BeginEdit();
            for (int x = 240; x < 1000; x += 9)
                doc.Stamp(x, 492 + i % 7, 80, brush, 0x716b367b, 1, false, false);
            doc.Commit();
        }
        doc.Select(doc.Layers[25].Id);
        expect(doc.Layers.Count == 50 && doc.Layers.All(l => l.Visible && l.Tiles.Count > 0), "50 visible populated layers on a 3000 × 3000 canvas");
        var sample = new List<double>();
        doc.PixelsChanged += keys => { if (keys != null) foreach (var key in keys) doc.Composite(key); };
        doc.BeginEdit();
        for (int i = 0; i < 150; i++)
        {
            long start = Stopwatch.GetTimestamp();
            doc.Stamp(254 + i * 4, 505.5, 18, brush, 0xff211625, 1, false, false);
            doc.Flush();
            sample.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        doc.Commit();
        sample.Sort();
        log($"Engine only, sparse strokes, 50 layers, p50 {sample[74]:F2} ms, p95 {sample[142]:F2} ms, max {sample[^1]:F2} ms.");
    }

    private static void RunOverlappingLayersBenchmark(Func<string, string> log, Action<bool, string> expect)
    {
        var doc = new Document(3000, 3000, 0xffffffff);
        doc.FillRegion(0xffb899ca, new Selection(SelectionKind.Rectangle, 128, 128, 896, 896));
        for (int i = 1; i < 50; i++)
        {
            doc.Duplicate();
            doc.SetOpacity(55);
            doc.SetBlend(i % 2 == 0 ? Blend.Multiply : Blend.Screen);
        }
        doc.PixelsChanged += keys => { if (keys != null) foreach (var key in keys) _ = doc.Composite(key); };
        var sample = new double[110];
        var brush = Core.Brushes.BuiltIn[0];
        for (int x = 1; x <= 5; x++) _ = doc.Composite(new TileKey(x, 4));
        doc.BeginEdit();
        for (int i = 0; i < sample.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            doc.Stamp(145 + i * 5, 520, 22, brush, 0xff4a394f, 1, false, false, .65);
            doc.Flush();
            sample[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        doc.Commit();
        uint preview = doc.Pixel(220, 520, true);
        var key = TileKey.At(220, 520);
        uint final = doc.Composite(key, cache: false)[TileKey.Index(220, 520)];
        expect(preview == final && doc.Layers.Count == 50, "Overlapping mixed-blend stroke preview agrees with final rendering");
        Array.Sort(sample);
        log($"Engine only, 50 overlapping mixed-blend layers, previously displayed tiles, p95 {sample[104]:F2} ms, max {sample[^1]:F2} ms.");
    }
}
