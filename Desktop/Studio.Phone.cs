using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows;
using Microsoft.Win32;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private static string PhoneGallery { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Raint", "Phone Sync", "Paintings");
    private static bool IsProjectExtension(string extension) => extension.Equals(".raint", StringComparison.OrdinalIgnoreCase)
        || extension.Equals(".raintanim", StringComparison.OrdinalIgnoreCase);
    private static bool IsAnimationFile(string path) => Path.GetExtension(path).Equals(".raintanim", StringComparison.OrdinalIgnoreCase);
    private static string? PhoneRevision(string path)
    {
        if (!File.Exists(path)) return null;
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
    }
    private static bool IsPhonePainting(string path) =>
        string.Equals(Path.GetDirectoryName(path), PhoneGallery, StringComparison.OrdinalIgnoreCase)
        && IsProjectExtension(Path.GetExtension(path));

    private void StartPhoneSync()
    {
        try
        {
            string executable = Path.Combine(AppContext.BaseDirectory, "Raint Phone Sync.exe");
            Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true })?.Dispose();
            Report("Raint Phone Sync opened");
        }
        catch (Exception ex) { Problem("Could not start phone sync", ex); }
    }

    private void OpenPhoneGallery()
    {
        Directory.CreateDirectory(PhoneGallery);
        var dialog = new OpenFileDialog { Filter = "Raint projects|*.raint;*.raintanim", InitialDirectory = PhoneGallery };
        if (dialog.ShowDialog(this) == true) OpenPath(dialog.FileName);
    }

    private void ShareWithPhone()
    {
        if (applyingFilter || page is not { } item || item.Doc.InEdit) return;
        if (item.Path != null && IsPhonePainting(item.Path)) { Save(); return; }
        try
        {
            Directory.CreateDirectory(PhoneGallery);
            var dialog = new SaveFileDialog
            {
                Filter = item.Animation == null ? "Raint painting|*.raint" : "Raint animation|*.raintanim",
                InitialDirectory = PhoneGallery, FileName = SafeName(item.Name),
                AddExtension = true, DefaultExt = item.Extension, OverwritePrompt = false
            };
            if (dialog.ShowDialog(this) != true) return;
            if (!IsPhonePainting(dialog.FileName) || !dialog.FileName.EndsWith(item.Extension, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"Choose a {item.Extension} project inside the synced paintings folder.");
            if (pages.Any(p => p != item && string.Equals(p.Path, dialog.FileName, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("This painting is already open in another tab.");
            SavePhonePainting(item, dialog.FileName, Path.GetFileNameWithoutExtension(dialog.FileName));
        }
        catch (Exception ex) { Problem("Could not add the painting to phone sync", ex); }
    }

    private void OpenPhonePainting(string path)
    {
        var previous = pages.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
        if (previous != null && PhoneStamp(path) == previous.PhoneStamp) { Activate(previous); return; }
        var revision = PhoneRevision(path);
        if (previous != null && (previous.Dirty || previous.PhoneRevision == revision))
        {
            Activate(previous);
            if (previous.Dirty && previous.PhoneRevision != revision)
                Report("Both devices have changes. Save to keep your PC version as a separate copy.");
            return;
        }
        var updated = ReadPhoneProject(path);
        if (previous != null) ReplacePhonePage(previous, updated, true);
        else AddPage(updated);
        Remember(path);
        Report("Opened " + updated.Name);
    }

    private static (DateTime Modified, long Size) PhoneStamp(string path)
    {
        var file = new FileInfo(path);
        return (file.LastWriteTimeUtc, file.Exists ? file.Length : -1);
    }

    private static Page ReadPhoneProject(string path)
    {
        // Bind the decoded document, revision and timestamp to a single stable copy.
        var temporary = Path.Combine(Path.GetTempPath(), $"raint-open-{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            var stamp = PhoneStamp(path);
            using (var from = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var to = File.Create(temporary)) from.CopyTo(to);
            var revision = PhoneRevision(temporary);
            Page updated;
            if (IsAnimationFile(path))
            {
                var (animation, title) = AnimationFile.Open(temporary);
                updated = new Page(animation.Current.Document, title, path) { Animation = animation };
            }
            else
            {
                var (document, title) = ProjectFile.Open(temporary);
                updated = new Page(document, title, path);
            }
            updated.PhoneRevision = revision;
            updated.PhoneStamp = stamp;
            return updated;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void ReplacePhonePage(Page previous, Page updated, bool activate)
    {
        int index = pages.IndexOf(previous);
        bool active = previous == page;
        if (active)
        {
            previous.Doc.StructureChanged -= DocumentChanged;
            page = null;
        }
        updated.Ruler = previous.Ruler;
        if (!activate && updated.Doc.Layers.Any(layer => layer.Id == previous.Doc.ActiveId))
            updated.Doc.Select(previous.Doc.ActiveId);
        RemoveRecovery(previous);
        pages[index] = updated;
        if (activate || active)
        {
            bool welcome = Welcome.IsVisible;
            var viewport = Surface.CaptureViewport();
            Activate(updated);
            if (active && previous.Doc.Width == updated.Doc.Width && previous.Doc.Height == updated.Doc.Height)
                Surface.RestoreViewport(viewport);
            if (!activate && welcome) ShowWelcome();
        }
        else RefreshTabs();
    }

    private static FileStream LockPhoneGallery()
    {
        string file = Path.Combine(PhoneGallery, ".write-lock");
        for (int attempt = 0; attempt < 30; attempt++)
        {
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 29) { Thread.Sleep(40); }
        }
        throw new IOException("The phone gallery is busy.");
    }

    private void SavePhonePainting(Page item, string destination, string title)
    {
        Directory.CreateDirectory(PhoneGallery);
        string draft = Path.Combine(PhoneGallery, $".raint-sync-{Guid.NewGuid():N}");
        bool conflict;
        try
        {
            WritePhoneProject(draft, item.Doc, item.Animation, title);
            conflict = CommitPhoneProject(item, draft, ref destination, ref title);
        }
        finally { if (File.Exists(draft)) File.Delete(draft); }
        CompletePhoneSave(item, destination, title, conflict);
    }

    private static void WritePhoneProject(string draft, Document document, AnimationProject? animation, string title)
    {
        if (animation != null)
        {
            if (animation.Frames.Count > 120) throw new InvalidDataException("Phone sync supports up to 120 animation frames.");
            AnimationFile.Save(animation, draft, title);
        }
        else ProjectFile.Save(document, draft, title);
        if (new FileInfo(draft).Length > 80L * 1024 * 1024) throw new InvalidDataException("This project exceeds the 80 MB phone sync limit.");
        using var archive = ZipFile.OpenRead(draft);
        if (archive.Entries.Count > 4096 || archive.Entries.Sum(entry => entry.Length) > 256L * 1024 * 1024)
            throw new InvalidDataException("This project has too much artwork data for phone sync.");
    }

    private static bool CommitPhoneProject(Page item, string draft, ref string destination, ref string title)
    {
        using (LockPhoneGallery())
        {
            string? current = PhoneRevision(destination);
            bool same = string.Equals(item.Path, destination, StringComparison.OrdinalIgnoreCase);
            bool conflict = same ? current != item.PhoneRevision : current != null;
            if (conflict)
            {
                title = title[..Math.Min(title.Length, 64)] + " (PC copy)";
                destination = Path.Combine(PhoneGallery, Guid.NewGuid().ToString("N") + item.Extension);
                RenameArchive(draft, draft, title, item.Animation == null ? "manifest.json" : "animation.json", item.Animation == null ? "title" : "Title");
            }
            else if (current != null)
            {
                string history = Path.Combine(PhoneGallery, ".history");
                Directory.CreateDirectory(history);
                string backup = Path.Combine(history, current + item.Extension);
                if (!File.Exists(backup)) File.Copy(destination, backup);
            }
            string? savedRevision = PhoneRevision(draft);
            File.Move(draft, destination, overwrite: !conflict);
            item.PhoneRevision = savedRevision;
            item.PhoneStamp = PhoneStamp(destination);
            return conflict;
        }
    }

    private void CompletePhoneSave(Page item, string destination, string title, bool conflict)
    {
        item.Path = destination;
        item.Name = title;
        if (item.Animation is { } animation) animation.MarkSaved();
        else item.Doc.MarkSaved();
        item.NeedsSave = false;
        RemoveRecovery(item);
        Remember(destination);
        RefreshTabs();
        if (page == item) DocumentChanged();
        Report(conflict ? "Both devices made changes. Your PC edits are saved as a separate project." : "Saved to the phone gallery");
    }
}
