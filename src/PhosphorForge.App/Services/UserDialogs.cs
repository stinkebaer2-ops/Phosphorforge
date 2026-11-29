using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Services;

/// <summary>Angaben beim Speichern eines Presets.</summary>
public sealed record PresetSaveInfo(string Name, string Category, IReadOnlyList<string> Tags, string Description);

/// <summary>Rückfragen und Dateidialoge – als Schnittstelle, damit ViewModels nichts von Fenstern wissen.</summary>
public interface IUserDialogs
{
    string? OpenFile(string title, string filter);

    string? SaveFile(string title, string filter, string defaultName);

    /// <summary>Ja = true, Nein = false, Abbrechen = null.</summary>
    bool? AskYesNoCancel(string message, string title);

    bool AskYesNo(string message, string title);

    void Info(string message, string title);

    void Error(string message, string title);

    PresetSaveInfo? AskPresetInfo(string title, string defaultName, IEnumerable<string> categories);
}

/// <summary>WPF-Umsetzung der Dialoge (Besitzer ist das Hauptfenster).</summary>
public sealed class WpfUserDialogs : IUserDialogs
{
    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsLoaded)
        ?? (Application.Current?.MainWindow is { IsLoaded: true } m ? m : null);

    public string? OpenFile(string title, string filter)
    {
        var d = new OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }

    public string? SaveFile(string title, string filter, string defaultName)
    {
        var d = new SaveFileDialog { Title = title, Filter = filter, FileName = defaultName, AddExtension = true, OverwritePrompt = true };
        return d.ShowDialog(Owner) == true ? d.FileName : null;
    }

    public bool? AskYesNoCancel(string message, string title) =>
        Show(message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    public bool AskYesNo(string message, string title) =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void Info(string message, string title) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void Error(string message, string title) => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public PresetSaveInfo? AskPresetInfo(string title, string defaultName, IEnumerable<string> categories)
    {
        var name = new TextBox { Text = defaultName, Margin = new Thickness(0, 2, 0, 8) };
        var category = new ComboBox { IsEditable = true, ItemsSource = categories.ToList(), Text = L.T("Eigene"), Margin = new Thickness(0, 2, 0, 8) };
        var tags = new TextBox { Margin = new Thickness(0, 2, 0, 8), ToolTip = L.T("Mit Komma trennen") };
        var description = new TextBox { Height = 54, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Margin = new Thickness(0, 2, 0, 10) };
        var ok = new Button { Content = L.T("Speichern"), IsDefault = true, Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = L.T("Abbrechen"), IsCancel = true, Padding = new Thickness(14, 3, 14, 3) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };

        static TextBlock Label(string text) => new() { Text = text };
        var panel = new StackPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                Label(L.T("Name")), name, Label(L.T("Kategorie")), category, Label(L.T("Schlagwörter (mit Komma getrennt)")), tags,
                Label(L.T("Beschreibung")), description, buttons,
            },
        };

        var window = new Window
        {
            Title = title,
            Content = panel,
            Width = 360,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Owner = Owner,
        };
        if (Application.Current?.TryFindResource("BackgroundBrush") is System.Windows.Media.Brush bg)
        {
            window.Background = bg;
        }

        if (Application.Current?.TryFindResource("TextBrush") is System.Windows.Media.Brush fg)
        {
            window.Foreground = fg;
        }

        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                name.Focus();
                return;
            }

            window.DialogResult = true;
        };
        window.Loaded += (_, _) =>
        {
            name.Focus();
            name.SelectAll();
        };

        if (window.ShowDialog() != true)
        {
            return null;
        }

        return new PresetSaveInfo(
            name.Text.Trim(),
            string.IsNullOrWhiteSpace(category.Text) ? L.T("Eigene") : category.Text.Trim(),
            [.. tags.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            description.Text.Trim());
    }

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } o ? MessageBox.Show(o, message, title, buttons, image) : MessageBox.Show(message, title, buttons, image);
}
