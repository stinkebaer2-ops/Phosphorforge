using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.App.Services;

/// <summary>Bindet die Bibliotheks-Logging-Abstraktion an Serilog an.</summary>
public sealed class SerilogLog(Serilog.ILogger logger) : ILog
{
    public void Info(string messageTemplate, params object?[] args) => logger.Information(messageTemplate, args);

    public void Warn(string messageTemplate, params object?[] args) => logger.Warning(messageTemplate, args);

    public void Error(Exception? exception, string messageTemplate, params object?[] args) => logger.Error(exception, messageTemplate, args);
}
