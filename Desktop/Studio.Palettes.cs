using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Raint.Desktop;

public partial class Studio
{
    private void InitializePalettes()
    {
        var menu = PopupMenu(AddSwatch);
        menu.Items.Add(Item("Add crimson palette", () => AddPalette(Preferences.CrimsonPalette)));
        menu.Items.Add(Item("Import palette…", ImportPalette));
        menu.Items.Add(Item("Export palette…", ExportPalette));
        AddSwatch.ContextMenu = menu;
        SwatchScroll.PreviewMouseWheel += (_, args) =>
        {
            if (SwatchScroll.ScrollableWidth <= 0) return;
            SwatchScroll.ScrollToHorizontalOffset(SwatchScroll.HorizontalOffset - args.Delta / 3.0);
            args.Handled = true;
        };
    }

    private void AddPalette(IEnumerable<uint> colors)
    {
        foreach (uint color in colors)
            if (preferences.Swatches.Count < 128 && !preferences.Swatches.Contains(color)) preferences.Swatches.Add(color);
        RefreshSwatches();
        SwatchScroll.ScrollToRightEnd();
    }

    private void ImportPalette()
    {
        var dialog = new OpenFileDialog { Filter = "Raint palette|*.raintpalette" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 16_384) throw new InvalidDataException("The palette is too large.");
            string[] entries = JsonSerializer.Deserialize<string[]>(File.ReadAllText(dialog.FileName))
                ?? throw new InvalidDataException("The palette contains no colors.");
            if (entries.Length is < 1 or > 128) throw new InvalidDataException("The palette must contain up to 128 colors.");
            uint[] colors = new uint[entries.Length];
            for (int i = 0; i < entries.Length; i++)
            {
                string word = entries[i]?.Trim().TrimStart('#') ?? "";
                if (word.Length is not (6 or 8) || !uint.TryParse(word, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color))
                    throw new InvalidDataException("The palette contains an invalid RGB or ARGB color.");
                colors[i] = word.Length == 6 ? color | 0xff000000 : color;
            }
            AddPalette(colors);
        }
        catch (Exception ex) { Problem("Could not import palette", ex); }
    }

    private void ExportPalette()
    {
        if (preferences.Swatches.Count == 0) return;
        var dialog = new SaveFileDialog { Filter = "Raint palette|*.raintpalette", DefaultExt = ".raintpalette",
            AddExtension = true, FileName = "Palette" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            string[] entries = preferences.Swatches.Take(128).Select(c => $"#{c:X8}").ToArray();
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Problem("Could not export palette", ex); }
    }
}
