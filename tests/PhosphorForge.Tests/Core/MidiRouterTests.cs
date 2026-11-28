using PhosphorForge.Core.Engine;
using PhosphorForge.Core.Synth;

namespace PhosphorForge.Tests.Core;

public class MidiRouterTests
{
    private static int Msg(int status, int d1, int d2) => status | (d1 << 8) | (d2 << 16);

    [Fact]
    public void Note_on_and_off_are_translated()
    {
        MidiRouter.TryTranslate(Msg(0x90, 60, 127), 0, out var cmd, out var evt).Should().BeTrue();
        cmd.Should().Be(EngineCommand.NoteOn(60, 1.0));
        evt.Should().Be(new MidiInputEvent(MidiEventKind.NoteOn, 1, 60, 127));

        MidiRouter.TryTranslate(Msg(0x83, 60, 40), 0, out cmd, out evt).Should().BeTrue();
        cmd.Type.Should().Be(EngineCommandType.NoteOff);
        evt.Channel.Should().Be(4);

        // Note-On mit Anschlag 0 ist laut MIDI-Norm ein Note-Off.
        MidiRouter.TryTranslate(Msg(0x90, 64, 0), 0, out cmd, out _).Should().BeTrue();
        cmd.Should().Be(EngineCommand.NoteOff(64));
    }

    [Fact]
    public void Pitch_bend_is_centered_and_scaled()
    {
        MidiRouter.TryTranslate(Msg(0xE0, 0, 64), 0, out var cmd, out _).Should().BeTrue();
        cmd.Value.Should().Be(0);
        MidiRouter.TryTranslate(Msg(0xE0, 127, 127), 0, out cmd, out _);
        cmd.Value.Should().BeApproximately(1, 1e-3);
        MidiRouter.TryTranslate(Msg(0xE0, 0, 0), 0, out cmd, out _);
        cmd.Value.Should().Be(-1);
    }

    [Fact]
    public void Sustain_pedal_and_all_notes_off_controllers()
    {
        MidiRouter.TryTranslate(Msg(0xB0, 64, 127), 0, out var cmd, out _).Should().BeTrue();
        cmd.Should().Be(EngineCommand.Set(EngineParam.SustainPedal, true));
        MidiRouter.TryTranslate(Msg(0xB0, 123, 0), 0, out cmd, out var evt).Should().BeTrue();
        cmd.Type.Should().Be(EngineCommandType.AllNotesOff);
        evt.Kind.Should().Be(MidiEventKind.AllNotesOff);

        // Modrad geht an die Engine; andere Controller nur als Ereignis (für MIDI-Learn).
        MidiRouter.TryTranslate(Msg(0xB0, 1, 127), 0, out cmd, out _).Should().BeTrue();
        cmd.Should().Be(EngineCommand.Set(EngineParam.ModWheel, 1.0));
        MidiRouter.TryTranslate(Msg(0xB0, 74, 99), 0, out _, out evt).Should().BeFalse();
        evt.Should().Be(new MidiInputEvent(MidiEventKind.ControlChange, 1, 74, 99));
    }

    [Fact]
    public void Channel_filter_and_system_messages()
    {
        MidiRouter.TryTranslate(Msg(0x91, 60, 100), 1, out _, out _).Should().BeFalse(); // Kanal 2, Filter 1
        MidiRouter.TryTranslate(Msg(0x91, 60, 100), 2, out _, out _).Should().BeTrue();
        MidiRouter.TryTranslate(0xF8, 0, out _, out var evt).Should().BeFalse();          // MIDI-Clock
        evt.Kind.Should().Be(MidiEventKind.None);
        MidiRouter.TryTranslate(Msg(0x40, 1, 2), 0, out _, out _).Should().BeFalse();     // kein Statusbyte
    }
}
