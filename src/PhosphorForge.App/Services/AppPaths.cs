using System.IO;
using PhosphorForge.Core;

namespace PhosphorForge.App.Services;

/// <summary>Ablageorte der Anwendung unter %APPDATA%\PhosphorForge.</summary>
public sealed class AppPaths
{
    public AppPaths()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppInfo.Name))
    {
    }

    public AppPaths(string root)
    {
        Root = root;
        Logs = Path.Combine(root, "logs");
        Autosave = Path.Combine(root, "autosave");
        UserPresets = Path.Combine(root, "presets");
        SettingsFile = Path.Combine(root, "settings.json");
    }

    public string Root { get; }
    public string Logs { get; }
    public string Autosave { get; }
    public string UserPresets { get; }
    public string SettingsFile { get; }

    /// <summary>Legt alle Verzeichnisse an (idempotent).</summary>
    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Autosave);
        Directory.CreateDirectory(UserPresets);
    }
}
