using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using PhosphorForge.App.Services;
using PhosphorForge.App.ViewModels;
using PhosphorForge.App.Views;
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
