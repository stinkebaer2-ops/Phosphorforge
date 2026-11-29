using System.IO;
using System.Windows;
using PhosphorForge.App.Services;
using PhosphorForge.Core;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Views;

/// <summary>Startbildschirm: neues Projekt, öffnen, zuletzt geöffnet, Demo-Projekte.</summary>
public partial class WelcomeWindow : Window
{
    private readonly SettingsService _settings;

    public WelcomeWindow(SettingsService settings)
    {
        InitializeComponent();
        _settings = settings;
        Subtitle.Text = L.F("Studio für Oszilloskop-Musik · Version {0}", AppInfo.Version);
        ShowOnStart.IsChecked = settings.Current.ShowWelcome;

        var demos = DemoProjects().ToList();
        DemoList.ItemsSource = demos;
        DemoHeader.Visibility = demos.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var recent = settings.Current.RecentProjects.Where(File.Exists)
            .Select(p => new FileEntry(p, Path.GetFileNameWithoutExtension(p), Path.GetDirectoryName(p) ?? string.Empty)).ToList();
        RecentList.ItemsSource = recent;
        RecentHeader.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = recent.Count == 0 && demos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Gewählte Aktion, wird nach dem Schließen vom Hauptfenster ausgeführt.</summary>
    public WelcomeChoice Choice { get; private set; }

    /// <summary>Datei zu <see cref="WelcomeChoice.Recent"/> bzw. <see cref="WelcomeChoice.Demo"/>.</summary>
    public string? ChosenPath { get; private set; }

    /// <summary>Mitgelieferte Demo-Projekte (Ordner „demos“ neben dem Programm).</summary>
    public static IEnumerable<FileEntry> DemoProjects()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "demos");
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(folder, "*.pfproj").Order(StringComparer.CurrentCultureIgnoreCase)
            .Select(p => new FileEntry(p, L.T(Path.GetFileNameWithoutExtension(p)), folder));
    }

    protected override void OnClosed(EventArgs e)
    {
        if (ShowOnStart.IsChecked != _settings.Current.ShowWelcome)
        {
            _settings.Current.ShowWelcome = ShowOnStart.IsChecked == true;
            _settings.Save();
        }

        base.OnClosed(e);
    }

    private void OnNewClick(object sender, RoutedEventArgs e) => Close();

    private void OnOpenClick(object sender, RoutedEventArgs e) => Choose(WelcomeChoice.Open, null);

    private void OnShortcutsClick(object sender, RoutedEventArgs e) => Choose(WelcomeChoice.Shortcuts, null);

    private void OnRecentClick(object sender, RoutedEventArgs e) => Choose(WelcomeChoice.Recent, (sender as FrameworkElement)?.Tag as string);

    private void OnDemoClick(object sender, RoutedEventArgs e) => Choose(WelcomeChoice.Demo, (sender as FrameworkElement)?.Tag as string);

    private void Choose(WelcomeChoice choice, string? path)
    {
        Choice = choice;
        ChosenPath = path;
        Close();
    }

    /// <summary>Eintrag einer Dateiliste.</summary>
    public sealed record FileEntry(string Path, string Name, string Folder);
}

/// <summary>Auswahl im Startbildschirm.</summary>
public enum WelcomeChoice
{
    New,
    Open,
    Recent,
    Demo,
    Shortcuts,
}
