using System.Reflection;

namespace PhosphorForge.Core;

/// <summary>Statische Informationen über die Anwendung (Name, Version).</summary>
public static class AppInfo
{
    public const string Name = "PhosphorForge";

    /// <summary>Produktversion aus Directory.Build.props (ohne Build-Metadaten).</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var info = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info))
        {
            return typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? info[..plus] : info;
    }
}
