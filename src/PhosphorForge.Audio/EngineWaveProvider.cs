using System.Runtime.InteropServices;
using NAudio.Wave;
using PhosphorForge.Core.Engine;

namespace PhosphorForge.Audio;

/// <summary>
/// Brücke zwischen NAudio und <see cref="SignalEngine"/>. <see cref="Read"/> läuft im Audio-Thread
/// und arbeitet direkt auf dem Byte-Puffer von NAudio (keine Kopie, keine Allokation).
/// </summary>
public sealed class EngineWaveProvider : IWaveProvider
{
    private readonly SignalEngine _engine;
    private bool _threadPrepared;
    private bool _faulted;

    public EngineWaveProvider(SignalEngine engine, int sampleRate)
    {
        _engine = engine;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

    /// <summary>
    /// Ein Fehler beim Rendern (Audio-Thread). Wird einmal je Fehlerserie gemeldet; bis zum nächsten
    /// erfolgreichen Block wird Stille ausgegeben. Der Prozess stürzt nie im Audio-Thread ab.
    /// </summary>
    public event Action<Exception>? RenderFailed;

    public int Read(byte[] buffer, int offset, int count)
    {
        if (!_threadPrepared)
        {
            _threadPrepared = true;
            AudioThreadPriority.Raise();
        }

        // Nur ganze Stereo-Frames (8 Byte) rendern; Rest mit Stille füllen.
        var frameBytes = count & ~7;
        var floats = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frameBytes));
        try
        {
            _engine.Render(floats);
            _faulted = false;
        }
        catch (Exception ex)
        {
            // Ein unbehandelter Fehler hier würde den ganzen Prozess beenden (NAudio-Thread).
            floats.Clear();
            if (!_faulted)
            {
                _faulted = true;
                RenderFailed?.Invoke(ex);
            }
        }
        if (frameBytes < count)
        {
            buffer.AsSpan(offset + frameBytes, count - frameBytes).Clear();
        }

        return count;
    }

    /// <summary>Für einen Neustart: Thread-Priorität beim nächsten Callback erneut setzen.</summary>
    internal void ResetThreadFlag() => _threadPrepared = false;
}
