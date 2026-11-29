using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhosphorForge.App.Services;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Timeline;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.ViewModels;

/// <summary>Ein Eintrag in der Preset-Liste.</summary>
public sealed partial class PresetItemViewModel(PresetInfo info, bool favorite) : ObservableObject
{
    public PresetInfo Info { get; } = info;

    public string Name => Info.Name;

    public string Category => Info.Category;

    public string KindText => Info.Kind == PresetKind.Scene ? L.T("Szene") : L.T("Shape");

    public string Details
    {
        get
        {
            var origin = Info.IsBuiltIn ? L.T("mitgeliefert") : L.T("eigenes");
            var tags = Info.Tags.Count > 0 ? " · " + string.Join(", ", Info.Tags) : string.Empty;
            var desc = string.IsNullOrWhiteSpace(Info.Description) ? string.Empty : "\n" + Info.Description;
            return $"{KindText} · {Info.Category} · {origin}{tags}{desc}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FavoriteGlyph))]
    private bool _isFavorite = favorite;

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";
}

/// <summary>
/// Preset-Browser: mitgelieferte und eigene Presets, Kategorien, Suche, Favoriten.
/// Shape-Presets werden zur Szene hinzugefügt, Szenen-Presets ersetzen Bild und Klang (Noten bleiben).
/// </summary>
public sealed partial class PresetBrowserViewModel : ObservableObject
{
    public static string AllCategories { get; } = L.T("Alle Kategorien");
    public static string Favorites { get; } = L.T("★ Favoriten");

    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly ProjectViewModel _project;
    private readonly SceneViewModel _scene;
    private readonly IUserDialogs _dialogs;
    private readonly ILog _log;
    private List<PresetItemViewModel> _all = [];

    public PresetBrowserViewModel(AppPaths paths, SettingsService settings, ProjectViewModel project, SceneViewModel scene, IUserDialogs dialogs, ILog log)
    {
        _paths = paths;
        _settings = settings;
        _project = project;
        _scene = scene;
        _dialogs = dialogs;
        _log = log;
        Refresh();
    }

    /// <summary>Mitgelieferte Presets liegen neben dem Programm.</summary>
    public static string BuiltInFolder => Path.Combine(AppContext.BaseDirectory, "presets");

    public ObservableCollection<string> Categories { get; } = [];

    public ObservableCollection<PresetItemViewModel> Items { get; } = [];

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _selectedCategory = AllCategories;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(DeleteCommand))]
    private PresetItemViewModel? _selected;

    [ObservableProperty]
    private string _statusText = string.Empty;

    partial void OnSearchTextChanged(string value) => Filter();

    partial void OnSelectedCategoryChanged(string value) => Filter();

    [RelayCommand]
    private void Refresh()
    {
        var favorites = _settings.Current.FavoritePresets.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _all = [.. PresetSerializer.Scan(BuiltInFolder, _paths.UserPresets).Select(p => new PresetItemViewModel(p, favorites.Contains(p.Key)))];
        var keep = SelectedCategory;
        Categories.Clear();
        Categories.Add(AllCategories);
        Categories.Add(Favorites);
        foreach (var c in _all.Select(p => p.Category).Distinct(StringComparer.CurrentCultureIgnoreCase))
        {
            Categories.Add(c);
        }

        SelectedCategory = Categories.Contains(keep) ? keep : AllCategories;
        Filter();
    }

