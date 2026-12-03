using System.Buffers.Binary;
using System.Text;

namespace Raint.Core;

public static class PsdFile
{
    private static readonly Dictionary<Blend, string> Modes = new()
    {
        [Blend.Normal] = "norm", [Blend.Multiply] = "mul ", [Blend.Screen] = "scrn", [Blend.Overlay] = "over",
        [Blend.Darken] = "dark", [Blend.Lighten] = "lite", [Blend.Add] = "lddg", [Blend.Difference] = "diff",
        [Blend.SoftLight] = "sLit", [Blend.HardLight] = "hLit", [Blend.ColorDodge] = "div ", [Blend.ColorBurn] = "idiv",
        [Blend.Subtract] = "fsub", [Blend.Exclusion] = "smud",
        [Blend.Hue] = "hue ", [Blend.Saturation] = "sat ", [Blend.Color] = "colr", [Blend.Luminosity] = "lum "
    };

    private static readonly short[] ChannelIds = { 0, 1, 2, -1 };
    private static readonly int[] Shifts = { 16, 8, 0, 24 };
    private sealed record Entry(Layer? Layer, string Name, int X, int Y, int Width, int Height);
    private sealed record Record(Layer Layer, int X, int Y, int Width, int Height, (short Id, uint Size)[] Channels);
    private const long Limit = 1_550_000_000;

    public static void Write(Document doc, Stream output)
    {
        if (doc.Layers.Any(l => l.IsGroup || l.HasMask || !Modes.ContainsKey(l.Blend)))
            throw new InvalidOperationException("PSD export currently supports flat raster layers. Save as .raint to keep groups or masks.");
        var entries = doc.Layers.Reverse().Select(Describe).ToList();
        if (doc.Paper != 0) entries.Add(new(null, "Paper", 0, 0, doc.Width, doc.Height));
        long estimated = 4L * doc.Width * doc.Height + entries.Sum(l => 4L * l.Width * l.Height);
        if (estimated > Limit || entries.Count > Document.LayerLimit)
            throw new InvalidOperationException("This project exceeds Raint’s current PSD export limits.");
        var be = new Endian(output);
        be.Tag("8BPS"); be.U16(1); output.Write(new byte[6]);
        be.U16(4); be.U32((uint)doc.Height); be.U32((uint)doc.Width); be.U16(8); be.U16(3);
        be.U32(0);
        be.Section(() =>
        {
            be.Tag("8BIM"); be.U16(1005); be.U16(0); be.U32(16);
            be.U32((uint)doc.Dpi << 16); be.U16(1); be.U16(1);
            be.U32((uint)doc.Dpi << 16); be.U16(1); be.U16(1);
        });
        be.Section(() =>
        {
            be.Section(() =>
            {
                long begin = output.Position;
                be.U16(unchecked((ushort)-entries.Count));
                foreach (var entry in entries)
                {
                    be.I32(entry.Y); be.I32(entry.X); be.I32(entry.Y + entry.Height); be.I32(entry.X + entry.Width);
                    be.U16(4);
                    foreach (short id in ChannelIds)
                    {
                        be.U16(unchecked((ushort)id));
                        int length = entry.Width * entry.Height;
                        be.U32((uint)(2 + length + (length & 1)));
                    }
                    be.Tag("8BIM"); be.Tag(entry.Layer == null ? "norm" : Modes[entry.Layer.Blend]);
                    output.WriteByte(entry.Layer?.Opacity ?? 255);
                    output.WriteByte(entry.Layer?.Clip == true ? (byte)1 : (byte)0);
                    output.WriteByte((byte)((entry.Layer?.Visible == false ? 2 : 0) | (entry.Layer?.AlphaLock == true ? 1 : 0)));
                    output.WriteByte(0);
                    be.Section(() =>
                    {
                        be.U32(0); be.U32(0);
                        var name = Encoding.Latin1.GetBytes(entry.Name[..Math.Min(255, entry.Name.Length)]);
                        output.WriteByte((byte)name.Length); output.Write(name);
                        for (int extra = (4 - (name.Length + 1) % 4) % 4; extra > 0; extra--) output.WriteByte(0);
                        be.Tag("8BIM"); be.Tag("luni");
                        var unicode = Encoding.BigEndianUnicode.GetBytes(entry.Name);
                        be.U32((uint)(4 + unicode.Length));
                        be.U32((uint)entry.Name.Length);
                        output.Write(unicode);
                    });
                }
                foreach (var entry in entries)
                for (int i = 0; i < 4; i++)
                {
                    be.U16(0);
                    WritePlane(entry, Shifts[i], merged: false);
                    if ((entry.Width * entry.Height & 1) != 0) output.WriteByte(0);
                }
                if ((output.Position - begin) % 2 != 0) output.WriteByte(0);
            });
            be.U32(0);
        });
        be.U16(0);
        var canvas = new Entry(null, "", 0, 0, doc.Width, doc.Height);
        foreach (int shift in Shifts) WritePlane(canvas, shift, merged: true);

        Entry Describe(Layer layer)
        {
            if (layer.Paint.Count == 0) return new(layer, layer.Name, 0, 0, 0, 0);
            int left = layer.Paint.Keys.Min(t => t.Left), top = layer.Paint.Keys.Min(t => t.Top);
            int right = Math.Min(doc.Width, layer.Paint.Keys.Max(t => t.Left) + TileKey.Edge);
            int bottom = Math.Min(doc.Height, layer.Paint.Keys.Max(t => t.Top) + TileKey.Edge);
            return new(layer, layer.Name, left, top, right - left, bottom - top);
        }

        void WritePlane(Entry entry, int shift, bool merged)
        {
            byte[] row = new byte[entry.Width];
            for (int y = entry.Y; y < entry.Y + entry.Height; y++)
            {
                int x = entry.X, right = entry.X + entry.Width;
                while (x < right)
                {
                    var key = TileKey.At(x, y);
                    uint[]? tile = null;
                    if (merged)
                    {
                        if (doc.HasVisiblePaint(key)) tile = doc.Composite(key);
                    }
                    else if (entry.Layer != null) entry.Layer.Paint.TryGetValue(key, out tile);
                    int count = Math.Min(right, key.Left + TileKey.Edge) - x;
                    int offset = TileKey.Index(x, y);
                    byte fill = entry.Layer == null ? (byte)(doc.Paper >> shift) : (byte)0;
                    for (int i = 0; i < count; i++)
                        row[x - entry.X + i] = tile == null ? fill : (byte)(Pixels.Straight(tile[offset + i]) >> shift);
                    x += count;
                }
                output.Write(row);
            }
        }
    }

