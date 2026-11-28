using Microsoft.Extensions.DependencyInjection;
using PhosphorForge.App.ViewModels;
using PhosphorForge.App.Views;
using Serilog;

namespace PhosphorForge.App.Services;

/// <summary>Zentrale DI-Registrierung aller Dienste, ViewModels und Fenster.</summary>
public static class ServiceRegistration
{
    public static ServiceProvider Build(AppPaths paths, ILogger logger, CrashHandler crashHandler)
    {
        var services = new ServiceCollection();

        services.AddSingleton(paths);
        services.AddSingleton(logger);
        services.AddSingleton(crashHandler);

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }
}
