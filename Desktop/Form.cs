using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;

namespace Raint.Desktop;

internal sealed class Form : Window
{
    private readonly StackPanel fields = new() { Margin = new Thickness(18) };
    private Action? accept;
    public Form(Window owner, string title, int width = 365)
    {
        Owner = owner;
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 75);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = (Brush)owner.FindResource("Panel");
        Foreground = (Brush)owner.FindResource("Text");
        FontFamily = owner.FontFamily;
        FontSize = 13;
        var content = new DockPanel();
        Content = content;
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(18, 0, 18, 16) };
        var apply = new Button { Content = "OK", MinWidth = 75, IsDefault = true, Margin = new(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", MinWidth = 75, IsCancel = true };
        Decorate(apply); Decorate(cancel);
        apply.Click += (_, _) =>
        {
            try { accept?.Invoke(); DialogResult = true; }
            catch (ArgumentException ex) { MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
        };
        footer.Children.Add(apply);
        footer.Children.Add(cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);
        content.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private void Decorate(Control c)
    {
        if (Owner.TryFindResource(c.GetType()) is Style style) c.Style = style;
    }

    public void Note(string text)
    {
        fields.Children.Add(new TextBlock { Text = text, Foreground = Foreground, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) });
    }

    private Label Row(string name, Control field)
    {
        Decorate(field);
        var grid = new Grid { Margin = new(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new() { Width = new(145) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var label = new Label { Content = name, Target = field, Foreground = Foreground, VerticalAlignment = VerticalAlignment.Center, Padding = new(0, 0, 5, 0) };
        grid.Children.Add(label);
        Grid.SetColumn(field, 1);
        grid.Children.Add(field);
        fields.Children.Add(grid);
        return label;
    }

    public TextBox Text(string name, string value)
    {
        var input = new TextBox { Text = value, MinHeight = 28 };
        Row(name, input);
        return input;
    }

    public TextBox Numeric(string name, string value, double min, double max, double step = 1) =>
        Numeric(name, value, () => new NumberDrag.Range(min, max, step));

    public TextBox Numeric(string name, string value, Func<NumberDrag.Range> range)
    {
        var input = new TextBox { Text = value, MinHeight = 28 };
        var label = Row(name, input);
        double Read() => double.TryParse(input.Text, out double number) && double.IsFinite(number) ? number : range().Minimum;
        void Write(double number) => input.Text = number.ToString("0.######", CultureInfo.CurrentCulture);
        void Edit() { input.Focus(); input.SelectAll(); }
        bool Start() { Edit(); return true; }
        NumberDrag.Attach(input, range, Read, Write, Edit, Start);
        NumberDrag.Attach(label, range, Read, Write, Edit, Start);
        return input;
    }

    public CheckBox Check(string name, bool value)
    {
        var input = new CheckBox { IsChecked = value };
        Row(name, input);
        return input;
    }

    public ComboBox Choice<T>(string name, IEnumerable<T> values, T selected)
    {
        var input = new ComboBox { ItemsSource = values, SelectedItem = selected };
        if (Owner.TryFindResource(typeof(ComboBoxItem)) is Style style) input.ItemContainerStyle = style;
        Row(name, input);
        return input;
    }

    public bool Run(Action apply)
    {
        accept = apply;
        return ShowDialog() == true;
    }

    public static int Integer(TextBox box, int min, int max)
    {
        if (!int.TryParse(box.Text, out var n) || n < min || n > max) throw new ArgumentException($"Enter a whole number from {min} to {max}.");
        return n;
    }

    public static double Number(TextBox box, double min, double max)
    {
        if (!double.TryParse(box.Text, out var n) || !double.IsFinite(n) || n < min || n > max) throw new ArgumentException($"Enter a number from {min} to {max}.");
        return n;
    }
}