    public static Document Read(Stream input)
    {
        if (!input.CanSeek || input.Length > Limit) throw new InvalidDataException("The PSD exceeds Raint’s current size limit.");
        var be = new Endian(input);
        if (be.Tag() != "8BPS" || be.U16() != 1) throw new InvalidDataException("Use a standard .psd file.");
        input.Position += 6;
        int channelCount = be.U16(), height = checked((int)be.U32()), width = checked((int)be.U32());
        if (channelCount is < 3 or > 4 || width is < 1 or > Document.DimensionLimit || height is < 1 or > Document.DimensionLimit ||
            be.U16() != 8 || be.U16() != 3)
            throw new InvalidDataException("Raint supports 8-bit RGB PSD files with up to four channels.");
        input.Position = be.End();
        long resourcesEnd = be.End();
        int dpi = 96;
        while (input.Position + 12 <= resourcesEnd)
        {
            if (be.Tag() != "8BIM") break;
            ushort id = be.U16();
            int nameLength = be.Byte();
            input.Position += nameLength + ((nameLength + 1) & 1);
            uint length = be.U32();
            long end = input.Position + length + (length & 1);
            if (end > resourcesEnd) break;
            if (id == 1005 && length >= 16) dpi = Math.Clamp((int)Math.Round(be.U32() / 65536.0), 1, 1200);
            input.Position = end;
        }
        input.Position = resourcesEnd;
        long layerEnd = be.End();
        var records = new List<Record>();
        if (input.Position + 4 <= layerEnd)
        {
            long infoEnd = be.End();
            if (infoEnd > layerEnd) throw new InvalidDataException("PSD layer info is truncated.");
            if (input.Position + 2 <= infoEnd)
            {
                int count = Math.Abs((short)be.U16());
                if (count > Document.LayerLimit) throw new InvalidDataException("The PSD has too many layers.");
                long decoded = 0;
                for (int i = 0; i < count; i++)
                {
                    int y = be.I32(), x = be.I32();
                    long h = (long)be.I32() - y, w = (long)be.I32() - x;
                    int channels = be.U16();
                    if (h < 0 || w < 0 || h > Document.DimensionLimit || w > Document.DimensionLimit || channels > 4 ||
                        Math.Abs((long)x) > 100_000 || Math.Abs((long)y) > 100_000 || (decoded += w * h * 4) > Limit)
                        throw new InvalidDataException("The PSD layer dimensions or channels exceed the supported limits.");
                    var descriptors = new (short Id, uint Size)[channels];
                    for (int c = 0; c < channels; c++)
                    {
                        descriptors[c] = ((short)be.U16(), be.U32());
                        if (!ChannelIds.Contains(descriptors[c].Id) || descriptors[c].Size < 2)
                            throw new InvalidDataException("PSD layers with masks or extra channels need to be flattened before import.");
                    }
                    if (be.Tag() != "8BIM") throw new InvalidDataException("Invalid PSD layer signature.");
                    string mode = be.Tag();
                    var selected = Modes.FirstOrDefault(p => p.Value == mode);
                    if (selected.Value == null) throw new InvalidDataException("The PSD uses an unsupported blend mode.");
                    byte opacity = (byte)be.Byte(), clip = (byte)be.Byte(), flags = (byte)be.Byte();
                    be.Byte();
                    long extraEnd = be.End();
                    if (extraEnd > infoEnd) throw new InvalidDataException("Invalid PSD layer details.");
                    if (be.U32() != 0) throw new InvalidDataException("PSD layer masks are currently unsupported.");
                    input.Position = be.End();
                    int length = be.Byte();
                    var nameData = new byte[length];
                    input.ReadExactly(nameData);
                    string name = Encoding.Latin1.GetString(nameData);
                    input.Position += (4 - (length + 1) % 4) % 4;
                    while (input.Position + 12 <= extraEnd)
                    {
                        string signature = be.Tag();
                        string key = be.Tag();
                        uint size = be.U32();
                        long end = input.Position + size + (size & 1);
                        if (signature != "8BIM" || end > extraEnd) break;
                        if ((key == "lsct" || key == "lsdk") && size >= 4 && be.U32() != 0)
                            throw new InvalidDataException("Raint currently imports flat PSD layer stacks. Ungroup the layers first.");
                        if (key == "luni" && size >= 4)
                        {
                            uint letters = be.U32();
                            if (letters <= 32768 && 4 + letters * 2 <= size)
                            {
                                var unicode = new byte[letters * 2];
                                input.ReadExactly(unicode);
                                name = Encoding.BigEndianUnicode.GetString(unicode).TrimEnd('\0');
                            }
                        }
                        input.Position = end;
                    }
                    input.Position = extraEnd;
                    var layer = new Layer { Name = string.IsNullOrWhiteSpace(name) ? "Layer" : name, Blend = selected.Key,
                        Opacity = opacity, Visible = (flags & 2) == 0, AlphaLock = (flags & 1) != 0, Clip = clip != 0 };
                    records.Add(new(layer, x, y, (int)w, (int)h, descriptors));
                }
                foreach (var record in records)
                {
                    uint[] pixels = new uint[record.Width * record.Height];
                    if (!record.Channels.Any(c => c.Id == -1)) Array.Fill(pixels, 0xff000000);
                    foreach (var (id, size) in record.Channels)
                    {
                        long end = input.Position + size;
                        if (end > infoEnd) throw new InvalidDataException("PSD channel extends beyond the layer.");
                        int compression = be.U16();
                        int shift = Shifts[Array.IndexOf(ChannelIds, id)];
                        var rows = compression == 1 ? RowLengths(record.Height) : null;
                        ReadPlane(pixels, record.Width, record.Height, shift, compression, rows, 0);
                        if (input.Position > end) throw new InvalidDataException("PSD channel data is invalid.");
                        input.Position = end;
                    }
                    StorePixels(record.Layer, pixels, record.Width, record.Height, record.X, record.Y);
                }
            }
        }
        if (records.Count == 0)
        {
            input.Position = layerEnd;
            uint[] pixels = new uint[width * height];
            if (channelCount == 3) Array.Fill(pixels, 0xff000000);
            int compression = be.U16();
            var rows = compression == 1 ? RowLengths(height * channelCount) : null;
            for (int c = 0; c < channelCount; c++) ReadPlane(pixels, width, height, Shifts[c], compression, rows, c * height);
            var layer = new Layer { Name = "Image" };
            StorePixels(layer, pixels, width, height, 0, 0);
            records.Add(new(layer, 0, 0, width, height, Array.Empty<(short, uint)>()));
        }
        var ordered = records.Select(r => r.Layer).Reverse().ToArray();
        var doc = new Document(width, height, 0, dpi);
        doc.RestoreFromFile(ordered, ordered[^1].Id);
        return doc;

        ushort[] RowLengths(int count)
        {
            var values = new ushort[count];
            for (int i = 0; i < count; i++) values[i] = be.U16();
            return values;
        }

        void ReadPlane(uint[] pixels, int w, int h, int shift, int compression, ushort[]? lengths, int start)
        {
            if (compression is not (0 or 1)) throw new InvalidDataException("Raint currently reads uncompressed or RLE-compressed PSD layers.");
            var row = new byte[w];
            for (int y = 0; y < h; y++)
            {
                if (lengths != null) ReadRle(row, lengths[start + y]);
                else input.ReadExactly(row);
                for (int x = 0; x < w; x++) pixels[y * w + x] |= (uint)row[x] << shift;
            }
        }

        void ReadRle(byte[] row, int length)
        {
            long end = input.Position + length;
            int write = 0;
            while (input.Position < end && write < row.Length)
            {
                int op = (sbyte)be.Byte();
                if (op == -128) continue;
                int count = op >= 0 ? op + 1 : 1 - op;
                if (write + count > row.Length || input.Position + (op >= 0 ? count : 1) > end)
                    throw new InvalidDataException("PSD RLE row is invalid.");
                if (op >= 0) input.ReadExactly(row.AsSpan(write, count));
                else Array.Fill(row, (byte)be.Byte(), write, count);
                write += count;
            }
            if (write != row.Length) throw new InvalidDataException("PSD RLE row is truncated.");
            input.Position = end;
        }

        void StorePixels(Layer layer, uint[] pixels, int w, int h, int x0, int y0)
        {
            for (int y = Math.Max(0, -y0); y < Math.Min(h, height - y0); y++)
            for (int x = Math.Max(0, -x0); x < Math.Min(w, width - x0); x++)
            {
                uint p = Pixels.FromStraight(pixels[y * w + x]);
                if (p == 0) continue;
                var key = TileKey.At(x + x0, y + y0);
                if (!layer.Paint.TryGetValue(key, out var tile)) layer.Paint[key] = tile = new uint[TileKey.Area];
                tile[TileKey.Index(x + x0, y + y0)] = p;
            }
        }
    }

