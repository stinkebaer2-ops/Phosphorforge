using PhosphorForge.Core.Engine;

namespace PhosphorForge.Core.Synth;

/// <summary>Art einer MIDI-Nachricht, soweit sie für die UI interessant ist (Tasten-Anzeige, MIDI-Learn).</summary>
public enum MidiEventKind : byte
{
    None,
    NoteOn,
    NoteOff,
    PitchBend,
    ControlChange,
    AllNotesOff,
}

/// <summary>Ausgewertete MIDI-Nachricht.</summary>
public readonly record struct MidiInputEvent(MidiEventKind Kind, int Channel, int Data1, int Data2);

/// <summary>
/// Übersetzt rohe MIDI-Kurznachrichten (Status + 2 Datenbytes, wie von Windows geliefert) in
/// Engine-Commands. Ohne Abhängigkeit von NAudio, damit vollständig testbar.
/// Läuft im MIDI-Thread: allokationsfrei.
/// </summary>
public static class MidiRouter
{
    public const int CcModWheel = 1;
    public const int CcSustain = 64;
    public const int CcAllSoundOff = 120;
    public const int CcAllNotesOff = 123;

    /// <param name="raw">Nachricht wie von winmm: Byte 0 = Status, Byte 1/2 = Daten.</param>
    /// <param name="channelFilter">0 = alle Kanäle (Omni), 1..16 = nur dieser Kanal.</param>
    /// <param name="command">Zu sendender Engine-Command (falls Rückgabe true).</param>
    /// <param name="evt">Ausgewertete Nachricht für die UI (auch wenn kein Command entsteht, z. B. CC).</param>
    public static bool TryTranslate(int raw, int channelFilter, out EngineCommand command, out MidiInputEvent evt)
    {
        command = default;
        evt = default;
        var status = raw & 0xFF;
        var d1 = (raw >> 8) & 0x7F;
        var d2 = (raw >> 16) & 0x7F;
        if (status < 0x80 || status >= 0xF0)
        {
            return false; // laufender Status / System-Nachrichten (Clock, SysEx) ignorieren
        }

        var channel = (status & 0x0F) + 1;
        if (channelFilter is >= 1 and <= 16 && channel != channelFilter)
        {
            return false;
        }

        switch (status & 0xF0)
        {
            case 0x90 when d2 > 0:
                command = EngineCommand.NoteOn(d1, d2 / 127.0);
                evt = new MidiInputEvent(MidiEventKind.NoteOn, channel, d1, d2);
                return true;
            case 0x90:
            case 0x80:
                command = EngineCommand.NoteOff(d1);
                evt = new MidiInputEvent(MidiEventKind.NoteOff, channel, d1, d2);
                return true;
            case 0xE0:
                var bend = (d1 | (d2 << 7)) - 8192;
                command = EngineCommand.PitchBend(bend / 8192.0);
                evt = new MidiInputEvent(MidiEventKind.PitchBend, channel, bend, 0);
                return true;
            case 0xB0:
                evt = new MidiInputEvent(MidiEventKind.ControlChange, channel, d1, d2);
                switch (d1)
                {
                    case CcModWheel:
                        command = EngineCommand.Set(EngineParam.ModWheel, d2 / 127.0);
                        return true;
                    case CcSustain:
                        command = EngineCommand.Set(EngineParam.SustainPedal, d2 >= 64);
                        return true;
                    case CcAllSoundOff:
                    case CcAllNotesOff:
                        command = EngineCommand.AllNotesOff(hard: d1 == CcAllSoundOff);
                        evt = new MidiInputEvent(MidiEventKind.AllNotesOff, channel, d1, d2);
                        return true;
                    default:
                        return false; // übrige Controller: nur für die UI (MIDI-Learn in M8)
                }

            default:
                return false;
        }
    }
}
