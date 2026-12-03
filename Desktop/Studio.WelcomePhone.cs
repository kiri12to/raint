using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Threading;

namespace Raint.Desktop;

internal sealed record PhonePainting(string Path, string Title, DateTime Modified);

public partial class Studio
{
    private readonly DispatcherTimer welcomeSyncTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool readingWelcomePhone;
    private bool welcomePhoneReady;

    private void InitializeWelcomePhone()
    {
        Welcome.PhoneRequested += ShowPhonePairing;
        Welcome.IsVisibleChanged += (_, _) =>
        {
            if (Welcome.IsVisible) welcomeSyncTimer.Start();
            else welcomeSyncTimer.Stop();
        };
        welcomeSyncTimer.Tick += async (_, _) => await RefreshWelcomePhone();
        Closed += (_, _) => welcomeSyncTimer.Stop();
    }

    internal void ResumePhoneSyncOnStartup()
    {
        Loaded += async (_, _) =>
        {
            try
            {
                if (ReadPairingIdentity() == null) return;
                await EnsurePhoneRelay();
                welcomePhoneReady = true;
                await RefreshWelcomePhone();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException or JsonException or
                KeyNotFoundException or FormatException)
            {
                welcomePhoneReady = false;
                await RefreshWelcomePhone();
            }
        };
    }

    private async Task RefreshWelcomePhone()
    {
        if (readingWelcomePhone || closing || !Welcome.IsVisible) return;
        readingWelcomePhone = true;
        try
        {
            var paintings = await Task.Run(() => ScanPhoneGallery(PhoneGallery));
            if (qrRelay is { HasExited: true }) welcomePhoneReady = false;
            if (!closing && Welcome.IsVisible) Welcome.PresentSynced(paintings, welcomePhoneReady);
        }
        finally { readingWelcomePhone = false; }
    }

    internal static PhonePainting[] ScanPhoneGallery(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return Array.Empty<PhonePainting>();
            var result = new List<PhonePainting>();
            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles().Where(f => IsProjectExtension(f.Extension))
                .OrderByDescending(file => file.LastWriteTimeUtc))
            {
                try
                {
                    using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                        FileShare.Read | FileShare.Delete);
                    using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                    bool animation = IsAnimationFile(file.FullName);
                    var entry = zip.GetEntry(animation ? "animation.json" : "manifest.json");
                    if (entry == null || entry.Length > 2_000_000) continue;
                    using var entryStream = entry.Open();
                    using var manifest = JsonDocument.Parse(entryStream);
                    var root = manifest.RootElement;
                    if (!animation && (!root.TryGetProperty("format", out var format) || format.GetString() != "raint")) continue;
                    if (animation && (!root.TryGetProperty("Version", out var version) || !version.TryGetInt32(out int v) || v != 1)) continue;
                    var name = root.TryGetProperty(animation ? "Title" : "title", out var title) && title.ValueKind == JsonValueKind.String
                        ? title.GetString()?.Trim() : null;
                    result.Add(new(file.FullName, string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(file.Name) : name,
                        file.LastWriteTimeUtc));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException
                    or InvalidDataException) { }
            }
            return result.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Array.Empty<PhonePainting>(); }
    }
}
