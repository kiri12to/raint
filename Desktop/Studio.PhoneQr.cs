using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Net.Codecrete.QrCodeGenerator;

namespace Raint.Desktop;

public partial class Studio
{
    private const int PairingPort = 41718;
    private Process? qrRelay;
    private bool loadingPhoneQr;
    private bool qrRelayCleanupRegistered;
    private Task<PairingIdentity>? relayStarting;
    private sealed record PairingIdentity(string Pin, string Token)
    {
        internal string Code(string address) => $"raint1|{address}|{PairingPort}|{Pin}|{Token}";
    }
    private sealed record PairingAddress(string Name, string Address)
    {
        public override string ToString() => $"{Name} · {Address}";
    }
    private static PairingAddress[] PhoneAddresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not
            (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
        .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
        .ThenBy(n => n.Description.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
        .SelectMany(n => n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => new PairingAddress(n.Name, a.Address.ToString())))
        .Where(n => !n.Address.StartsWith("169.254.", StringComparison.Ordinal))
        .DistinctBy(n => n.Address).ToArray();

    private static PairingIdentity? ReadPairingIdentity()
    {
        string file = Path.Combine(Path.GetDirectoryName(PhoneGallery)!, "pairing.json");
        if (!File.Exists(file)) return null;
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        var data = document.RootElement;
        var token = data.GetProperty("Token").GetString() ?? "";
        if (token.Length != 64 || !token.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid Phone Sync identity.");
        string pem = System.Text.Encoding.ASCII.GetString(data.GetProperty("Cert").GetBytesFromBase64());
        using var certificate = X509Certificate2.CreateFromPem(pem);
        return new(certificate.GetCertHashString(HashAlgorithmName.SHA256).ToLowerInvariant(), token.ToLowerInvariant());
    }

    private static async Task<bool> RelayResponds(PairingIdentity identity)
    {
        byte[] pin = Convert.FromHexString(identity.Pin);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false };
        handler.ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
            certificate != null && CryptographicOperations.FixedTimeEquals(certificate.GetCertHash(HashAlgorithmName.SHA256), pin);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(650) };
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://127.0.0.1:{PairingPort}/v1/projects");
        request.Headers.Authorization = new("Bearer", identity.Token);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException) { return false; }
        catch (OperationCanceledException) { return false; }
    }

    private Task<PairingIdentity> EnsurePhoneRelay()
    {
        if (relayStarting is { IsCompleted: false }) return relayStarting;
        relayStarting = StartPhoneRelay();
        return relayStarting;
    }

    private async Task<PairingIdentity> StartPhoneRelay()
    {
        var identity = ReadPairingIdentity();
        if (identity != null && await RelayResponds(identity)) return identity;
        var executable = Path.Combine(AppContext.BaseDirectory, "Raint Phone Sync.exe");
        string state = Path.Combine(Path.GetDirectoryName(PhoneGallery)!, ".instance-" + Guid.NewGuid().ToString("N"));
        var settings = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        settings.ArgumentList.Add("-pair-file");
        settings.ArgumentList.Add(state);
        qrRelay?.Dispose();
        qrRelay = Process.Start(settings) ?? throw new IOException("Could not start Phone Sync.");
        if (!qrRelayCleanupRegistered)
        {
            qrRelayCleanupRegistered = true;
            Closed += (_, _) =>
            {
                try { if (qrRelay is { HasExited: false }) qrRelay.Kill(); }
                catch (InvalidOperationException) { }
                finally { qrRelay?.Dispose(); }
            };
        }
        try
        {
            for (int i = 0; i < 18; i++)
            {
                identity = ReadPairingIdentity();
                if (identity != null && await RelayResponds(identity)) return identity;
                if (qrRelay.HasExited) break;
                await Task.Delay(130);
            }
            throw new IOException("Phone Sync did not start. Close any old Phone Sync window, then try again.");
        }
        finally { if (File.Exists(state)) File.Delete(state); }
    }

    internal static BitmapSource PairingBitmap(string payload)
    {
        var code = QrCode.EncodeText(payload, QrCode.Ecc.Medium);
        const int padding = 4, scale = 6;
        int side = (code.Size + 2 * padding) * scale;
        byte[] data = Enumerable.Repeat((byte)255, side * side).ToArray();
        for (int y = 0; y < code.Size; y++)
        for (int x = 0; x < code.Size; x++)
        {
            if (!code.GetModule(x, y)) continue;
            int start = (y + padding) * scale * side + (x + padding) * scale;
            for (int row = 0; row < scale; row++) Array.Clear(data, start + row * side, scale);
        }
        var bitmap = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, data, side);
        bitmap.Freeze();
        return bitmap;
    }

    private async void ShowPhonePairing()
    {
        if (loadingPhoneQr) return;
        loadingPhoneQr = true;
        try
        {
            var addresses = PhoneAddresses();
            if (addresses.Length == 0) throw new IOException("Connect this PC to a network your phone can reach.");
            var identity = await EnsurePhoneRelay();
            if (closing) return;
            welcomePhoneReady = true;
            await RefreshWelcomePhone();
            var dialog = new Window
            {
                Owner = this, Title = "Pair phone", Width = 448, Height = 535, MinHeight = 450,
                MinWidth = 390, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = C("Panel"), Foreground = C("Text"), FontSize = 13
            };
            foreach (Type type in new[] { typeof(Button), typeof(ComboBox), typeof(ComboBoxItem) })
                if (TryFindResource(type) is Style style) dialog.Resources.Add(type, style);
            var layout = new DockPanel { Margin = new Thickness(16) };
            dialog.Content = layout;
            var header = new StackPanel();
            DockPanel.SetDock(header, Dock.Top);
            layout.Children.Add(header);
            header.Children.Add(new TextBlock
            {
                Text = "On Android, open Raint Studio → Gallery → Phone sync → Scan PC code.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 9)
            });
            var network = new ComboBox { ItemsSource = addresses, SelectedIndex = 0 };
            System.Windows.Automation.AutomationProperties.SetName(network, "PC network");
            header.Children.Add(network);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(buttons, Dock.Bottom);
            layout.Children.Add(buttons);
            var copy = new Button { Content = "Copy code", Margin = new Thickness(0, 8, 9, 0) };
            var done = new Button { Content = "Done", IsCancel = true, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(copy);
            buttons.Children.Add(done);
            string Payload() => identity.Code(((PairingAddress)network.SelectedItem).Address);
            var picture = new Image { Source = PairingBitmap(Payload()), Margin = new Thickness(0, 12, 0, 0),
                Stretch = Stretch.Uniform, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            network.SelectionChanged += (_, _) => picture.Source = PairingBitmap(Payload());
            copy.Click += (_, _) => { Clipboard.SetText(Payload()); copy.Content = "Copied"; };
            done.Click += (_, _) => dialog.Close();
            layout.Children.Add(picture);
            dialog.ShowDialog();
        }
        catch (Exception ex) { Problem("Could not show the pairing QR", ex); }
        finally { loadingPhoneQr = false; }
    }
}
