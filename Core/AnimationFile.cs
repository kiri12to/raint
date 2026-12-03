using System.IO.Compression;
using System.Text.Json;

namespace Raint.Core;

public static class AnimationFile
{
    private const string Entry = "animation.json";
    private const long TileLimit = 2L * 1024 * 1024 * 1024;
    private sealed record FrameInfo(Guid Id, int Exposure);
    private sealed record Manifest(int Version, string Title, int Fps, bool Loop, int Active, FrameInfo[] Frames);

    public static void Save(AnimationProject animation, string path, string title)
    {
        ProjectFile.WriteAtomically(path, zip =>
        {
            var info = new Manifest(1, title, animation.Fps, animation.Loop, animation.Index,
                animation.Frames.Select(f => new FrameInfo(f.Id, f.Exposure)).ToArray());
            using (var stream = zip.CreateEntry(Entry, CompressionLevel.Fastest).Open())
                JsonSerializer.Serialize(stream, info);
            long tileBytes = 0;
            for (int i = 0; i < animation.Frames.Count; i++)
            {
                var doc = animation.Frames[i].Document;
                tileBytes += doc.Layers.Sum(layer => (long)layer.Paint.Count + (layer.Mask?.Count ?? 0)) * TileKey.Area * sizeof(uint);
                if (tileBytes > TileLimit) throw new InvalidDataException("The animation exceeds the current project size limit.");
                ProjectFile.WriteDocument(zip, Prefix(i), doc, "");
            }
        });
    }

    public static (AnimationProject Animation, string Title) Open(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry(Entry);
        if (entry == null || entry.Length > 128_000) throw new InvalidDataException("Missing or invalid animation manifest.");
        using var header = entry.Open();
        var info = JsonSerializer.Deserialize<Manifest>(header);
        if (info == null || info.Version != 1 || info.Frames is not { Length: >= 1 and <= AnimationProject.FrameLimit })
            throw new InvalidDataException("Unsupported animation format.");
        var frames = new AnimationFrame[info.Frames.Length];
        var tiles = zip.Entries.Where(e => e.FullName.StartsWith("frames/", StringComparison.Ordinal) && e.FullName.Length >= 11)
            .ToLookup(e => e.FullName[..11], StringComparer.Ordinal);
        long tileBytes = 0;
        for (int i = 0; i < frames.Length; i++)
        {
            string prefix = Prefix(i);
            var entries = tiles[prefix];
            foreach (var chunk in entries)
            {
                if (chunk.Length < 0 || chunk.Length > TileLimit - tileBytes)
                    throw new InvalidDataException("The animation exceeds the current project size limit.");
                tileBytes += chunk.Length;
            }
            var doc = ProjectFile.ReadDocument(zip, prefix, "", entries).Document;
            frames[i] = new(info.Frames[i].Id, doc, info.Frames[i].Exposure);
        }
        return (new AnimationProject(frames, info.Fps, info.Loop, info.Active), info.Title ?? Path.GetFileNameWithoutExtension(path));
    }

    private static string Prefix(int index) => $"frames/{index:D3}/";
}
