namespace PhosphorForge.Audio;

/// <summary>Vom Nutzer wählbare Audio-Grundeinstellungen.</summary>
public sealed record AudioFormat(int SampleRate, int BufferSize)
{
    /// <summary>Unterstützte Sampleraten in Hz.</summary>
    public static IReadOnlyList<int> SupportedSampleRates { get; } = [44100, 48000, 96000, 192000];

    /// <summary>Unterstützte Puffergrößen in Samples.</summary>
    public static IReadOnlyList<int> SupportedBufferSizes { get; } = [64, 128, 256, 512, 1024, 2048];

    public static AudioFormat Default { get; } = new(48000, 256);

    /// <summary>Latenz eines Puffers in Millisekunden.</summary>
    public double BufferLatencyMs => BufferSize * 1000.0 / SampleRate;

    public bool IsValid => SupportedSampleRates.Contains(SampleRate) && SupportedBufferSizes.Contains(BufferSize);
}
