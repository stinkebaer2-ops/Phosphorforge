using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.Tests.Core;

public class SpscRingBufferTests
{
    [Fact]
    public void Capacity_is_rounded_up_to_power_of_two()
    {
        new SpscRingBuffer<int>(1000).Capacity.Should().Be(1024);
        new SpscRingBuffer<int>(1024).Capacity.Should().Be(1024);
    }

    [Fact]
    public void TryWrite_fails_when_full_and_TryRead_fails_when_empty()
    {
        var ring = new SpscRingBuffer<int>(4);
        for (var i = 0; i < 4; i++)
        {
            ring.TryWrite(i).Should().BeTrue();
        }

        ring.TryWrite(99).Should().BeFalse();
        ring.Count.Should().Be(4);

        for (var i = 0; i < 4; i++)
        {
            ring.TryRead(out var v).Should().BeTrue();
            v.Should().Be(i);
        }

        ring.TryRead(out _).Should().BeFalse();
    }

    [Fact]
    public void Bulk_write_and_read_wrap_around_correctly()
    {
        var ring = new SpscRingBuffer<float>(8);
        var buf = new float[8];

        // Leser/Schreiber gegeneinander versetzen, damit der Umbruch getestet wird.
        ring.Write([1f, 2f, 3f, 4f, 5f]).Should().Be(5);
        ring.Read(buf.AsSpan(0, 3)).Should().Be(3);
        ring.Write([6f, 7f, 8f, 9f, 10f, 11f, 12f]).Should().Be(6, "nur 6 Plätze sind frei");

        var n = ring.Read(buf);
        n.Should().Be(8);
        buf.Should().Equal(4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f);
    }

    [Fact]
    public async Task Concurrent_producer_and_consumer_preserve_order_without_loss()
    {
        const int total = 2_000_000;
        var ring = new SpscRingBuffer<long>(1024);
        var producer = Task.Run(() =>
        {
            long next = 0;
            var spin = new SpinWait();
            while (next < total)
            {
                if (ring.TryWrite(next))
                {
                    next++;
                }
                else
                {
                    spin.SpinOnce();
                }
            }
        });

        long expected = 0;
        var errors = 0;
        var readSpin = new SpinWait();
        while (expected < total)
        {
            if (ring.TryRead(out var v))
            {
                if (v != expected)
                {
                    errors++;
                }

                expected++;
            }
            else
            {
                readSpin.SpinOnce();
            }
        }

        await producer;
        errors.Should().Be(0);
    }

    [Fact]
    public void Clear_discards_pending_items()
    {
        var ring = new SpscRingBuffer<int>(8);
        ring.Write([1, 2, 3]);
        ring.Clear();
        ring.Count.Should().Be(0);
        ring.TryRead(out _).Should().BeFalse();
    }
}
