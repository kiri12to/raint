using System.IO;
using System.Windows;
using System.Windows.Threading;
using Raint.Core;

namespace Raint.Desktop;

public partial class Studio
{
    private readonly DispatcherTimer phoneHandoffTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool checkingPhoneHandoff;
    private bool manualPhoneHandoff;

    private void InitializePhoneHandoff()
    {
        phoneHandoffTimer.Tick += async (_, _) => await CheckPhoneHandoff();
        Activated += async (_, _) => { if (!manualPhoneHandoff) await CheckPhoneHandoff(); };
        Loaded += (_, _) => { if (!manualPhoneHandoff) phoneHandoffTimer.Start(); };
        Closed += (_, _) => phoneHandoffTimer.Stop();
    }

    private async Task CheckPhoneHandoff()
    {
        if (checkingPhoneHandoff || closing || applyingFilter || animationClock.IsRunning || page?.Doc.InEdit == true) return;
        checkingPhoneHandoff = true;
        try
        {
            var now = DateTime.UtcNow;
            foreach (var item in pages.Where(p => p.Path != null && IsPhonePainting(p.Path)).OrderByDescending(p => p == page).ToArray())
            {
                if (closing || applyingFilter || animationClock.IsRunning || page?.Doc.InEdit == true) break;
                if (item.Path is not { } path || !pages.Contains(item)) continue;
                if (item.Dirty)
                {
                    if (!item.Doc.InEdit && now - item.PhoneEditedAt >= TimeSpan.FromSeconds(1.4))
                    {
                        // Throttle retries if this document temporarily exceeds a sync limit.
                        item.PhoneEditedAt = now;
                        await SaveIdlePhoneProject(item, path);
                    }
                }
                else if (item == page && !Welcome.IsVisible)
                {
                    var stamp = PhoneStamp(path);
                    if (stamp.Size < 0 || stamp == item.PhoneStamp) continue;
                    var updated = await Task.Run(() => ReadPhoneProject(path));
                    if (closing || item != page || item.Path != path || item.Dirty || item.Doc.InEdit || applyingFilter || animationClock.IsRunning || Welcome.IsVisible) continue;
                    if (updated.PhoneRevision == item.PhoneRevision) { item.PhoneStamp = updated.PhoneStamp; continue; }
                    ReplacePhonePage(item, updated, false);
                    Report("Updated from Phone Sync");
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            if (!closing) Report("Phone Sync: " + error.Message);
        }
        finally { checkingPhoneHandoff = false; }
    }

    private async Task SaveIdlePhoneProject(Page item, string path)
    {
        var generation = item.PhoneEdit;
        var previousRevision = item.PhoneRevision;
        var animation = item.Animation?.Snapshot();
        var document = animation?.Current.Document ?? item.Doc.Snapshot();
        string title = item.Name;
        string draft = Path.Combine(PhoneGallery, $".raint-autosync-{Guid.NewGuid():N}");
        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(draft)!);
                WritePhoneProject(draft, document, animation, title);
            });
            if (closing || applyingFilter || animationClock.IsRunning || item.Doc.InEdit || !item.Dirty || !pages.Contains(item) ||
                item.PhoneEdit != generation || item.Path != path || item.Name != title || item.PhoneRevision != previousRevision) return;
            bool conflict = CommitPhoneProject(item, draft, ref path, ref title);
            CompletePhoneSave(item, path, title, conflict);
        }
        finally { if (File.Exists(draft)) File.Delete(draft); }
    }

    internal static void RunPhoneHandoffChecks(string folder, Action<bool, string> expect)
    {
        string originalGallery = PhoneGallery;
        var originalContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        PhoneGallery = folder;
        Directory.CreateDirectory(folder);
        Studio? studio = null;
        try
        {
            string file = Path.Combine(folder, "shared-check.raint");
            var first = new Document(64, 64, 0);
            ProjectFile.Save(first, file, "Phone handoff");
            studio = new Studio { manualPhoneHandoff = true };
            studio.LoadOnStart(file);
            studio.Show();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            studio.UpdateLayout();
            void Tick()
            {
                Task task = studio.CheckPhoneHandoff();
                while (!task.IsCompleted)
                {
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(5);
                }
                task.GetAwaiter().GetResult();
            }
            static void PaintDot(Document doc, uint color)
            {
                doc.BeginEdit();
                doc.Stamp(20, 20, 12, Core.Brushes.BuiltIn[0], color, 1, false, false);
                doc.Commit();
            }
            studio.Surface.RestoreViewport((1.7, new Point(65, 42), .18, true));
            var viewport = studio.Surface.CaptureViewport();
            var remote = first.Snapshot();
            PaintDot(remote, 0xff3b7fa0);
            ProjectFile.Save(remote, file, "Phone handoff");
            Tick();
            expect(studio.Doc.Pixel(20, 20) == remote.Pixel(20, 20), "A clean open desktop project receives the phone revision");
            expect(studio.Surface.CaptureViewport() == viewport, "A clean desktop handoff keeps the drawing viewport");
            PaintDot(studio.Doc, 0xffba4361);
            studio.page!.PhoneEditedAt = DateTime.MinValue;
            Tick();
            var saved = ProjectFile.Open(file).Document;
            expect(!studio.page!.Dirty && saved.Pixel(20, 20) == studio.Doc.Pixel(20, 20),
                "Desktop edits autosave to the shared file after pausing");
            PaintDot(studio.Doc, 0xffefd8b1);
            PaintDot(saved, 0xff3d905b);
            ProjectFile.Save(saved, file, "Phone handoff");
            studio.page!.PhoneEditedAt = DateTime.MinValue;
            Tick();
            expect(studio.page!.Path != file && File.Exists(studio.page.Path) && ProjectFile.Open(file).Document.Pixel(20, 20) == saved.Pixel(20, 20),
                "Simultaneous changes create a PC copy and preserve the incoming project");
            studio.AddBlank(64, 64, 0, "Started on desktop", 96, animation: true, shareWithPhone: true);
            studio.page!.PhoneEditedAt = DateTime.MinValue;
            Tick();
            expect(studio.page is { Dirty: false, Path: { } newFile } && AnimationFile.Open(newFile).Title == "Started on desktop",
                "A new shared animation becomes available without a manual save");
        }
        finally
        {
            if (studio != null) { studio.closing = true; studio.Close(); }
            PhoneGallery = originalGallery;
            SynchronizationContext.SetSynchronizationContext(originalContext);
        }
    }
}
