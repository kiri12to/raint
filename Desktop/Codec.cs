using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;
using Raint.Core;

namespace Raint.Desktop;

internal static class Codec
{
    internal static Color Color(uint value) => System.Windows.Media.Color.FromArgb(Pixels.A(value), Pixels.R(value), Pixels.G(value), Pixels.B(value));
    internal static uint Value(Color c) => (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
    internal static BitmapSource Bitmap(int width, int height, uint[] pixels)
    {
        var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bmp.Freeze();
        return bmp;
    }

    internal static (int Width, int Height, uint[] Pixels) Decode(BitmapSource bitmap)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        if (width < 1 || height < 1 || width > Document.DimensionLimit || height > Document.DimensionLimit)
            throw new InvalidDataException("Images must be between 1 and 8192 pixels per side.");
        var source = new FormatConvertedBitmap(bitmap, PixelFormats.Pbgra32, null, 0);
        uint[] data = new uint[width * height];
        source.CopyPixels(data, width * 4, 0);
        return (width, height, data);
    }

    internal static BitmapSource OpenBitmap(Stream stream)
    {
        if (!stream.CanSeek)
        {
            using var seekable = new MemoryStream();
            stream.CopyTo(seekable);
            seekable.Position = 0;
            return OpenBitmap(seekable);
        }
        var bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (bitmap.ColorContexts is { Count: > 0 })
        {
            try
            {
                var normalized = new ColorConvertedBitmap(bitmap, bitmap.ColorContexts[0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32);
                normalized.Freeze();
                return normalized;
            }
            catch (Exception e) when (e is FileFormatException or NotSupportedException or ArgumentException) { }
        }
        bitmap.Freeze();
        return bitmap;
    }

    internal static BitmapSource OpenBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        return OpenBitmap(stream);
    }

    internal static WriteableBitmap Merge(Document doc, bool includePaper, bool forceOpaque = false)
    {
        var result = new WriteableBitmap(doc.Width, doc.Height, doc.Dpi, doc.Dpi, PixelFormats.Pbgra32, null);
        for (int y = 0; y <= (doc.Height - 1) / TileKey.Edge; y++)
        for (int x = 0; x <= (doc.Width - 1) / TileKey.Edge; x++)
        {
            var key = new TileKey(x, y);
            if (!doc.HasVisiblePaint(key) && !(includePaper && doc.Paper != 0) && !forceOpaque) continue;
            var data = doc.Composite(key, includePaper, cache: false);
            if (forceOpaque)
                for (int i = 0; i < data.Length; i++) data[i] = Pixels.Over(0xffffffff, data[i]);
            WriteTile(result, key, data);
        }
        return result;
    }

    private static void WriteTile(WriteableBitmap bitmap, TileKey key, uint[] data)
    {
        var rect = new Int32Rect(key.Left, key.Top, Math.Min(TileKey.Edge, bitmap.PixelWidth - key.Left),
            Math.Min(TileKey.Edge, bitmap.PixelHeight - key.Top));
        bitmap.WritePixels(rect, data, TileKey.Edge * sizeof(uint), 0);
    }

    internal static BitmapSource Thumbnail(Document doc, Layer layer)
    {
        const int width = 36, height = 28;
        var data = new uint[width * height];
        double scale = Math.Max(doc.Width / (double)width, doc.Height / (double)height);
        double offsetX = (width - doc.Width / scale) / 2, offsetY = (height - doc.Height / scale) / 2;
        int sy = Math.Max(1, (int)Math.Ceiling(scale / 4));
        foreach (var (key, tile) in layer.Tiles)
        {
            for (int y = 0; y < TileKey.Edge; y += sy)
            for (int x = 0; x < TileKey.Edge; x += sy)
            {
                uint p = tile[y * TileKey.Edge + x];
                if (p == 0) continue;
                int dx = (int)((key.Left + x) / scale + offsetX), dy = (int)((key.Top + y) / scale + offsetY);
                if ((uint)dx < width && (uint)dy < height && Pixels.A(p) >= Pixels.A(data[dy * width + dx]))
                    data[dy * width + dx] = p;
            }
        }
        return Bitmap(width, height, data);
    }

