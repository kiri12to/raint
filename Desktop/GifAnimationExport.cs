using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Raint.Core;

namespace Raint.Desktop;

internal static class GifAnimationExport
{
    internal static void Write(AnimationProject animation, string path, bool paper)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string temporary = Path.Combine(folder, $".raint-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var writer = new BinaryWriter(File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
            {
                var first = animation.Frames[0].Document;
                writer.Write("GIF89a"u8);
                writer.Write((ushort)first.Width);
                writer.Write((ushort)first.Height);
                writer.Write(new byte[] { 0x70, 0, 0 });
                if (animation.Loop)
                {
                    writer.Write(new byte[] { 0x21, 0xff, 11 });
                    writer.Write("NETSCAPE2.0"u8);
                    writer.Write(new byte[] { 3, 1, 0, 0, 0 });
                }

                int elapsed = 0, ticks = 0;
                foreach (var frame in animation.Frames)
                {
                    elapsed += frame.Exposure;
                    int targetTicks = (int)Math.Round(elapsed * 100.0 / animation.Fps);
                    // Viewers commonly replace 0–1 centisecond delays with a slower default.
                    var delay = (ushort)Math.Max(2, targetTicks - ticks);
                    ticks += delay;
                    writer.Write(new byte[] { 0x21, 0xf9, 4, 0x04 });
                    writer.Write(delay);
                    writer.Write((ushort)0);
                    WriteImage(writer, frame.Document, paper);
                }
                writer.Write((byte)0x3b);
            }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void WriteImage(BinaryWriter output, Document doc, bool paper)
    {
        // Use the Windows codec for color reduction and LZW, one frame at a time.
        var encoder = new GifBitmapEncoder();
        var rendered = Codec.Merge(doc, paper, forceOpaque: true);
        var indexed = new FormatConvertedBitmap(rendered, PixelFormats.Indexed8, new BitmapPalette(rendered, 256), 0);
        encoder.Frames.Add(BitmapFrame.Create(indexed));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        buffer.Position = 10;
        using var input = new BinaryReader(buffer);
        byte flags = input.ReadByte();
        buffer.Position += 2;
        var palette = (flags & 0x80) != 0 ? input.ReadBytes(PaletteSize(flags)) : Array.Empty<byte>();
        int marker;
        while ((marker = input.ReadByte()) == 0x21)
        {
            _ = input.ReadByte();
            int length;
            while ((length = input.ReadByte()) != 0) buffer.Position += length;
        }
        if (marker != 0x2c) throw new InvalidDataException("Windows did not return an encoded GIF frame.");
        var descriptor = input.ReadBytes(9);
        if ((descriptor[8] & 0x80) != 0) palette = input.ReadBytes(PaletteSize(descriptor[8]));
        else descriptor[8] = (byte)((descriptor[8] & 0x40) | 0x80 | (flags & 7));
        if (palette.Length == 0) throw new InvalidDataException("The GIF frame has no color palette.");
        output.Write((byte)marker);
        output.Write(descriptor);
        output.Write(palette);
        output.Write(buffer.GetBuffer().AsSpan((int)buffer.Position, (int)(buffer.Length - buffer.Position - 1)));
    }

    private static int PaletteSize(byte flags) => 3 * (2 << (flags & 7));
}
