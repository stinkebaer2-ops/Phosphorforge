using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Views;

/// <summary>Programmeinstellungen: Sprache, Autosave, ffmpeg, Startbildschirm.</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly ProjectViewModel _project;
    private readonly ExportViewModel _export;
    private readonly AppPaths _paths;

    public SettingsWindow(SettingsService settings, ProjectViewModel project, ExportViewModel export, AppPaths paths)
    {
        InitializeComponent();
        _settings = settings;
        _project = project;
        _export = export;
        _paths = paths;

        LanguageBox.ItemsSource = new[] { new LanguageOption(string.Empty, L.T("Wie Windows")) }
            .Concat(L.Languages.Select(x => new LanguageOption(x.Code, x.Name))).ToList();
        LanguageBox.SelectedValue = settings.Current.Language;
        AutosaveBox.ItemsSource = new[] { 0, 1, 2, 5, 10 }
            .Select(m => new AutosaveOption(m, m == 0 ? L.T("Aus") : L.F("Alle {0} Minuten", m))).ToList();
        AutosaveBox.SelectedValue = settings.Current.AutosaveMinutes is 0 or 1 or 2 or 5 or 10 ? settings.Current.AutosaveMinutes : 2;
        FfmpegBox.Text = export.FfmpegPath;
        WelcomeBox.IsChecked = settings.Current.ShowWelcome;
    }

    /// <summary>true, wenn eine neue Sprache gewählt wurde (Neustart nötig).</summary>
    public bool LanguageChanged { get; private set; }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("ffmpeg.exe auswählen"),
            Filter = L.T("ffmpeg (ffmpeg.exe)|ffmpeg.exe|Programme (*.exe)|*.exe"),
        };
        if (dialog.ShowDialog(this) == true)
        {
            FfmpegBox.Text = dialog.FileName;
        }
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = _paths.Root, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or Win32Exception)
        {
            MessageBox.Show(this, L.F("Der Ordner konnte nicht geöffnet werden:\n{0}", ex.Message), L.T("Einstellungen"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnResetLayoutClick(object sender, RoutedEventArgs e)
    {
        _settings.Current.Layout = new WindowLayout { ResetPending = true };
        _settings.Save();
        MessageBox.Show(this, L.T("Das Layout wird beim nächsten Start zurückgesetzt."), L.T("Einstellungen"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        var language = LanguageBox.SelectedValue as string ?? string.Empty;
        LanguageChanged = !string.Equals(language, _settings.Current.Language, StringComparison.OrdinalIgnoreCase);
        _settings.Current.Language = language;
        _settings.Current.ShowWelcome = WelcomeBox.IsChecked == true;
        _settings.Save();
        _project.SetAutosaveMinutes(AutosaveBox.SelectedValue is int m ? m : 2);
        _export.FfmpegPath = FfmpegBox.Text.Trim();
        DialogResult = true;
    }

    private sealed record LanguageOption(string Code, string Name);

    private sealed record AutosaveOption(int Minutes, string Name);
}
