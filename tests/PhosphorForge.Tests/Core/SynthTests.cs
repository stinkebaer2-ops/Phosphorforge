using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Shapes;
using PhosphorForge.Core.Synth;

namespace PhosphorForge.Tests.Core;

public class SynthTests
{
    private const int Rate = 48000;

    private static void Run(PolySynth s, double seconds)
    {
        for (var i = 0; i < (int)(seconds * Rate); i++)
        {
            s.Tick();
        }
    }

    private static PolySynth NewSynth()
    {
        var s = new PolySynth();
        s.Prepare(Rate);
        return s;
    }

    [Fact]
    public void Note_to_frequency_is_equal_tempered()
    {
        PolySynth.NoteToFrequency(69).Should().BeApproximately(440, 1e-9);
        PolySynth.NoteToFrequency(81).Should().BeApproximately(880, 1e-9);
        PolySynth.NoteToFrequency(60).Should().BeApproximately(261.6256, 1e-3);
        PolySynth.FrequencyToNote(220).Should().BeApproximately(57, 1e-9);
    }

    [Fact]
    public void Envelope_follows_attack_decay_sustain_release()
    {
        var s = NewSynth();
        s.SetAdsr(attack: 0.01, decay: 0.1, sustain: 0.5, release: 0.1);
        s.VelocitySensitivity = 0;
        s.NoteOn(60, 1);
        Run(s, 0.005);
        s.Voices[0].Amplitude.Should().BeApproximately(0.5, 0.02);   // halber Attack
        Run(s, 0.2);
        s.Voices[0].Amplitude.Should().BeApproximately(0.5, 0.01);   // Sustain erreicht
        s.NoteOff(60);
        Run(s, 0.1);
        s.Voices[0].Amplitude.Should().BeLessThan(0.5 * 0.02);       // nach Release-Zeit unter 1 %
        Run(s, 0.2);
        s.Voices[0].IsActive.Should().BeFalse();
    }

    [Fact]
    public void Polyphony_uses_separate_voices_and_steals_the_oldest()
    {
        var s = NewSynth();
        s.SetVoiceLimit(3);
        s.NoteOn(60, 1);
        s.NoteOn(64, 1);
        s.NoteOn(67, 1);
        Run(s, 0.01);
        s.ActiveVoiceCount.Should().Be(3);
        s.Voices.Take(3).Select(v => v.Note).Should().BeEquivalentTo([60, 64, 67]);

        s.NoteOn(72, 1); // voll → älteste (60) wird übernommen
        s.Voices.Take(3).Select(v => v.Note).Should().BeEquivalentTo([72, 64, 67]);
        s.Voices.Skip(3).Should().OnlyContain(v => !v.IsActive);
    }

    [Fact]
    public void Released_voice_is_stolen_before_held_ones()
    {
        var s = NewSynth();
        s.SetVoiceLimit(2);
        s.SetAdsr(release: 2);
        s.NoteOn(60, 1);
        s.NoteOn(62, 1);
        Run(s, 0.05);
        s.NoteOff(60);
        Run(s, 0.01);
        s.NoteOn(65, 1);
        s.Voices.Take(2).Select(v => v.Note).Should().BeEquivalentTo([65, 62]);
    }

    [Fact]
    public void Mono_mode_plays_legato_and_returns_to_held_note()
    {
        var s = NewSynth();
        s.SetVoiceLimit(1);
        s.NoteOn(60, 1);
        Run(s, 0.05);
        s.NoteOn(67, 1);
        Run(s, 0.01);
        var v = s.Voices[0];
        v.Note.Should().Be(67);
        v.Envelope.Current.Should().NotBe(AdsrEnvelope.Stage.Attack, "legato: kein Neuanschlag");
        s.NoteOff(67);
        Run(s, 0.01);
        v.Note.Should().Be(60);
        v.Held.Should().BeTrue();
        s.NoteOff(60);
        Run(s, 0.01);
        v.Envelope.Current.Should().Be(AdsrEnvelope.Stage.Release);
    }

