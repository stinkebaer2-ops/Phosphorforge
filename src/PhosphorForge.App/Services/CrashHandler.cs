using System.Windows;
using System.Windows.Threading;
using Serilog;
using PhosphorForge.Core.Localization;

namespace PhosphorForge.App.Services;

/// <summary>
/// Globale Fehlerbehandlung: loggt jeden unbehandelten Fehler, versucht das Projekt zu retten
/// und zeigt einen freundlichen Dialog statt eines Absturzes.
/// </summary>
public sealed class CrashHandler
{
    private readonly ILogger _log;
    private readonly List<Action> _rescueActions = [];
    private int _dialogOpen;

    public CrashHandler(ILogger log) => _log = log;

    /// <summary>Registriert eine Aktion, die im Fehlerfall den Arbeitsstand sichert (z. B. Notfall-Autosave).</summary>
    public void RegisterRescueAction(Action rescue) => _rescueActions.Add(rescue);

    public void Install(Application app)
    {
        app.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log.Error(e.Exception, "Unbehandelte Ausnahme im UI-Thread");
        Rescue();
        ShowDialog(e.Exception);
        e.Handled = true; // App läuft weiter
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        _log.Fatal(e.ExceptionObject as Exception, "Unbehandelte Ausnahme (terminating={Terminating})", e.IsTerminating);
        Rescue();
        Log.CloseAndFlush();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log.Error(e.Exception, "Unbeobachtete Task-Ausnahme");
        e.SetObserved();
    }

    private void Rescue()
    {
        foreach (var action in _rescueActions)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Rettungsaktion fehlgeschlagen");
            }
        }
    }

    private void ShowDialog(Exception ex)
    {
        // Mehrere Fehler kurz hintereinander sollen nicht einen Dialog-Stapel erzeugen.
        if (Interlocked.Exchange(ref _dialogOpen, 1) == 1)
        {
            return;
        }

        try
        {
            MessageBox.Show(
                L.T("Hoppla, da ist etwas schiefgelaufen. Dein Projekt wurde gesichert und der Fehler protokolliert.\n\n") +
                L.F("Details: {0}", ex.Message),
                Core.AppInfo.Name,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            Volatile.Write(ref _dialogOpen, 0);
        }
    }
}
