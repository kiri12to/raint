using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Raint.Core;

public static class BrushExchange
{
    public const int OnlineLimit = 12 * 1024 * 1024;
    public const int PresetLimit = 196_608;

    public static BrushPreset ReadPreset(ReadOnlySpan<byte> data)
    {
        if (data.Length > PresetLimit) throw new InvalidDataException("The brush preset exceeds the size limit.");
        var preset = JsonSerializer.Deserialize<BrushPreset>(data);
        if (!Valid(preset)) throw new InvalidDataException("The brush preset contains unsupported settings.");
        return preset!;
    }

    public static BrushPreset ReadGimpBrush(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20 || data.Length > OnlineLimit) throw new InvalidDataException("Invalid GIMP brush size.");
        uint header = U32(data), version = U32(data[4..]), width = U32(data[8..]), height = U32(data[12..]), components = U32(data[16..]);
        if (version is not (1 or 2) || width is < 1 or > 2048 || height is < 1 or > 2048 ||
            components is not (1 or 4) || header > data.Length || header > 1024)
            throw new InvalidDataException("Use a GIMP GBR v1 or v2 raster brush.");
        int start = version == 2 ? 28 : 20;
        if (header < start || data.Length < start || version == 2 && !data[20..24].SequenceEqual("GIMP"u8))
            throw new InvalidDataException("The GIMP brush header is invalid.");
        long size = (long)width * height * components;
        if (header + size != data.Length) throw new InvalidDataException("The brush raster length is invalid.");
        string name = Encoding.UTF8.GetString(data[start..(int)header]).TrimEnd('\0').Trim();
        name = string.IsNullOrWhiteSpace(name) ? "Imported GBR" : name[..Math.Min(60, name.Length)];
        double spacing = version == 2 ? Math.Clamp(U32(data[24..]) / 100.0, .02, 1.5) : .16;
        var source = data[(int)header..];
        double scale = Math.Min(1, 128.0 / Math.Max(width, height));
        int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
        var pixels = new byte[w * h];
        int channels = (int)components;
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int sx = (int)Math.Min(width - 1, Math.Floor((x + .5) * width / w));
            int sy = (int)Math.Min(height - 1, Math.Floor((y + .5) * height / h));
            pixels[y * w + x] = source[(sy * (int)width + sx) * channels + channels - 1];
        }
        if (Array.TrueForAll(pixels, value => value == 0)) throw new InvalidDataException("The brush tip is empty.");
        double ratio = h <= w ? h / (double)w : w / (double)h;
        if (h > w)
        {
            var rotated = new byte[pixels.Length];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) rotated[(w - 1 - x) * h + y] = pixels[y * w + x];
            pixels = rotated;
            (w, h) = (h, w);
            return new(name, Tip.Image, .99, 1, spacing, Math.Max(.05, ratio), 90, TipWidth: w, TipHeight: h, TipPixels: pixels);
        }
        return new(name, Tip.Image, .99, 1, spacing, Math.Max(.05, ratio), TipWidth: w, TipHeight: h, TipPixels: pixels);
    }

    public static bool Valid(BrushPreset? p) => p != null && !string.IsNullOrWhiteSpace(p.Name) && p.Name.Length <= 64 && Enum.IsDefined(p.Tip) &&
        In(p.Hardness, 0, 1) && In(p.Flow, .01, 1) && In(p.Spacing, .02, 1.5) && In(p.Aspect, .05, 1) && In(p.Angle, -180, 180) &&
        In(p.Texture, 0, 1) && In(p.ColorLoad, 0, 1) && In(p.Pickup, 0, 1) && In(p.SampleRadius, 0, 1) &&
        p.Stabilizer is >= -1 and <= 100 && In(p.StartTaper, 0, 300) && In(p.MinimumPressureSize, 0, 1) &&
        (p.Tip != Tip.Image || Shape(p.TipWidth, p.TipHeight, p.TipPixels)) &&
        (p.Dynamics == null || ValidDynamics(p.Dynamics));

    private static bool ValidDynamics(BrushDynamics d) =>
        Enum.IsDefined(d.Family) && Enum.IsDefined(d.Grain) && In(d.GrainScale, .45, 32) && In(d.Scatter, 0, 1) &&
        In(d.SizeJitter, 0, 1) && In(d.AngleJitter, 0, 180) && In(d.FlowJitter, 0, 1) && In(d.PressureFlow, 0, 1) &&
        In(d.Dual, 0, 1) && (d.Grain != Grain.Custom || Shape(d.GrainWidth, d.GrainHeight, d.GrainPixels));

    private static bool Shape(int w, int h, byte[]? values) => w is > 0 and <= 128 && h is > 0 and <= 128 && values?.Length == w * h;
    private static bool In(double n, double low, double high) => n >= low && n <= high;
    private static uint U32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32BigEndian(data);
}
