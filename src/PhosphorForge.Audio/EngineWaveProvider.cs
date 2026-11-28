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

    public EngineWaveProvider(SignalEngine engine, int sampleRate)
    {
        _engine = engine;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
    }

    public WaveFormat WaveFormat { get; }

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
        _engine.Render(floats);
        if (frameBytes < count)
        {
            buffer.AsSpan(offset + frameBytes, count - frameBytes).Clear();
        }

        return count;
    }

    /// <summary>Für einen Neustart: Thread-Priorität beim nächsten Callback erneut setzen.</summary>
    internal void ResetThreadFlag() => _threadPrepared = false;
}