    [Fact]
    public void Glide_moves_pitch_smoothly_to_the_new_note()
    {
        var s = NewSynth();
        s.SetVoiceLimit(1);
        s.SetGlide(0.1);
        s.NoteOn(60, 1);
        Run(s, 0.01);
        s.NoteOn(72, 1);
        Run(s, 0.02);
        var p = s.Voices[0].Pitch;
        p.Should().BeGreaterThan(60.5).And.BeLessThan(71.5);
        Run(s, 0.2);
        s.Voices[0].Pitch.Should().BeApproximately(72, 0.01);
        s.Voices[0].Frequencies[0].Should().BeApproximately(PolySynth.NoteToFrequency(72), 0.1);
    }

    [Fact]
    public void Sustain_pedal_holds_released_notes_until_lifted()
    {
        var s = NewSynth();
        s.SetSustainPedal(true);
        s.NoteOn(60, 1);
        Run(s, 0.05);
        s.NoteOff(60);
        Run(s, 0.5);
        s.Voices[0].Envelope.Current.Should().Be(AdsrEnvelope.Stage.Sustain);
        s.SetSustainPedal(false);
        Run(s, 0.001);
        s.Voices[0].Envelope.Current.Should().Be(AdsrEnvelope.Stage.Release);
    }

    [Fact]
    public void Unison_copies_are_detuned_symmetrically_and_pitch_bend_applies()
    {
        var s = NewSynth();
        s.SetUnison(3, 10);
        s.PitchBendRange = 2;
        s.NoteOn(69, 1);
        s.Tick();
        var f = s.Voices[0].Frequencies;
        f[1].Should().BeApproximately(440, 1e-6);
        f[0].Should().BeApproximately(PolySynth.NoteToFrequency(68.9), 1e-6);
        f[2].Should().BeApproximately(PolySynth.NoteToFrequency(69.1), 1e-6);
        s.SetPitchBend(1);
        s.Tick();
        s.Voices[0].Frequencies[1].Should().BeApproximately(PolySynth.NoteToFrequency(71), 1e-6);
    }

    [Fact]
    public void Velocity_sensitivity_scales_amplitude()
    {
        var s = NewSynth();
        s.SetAdsr(attack: 0, sustain: 1);
        s.VelocitySensitivity = 1;
        s.NoteOn(60, 0.25);
        Run(s, 0.01);
        s.Voices[0].Amplitude.Should().BeApproximately(0.25, 1e-3);
        s.NoteOn(62, 0); // Anschlag 0 = Note aus
        s.Voices[1].IsActive.Should().BeFalse();
    }

    [Fact]
    public void Invalid_notes_are_ignored()
    {
        var s = NewSynth();
        s.NoteOn(-1, 1);
        s.NoteOn(128, 1);
        s.NoteOff(500);
        s.ActiveVoiceCount.Should().Be(0);
    }

    // ---------- Engine ----------
    private static SignalEngine NewEngine(bool drone)
    {
        var e = new SignalEngine(Rate);
        e.SetImmediate(EngineParam.Oversampling, 1);
        e.SetImmediate(EngineParam.DcBlocker, false);
        e.SetImmediate(EngineParam.Limiter, false);
        e.SetImmediate(EngineParam.MasterVolume, 1);
        e.SetImmediate(EngineParam.ShapeSize, 1);
        e.SetImmediate(EngineParam.Drone, drone);
        e.SetImmediate(EngineParam.Attack, 0);
        e.SetImmediate(EngineParam.Sustain, 1);
        e.SetImmediate(EngineParam.VelocitySensitivity, 0);
        e.SetScene(CircleScene.Instance);
        return e;
    }