    private void Filter()
    {
        var keep = Selected?.Info.Path;
        Items.Clear();
        foreach (var p in _all)
        {
            var c = SelectedCategory;
            var inCategory = c is null || c == AllCategories
                || (c == Favorites ? p.IsFavorite : string.Equals(p.Category, c, StringComparison.CurrentCultureIgnoreCase));
            if (inCategory && p.Info.Matches(SearchText))
            {
                Items.Add(p);
            }
        }

        Selected = Items.FirstOrDefault(i => i.Info.Path == keep);
        StatusText = _all.Count == 0
            ? L.T("Noch keine Presets vorhanden.")
            : L.F("{0} von {1} Presets", Items.Count, _all.Count);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Apply(PresetItemViewModel? item)
    {
        item ??= Selected;
        if (item is null)
        {
            return;
        }

        var warnings = new List<string>();
        PresetDocument preset;
        try
        {
            preset = PresetSerializer.LoadFile(item.Info.Path, warnings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _log.Warn("Preset {Path} konnte nicht geladen werden: {Message}", item.Info.Path, ex.Message);
            _dialogs.Error(L.F("Das Preset konnte nicht geladen werden:\n{0}", ex.Message), L.T("Preset"));
            return;
        }

        if (preset.Kind == PresetKind.Shape && preset.Shape is { } shape)
        {
            _project.RunUndoable(L.F("Preset „{0}“", item.Name), () => _scene.AddShapeCopy(shape, preset.Name));
            StatusText = L.F("„{0}“ zur Szene hinzugefügt.", item.Name);
        }
        else if (preset.Project is { } doc)
        {
            _project.ApplyScenePreset(doc, item.Name);
            StatusText = L.F("„{0}“ geladen (Strg+Z macht es rückgängig).", item.Name);
        }

        if (warnings.Count > 0)
        {
            _dialogs.Info(L.T("Einige Teile des Presets wurden übersprungen:\n\n• ") + string.Join("\n• ", warnings), L.T("Preset"));
        }
    }

    /// <summary>
    /// Öffnet eine Preset-Datei von außen (Doppelklick im Explorer): wird in die eigenen Presets kopiert,
    /// sofern sie nicht schon in einem Preset-Ordner liegt, und dann angewendet.
    /// </summary>
    public void OpenExternal(string path)
    {
        string target;
        try
        {
            var preset = PresetSerializer.LoadFile(path);
            var full = Path.GetFullPath(path);
            var known = new[] { BuiltInFolder, _paths.UserPresets }
                .Any(folder => full.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (known)
            {
                target = full;
            }
            else
            {
                Directory.CreateDirectory(_paths.UserPresets);
                var name = string.IsNullOrWhiteSpace(preset.Name) ? Path.GetFileNameWithoutExtension(path) : preset.Name;
                target = PresetSerializer.UniqueFileName(_paths.UserPresets, name);
                File.Copy(full, target);
                _log.Info("Preset übernommen: {Source} → {Target}", full, target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            _log.Warn("Preset {Path} konnte nicht geöffnet werden: {Message}", path, ex.Message);
            _dialogs.Error(L.F("Das Preset konnte nicht geladen werden:\n{0}", ex.Message), L.T("Preset"));
            return;
        }

        Refresh();
        SearchText = string.Empty;
        SelectedCategory = AllCategories;
        Selected = Items.FirstOrDefault(i => string.Equals(Path.GetFullPath(i.Info.Path), target, StringComparison.OrdinalIgnoreCase));
        if (Selected is not null)
        {
            Apply(Selected);
        }
    }

    [RelayCommand]
    private void ToggleFavorite(PresetItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        item.IsFavorite = !item.IsFavorite;
        var list = _settings.Current.FavoritePresets;
        list.RemoveAll(k => string.Equals(k, item.Info.Key, StringComparison.OrdinalIgnoreCase));
        if (item.IsFavorite)
        {
            list.Add(item.Info.Key);
        }

        _settings.Save();
        if (SelectedCategory == Favorites)
        {
            Filter();
        }
    }

    [RelayCommand]
    private void SaveShapePreset()
    {
        if (_scene.SelectedShape is not { } shape)
        {
            _dialogs.Info(L.T("Bitte zuerst links eine Shape auswählen."), L.T("Shape als Preset speichern"));
            return;
        }

        if (AskInfo(L.T("Shape als Preset speichern"), shape.Name) is not { } info)
        {
            return;
        }

        var copy = shape.Model.Clone();
        copy.Name = info.Name;
        Write(new PresetDocument { Kind = PresetKind.Shape, Shape = copy }, info);
    }

    [RelayCommand]
    private void SaveScenePreset()
    {
        if (AskInfo(L.T("Szene als Preset speichern"), _scene.SceneName) is not { } info)
        {
            return;
        }

        // Szenen-Presets enthalten Bild und Klang, aber keine Noten/Automation (die gehören zum Projekt).
        var doc = _project.CaptureCopy();
        doc.AudioTrack = null;
        doc.Name = info.Name;
        doc.Timeline = new TimelineModel { Bpm = doc.Timeline.Bpm, BeatsPerBar = doc.Timeline.BeatsPerBar };
        Write(new PresetDocument { Kind = PresetKind.Scene, Project = doc }, info);
    }

    private PresetSaveInfo? AskInfo(string title, string name) =>
        _dialogs.AskPresetInfo(title, name, _all.Select(p => p.Category).Append(L.T("Eigene")).Distinct(StringComparer.CurrentCultureIgnoreCase).Order());

    private void Write(PresetDocument preset, PresetSaveInfo info)
    {
        preset.Name = info.Name;
        preset.Category = info.Category;
        preset.Tags = [.. info.Tags];
        preset.Description = info.Description;
        preset.Author = Environment.UserName;
        try
        {
            Directory.CreateDirectory(_paths.UserPresets);
            var path = PresetSerializer.UniqueFileName(_paths.UserPresets, info.Name);
            PresetSerializer.SaveFile(preset, path);
            _log.Info("Preset gespeichert: {Path}", path);
            Refresh();
            Selected = Items.FirstOrDefault(i => i.Info.Path == path);
            StatusText = L.F("„{0}“ gespeichert.", info.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error(L.F("Das Preset konnte nicht gespeichert werden:\n{0}", ex.Message), L.T("Preset speichern"));
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete(PresetItemViewModel? item)
    {
        item ??= Selected;
        if (item is null || item.Info.IsBuiltIn || !_dialogs.AskYesNo(L.F("Preset „{0}“ löschen?", item.Name), L.T("Preset löschen")))
        {
            return;
        }

        try
        {
            File.Delete(item.Info.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dialogs.Error(L.F("Das Preset konnte nicht gelöscht werden:\n{0}", ex.Message), L.T("Preset löschen"));
            return;
        }

        Refresh();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_paths.UserPresets);
            Process.Start(new ProcessStartInfo { FileName = _paths.UserPresets, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _dialogs.Error(L.F("Der Ordner konnte nicht geöffnet werden:\n{0}", ex.Message), L.T("Presets"));
        }
    }

    private bool HasSelection(PresetItemViewModel? item) => (item ?? Selected) is not null;

    private bool CanDelete(PresetItemViewModel? item) => (item ?? Selected) is { Info.IsBuiltIn: false };
}
