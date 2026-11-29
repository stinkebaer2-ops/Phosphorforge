using PhosphorForge.Core.AudioFiles;
using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Infrastructure;
using PhosphorForge.Core.Project;
using PhosphorForge.Core.Rendering;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Tests.Core;

public class RenderTests
{
    private static ProjectDocument Project()
    {
        var doc = new ProjectDocument();
        doc.Scene.Shapes.Add(ShapeRegistry.Create("star", "Stern"));
        return doc;
    }

    private static float[] Render(ProjectDocument doc, double seconds, int rate = 48000, AudioClip? clip = null)
    {
        var r = new ProjectRenderer(doc, rate, clip);
        var output = new List<float>();
        r.RenderTo(seconds, s => output.AddRange(s.ToArray()));
        return [.. output];
    }

    private static double Rms(float[] s, double fromSec, double toSec, int rate = 48000)
    {
        var a = (int)(fromSec * rate) * 2;
        var b = (int)(toSec * rate) * 2;
        double sum = 0;
        for (var i = a; i < b; i++)
        {
            sum += s[i] * s[i];
        }

        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    [Fact]
    public void Offline_render_is_deterministic_and_has_the_right_length()
    {
        var a = Render(Project(), 0.5);
        var b = Render(Project(), 0.5);
        a.Length.Should().Be(48000);
        a.Should().Equal(b);
        Rms(a, 0.1, 0.5).Should().BeGreaterThan(0.05);
    }

    [Fact]
    public void Notes_play_at_their_beat()
    {
        var doc = Project();
        doc.Synth.Drone = false;
        doc.Synth.AttackMs = 1;
        doc.Timeline.Bpm = 120;
        doc.Timeline.Notes.Add(new NoteEvent { Start = 1, Length = 1, Note = 60 });
        var s = Render(doc, 1.5);
        Rms(s, 0, 0.45).Should().BeLessThan(1e-4);
        Rms(s, 0.55, 0.95).Should().BeGreaterThan(0.05);
    }

    [Fact]
    public void Volume_automation_is_applied()
    {
        var doc = Project();
        doc.Signal.Volume = 1;
        doc.Timeline.Bpm = 120;
        doc.Timeline.Lanes.Add(new AutomationLane
        {
            Kind = AutomationTargetKind.Volume,
            Points = [new() { Beat = 0, Value = 0.05 }, new() { Beat = 2, Value = 0.05, Curve = AutomationCurve.Step }, new() { Beat = 2.0001, Value = 0.9 }],
        });
        var s = Render(doc, 1.6);
        var quiet = Rms(s, 0.2, 0.9);
        var loud = Rms(s, 1.2, 1.6);
        (loud / quiet).Should().BeGreaterThan(8);
    }

    [Fact]
    public void Shape_automation_changes_the_picture_and_leaves_no_trace_in_the_original()
    {
        var plain = Render(Project(), 0.6);
        var doc = Project();
        var star = doc.Scene.Shapes[0];
        doc.Timeline.Lanes.Add(new AutomationLane
        {
            Kind = AutomationTargetKind.ShapeParam,
            ShapeId = star.Id,
            Key = "points",
            Points = [new() { Beat = 0, Value = 1 }],
        });
        var automated = Render(doc, 0.6);
        automated.Should().NotEqual(plain);
    }

    [Fact]
    public void Audio_track_replace_mode_outputs_the_file()
    {
        var rate = 48000;
        var data = new float[rate * 2];
        for (var i = 0; i < rate; i++)
        {
            data[2 * i] = (float)(0.5 * Math.Sin(2 * Math.PI * 300 * i / rate));
            data[(2 * i) + 1] = (float)(0.4 * Math.Cos(2 * Math.PI * 200 * i / rate));
        }

        var clip = new AudioClip(data, rate);
        var doc = Project();
        doc.Signal.Volume = 1;
        doc.Signal.ShapeSize = 1;
        doc.Signal.DcBlocker = false;
        doc.Signal.Limiter = false;
        doc.AudioTrack = new AudioTrackSettings { FileName = "a.wav", Replace = true, Gain = 1 };
        var s = Render(doc, 0.5, rate, clip);
        for (var i = 1000; i < 1100; i++)
        {
            s[2 * i].Should().BeApproximately(data[2 * (i + 1)], 1e-5f);
            s[(2 * i) + 1].Should().BeApproximately(data[(2 * (i + 1)) + 1], 1e-5f);
        }

        ProjectRenderer.DefaultDurationSeconds(doc, clip).Should().BeApproximately(1, 1e-9);
    }

    [Fact]
    public void Default_duration_follows_timeline_then_audio_then_ten_seconds()
    {
        var doc = Project();
        ProjectRenderer.DefaultDurationSeconds(doc, null).Should().Be(10);
        doc.Timeline.Bpm = 60;
        doc.Timeline.LengthBeats = 16;
        doc.Timeline.Notes.Add(new NoteEvent());
        ProjectRenderer.DefaultDurationSeconds(doc, null).Should().Be(16);
    }

    [Fact]
    public void Wav_and_flac_export_write_complete_files()
    {
        var dir = Directory.CreateTempSubdirectory("pf-export-");
        try
        {
            var wav = Path.Combine(dir.FullName, "a.wav");
            var progress = new List<double>();
            AudioExport.Export(Project(), null, wav, new AudioExportOptions(AudioExportFormat.Wav, SampleFormat.Pcm24, 44100, 0.75), new SyncProgress(progress));
            var w = WavReader.Read(File.ReadAllBytes(wav));
            w.Frames.Should().Be((int)Math.Round(0.75 * 44100));
            w.SampleRate.Should().Be(44100);
            progress.Should().NotBeEmpty();
            progress[^1].Should().Be(1);

            var flac = Path.Combine(dir.FullName, "a.flac");
            AudioExport.Export(Project(), null, flac, new AudioExportOptions(AudioExportFormat.Flac, SampleFormat.Float32, 48000, 0.5));
            var f = FlacReader.Read(File.ReadAllBytes(flac));
            f.SourceBits.Should().Be(24);
            f.Frames.Should().Be(24000);

            var cancelled = Path.Combine(dir.FullName, "c.wav");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var act = () => AudioExport.Export(Project(), null, cancelled, new AudioExportOptions(AudioExportFormat.Wav, SampleFormat.Pcm16, 48000, 5), null, cts.Token);
            act.Should().Throw<OperationCanceledException>();
            Directory.GetFiles(dir.FullName).Select(Path.GetFileName).Should().BeEquivalentTo(["a.wav", "a.flac"]); // keine Reste
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Recorder_gets_the_output_without_metronome_click()
    {
        var e = new SignalEngine(48000);
        e.SetImmediate(EngineParam.Drone, false);
        e.SetScene(CircleScene.Instance);
        e.SetImmediate(EngineParam.Metronome, true);
        e.SetImmediate(EngineParam.MetronomeVolume, 1);
        e.SetImmediate(EngineParam.SongEnd, 100);
        e.Commands.TryEnqueue(new EngineCommand(EngineCommandType.TransportPlay, default, 0));
        var ring = new SpscRingBuffer<ScopeSample>(1 << 16);
        e.SetRecorder(ring);
        var buf = new float[2 * 4800];
        e.Render(buf);
        buf.Max(MathF.Abs).Should().BeGreaterThan(0.1f, "der Klick ist im Ausgang");
        var recorded = new ScopeSample[4800];
        ring.Read(recorded).Should().Be(4800);
        recorded.Max(r => MathF.Max(MathF.Abs(r.X), MathF.Abs(r.Y))).Should().BeLessThan(1e-6f, "aber nicht in der Aufnahme");
        e.RecordDroppedFrames.Should().Be(0);
    }

    [Fact]
    public void Audio_data_is_stored_in_the_project_file()
    {
        var doc = Project();
        doc.AudioTrack = new AudioTrackSettings { FileName = @"C:\musik\stück.flac", Gain = 0.7, OffsetSeconds = 1.5 };
        doc.AudioData = [1, 2, 3, 4, 5];
        var back = ProjectSerializer.Load(new MemoryStream(ProjectSerializer.SaveToBytes(doc)));
        back.AudioData.Should().Equal(1, 2, 3, 4, 5);
        back.AudioTrack!.Gain.Should().Be(0.7);
        ProjectSerializer.ToJson(back).Should().NotContain("audioData");

        var missing = new ProjectDocument { AudioTrack = new AudioTrackSettings { FileName = "x.wav" } };
        var warnings = new List<string>();
        ProjectSerializer.Load(new MemoryStream(ProjectSerializer.SaveToBytes(missing)), warnings).AudioTrack.Should().BeNull();
        warnings.Should().ContainSingle();
    }

    /// <summary>Progress ohne SynchronizationContext (meldet sofort).</summary>
    private sealed class SyncProgress(List<double> target) : IProgress<double>
    {
        public void Report(double value) => target.Add(value);
    }
}

public class LiveRecorderTests
{
    [Fact]
    public void Records_what_the_engine_renders_without_blocking()
    {
        var dir = Directory.CreateTempSubdirectory("pf-rec-");
        try
        {
            var e = new SignalEngine(48000);
            e.SetScene(CircleScene.Instance);
            var path = Path.Combine(dir.FullName, "rec.wav");
            var rendered = new List<float>();
            using (var rec = new LiveRecorder(e, path))
            {
                var buf = new float[2 * 480];
                for (var i = 0; i < 100; i++)
                {
                    e.Render(buf);
                    rendered.AddRange(buf);
                }

                rec.Stop();
                rec.Error.Should().BeNull();
                rec.DroppedFrames.Should().Be(0);
                rec.Elapsed.TotalSeconds.Should().BeApproximately(1, 1e-9);
            }

            var back = WavReader.Read(File.ReadAllBytes(path));
            back.Interleaved.Should().Equal(rendered);
            e.Render(new float[2]); // ohne Recorder läuft die Engine einfach weiter
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
