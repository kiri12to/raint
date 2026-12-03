using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Raint.Core;

public static class ProjectFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true
    };

    private sealed record LayerInfo(Guid Id, string Name, bool Visible, bool Locked, bool AlphaLock, bool Clip, byte Opacity, Blend Blend, bool Mask,
        Guid? ParentId, bool IsGroup, TextLayer? Text = null);
    private sealed record Manifest(string Format, int Version, int Width, int Height, uint Paper, Guid Active, LayerInfo[] Layers, string? Title,
        int Dpi = 96);
    private const string Signature = "raint";
    private const string Metadata = "manifest.json";

    public static void Save(Document doc, string path, string title)
        => WriteAtomically(path, zip => WriteDocument(zip, "", doc, title));

    internal static void WriteAtomically(string path, Action<ZipArchive> write)
    {
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".raint-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = File.Open(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                    write(zip);
                output.Flush(true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    internal static void WriteDocument(ZipArchive zip, string prefix, Document doc, string title)
    {
        var manifest = new Manifest(Signature, 1, doc.Width, doc.Height, doc.Paper, doc.ActiveId, doc.Layers.Select(l =>
            new LayerInfo(l.Id, l.Name, l.Visible, l.Locked, l.AlphaLock, l.Clip, l.Opacity, l.Blend, l.HasMask, l.ParentId, l.IsGroup, l.Text)).ToArray(), title, doc.Dpi);
        using (var entry = zip.CreateEntry(prefix + Metadata, CompressionLevel.Fastest).Open())
            JsonSerializer.Serialize(entry, manifest, Options);
        foreach (var layer in doc.Layers)
        {
            WriteMap(zip, prefix, layer.Id, "paint", layer.Paint);
            if (layer.Mask != null) WriteMap(zip, prefix, layer.Id, "mask", layer.Mask);
        }
    }

    private static void WriteMap(ZipArchive zip, string prefix, Guid layer, string kind, Dictionary<TileKey, uint[]> map)
    {
        foreach (var (key, data) in map)
        {
            using var entry = zip.CreateEntry($"{prefix}layers/{layer:N}/{kind}/{key.X}_{key.Y}.bin", CompressionLevel.Fastest).Open();
            entry.Write(MemoryMarshal.AsBytes(data.AsSpan()));
        }
    }

    public static (Document Document, string Title) Open(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        return ReadDocument(zip, "", Path.GetFileNameWithoutExtension(path), zip.Entries);
    }

    internal static (Document Document, string Title) ReadDocument(ZipArchive zip, string prefix, string fallbackTitle,
        IEnumerable<ZipArchiveEntry> entries)
    {
        var info = zip.GetEntry(prefix + Metadata);
        if (info == null || info.Length > 2_000_000) throw new InvalidDataException("The project manifest is missing or too large.");
        using var manifestStream = info.Open();
        var manifest = JsonSerializer.Deserialize<Manifest>(manifestStream, Options);
        if (manifest == null || manifest.Format != Signature || manifest.Version != 1)
            throw new InvalidDataException("This Raint project uses an unsupported format version.");
        if (manifest.Width is < 1 or > Document.DimensionLimit || manifest.Height is < 1 or > Document.DimensionLimit ||
            manifest.Layers is null || manifest.Layers.Length is < 1 or > Document.LayerLimit)
            throw new InvalidDataException("The project exceeds the supported canvas or layer limits.");
        var layers = new Dictionary<Guid, Layer>();
        foreach (var item in manifest.Layers)
        {
            var layer = new Layer
            {
                Id = item.Id, Name = item.Name ?? "Layer", Visible = item.Visible, Locked = item.Locked,
                Clip = item.Clip, AlphaLock = item.AlphaLock, Opacity = item.Opacity, Blend = item.Blend,
                Mask = item.Mask ? new() : null, ParentId = item.ParentId, IsGroup = item.IsGroup, Text = item.Text
            };
            if (item.Id == Guid.Empty || !Enum.IsDefined(item.Blend) || !layers.TryAdd(item.Id, layer))
                throw new InvalidDataException("A layer has invalid or repeated metadata.");
            if (item.Text is { IsValid: false } || item.IsGroup && item.Text != null)
                throw new InvalidDataException("The project contains invalid text layer settings.");
        }
        long bytes = 0;
        foreach (var item in entries)
        {
            if (!item.FullName.StartsWith(prefix + "layers/", StringComparison.Ordinal)) continue;
            var parts = item.FullName[prefix.Length..].Split('/');
            if (parts.Length != 4 || !Guid.TryParseExact(parts[1], "N", out var id) ||
                !layers.TryGetValue(id, out var layer) || !parts[3].EndsWith(".bin", StringComparison.Ordinal))
                throw new InvalidDataException("The project contains an invalid layer tile.");
            var xy = parts[3][..^4].Split('_');
            if (xy.Length != 2 || !int.TryParse(xy[0], out int x) || !int.TryParse(xy[1], out int y) ||
                x < 0 || x > (manifest.Width - 1) / TileKey.Edge || y < 0 || y > (manifest.Height - 1) / TileKey.Edge ||
                item.Length != TileKey.Area * sizeof(uint))
                throw new InvalidDataException("A layer tile has invalid coordinates or size.");
            var map = parts[2] switch { "paint" => layer.Paint, "mask" => layer.Mask, _ => null };
            if (layer.IsGroup || map == null || map.ContainsKey(new(x, y))) throw new InvalidDataException("An unexpected layer tile was found.");
            bytes += item.Length;
            if (bytes > 3L * 1024 * 1024 * 1024) throw new InvalidDataException("This project exceeds the current memory limit.");
            var pixels = new uint[TileKey.Area];
            using var stream = item.Open();
            stream.ReadExactly(MemoryMarshal.AsBytes(pixels.AsSpan()));
            map.Add(new(x, y), pixels);
        }
        int dpi = manifest.Dpi == 0 ? 96 : manifest.Dpi;
        if (dpi is < 1 or > 1200) throw new InvalidDataException("The project has an invalid print resolution.");
        var document = new Document(manifest.Width, manifest.Height, manifest.Paper, dpi);
        var ordered = manifest.Layers.Select(i => layers[i.Id]).ToArray();
        Document.ValidateGroups(ordered);
        document.RestoreFromFile(ordered,
            layers.ContainsKey(manifest.Active) ? manifest.Active : manifest.Layers[^1].Id);
        return (document, manifest.Title ?? fallbackTitle);
    }
}
