using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;
using PhosphorForge.App.Views;
using PhosphorForge.Core.Localization;
using Serilog;

namespace PhosphorForge.App;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var paths = new AppPaths();
        paths.EnsureCreated();
        var logger = LoggingSetup.Create(paths);
        Log.Logger = logger;
        logger.Information("{App} {Version} startet ({Os}, .NET {Runtime})",
            Core.AppInfo.Name, Core.AppInfo.Version, Environment.OSVersion, Environment.Version);

        var crashHandler = new CrashHandler(logger);
        crashHandler.Install(this);

        _services = ServiceRegistration.Build(paths, logger, crashHandler);

        // Sprache vor dem ersten ViewModel setzen: alle Texte werden beim Erzeugen übersetzt.
        var settings = _services.GetRequiredService<SettingsService>();
        L.SetLanguage(settings.Current.Language);
        logger.Information("Sprache: {Language}", L.Language);

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("{App} wird beendet (Code {Code})", Core.AppInfo.Name, e.ApplicationExitCode);
        _services?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
