namespace PhosphorForge.Core.Infrastructure;

/// <summary>
/// Schlanke Logging-Abstraktion für die Bibliotheken. Die App bindet sie an Serilog an;
/// Core/Audio/Rendering bleiben so frei von Logging-Paketen.
/// Nie aus dem Audio-Callback aufrufen.
/// </summary>
public interface ILog
{
    void Info(string messageTemplate, params object?[] args);

    void Warn(string messageTemplate, params object?[] args);

    void Error(Exception? exception, string messageTemplate, params object?[] args);
}

/// <summary>Verwirft alle Meldungen (Tests, Offline-Werkzeuge).</summary>
public sealed class NullLog : ILog
{
    public static NullLog Instance { get; } = new();

    public void Info(string messageTemplate, params object?[] args)
    {
    }

    public void Warn(string messageTemplate, params object?[] args)
    {
    }

    public void Error(Exception? exception, string messageTemplate, params object?[] args)
    {
    }
}
