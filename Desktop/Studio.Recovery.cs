using System.ComponentModel;
using System.IO;
using System.Windows;

namespace Raint.Desktop;

public partial class Studio
{
    private string RecoveryFile(Page target) => Path.Combine(Preferences.RecoveryPath, target.RecoveryId.ToString("N") + target.Extension);

    private async void RecoverInBackground()
    {
        if (closing || writingRecovery) return;
        var jobs = pages.Where(p => p.Dirty && !p.Doc.InEdit)
            .Select(p => (Page: p, Document: p.Animation == null ? p.Doc.Snapshot() : null,
                Animation: p.Animation?.Snapshot(), Path: RecoveryFile(p), Title: p.Name)).ToArray();
        if (jobs.Length == 0) return;
        writingRecovery = true;
        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Preferences.RecoveryPath);
                foreach (var job in jobs)
                    if (job.Animation != null) Core.AnimationFile.Save(job.Animation, job.Path, job.Title);
                    else Core.ProjectFile.Save(job.Document!, job.Path, job.Title);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Report("Recovery copy could not be written"); }
        finally
        {
            foreach (var job in jobs)
                if (!pages.Contains(job.Page) || !job.Page.Dirty) RemoveRecovery(job.Page);
            writingRecovery = false;
        }
    }

    private void RemoveRecovery(Page item)
    {
        try { File.Delete(RecoveryFile(item)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void PromptRecovery()
    {
        try
        {
            if (!Directory.Exists(Preferences.RecoveryPath)) return;
            var copies = Directory.EnumerateFiles(Preferences.RecoveryPath)
                .Where(p => Path.GetExtension(p) is ".raint" or ".raintanim").OrderBy(File.GetLastWriteTimeUtc).Take(20).ToArray();
            if (copies.Length == 0) return;
            if (MessageBox.Show(this, $"Open {copies.Length} recovery {(copies.Length == 1 ? "copy" : "copies")} from a previous session?",
                "Recover canvases", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            foreach (string path in copies)
            {
                try
                {
                    Page recovered;
                    if (Path.GetExtension(path) == ".raintanim")
                    {
                        var file = Core.AnimationFile.Open(path);
                        recovered = new Page(file.Animation.Current.Document, file.Title + " (recovered)")
                            { Animation = file.Animation, NeedsSave = true };
                    }
                    else
                    {
                        var file = Core.ProjectFile.Open(path);
                        recovered = new Page(file.Document, file.Title + " (recovered)") { NeedsSave = true };
                    }
                    if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) recovered.RecoveryId = id;
                    AddPage(recovered);
                }
                catch (Exception ex) { Problem("Could not open the recovery copy", ex); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report("Recovery folder could not be read"); }
    }

    private bool ConfirmClose(Page item)
    {
        if (item.Doc.InEdit) return false;
        if (!item.Dirty) return true;
        var answer = MessageBox.Show(this, $"Save changes to {item.Name}?", "Close canvas",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && Save(target: item));
    }

    private void ClosePage(Page item)
    {
        StopPlayback();
        if (page?.Doc.InEdit == true || !ConfirmClose(item)) return;
        int index = pages.IndexOf(item);
        pages.Remove(item);
        RemoveRecovery(item);
        if (item != page) { RefreshTabs(); return; }
        item.Doc.StructureChanged -= DocumentChanged;
        page = null;
        if (pages.Count > 0) Activate(pages[Math.Clamp(index, 0, pages.Count - 1)]);
        else
        {
            Surface.Document = null;
            RefreshTimeline();
            RefreshTabs();
            ShowWelcome();
        }
    }

    private void CloseWindow(object? sender, CancelEventArgs args)
    {
        if (closing) return;
        if (applyingFilter) { args.Cancel = true; return; }
        StopPlayback();
        if (writingRecovery)
        {
            args.Cancel = true;
            WaitForRecoveryAndClose();
            return;
        }
        if (pages.Any(item => !ConfirmClose(item))) { args.Cancel = true; return; }
        closing = true;
        recovery.Stop();
        thumbnailTimer.Stop();
        foreach (var page in pages) RemoveRecovery(page);
        CapturePreferences();
        PersistPreferences();
    }

    private async void WaitForRecoveryAndClose()
    {
        recovery.Stop();
        while (writingRecovery) await Task.Delay(50);
        Close();
        if (!closing) ApplyPreferences();
    }

    private void CapturePreferences()
    {
        preferences.Foreground = Surface.Color;
        preferences.Background = Surface.Secondary;
        preferences.Size = (int)Surface.Size;
        preferences.Opacity = (int)Math.Round(Surface.StrokeOpacity * 100);
        preferences.Stabilizer = Surface.Stabilizer;
        if (brushesReady) preferences.Brush = Surface.Preset.Name;
    }

    private void PersistPreferences()
    {
        try { preferences.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Report("Preferences could not be saved"); }
    }
}
