using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

static object Asset(string folder, string name)
{
    string path = Path.Combine(folder, name);
    using var bytes = File.OpenRead(path);
    return new { file = name, size = bytes.Length, sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() };
}
static string Password()
{
    string value = Environment.GetEnvironmentVariable("RAINT_RELEASE_KEY_PASSWORD") ?? "";
    return value.Length >= 16 ? value : throw new InvalidOperationException("Set RAINT_RELEASE_KEY_PASSWORD to a strong secret of at least 16 characters.");
}
static void WriteNew(string path, string text)
{
    using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    using var writer = new StreamWriter(file);
    writer.Write(text);
}
using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var config = new JsonSerializerOptions { WriteIndented = true };
if (args.Length == 3 && args[0] == "create-key")
{
    WriteNew(args[1], key.ExportEncryptedPkcs8PrivateKeyPem(Password(),
        new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 300_000)));
    WriteNew(args[2], Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
}
else if (args.Length == 4 && args[0] == "config")
{
    if (args[1].Length != 0 && !Regex.IsMatch(args[1], @"\A[A-Za-z0-9-]{1,39}/[A-Za-z0-9_.-]{1,100}\z"))
        throw new ArgumentException("Use the public GitHub release repository in owner/name format.");
    string publicKey = File.ReadAllText(args[2]).Trim();
    key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
    if (key.KeySize != 256) throw new InvalidDataException("The release public key must be P-256.");
    File.WriteAllText(args[3], JsonSerializer.Serialize(new { repository = args[1], publicKey }, config));
}
else if (args.Length == 6 && args[0] == "release")
{
    string folder = args[2], version = args[3];
    if (!Regex.IsMatch(version, @"\A(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\.(0|[1-9]\d{0,3})\z") ||
        !int.TryParse(args[4], out int androidCode) || androidCode < 4)
        throw new ArgumentException("Use a stable three-part version and an increasing Android version code.");
    string notes = File.ReadAllText(args[5]).Trim();
    if (notes.Length > 18_000) throw new ArgumentException("Release notes cannot exceed 18,000 characters.");
    key.ImportFromEncryptedPem(File.ReadAllText(args[1]), Password());
    if (key.KeySize != 256) throw new InvalidDataException("The release key must be P-256.");
    var windows = Asset(folder, "Raint-Setup.exe");
    var android = Asset(folder, "Raint-Android.apk");
    var metadata = JsonSerializer.SerializeToUtf8Bytes(new
    {
        schema = 1, channel = "stable", version, androidVersionCode = androidCode, notes, windows, android
    }, config);
    byte[] signature = key.SignData(metadata, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    if (!key.VerifyData(metadata, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
        throw new CryptographicException("The generated signature failed verification.");
    File.WriteAllBytes(Path.Combine(folder, "raint-update.json"), metadata);
    File.WriteAllText(Path.Combine(folder, "raint-update.sig"), Convert.ToBase64String(signature));
    var names = new[] { "Raint-Setup.exe", "Raint-Android.apk", "raint-update.json", "raint-update.sig" };
    File.WriteAllLines(Path.Combine(folder, "SHA256SUMS.txt"), names.Select(name =>
    {
        using var bytes = File.OpenRead(Path.Combine(folder, name));
        return $"{Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()}  {name}";
    }));
}
else if (args.Length == 3 && args[0] == "verify")
{
    key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(File.ReadAllText(args[1]).Trim()), out _);
    string folder = args[2];
    byte[] metadata = File.ReadAllBytes(Path.Combine(folder, "raint-update.json"));
    byte[] signature = Convert.FromBase64String(File.ReadAllText(Path.Combine(folder, "raint-update.sig")));
    if (!key.VerifyData(metadata, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
        throw new CryptographicException("The manifest signature failed.");
    using var json = JsonDocument.Parse(metadata);
    foreach (string platform in new[] { "windows", "android" })
    {
        JsonElement asset = json.RootElement.GetProperty(platform);
        string file = platform == "windows" ? "Raint-Setup.exe" : "Raint-Android.apk";
        if (asset.GetProperty("file").GetString() != file) throw new InvalidDataException("Unexpected release asset.");
        using var bytes = File.OpenRead(Path.Combine(folder, file));
        if (bytes.Length != asset.GetProperty("size").GetInt64() ||
            !Convert.ToHexString(SHA256.HashData(bytes)).Equals(asset.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The release asset did not match the manifest.");
    }
    Console.WriteLine("Release signature and both asset hashes verified.");
}
else throw new ArgumentException("Use create-key, config, release, or verify.");
