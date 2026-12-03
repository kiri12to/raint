using System.Security.Cryptography;
using System.Text;
using Raint.Desktop;

const string hash = "65ae3f98e2a191daf31b6b51eb54f00a18bbb87bca3122929253b987790a4e56";
using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
byte[] publicKey = signingKey.ExportSubjectPublicKeyInfo();
byte[] Manifest(string version, string channel = "stable", string installer = "Raint-Setup.exe") =>
    Encoding.UTF8.GetBytes($$"""
    {"schema":1,"channel":"{{channel}}","version":"{{version}}","notes":"A test release", "windows":{"file":"{{installer}}","size":100,"sha256":"{{hash}}"} }
    """);
byte[] Sign(byte[] manifest) => signingKey.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
static void Reject<T>(Action run) where T : Exception
{
    try { run(); }
    catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}
byte[] valid = Manifest("1.1.0");
var update = ReleaseFeed.ReadSigned(valid, Sign(valid), publicKey);
if (update.Version <= ReleaseFeed.Current || update.Installer.Hash != hash) throw new InvalidOperationException("Valid release was rejected.");
Reject<CryptographicException>(() => ReleaseFeed.ReadSigned(Manifest("2.0.0"), Sign(valid), publicKey));
using var foreign = ECDsa.Create(ECCurve.NamedCurves.nistP256);
Reject<CryptographicException>(() => ReleaseFeed.ReadSigned(valid, Sign(valid), foreign.ExportSubjectPublicKeyInfo()));
foreach (byte[] bad in new[] { Manifest("1.1.0-alpha"), Manifest("1.1.0", "beta"), Manifest("1.1.0", installer: "../Raint-Setup.exe") })
    Reject<InvalidDataException>(() => ReleaseFeed.ReadSigned(bad, Sign(bad), publicKey));
byte[] old = Manifest("0.5.0");
if (ReleaseFeed.ReadSigned(old, Sign(old), publicKey).Version >= ReleaseFeed.Current) throw new InvalidOperationException("Version comparison failed.");
Console.WriteLine("PASS Desktop feed accepts a signed stable release and rejects tampering, a foreign key, an unsafe filename, and pre-releases.");

namespace Raint.Desktop
{
    internal static class Preferences
    {
        internal static string DirectoryPath => Path.GetTempPath();
    }
}
