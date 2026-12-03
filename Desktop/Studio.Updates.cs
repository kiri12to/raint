using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Raint.Desktop;

public partial class Studio
{
    private ReleaseFeed? updateFeed;
    private ReleaseFeed.Update? offeredUpdate;
    private bool checkingForUpdates;

    private void InitializeUpdates()
    {
        updateFeed = ReleaseFeed.Open();
        Welcome.UpdateButton.Click += (_, _) => ShowUpdate();
        if (updateFeed == null) return;
        var startup = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        startup.Tick += async (_, _) => { startup.Stop(); await FindUpdates(false); };
        Loaded += (_, _) => startup.Start();
        Closed += (_, _) => startup.Stop();
    }

    private async void CheckUpdatesFromMenu() => await FindUpdates(true);

    private async Task FindUpdates(bool manual)
    {
        if (updateFeed == null)
        {
            if (manual) Report("This build has no GitHub release feed.");
            return;
        }
        if (checkingForUpdates) return;
        checkingForUpdates = true;
        try
        {
            offeredUpdate = await updateFeed.Check(CancellationToken.None);
            if (closing) return;
            Welcome.UpdateButton.Visibility = offeredUpdate == null ? Visibility.Collapsed : Visibility.Visible;
            if (offeredUpdate != null)
            {
                Welcome.UpdateButton.Content = $"Update {offeredUpdate.Version.ToString(3)} available";
                Report("A Raint update is available under Help.");
                if (manual) ShowUpdate();
            }
            else if (manual) MessageBox.Show(this, $"Raint {ReleaseFeed.Current.ToString(3)} is up to date.",
                "Raint updates", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            if (manual && !closing) Problem("Could not check for updates", ex);
        }
        finally { checkingForUpdates = false; }
    }

    private void ShowUpdate()
    {
        var update = offeredUpdate;
        if (update == null || updateFeed == null || closing || applyingFilter || page?.Doc.InEdit == true) return;
        var dialog = new Window
        {
            Title = "Raint update", Owner = this, Width = 515, Height = 417, MinHeight = 330, MinWidth = 405,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = C("Panel"), Foreground = C("Text")
        };
        if (TryFindResource(typeof(Button)) is Style buttonStyle) dialog.Resources.Add(typeof(Button), buttonStyle);
        var shell = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = shell;
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        if (Icon != null) header.Children.Add(new Image { Source = Icon, Width = 44, Height = 44, Margin = new Thickness(0, 0, 11, 0) });
        var version = new StackPanel();
        version.Children.Add(new TextBlock { Text = $"Raint {update.Version.ToString(3)}", FontSize = 19, FontWeight = FontWeights.SemiBold });
        version.Children.Add(new TextBlock { Text = $"Installed {ReleaseFeed.Current.ToString(3)}  ·  {update.Installer.Size / 1048576d:F1} MB", Foreground = C("Muted") });
        header.Children.Add(version);
        DockPanel.SetDock(header, Dock.Top);
        shell.Children.Add(header);
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var progress = new ProgressBar { Height = 5, Maximum = update.Installer.Size, Foreground = C("Accent") };
        var status = new TextBlock { Foreground = C("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 10) };
        footer.Children.Add(progress);
        footer.Children.Add(status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var later = new Button { Content = "Remind me later", Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 8, 0) };
        var install = new Button { Content = "Download and install", Padding = new Thickness(10, 6, 10, 6),
            Background = C("Selected"), BorderBrush = C("Accent") };
        buttons.Children.Add(later);
        buttons.Children.Add(install);
        footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);
        shell.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new TextBlock
        {
            Text = update.Notes, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 8, 0)
        } });
        var cancelled = new CancellationTokenSource();
        string? downloaded = null;
        dialog.Closed += (_, _) => cancelled.Cancel();
        later.Click += (_, _) => dialog.Close();
        install.Click += async (_, _) =>
        {
            install.IsEnabled = false;
            try
            {
                if (downloaded == null)
                {
                    status.Text = "Downloading the verified release…";
                    downloaded = await updateFeed.Download(update, new Progress<ReleaseFeed.Progress>(p =>
                    {
                        progress.Value = p.Bytes;
                        status.Text = $"{(p.Total - p.Bytes) / 1048576d:F1} MB remaining  ·  {p.BytesPerSecond / 1048576d:F1} MB/s";
                    }), cancelled.Token);
                    if (cancelled.IsCancellationRequested) return;
                    status.Text = "Ready. Raint will ask you to save any open changes.";
                    progress.Value = update.Installer.Size;
                    install.Content = "Restart and update";
                    return;
                }
                if (writingRecovery || applyingFilter || pages.Any(p => p.Doc.InEdit))
                { status.Text = "Finish the active edit or recovery save first."; return; }
                foreach (var item in pages.ToArray())
                    if (item.Dirty && !Save(target: item))
                    { status.Text = "Save your artwork to finish the update."; return; }
                LaunchUpdateAfterExit(downloaded, update.Installer.Hash);
                dialog.Close();
                Close();
            }
            catch (Exception ex)
            {
                if (!cancelled.IsCancellationRequested)
                {
                    status.Text = ex.Message;
                    install.Content = downloaded == null ? "Retry download" : "Retry update";
                }
            }
            finally { install.IsEnabled = true; }
        };
        dialog.ShowDialog();
        cancelled.Dispose();
    }

    private static void LaunchUpdateAfterExit(string installer, string hash)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        string app = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Raint.exe");
        string directory = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        string log = Path.Combine(Path.GetDirectoryName(installer)!, "install.log");
        string powershell = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        string script = "$ErrorActionPreference='Stop';" +
            $"$setup={Quote(installer)};$app={Quote(app)};$where={Quote(directory)};$log={Quote(log)};" +
            $"Wait-Process -Id {Environment.ProcessId} -Timeout 60 -ErrorAction SilentlyContinue;" +
            $"if (Get-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue) {{ exit 1 }};" +
            "try {" +
            $"if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash -ne {Quote(hash)}) {{ throw 'Installer verification failed.' }};" +
            "$args=@('/SILENT','/NORESTART','/NOCLOSEAPPLICATIONS',('/DIR=\"'+$where+'\"'),('/LOG=\"'+$log+'\"'));" +
            "$result=Start-Process -FilePath $setup -ArgumentList $args -Wait -PassThru;" +
            "if($result.ExitCode -ne 0){ throw ('Installer exit code '+$result.ExitCode) }" +
            "} catch { Add-Content -LiteralPath $log -Value $_.Exception.Message;" +
            "Add-Type -AssemblyName PresentationFramework;[void][Windows.MessageBox]::Show(('Raint could not install the update. Reopen Raint and retry.'), 'Raint update') }" +
            " finally { if(Test-Path -LiteralPath $app){ Start-Process -FilePath $app } }";
        var setup = new ProcessStartInfo(powershell) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "-NoProfile", "-WindowStyle", "Hidden", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
            setup.ArgumentList.Add(arg);
        using var process = Process.Start(setup) ?? throw new IOException("Could not start the installer.");
    }
}
