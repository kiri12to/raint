using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Raint.Desktop;

public partial class WelcomePage : UserControl
{
    internal const string SignatureFontFamily = "Symphonie Calligraphy DEMO";
    public event Action? NewRequested;
    public event Action? NewAnimationRequested;
    public event Action? OpenRequested;
    public event Action? ResumeRequested;
    public event Action<string>? RecentRequested;
    internal Func<FrameworkElement, string, string, ContextMenu>? ProjectMenu { get; set; }
    public event Action? PhoneRequested;
    private PhonePainting[] synced = Array.Empty<PhonePainting>();

    public WelcomePage()
    {
        InitializeComponent();
        var signatureFont = Fonts.SystemFontFamilies.FirstOrDefault(IsSignatureFont) ??
            FindSignatureFont(Path.Combine(Preferences.DirectoryPath, "Fonts"));
        if (signatureFont != null) WelcomeSignature.FontFamily = signatureFont;
        string personalArtwork = Path.Combine(Preferences.DirectoryPath, "Welcome.png");
        try
        {
            if (File.Exists(personalArtwork))
            {
                using var stream = File.OpenRead(personalArtwork);
                WelcomeArtwork.Source = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException)
        {
            // A missing or damaged local image should never prevent opening Raint.
        }
        NewButton.Click += (_, _) => NewRequested?.Invoke();
        AnimationButton.Click += (_, _) => NewAnimationRequested?.Invoke();
        OpenButton.Click += (_, _) => OpenRequested?.Invoke();
        ResumeButton.Click += (_, _) => ResumeRequested?.Invoke();
        PhoneButton.Click += (_, _) => PhoneRequested?.Invoke();
    }

    private static bool IsSignatureFont(FontFamily font) => font.FamilyNames.Values.Any(name =>
        name.Equals(SignatureFontFamily, StringComparison.OrdinalIgnoreCase));

    internal static FontFamily? FindSignatureFont(string directory)
    {
        string path = Path.Combine(directory, "SymphonieCalligraphyDEMO-Regular.otf");
        if (!File.Exists(path)) return null;
        try { return Fonts.GetFontFamilies(path).FirstOrDefault(IsSignatureFont); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return null; }
    }

    internal void Present(IEnumerable<string> recent, bool canResume)
    {
        ResumeButton.Visibility = canResume ? Visibility.Visible : Visibility.Collapsed;
        RecentItems.Children.Clear();
        foreach (string path in recent.Where(File.Exists).Take(9))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            var title = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis };
            var details = new TextBlock { Text = Path.GetDirectoryName(path), TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource("Muted"), FontSize = 11, Margin = new(0, 2, 0, 0) };
            var detailsStack = new StackPanel { Children = { title, details } };
            var content = new DockPanel();
            var icon = Icons.Get("File", (Brush)FindResource("Muted"), 16);
            icon.Margin = new(0, 0, 9, 0);
            content.Children.Add(icon);
            content.Children.Add(detailsStack);
            var button = new Button
            {
                Content = content, ToolTip = path, Height = 47,
                Margin = new(0, 0, 0, 4), Padding = new(8, 0, 7, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent
            };
            AutomationProperties.SetName(button, "Open " + name);
            button.ContextMenu = ProjectMenu?.Invoke(button, path, name);
            button.Click += (_, _) => RecentRequested?.Invoke(path);
            RecentItems.Children.Add(button);
        }
        RecentLabel.Visibility = RecentItems.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void PresentSynced(PhonePainting[] paintings, bool ready)
    {
        PhoneStatus.Text = paintings.Length > 0
            ? (ready ? "Available on this PC" : "Saved on this PC · Phone sync is off")
            : ready ? "Send a painting from Raint Studio on your phone to see it here."
                : "Open Phone sync to receive paintings.";
        if (paintings.SequenceEqual(synced)) return;
        synced = paintings;
        SyncedItems.Children.Clear();
        foreach (var item in paintings)
        {
            var label = new TextBlock { Text = item.Title, TextTrimming = TextTrimming.CharacterEllipsis };
            var row = new DockPanel();
            var icon = Icons.Get("File", (Brush)FindResource("Muted"), 15);
            icon.Margin = new(0, 0, 9, 0);
            row.Children.Add(icon);
            row.Children.Add(label);
            var button = new Button
            {
                Content = row, ToolTip = item.Title, Height = 33, Margin = new(0, 0, 0, 4), Padding = new(8, 0, 7, 0),
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent
            };
            AutomationProperties.SetName(button, "Open synced painting " + item.Title);
            button.ContextMenu = ProjectMenu?.Invoke(button, item.Path, item.Title);
            button.Click += (_, _) => RecentRequested?.Invoke(item.Path);
            SyncedItems.Children.Add(button);
        }
    }

    internal void FocusStart() => NewButton.Focus();
}
