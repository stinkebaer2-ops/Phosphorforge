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

        services.AddSingleton<PhosphorForge.Core.Infrastructure.ILog>(new SerilogLog(logger));
        services.AddSingleton(_ => new PhosphorForge.Core.Engine.SignalEngine());
        services.AddSingleton<PhosphorForge.Audio.IAudioOutputService, PhosphorForge.Audio.WasapiOutputService>();
        services.AddSingleton<PhosphorForge.Audio.IMidiInputService, PhosphorForge.Audio.MidiInputService>();
        services.AddSingleton<ScopeController>();

        services.AddSingleton<AudioViewModel>();
        services.AddSingleton<ScopeViewModel>();
        services.AddSingleton<SceneViewModel>();
        services.AddSingleton<SynthViewModel>();
        services.AddSingleton<ModulationViewModel>();
        services.AddSingleton<TimelineViewModel>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<IUserDialogs, WpfUserDialogs>();
        services.AddSingleton<AudioTrackViewModel>();
        services.AddSingleton<RecordingViewModel>();
        services.AddSingleton<ProjectViewModel>();
        services.AddSingleton<ExportViewModel>();
        services.AddSingleton<PresetBrowserViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }
}
