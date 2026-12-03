using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Raint.Desktop;

internal sealed class ReleaseFeed
{
    internal sealed record Update(Version Version, string Notes, Asset Installer);
    internal sealed record Asset(string File, long Size, string Hash);
    internal sealed record Progress(long Bytes, long Total, double BytesPerSecond);
    private static readonly Regex Repo = new(@"\A[A-Za-z0-9-]{1,39}/[A-Za-z0-9_.-]{1,100}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Versions = new(@"\A(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\z", RegexOptions.CultureInvariant);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = Timeout.InfiniteTimeSpan };
    internal static Version Current { get; } = typeof(ReleaseFeed).Assembly.GetName().Version is { } v
        ? new(v.Major, v.Minor, v.Build) : new(1, 0, 0);
    private readonly string repository;
    private readonly byte[] key;
    private ReleaseFeed(string repository, byte[] key) { this.repository = repository; this.key = key; }
    internal static ReleaseFeed? Open()
    {
        using var resource = typeof(ReleaseFeed).Assembly.GetManifestResourceStream("Raint.Distribution.json");
        if (resource == null) return null;
        using var json = JsonDocument.Parse(resource);
        string location = json.RootElement.GetProperty("repository").GetString() ?? "";
        return Repo.IsMatch(location) ? new(location, Convert.FromBase64String(json.RootElement.GetProperty("publicKey").GetString()!)) : null;
    }
    private Uri Link(string route) => new($"https://github.com/{repository}/releases/{route}");
    internal static Update ReadSigned(byte[] data, byte[] signature, byte[] key)
    {
        using var publicKey = ECDsa.Create();
        publicKey.ImportSubjectPublicKeyInfo(key, out int used);
        if (used != key.Length || publicKey.KeySize != 256 ||
            !publicKey.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException("The release signature could not be verified.");
        using var json = JsonDocument.Parse(data);
        var root = json.RootElement;
        string version = root.GetProperty("version").GetString() ?? "";
        if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("channel").GetString() != "stable" ||
            !Versions.IsMatch(version)) throw new InvalidDataException("The update is not a supported stable release.");
        var asset = root.GetProperty("windows");
        string name = asset.GetProperty("file").GetString() ?? "";
        string hash = asset.GetProperty("sha256").GetString() ?? "";
        long size = asset.GetProperty("size").GetInt64();
        string notes = root.GetProperty("notes").GetString() ?? "";
        if (name != "Raint-Setup.exe" || size is < 1 or > 314_572_800 || hash.Length != 64 ||
            !hash.All(Uri.IsHexDigit) || notes.Length > 18_000)
            throw new InvalidDataException("The signed Windows update contains invalid metadata.");
        return new(Version.Parse(version), notes, new(name, size, hash));
    }
    internal async Task<Update?> Check(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(14));
        byte[] data = await ReadSmall(Link("latest/download/raint-update.json"), 65_536, timeout.Token);
        string text = System.Text.Encoding.ASCII.GetString(await ReadSmall(Link("latest/download/raint-update.sig"), 256, timeout.Token));
        var update = ReadSigned(data, Convert.FromBase64String(text), key);
        return update.Version > Current ? update : null;
    }
    private static async Task<byte[]> ReadSmall(Uri uri, int limit, CancellationToken token)
    {
        using var response = await Get(uri, null, token);
        response.EnsureSuccessStatusCode();
        await using var source = await response.Content.ReadAsStreamAsync(token);
        using var result = new MemoryStream();
        byte[] buffer = new byte[4096];
        for (int n; (n = await source.ReadAsync(buffer, token)) != 0;)
        {
            if (result.Length + n > limit) throw new InvalidDataException("The update metadata is too large.");
            result.Write(buffer, 0, n);
        }
        return result.ToArray();
    }
    private static async Task<HttpResponseMessage> Get(Uri uri, long? start, CancellationToken token)
    {
        for (int redirects = 0; redirects < 6; redirects++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com"))
                throw new InvalidDataException("GitHub directed the update outside the approved download service.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Raint");
            if (start > 0) request.Headers.Range = new RangeHeaderValue(start, null);
            using var headersTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            headersTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headersTimeout.Token);
            int code = (int)response.StatusCode;
            if (code is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
                uri = response.Headers.Location is { } target
                    ? new Uri(uri, target) : throw new InvalidDataException("The download redirect is incomplete.");
        }
        throw new InvalidDataException("Too many redirects while contacting GitHub.");
    }
    internal async Task<string> Download(Update update, IProgress<Progress> progress, CancellationToken cancellation)
    {
        if (update.Version <= Current) throw new InvalidDataException("Raint cannot install an older version.");
        var asset = update.Installer;
        string folder = Path.Combine(Preferences.DirectoryPath, "Updates", update.Version.ToString(3) + "-" + asset.Hash[..16]);
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, asset.File), partial = file + ".partial";
        if (File.Exists(file) && await Verify(file, asset, cancellation)) return file;
        long offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (offset > asset.Size) { File.Delete(partial); offset = 0; }
        if (offset != asset.Size)
        {
            using var response = await Get(Link($"download/v{update.Version.ToString(3)}/{asset.File}"), offset, cancellation);
            response.EnsureSuccessStatusCode();
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                if (range?.From != offset || range?.Length != asset.Size)
                    throw new InvalidDataException("The server returned an unexpected part of the installer.");
            }
            else offset = 0;
            var timer = Stopwatch.StartNew();
            await using var source = await response.Content.ReadAsStreamAsync(cancellation);
            await using var output = new FileStream(partial, offset == 0 ? FileMode.Create : FileMode.Append,
                FileAccess.Write, FileShare.None, 80 * 1024, FileOptions.Asynchronous);
            long count = offset, previous = -1;
            byte[] buffer = new byte[80 * 1024];
            while (true)
            {
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(24));
                int n = await source.ReadAsync(buffer, readTimeout.Token);
                if (n == 0) break;
                count += n;
                if (count > asset.Size) throw new InvalidDataException("The installer is larger than the signed size.");
                await output.WriteAsync(buffer.AsMemory(0, n), cancellation);
                long now = timer.ElapsedMilliseconds;
                if (previous < 0 || now - previous >= 150 || count == asset.Size)
                {
                    progress.Report(new(count, asset.Size, (count - offset) / Math.Max(.1, timer.Elapsed.TotalSeconds)));
                    previous = now;
                }
            }
            await output.FlushAsync(cancellation);
            if (count != asset.Size) throw new IOException("The download was interrupted. Try again to resume.");
        }
        if (!await Verify(partial, asset, cancellation))
        {
            File.Delete(partial);
            throw new CryptographicException("The installer did not match the signed release. Download it again.");
        }
        File.Move(partial, file, true);
        return file;
    }
    private static async Task<bool> Verify(string path, Asset asset, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        return file.Length == asset.Size &&
            CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(file, token), Convert.FromHexString(asset.Hash));
    }
}
