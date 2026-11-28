using System.Runtime.InteropServices;

namespace PhosphorForge.Audio;

/// <summary>
/// Meldet den aktuellen Thread beim Windows-Multimedia-Scheduler (MMCSS) als „Pro Audio“ an.
/// Einmal pro Audio-Thread aufrufen; auf anderen Systemen ohne Wirkung.
/// </summary>
internal static partial class AudioThreadPriority
{
    public static void Raise()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            uint taskIndex = 0;
            _ = AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
        }
        catch (DllNotFoundException)
        {
            // avrt.dll fehlt (sehr altes/abgespecktes Windows) – normale Priorität genügt.
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    [LibraryImport("avrt.dll", EntryPoint = "AvSetMmThreadCharacteristicsW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);
}
