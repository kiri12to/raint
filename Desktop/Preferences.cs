using System.IO;
using System.Text.Json;
using Raint.Core;

namespace Raint.Desktop;

internal sealed class Preferences
{
    public bool PressureSize { get; set; } = true;
    public bool PressureOpacity { get; set; } = true;
    public double PressureCurve { get; set; } = .8;
    public bool InvertZoom { get; set; }
    public bool SampleMerged { get; set; } = true;
    public bool PixelGrid { get; set; }
    public bool OnionEnabled { get; set; } = true;
    public int OnionPrevious { get; set; } = 1;
    public int OnionNext { get; set; } = 1;
    public int OnionOpacity { get; set; } = 34;
    public int AutosaveMinutes { get; set; } = 2;
    public int JpegQuality { get; set; } = 94;
    public uint Foreground { get; set; } = 0xff302538;
    public uint Background { get; set; } = 0xffeee5d9;
    public int Size { get; set; } = 12;
    public int Opacity { get; set; } = 100;
    public int Stabilizer { get; set; } = 15;
    public string Brush { get; set; } = "Tapered Ink";
    public List<BrushPreset> Custom { get; set; } = new();
    public List<string> FavoriteBrushes { get; set; } = new();
    public List<string> BrushHistory { get; set; } = new();
    internal static readonly uint[] CrimsonPalette = { 0xff351c26, 0xff5c2133, 0xff812a44, 0xffb62443, 0xffda4646, 0xffed9d90, 0xffeee5d9 };
    public List<uint> Swatches { get; set; } = new(CrimsonPalette);
    public List<string> Recent { get; set; } = new();
    internal static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Raint");
    internal static string RecoveryPath => Path.Combine(DirectoryPath, "Recovery");
    private static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    internal static Preferences Open()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }

    internal void Save()
    {
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, FilePath, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
