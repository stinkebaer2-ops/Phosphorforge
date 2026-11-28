using System.IO;
using Serilog;
using Serilog.Events;

namespace PhosphorForge.App.Services;

/// <summary>Konfiguriert Serilog mit täglich rollierender Log-Datei.</summary>
public static class LoggingSetup
{
    public static ILogger Create(AppPaths paths)
    {
        return new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.WithProperty("App", Core.AppInfo.Name)
            .WriteTo.File(
                Path.Combine(paths.Logs, "phosphorforge-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                restrictedToMinimumLevel: LogEventLevel.Information,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }
}
