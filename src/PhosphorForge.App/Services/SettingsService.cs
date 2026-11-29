using System.IO;
using System.Text.Json;
using PhosphorForge.Core.Project;

namespace PhosphorForge.App.Services;

/// <summary>Programmeinstellungen (nicht Teil eines Projekts).</summary>
public sealed class AppSettings
{
    public List<string> RecentProjects { get; set; } = [];

    public List<string> FavoritePresets { get; set; } = [];

    /// <summary>Autosave-Abstand in Minuten (0 = aus).</summary>
    public int AutosaveMinutes { get; set; } = 2;

    /// <summary>Pfad zu ffmpeg.exe (leer = automatisch suchen).</summary>
    public string FfmpegPath { get; set; } = string.Empty;

    /// <summary>Sprache der Oberfläche ("de", "en"; leer = wie Windows). Wirkt nach Neustart.</summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>Startbildschirm beim Programmstart zeigen.</summary>
    public bool ShowWelcome { get; set; } = true;

    public WindowLayout Layout { get; set; } = new();

    public DeviceSettings Devices { get; set; } = new();
}

/// <summary>Fenstergröße und Aufteilung (0 = Standard).</summary>
public sealed class WindowLayout
{
    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; }

    public double Height { get; set; }

    public bool Maximized { get; set; }

    public double LeftPanelWidth { get; set; }

    public double RightPanelWidth { get; set; }

    public double TimelineHeight { get; set; }

    public bool TimelineVisible { get; set; } = true;

    /// <summary>„Layout zurücksetzen“ gewählt: beim Beenden nicht überschreiben.</summary>
    public bool ResetPending { get; set; }
}

/// <summary>Zuletzt benutzte Geräte und Bedienzustand.</summary>
public sealed class DeviceSettings
{
    /// <summary>Audio-Ausgabegerät (leer = Standardgerät).</summary>
    public string AudioDeviceId { get; set; } = string.Empty;

    public bool Exclusive { get; set; }

    public int SampleRate { get; set; }

    public int BufferSize { get; set; }

    /// <summary>Name des MIDI-Eingangs (leer = keiner).</summary>
    public string MidiDevice { get; set; } = string.Empty;

    public int MidiChannelIndex { get; set; }

    public int KeyboardOctave { get; set; } = 4;
}

/// <summary>Lädt und speichert <see cref="AppSettings"/> als JSON unter %APPDATA%\PhosphorForge.</summary>
public sealed class SettingsService
{
    public const int MaxRecent = 10;

    private static readonly JsonSerializerOptions Options = ProjectSerializer.CreateOptions(indented: true);
    private readonly string _path;
    private readonly PhosphorForge.Core.Infrastructure.ILog _log;

    public SettingsService(AppPaths paths, PhosphorForge.Core.Infrastructure.ILog log)
    {
        _path = paths.SettingsFile;
        _log = log;
        Current = Load();
    }

    public AppSettings Current { get; }

    public void AddRecent(string path)
    {
        var full = Path.GetFullPath(path);
        Current.RecentProjects.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        Current.RecentProjects.Insert(0, full);
        if (Current.RecentProjects.Count > MaxRecent)
        {
            Current.RecentProjects.RemoveRange(MaxRecent, Current.RecentProjects.Count - MaxRecent);
        }

        Save();
    }

    public void RemoveRecent(string path)
    {
        Current.RecentProjects.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        Save();
    }

    public void Save()
    {
        try
        {
            ProjectSerializer.WriteFileAtomic(_path, JsonSerializer.SerializeToUtf8Bytes(Current, Options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Einstellungen konnten nicht gespeichert werden: {Message}", ex.Message);
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings();
                s.RecentProjects = [.. (s.RecentProjects ?? []).Where(p => !string.IsNullOrWhiteSpace(p))];
                s.FavoritePresets = [.. (s.FavoritePresets ?? []).Where(p => !string.IsNullOrWhiteSpace(p))];
                s.Layout ??= new WindowLayout();
                s.Devices ??= new DeviceSettings();
                s.Language ??= string.Empty;
                s.FfmpegPath ??= string.Empty;
                return s;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Warn("Einstellungen konnten nicht gelesen werden, Standardwerte werden benutzt: {Message}", ex.Message);
        }

        return new AppSettings();
    }
}
