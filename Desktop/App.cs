using System.Windows;
using System.Windows.Media;

namespace Raint.Desktop;

public sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--smoke")
        {
            DesktopChecks.Run(args[1]);
            return;
        }
        if (args.Length == 3 && args[0] == "--verify-phone-qr")
        {
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(Studio.PairingBitmap(args[2])));
            using var output = System.IO.File.Create(args[1]);
            encoder.Save(output);
            return;
        }
        var app = new App();
        RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.Default;
        var studio = new Studio();
        studio.ResumePhoneSyncOnStartup();
        if (args.Length > 0) studio.LoadOnStart(args[0]);
        app.Run(studio);
    }
}
