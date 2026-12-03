using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;

namespace Raint.Desktop;

public partial class Studio
{
    private ContextMenu GalleryMenu(FrameworkElement anchor, string path, string title)
    {
        var menu = PopupMenu(anchor);
        menu.Items.Add(Item("_Open", () => OpenPath(path)));
        menu.Items.Add(Item("_Rename…", () => RenameGalleryProject(path, title)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("_Delete…", () => DeleteGalleryProject(path, title)));
        return menu;
    }

    private async void RenameGalleryProject(string path, string title)
    {
        bool shared = IsPhonePainting(path);
        var form = new Form(this, "Rename project");
        var input = form.Text("Name", title);
        input.MaxLength = 100;
        form.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        string name = title;
        if (!form.Run(() =>
        {
            name = input.Text.Trim();
            if (name.Length == 0 || name.Any(char.IsControl) || (!shared && SafeName(name) != name))
                throw new ArgumentException("Enter a valid project name.");
        }) || name == title) return;

        try
        {
            string destination = path;
            var open = pages.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
            if (shared)
            {
                using (LockPhoneGallery())
                {
                    string? previous = PhoneRevision(path);
                    if (previous == null) throw new FileNotFoundException("The project is no longer in the gallery.");
                    var animation = IsAnimationFile(path);
                    RenameArchive(path, path, name, animation ? "animation.json" : "manifest.json", animation ? "Title" : "title");
                    if (open != null && open.PhoneRevision == previous)
                    {
                        open.PhoneRevision = PhoneRevision(path);
                        open.PhoneStamp = PhoneStamp(path);
                    }
                }
            }
            else
            {
                string extension = Path.GetExtension(path);
                destination = Path.Combine(Path.GetDirectoryName(path)!, name + extension);
                switch (extension.ToLowerInvariant())
                {
                    case ".raint": RenameArchive(path, destination, name, "manifest.json", "title"); break;
                    case ".raintanim": RenameArchive(path, destination, name, "animation.json", "Title"); break;
                    default: File.Move(path, destination); break;
                }
            }
            if (open != null)
            {
                open.Path = destination;
                open.Name = name;
                RefreshTabs();
            }
            preferences.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            Remember(destination);
            await RefreshGalleryActions();
            Report("Renamed to " + name);
        }
        catch (Exception ex) { Problem("Could not rename the project", ex); }
    }

    internal static void RenameArchive(string path, string destination, string name, string entryName, string titleKey)
    {
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".raint-rename-{Guid.NewGuid():N}");
        bool moved = false;
        try
        {
            File.Copy(path, temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry(entryName);
                if (entry == null || entry.Length > 2_000_000) throw new InvalidDataException("Project metadata is unavailable.");
                JsonObject data;
                using (var stream = entry.Open())
                    data = JsonNode.Parse(stream) as JsonObject ?? throw new InvalidDataException("Invalid project metadata.");
                data[titleKey] = name;
                entry.Delete();
                using var output = zip.CreateEntry(entryName, CompressionLevel.Fastest).Open();
                using var writer = new System.Text.Json.Utf8JsonWriter(output);
                data.WriteTo(writer);
            }
            if (!string.Equals(path, destination, StringComparison.Ordinal))
            {
                File.Move(path, destination);
                moved = true;
            }
            File.Move(temp, destination, overwrite: true);
        }
        catch
        {
            if (moved) File.Move(destination, path);
            throw;
        }
        finally { File.Delete(temp); }
    }

    private async void DeleteGalleryProject(string path, string title)
    {
        if (pages.Any(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "Close this project before deleting it.", "Delete project");
            return;
        }
        bool shared = IsPhonePainting(path);
        string detail = shared ? "This removes it from the synced gallery on both devices." : "The file will go to the Windows Recycle Bin.";
        if (MessageBox.Show(this, $"Delete “{title}”?\n\n{detail}", "Delete project",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            if (shared)
            {
                using var galleryLock = LockPhoneGallery();
                string trash = Path.Combine(PhoneGallery, ".trash", Path.GetFileName(path));
                Directory.CreateDirectory(trash);
                File.Move(path, Path.Combine(trash, $"{Guid.NewGuid():N}{Path.GetExtension(path)}"));
            }
            else FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            preferences.Recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            await RefreshGalleryActions();
            Report("Deleted " + title);
        }
        catch (Exception ex) { Problem("Could not delete the project", ex); }
    }

    private async Task RefreshGalleryActions()
    {
        RefreshRecent();
        Welcome.Present(preferences.Recent, page != null);
        preferences.Save();
        await RefreshWelcomePhone();
    }
}
