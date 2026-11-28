using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Synth;
using PhosphorForge.Core.Timeline;

namespace PhosphorForge.Tests.Core;

public class TimelineTests
{
    private static AutomationLane Lane(params (double Beat, double Value, AutomationCurve Curve)[] pts) => new()
    {
        Points = [.. pts.Select(p => new AutomationPoint { Beat = p.Beat, Value = p.Value, Curve = p.Curve })],
    };

    [Fact]
    public void Automation_curves_interpolate_linear_ease_and_step()
    {
        Lane((0, 0, AutomationCurve.Linear), (4, 1, AutomationCurve.Linear)).Evaluate(1)!.Value.Should().BeApproximately(0.25, 1e-12);

        var ease = Lane((0, 0, AutomationCurve.Ease), (4, 1, AutomationCurve.Linear));
        ease.Evaluate(1)!.Value.Should().BeApproximately(0.15625, 1e-12);  // 3t² − 2t³ bei t = 0,25
        ease.Evaluate(2)!.Value.Should().BeApproximately(0.5, 1e-12);

        var step = Lane((0, 0.2, AutomationCurve.Step), (4, 0.9, AutomationCurve.Linear));
        step.Evaluate(3.99)!.Value.Should().Be(0.2);
        step.Evaluate(4)!.Value.Should().Be(0.9);
    }

    [Fact]
    public void Automation_holds_first_and_last_value_outside_points()
    {
        var lane = Lane((2, 0.3, AutomationCurve.Linear), (6, 0.7, AutomationCurve.Linear), (8, 0.1, AutomationCurve.Linear));
        lane.Evaluate(0)!.Value.Should().Be(0.3);
        lane.Evaluate(100)!.Value.Should().Be(0.1);
        lane.Evaluate(7)!.Value.Should().BeApproximately(0.4, 1e-12);
        new AutomationLane().Evaluate(1).Should().BeNull();
    }

    [Fact]
    public void Automation_maps_to_shape_values_and_engine_commands()
    {
        var scene = new Scene();
        var star = ShapeRegistry.Create("star");
        scene.Shapes.Add(star);
        var lane = new AutomationLane { Kind = AutomationTargetKind.ShapeParam, ShapeId = star.Id, Key = "points" };
        var d = ShapeRegistry.FindParam("star", "points")!;
        Automation.ShapeValue(scene, lane, 1).Should().Be(d.Max);
        Automation.ApplyToScene(scene, lane, 0).Should().BeTrue();
        star.Get("points").Should().Be(d.Min);
        Automation.ShapeNormalized(scene, lane).Should().Be(0);

        Automation.ToEngineCommand(new AutomationLane { Kind = AutomationTargetKind.Macro, Index = 2 }, 0.4)
            .Should().Be(EngineCommand.SetIndexed(EngineParam.Macro, 2, 0.4));
        Automation.DroneHz(0).Should().BeApproximately(20, 1e-9);
        Automation.DroneHz(1).Should().BeApproximately(2500, 1e-9);
        Automation.DroneNormalized(Automation.DroneHz(0.37)).Should().BeApproximately(0.37, 1e-9);
    }

    [Fact]
    public void Sequence_sorts_note_offs_before_note_ons_at_the_same_beat()
    {
        var seq = CompiledSequence.Create(
        [
            new NoteEvent { Start = 1, Length = 1, Note = 60 },
            new NoteEvent { Start = 0, Length = 1, Note = 60 },
        ], 4);
        seq.Events.Select(e => (e.Beat, e.On)).Should().Equal((0.0, true), (1.0, false), (1.0, true), (2.0, false));
        seq.FirstAtOrAfter(1).Should().Be(1);
        seq.FirstAtOrAfter(10).Should().Be(4);
    }

    private static (Sequencer Seq, PolySynth Synth) NewSequencer(params NoteEvent[] notes)
    {
        var synth = new PolySynth();
        synth.Prepare(48000);
        var seq = new Sequencer { Bpm = 120, LoopEnabled = false };
        seq.Prepare(48000);
        seq.SetSequence(CompiledSequence.Create(notes, 8));
        return (seq, synth);
    }

    private static void Run(Sequencer seq, PolySynth synth, double seconds)
    {
        for (var i = 0; i < (int)(seconds * 48000); i++)
        {
            seq.Tick(synth);
            synth.Tick();
        }
    }