    private sealed class Endian(Stream stream)
    {
        public int Byte() { int value = stream.ReadByte(); return value >= 0 ? value : throw new EndOfStreamException(); }
        public ushort U16() { Span<byte> raw = stackalloc byte[2]; stream.ReadExactly(raw); return BinaryPrimitives.ReadUInt16BigEndian(raw); }
        public uint U32() { Span<byte> raw = stackalloc byte[4]; stream.ReadExactly(raw); return BinaryPrimitives.ReadUInt32BigEndian(raw); }
        public int I32() => unchecked((int)U32());
        public string Tag() { Span<byte> raw = stackalloc byte[4]; stream.ReadExactly(raw); return Encoding.ASCII.GetString(raw); }
        public void U16(ushort value) { Span<byte> raw = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(raw, value); stream.Write(raw); }
        public void U32(uint value) { Span<byte> raw = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(raw, value); stream.Write(raw); }
        public void I32(int value) => U32(unchecked((uint)value));
        public void Tag(string value) => stream.Write(Encoding.ASCII.GetBytes(value));
        public long End()
        {
            uint length = U32();
            long end = stream.Position + length;
            return end <= stream.Length ? end : throw new InvalidDataException("A PSD section extends beyond the file.");
        }
        public void Section(Action write)
        {
            long start = stream.Position;
            U32(0);
            write();
            long end = stream.Position;
            stream.Position = start;
            U32(checked((uint)(end - start - 4)));
            stream.Position = end;
        }
    }
}