    internal static void Export(Document doc, string path, bool includePaper, int quality)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        BitmapEncoder encoder = extension switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = quality },
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Zip },
            _ => new PngBitmapEncoder()
        };
        encoder.Frames.Add(BitmapFrame.Create(Merge(doc, includePaper, encoder is JpegBitmapEncoder or BmpBitmapEncoder)));
        Atomic(path, output => encoder.Save(output));
    }

    private static readonly Dictionary<Blend, string> OraModes = new()
    {
        [Blend.Normal] = "src-over", [Blend.Multiply] = "multiply", [Blend.Screen] = "screen",
        [Blend.Overlay] = "overlay", [Blend.Darken] = "darken", [Blend.Lighten] = "lighten",
        [Blend.Add] = "plus", [Blend.Difference] = "difference", [Blend.SoftLight] = "soft-light",
        [Blend.HardLight] = "hard-light", [Blend.ColorDodge] = "color-dodge", [Blend.ColorBurn] = "color-burn",
        [Blend.Exclusion] = "exclusion", [Blend.Hue] = "hue", [Blend.Saturation] = "saturation",
        [Blend.Color] = "color", [Blend.Luminosity] = "luminosity"
    };

    internal static bool CanExportOra(Document doc) => doc.Layers.All(l => !l.Clip && !l.HasMask && !l.IsGroup && OraModes.ContainsKey(l.Blend));
    internal static void ExportPsd(Document doc, string path) => Atomic(path, output => PsdFile.Write(doc, output));

    internal static void ExportOra(Document doc, string path, string title)
    {
        if (!CanExportOra(doc)) throw new InvalidOperationException("The project contains clipping, masks, or blend modes that need a .raint file to stay editable.");
        Atomic(path, output =>
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
            using (var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open()) mime.Write("image/openraster"u8);
            var stack = new XElement("stack");
            var xml = new XElement("image", new XAttribute("version", "0.0.3"), new XAttribute("name", title),
                new XAttribute("w", doc.Width), new XAttribute("h", doc.Height), stack);
            int index = 0;
            foreach (var layer in doc.Layers.Reverse())
            {
                string name = $"data/layer{index++}.png";
                int left = layer.Tiles.Count > 0 ? layer.Tiles.Keys.Min(k => k.Left) : 0;
                int top = layer.Tiles.Count > 0 ? layer.Tiles.Keys.Min(k => k.Top) : 0;
                int width = layer.Tiles.Count > 0 ? Math.Min(doc.Width, layer.Tiles.Keys.Max(k => k.Left) + TileKey.Edge) - left : 1;
                int height = layer.Tiles.Count > 0 ? Math.Min(doc.Height, layer.Tiles.Keys.Max(k => k.Top) + TileKey.Edge) - top : 1;
                var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                foreach (var (key, data) in layer.Tiles)
                    WriteTile(bitmap, new(key.X - left / TileKey.Edge, key.Y - top / TileKey.Edge), data);
                stack.Add(Node(name, layer.Name, left, top, layer.Opacity, layer.Visible, layer.Blend));
                WritePng(zip, name, bitmap);
            }
            if (doc.Paper != 0)
            {
                string name = "data/paper.png";
                stack.Add(Node(name, "Paper", 0, 0, 255, true, Blend.Normal));
                var pixels = new uint[doc.Width * doc.Height];
                Array.Fill(pixels, Pixels.FromStraight(doc.Paper));
                WritePng(zip, name, Bitmap(doc.Width, doc.Height, pixels));
            }
            using (var contents = zip.CreateEntry("stack.xml").Open()) xml.Save(contents);
            var merged = Merge(doc, true);
            WritePng(zip, "mergedimage.png", merged);
            var thumbnail = new TransformedBitmap(merged, new ScaleTransform(Math.Min(1, 256.0 / Math.Max(doc.Width, doc.Height)),
                Math.Min(1, 256.0 / Math.Max(doc.Width, doc.Height))));
            WritePng(zip, "Thumbnails/thumbnail.png", thumbnail);
        });

        static XElement Node(string source, string name, int x, int y, byte opacity, bool visible, Blend mode) =>
            new("layer", new XAttribute("src", source), new XAttribute("name", name), new XAttribute("x", x), new XAttribute("y", y),
                new XAttribute("opacity", opacity / 255.0), new XAttribute("visibility", visible ? "visible" : "hidden"),
                new XAttribute("composite-op", "svg:" + OraModes[mode]));
    }

    internal static (Document Document, string Title) OpenOra(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var metadata = archive.GetEntry("stack.xml");
        if (metadata == null || metadata.Length > 1_000_000) throw new InvalidDataException("The OpenRaster stack is missing or too large.");
        using var stream = metadata.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 1_000_000 });
        var image = XElement.Load(reader);
        int width = (int?)image.Attribute("w") ?? 0, height = (int?)image.Attribute("h") ?? 0;
        var stack = image.Element("stack");
        if (image.Name != "image" || stack == null) throw new InvalidDataException("The OpenRaster stack is invalid.");
        var layers = stack.Elements().Reverse().ToArray();
        if (layers.Any(x => x.Name != "layer")) throw new InvalidDataException("This version supports OpenRaster files with a flat layer stack.");
        if (layers.Length > Document.LayerLimit) throw new InvalidDataException("This file has too many layers.");
        var document = new Document(width, height, 0);
        long bytes = 0;
        for (int i = 0; i < layers.Length; i++)
        {
            var layer = layers[i];
            string source = (string?)layer.Attribute("src") ?? "";
            var entry = archive.GetEntry(source) ?? throw new InvalidDataException("An OpenRaster layer image is missing.");
            if (entry.Length > 320L * 1024 * 1024) throw new InvalidDataException("An OpenRaster layer image exceeds the import limit.");
            using var layerStream = entry.Open();
            var decoded = Decode(OpenBitmap(layerStream));
            bytes += (long)decoded.Pixels.Length * sizeof(uint);
            if (bytes > 2L * 1024 * 1024 * 1024) throw new InvalidDataException("This OpenRaster file exceeds the current memory limit.");
            string name = (string?)layer.Attribute("name") ?? $"Layer {i + 1}";
            if (i == 0) document.Rename(name);
            else document.AddLayer(name);
            int x = Math.Clamp((int?)layer.Attribute("x") ?? 0, -Document.DimensionLimit, Document.DimensionLimit);
            int y = Math.Clamp((int?)layer.Attribute("y") ?? 0, -Document.DimensionLimit, Document.DimensionLimit);
            document.ImportPixels(decoded.Width, decoded.Height, decoded.Pixels, x, y);
            document.SetOpacity((byte)(Math.Clamp((double?)layer.Attribute("opacity") ?? 1, 0, 1) * 255 + .5));
            document.SetVisibility((string?)layer.Attribute("visibility") != "hidden");
            string mode = (string?)layer.Attribute("composite-op") ?? "svg:src-over";
            var match = OraModes.Where(pair => mode == "svg:" + pair.Value).ToArray();
            if (match.Length == 0) throw new InvalidDataException($"This OpenRaster file uses an unsupported blend mode ({mode}).");
            document.SetBlend(match[0].Key);
            document.ClearHistory();
        }
        document.MarkSaved();
        return (document, (string?)image.Attribute("name") ?? Path.GetFileNameWithoutExtension(path));
    }

    private static void WritePng(ZipArchive zip, string name, BitmapSource bitmap)
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(png);
        png.Position = 0;
        using var output = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        png.CopyTo(output);
    }

    private static void Atomic(string path, Action<Stream> write)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".raint-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) write(output);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
