using PhosphorForge.Audio;

namespace PhosphorForge.Tests.Audio;

public class AudioFormatTests
{
    [Fact]
    public void Default_format_is_valid_and_below_ten_ms_latency()
    {
        AudioFormat.Default.IsValid.Should().BeTrue();
        AudioFormat.Default.BufferLatencyMs.Should().BeLessThan(10);
    }

    [Theory]
    [InlineData(22050, 256, false)]
    [InlineData(48000, 100, false)]
    [InlineData(192000, 2048, true)]
    public void IsValid_checks_supported_values(int rate, int buffer, bool expected)
    {
        new AudioFormat(rate, buffer).IsValid.Should().Be(expected);
    }
}
