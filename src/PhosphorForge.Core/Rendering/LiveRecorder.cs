using System.Runtime.InteropServices;
using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.Core.Rendering;

/// <summary>
/// Echtzeit-Aufnahme: hängt einen Ring an den Aufnahme-Abgriff der Engine (Ausgang ohne Metronom)
/// und schreibt ihn auf einem eigenen Thread in eine WAV-Datei. Der Audio-Thread wartet nie.
/// </summary>
public sealed class LiveRecorder : IDisposable
{
    private readonly SignalEngine _engine;
    private readonly SpscRingBuffer<ScopeSample> _ring;
    private readonly WavWriter _writer;
    private readonly Thread _thread;
    private readonly long _droppedAtStart;
    private volatile bool _stopping;
    private long _frames;
    private bool _stopped;

    public LiveRecorder(SignalEngine engine, string path, SampleFormat format = SampleFormat.Float32)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        SampleRate = engine.SampleRate;
        Path = path;
        _ring = new SpscRingBuffer<ScopeSample>(Math.Max(1 << 16, SampleRate * 4)); // ~4 s Puffer
        _writer = new WavWriter(new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16), SampleRate, format);
        _droppedAtStart = engine.RecordDroppedFrames;
        _thread = new Thread(Loop) { IsBackground = true, Name = "PhosphorForge Aufnahme", Priority = ThreadPriority.AboveNormal };
        engine.SetRecorder(_ring);
        _thread.Start();
    }

    public string Path { get; }

    public int SampleRate { get; }

    public TimeSpan Elapsed => TimeSpan.FromSeconds((double)Interlocked.Read(ref _frames) / SampleRate);

    /// <summary>Frames, die verloren gingen, weil die Platte nicht nachkam.</summary>
    public long DroppedFrames => _engine.RecordDroppedFrames - _droppedAtStart;

    /// <summary>Fehler beim Schreiben (die Aufnahme ist dann beendet).</summary>
    public string? Error { get; private set; }

    /// <summary>Aufnahme beenden und Datei abschließen.</summary>
    public void Stop()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        _engine.SetRecorder(null);
        Thread.Sleep(30); // ein evtl. laufender Audio-Block schreibt noch zu Ende
        _stopping = true;
        _thread.Join();
        try
        {
            _writer.Dispose();
        }
        catch (IOException ex)
        {
            Error ??= ex.Message;
        }
    }

    public void Dispose() => Stop();

    private void Loop()
    {
        var buffer = new ScopeSample[8192];
        while (true)
        {
            var stopping = _stopping;
            int n;
            while ((n = _ring.Read(buffer)) > 0)
            {
                if (Error is null)
                {
                    try
                    {
                        _writer.Write(MemoryMarshal.Cast<ScopeSample, float>(buffer.AsSpan(0, n)));
                        Interlocked.Add(ref _frames, n);
                    }
                    catch (IOException ex)
                    {
                        Error = ex.Message;
                        _engine.SetRecorder(null);
                    }
                }
            }

            if (stopping)
            {
                return;
            }

            Thread.Sleep(20);
        }
    }
}
