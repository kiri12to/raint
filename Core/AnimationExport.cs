using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;

namespace Raint.Core;

public static class AnimationExport
{
    private static readonly uint[] CrcTable = BuildTable();

    public static void ExportApng(AnimationProject animation, string path, bool paper)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $".raint-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var first = animation.Frames[0].Document;
                Header(output, first);
                Span<byte> control = stackalloc byte[8];
                U32(control, animation.Frames.Count); U32(control[4..], animation.Loop ? 0 : 1);
                Chunk(output, "acTL"u8, control);
                int sequence = 0;
                for (int i = 0; i < animation.Frames.Count; i++)
                {
                    var frame = animation.Frames[i];
                    byte[] timing = new byte[26];
                    U32(timing, sequence++); U32(timing.AsSpan(4), first.Width); U32(timing.AsSpan(8), first.Height);
                    BinaryPrimitives.WriteUInt16BigEndian(timing.AsSpan(20), (ushort)frame.Exposure);
                    BinaryPrimitives.WriteUInt16BigEndian(timing.AsSpan(22), (ushort)animation.Fps);
                    Chunk(output, "fcTL"u8, timing);
                    bool defaultFrame = i == 0;
                    Data(frame.Document, paper, (buffer, length) =>
                    {
                        if (defaultFrame) Chunk(output, "IDAT"u8, buffer.AsSpan(4, length));
                        else
                        {
                            U32(buffer, sequence++);
                            Chunk(output, "fdAT"u8, buffer.AsSpan(0, length + 4));
                        }
                    });
                }
                Chunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
                output.Flush(true);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static string ExportSequence(AnimationProject animation, string directory, string name, bool paper)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("The animation needs a valid folder name.", nameof(name));
        string parent = Path.GetFullPath(directory);
        string temporary = Path.Combine(parent, $".raint-frames-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temporary);
        try
        {
            for (int i = 0; i < animation.Frames.Count; i++)
            {
                using var output = File.Open(Path.Combine(temporary, $"frame-{i + 1:D4}.png"), FileMode.CreateNew);
                var doc = animation.Frames[i].Document;
                Header(output, doc);
                Data(doc, paper, (buffer, length) => Chunk(output, "IDAT"u8, buffer.AsSpan(4, length)));
                Chunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
            }
            using (var info = File.Open(Path.Combine(temporary, "timing.json"), FileMode.CreateNew))
                JsonSerializer.Serialize(info, new { fps = animation.Fps, loop = animation.Loop, exposures = animation.Frames.Select(f => f.Exposure) });

            for (int suffix = 1; ; suffix++)
            {
                string destination = Path.Combine(parent, suffix == 1 ? name : $"{name} ({suffix})");
                if (Directory.Exists(destination) || File.Exists(destination)) continue;
                try { Directory.Move(temporary, destination); return destination; }
                catch (IOException) when (Directory.Exists(destination) || File.Exists(destination)) { }
            }
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                foreach (string file in Directory.EnumerateFiles(temporary)) File.Delete(file);
                Directory.Delete(temporary);
            }
        }
    }

    private static void Header(Stream output, Document doc)
    {
        output.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        byte[] header = new byte[13];
        U32(header, doc.Width); U32(header.AsSpan(4), doc.Height);
        header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR"u8, header);
        Chunk(output, "sRGB"u8, new byte[] { 0 });
        byte[] density = new byte[9];
        int ppm = (int)Math.Round(doc.Dpi / .0254);
        U32(density, ppm); U32(density.AsSpan(4), ppm); density[8] = 1;
        Chunk(output, "pHYs"u8, density);
    }

    private static void Data(Document doc, bool paper, Action<byte[], int> emit)
    {
        using var chunks = new DataChunks(emit);
        using var zlib = new ZLibStream(chunks, CompressionLevel.Fastest);
        byte[] row = new byte[1 + doc.Width * 4];
        row[0] = 1;
        uint[]?[] tiles = new uint[]?[(doc.Width + TileKey.Edge - 1) / TileKey.Edge];
        uint empty = paper ? doc.Paper : 0;
        for (int y = 0; y < doc.Height; y++)
        {
            if (y % TileKey.Edge == 0)
                for (int x = 0; x < tiles.Length; x++)
                {
                    var key = new TileKey(x, y / TileKey.Edge);
                    tiles[x] = doc.HasVisiblePaint(key) ? doc.Composite(key, paper, cache: false) : null;
                }
            uint previous = 0;
            for (int x = 0; x < doc.Width; x++)
            {
                var tile = tiles[x / TileKey.Edge];
                uint pixel = tile == null ? empty : Pixels.Straight(tile[TileKey.Index(x, y)]);
                int i = 1 + x * 4;
                row[i] = unchecked((byte)(Pixels.R(pixel) - Pixels.R(previous)));
                row[i + 1] = unchecked((byte)(Pixels.G(pixel) - Pixels.G(previous)));
                row[i + 2] = unchecked((byte)(Pixels.B(pixel) - Pixels.B(previous)));
                row[i + 3] = unchecked((byte)(Pixels.A(pixel) - Pixels.A(previous)));
                previous = pixel;
            }
            zlib.Write(row);
        }
    }

    private static void Chunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> numeric = stackalloc byte[4];
        U32(numeric, data.Length); output.Write(numeric);
        output.Write(type); output.Write(data);
        uint crc = uint.MaxValue;
        foreach (byte b in type) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(numeric, ~crc); output.Write(numeric);
    }

    private static void U32(Span<byte> bytes, int value) => BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)value);

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint crc = i;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
            table[i] = crc;
        }
        return table;
    }

    private sealed class DataChunks(Action<byte[], int> emit) : Stream
    {
        private readonly byte[] buffer = new byte[65540];
        private int used;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] bytes, int offset, int count) => Write(bytes.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> bytes)
        {
            while (!bytes.IsEmpty)
            {
                int count = Math.Min(65536 - used, bytes.Length);
                bytes[..count].CopyTo(buffer.AsSpan(4 + used, count));
                used += count;
                if (used == 65536) Flush();
                bytes = bytes[count..];
            }
        }

        public override void Flush()
        {
            if (used == 0) return;
            emit(buffer, used);
            used = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Flush();
            base.Dispose(disposing);
        }
    }
}