    [Fact]
    public void Sequencer_plays_notes_at_the_right_time()
    {
        // 120 BPM: 1 Beat = 0,5 s.
        var (seq, synth) = NewSequencer(new NoteEvent { Start = 1, Length = 1, Note = 64 });
        seq.Play();
        Run(seq, synth, 0.49);
        synth.ActiveVoiceCount.Should().Be(0);
        Run(seq, synth, 0.02);
        synth.Voices.Should().Contain(v => v.Note == 64 && v.Held);
        Run(seq, synth, 0.5);
        synth.Voices.Should().NotContain(v => v.Held);
        seq.Position.Should().BeApproximately(2.02, 0.001);
    }

    [Fact]
    public void Sequencer_loops_and_releases_notes_at_the_loop_end()
    {
        var (seq, synth) = NewSequencer(new NoteEvent { Start = 0, Length = 4, Note = 60 });
        seq.LoopEnabled = true;
        seq.LoopStart = 0;
        seq.LoopEnd = 2;
        seq.Play();
        Run(seq, synth, 0.9);
        synth.Voices.Should().Contain(v => v.Note == 60 && v.Held);
        Run(seq, synth, 0.2); // über das Loop-Ende (1 s) hinaus
        seq.Position.Should().BeApproximately(0.2, 0.001);
        synth.Voices.Should().Contain(v => v.Note == 60 && v.Held, "Note wird am Loop-Anfang neu angeschlagen");
    }

    [Fact]
    public void Sequencer_stops_at_the_end_without_loop_and_pause_releases_notes()
    {
        var (seq, synth) = NewSequencer(new NoteEvent { Start = 0, Length = 2, Note = 62 });
        seq.Play();
        Run(seq, synth, 0.25);
        seq.Pause(synth);
        synth.Voices.Should().NotContain(v => v.Held);
        seq.Play();
        Run(seq, synth, 5);
        seq.IsPlaying.Should().BeFalse();
        seq.Position.Should().BeApproximately(8, 0.001);
    }

    [Fact]
    public void Seek_into_the_middle_of_a_note_does_not_start_it()
    {
        var (seq, synth) = NewSequencer(new NoteEvent { Start = 0, Length = 4, Note = 60 }, new NoteEvent { Start = 3, Length = 1, Note = 67 });
        seq.Seek(2, synth);
        seq.Play();
        Run(seq, synth, 0.1);
        synth.ActiveVoiceCount.Should().Be(0);
        Run(seq, synth, 0.5);
        synth.Voices.Should().Contain(v => v.Note == 67 && v.Held);
    }

    [Fact]
    public void Metronome_clicks_once_per_beat()
    {
        var (seq, synth) = NewSequencer();
        seq.EndBeat = 100;
        seq.MetronomeEnabled = true;
        seq.MetronomeVolume = 1;
        seq.Play();
        // Hüllkurve in 1-ms-Blöcken: Einsatz = lauter Block nach einem stillen.
        var onsets = 0;
        var prevMax = 0f;
        for (var block = 0; block < 1900; block++) // 1,9 s: Beats 0, 1, 2, 3
        {
            var max = 0f;
            for (var i = 0; i < 48; i++)
            {
                max = MathF.Max(max, MathF.Abs(seq.Tick(synth)));
            }

            if (prevMax < 0.05f && max > 0.1f)
            {
                onsets++;
            }

            prevMax = max;
        }

        onsets.Should().Be(4);
    }

    [Fact]
    public void Engine_transport_commands_drive_the_sequencer()
    {
        var e = new SignalEngine(48000);
        e.SetImmediate(EngineParam.Drone, false);
        e.SetScene(CircleScene.Instance);
        e.SetSequence(CompiledSequence.Create([new NoteEvent { Start = 0, Length = 1, Note = 69 }], 4));
        e.Commands.TryEnqueue(EngineCommand.Set(EngineParam.LoopEnabled, false));
        e.Commands.TryEnqueue(new EngineCommand(EngineCommandType.TransportPlay, default, 0));
        var buf = new float[2 * 4800];
        e.Render(buf);
        e.Transport.IsPlaying.Should().BeTrue();
        e.Transport.Position.Should().BeApproximately(0.2, 0.001);
        buf.Skip(4000).Max(MathF.Abs).Should().BeGreaterThan(0.1f); // Note klingt

        e.Commands.TryEnqueue(new EngineCommand(EngineCommandType.TransportSeek, default, 3));
        e.Render(buf);
        e.Transport.Position.Should().BeApproximately(3.2, 0.001);
    }
}
