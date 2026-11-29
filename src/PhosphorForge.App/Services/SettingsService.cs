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