    [Fact]
    public void Without_drone_engine_is_silent_until_a_note_plays()
    {
        var e = NewEngine(drone: false);
        var buf = new float[2 * 4800];
        e.Render(buf);
        buf.Max(MathF.Abs).Should().BeLessThan(1e-4f);

        e.Commands.TryEnqueue(EngineCommand.NoteOn(69, 1));
        e.Render(buf);
        e.Render(buf);

        // Kreis mit 440 Hz: Nulldurchgänge von X zählen.
        var crossings = 0;
        for (var i = 1; i < buf.Length / 2; i++)
        {
            if (buf[2 * (i - 1)] < 0 && buf[2 * i] >= 0)
            {
                crossings++;
            }
        }

        crossings.Should().BeInRange(43, 45); // 0,1 s × 440 Hz
        var r = MathF.Sqrt((buf[^2] * buf[^2]) + (buf[^1] * buf[^1]));
        r.Should().BeApproximately(1f, 0.02f);
    }

    [Fact]
    public void Chord_in_sum_mode_stays_within_range()
    {
        var e = NewEngine(drone: false);
        foreach (var n in new[] { 60, 64, 67, 72 })
        {
            e.Commands.TryEnqueue(EngineCommand.NoteOn(n, 1));
        }

        var buf = new float[2 * 4800];
        e.Render(buf);
        buf.Max(MathF.Abs).Should().BeLessThanOrEqualTo(1.0001f);
        buf.Max(MathF.Abs).Should().BeGreaterThan(0.3f);
    }

    [Fact]
    public void Time_slicing_alternates_between_voices()
    {
        // Zwei Stimmen, unterschiedliche Formen per Note: Formel zeichnet Kreis mit Radius = note/100.
        var scene = new Scene();
        var f = ShapeRegistry.Create("formula");
        f.SetText("x", "note / 100 * cos(tau * t)");
        f.SetText("y", "note / 100 * sin(tau * t)");
        scene.Shapes.Add(f);
        var e = NewEngine(drone: false);
        e.SetScene(SceneCompiler.Compile(scene).Scene);
        e.SetImmediate(EngineParam.VoiceMix, 1);
        e.SetImmediate(EngineParam.SliceMs, 1);
        e.Commands.TryEnqueue(EngineCommand.NoteOn(40, 1));
        e.Commands.TryEnqueue(EngineCommand.NoteOn(80, 1));
        var buf = new float[2 * 9600];
        e.Render(buf);

        var radii = Enumerable.Range(4800, 4800).Select(i => MathF.Sqrt((buf[2 * i] * buf[2 * i]) + (buf[(2 * i) + 1] * buf[(2 * i) + 1]))).ToList();
        radii.Count(r => MathF.Abs(r - 0.4f) < 0.01f).Should().BeGreaterThan(1500);
        radii.Count(r => MathF.Abs(r - 0.8f) < 0.01f).Should().BeGreaterThan(1500);
    }

    [Fact]
    public void All_notes_off_releases_every_voice()
    {
        var e = NewEngine(drone: false);
        e.SetImmediate(EngineParam.Release, 0.01);
        e.Commands.TryEnqueue(EngineCommand.NoteOn(60, 1));
        e.Commands.TryEnqueue(EngineCommand.NoteOn(64, 1));
        var buf = new float[2 * 2400];
        e.Render(buf);
        e.Commands.TryEnqueue(EngineCommand.AllNotesOff());
        e.Render(buf);
        e.Render(buf);
        e.Synth.ActiveVoiceCount.Should().Be(0);
        MathF.Abs(buf[^2]).Should().BeLessThan(1e-3f);
    }

    [Fact]
    public void Eight_voices_with_unison_and_oversampling_do_not_allocate()
    {
        var e = NewEngine(drone: true);
        e.SetImmediate(EngineParam.Oversampling, 4);
        e.SetImmediate(EngineParam.Unison, 4);
        for (var n = 0; n < 8; n++)
        {
            e.Commands.TryEnqueue(EngineCommand.NoteOn(48 + (n * 3), 0.8));
        }

        var buf = new float[2 * 512];
        for (var i = 0; i < 300; i++)
        {
            e.Render(buf);
        }

        Thread.Sleep(200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            e.Render(buf);
            e.Commands.TryEnqueue(EngineCommand.NoteOn(60 + (i % 12), 1));
            e.Commands.TryEnqueue(EngineCommand.NoteOff(60 + ((i + 6) % 12)));
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        e.Synth.ActiveVoiceCount.Should().BeGreaterThan(0);
    }
}
