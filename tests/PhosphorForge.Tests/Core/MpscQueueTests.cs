using PhosphorForge.Core.Infrastructure;

namespace PhosphorForge.Tests.Core;

public class MpscQueueTests
{
    [Fact]
    public void Enqueue_fails_when_full_dequeue_fails_when_empty()
    {
        var q = new MpscQueue<int>(4);
        for (var i = 0; i < 4; i++)
        {
            q.TryEnqueue(i).Should().BeTrue();
        }

        q.TryEnqueue(4).Should().BeFalse();
        for (var i = 0; i < 4; i++)
        {
            q.TryDequeue(out var v).Should().BeTrue();
            v.Should().Be(i);
        }

        q.TryDequeue(out _).Should().BeFalse();
        q.TryEnqueue(5).Should().BeTrue("Plätze werden nach dem Lesen wieder frei");
    }

    [Fact]
    public async Task Many_producers_deliver_every_item_exactly_once_in_per_producer_order()
    {
        const int producers = 4;
        const int perProducer = 200_000;
        var q = new MpscQueue<long>(256);

        var tasks = Enumerable.Range(0, producers).Select(p => Task.Run(() =>
        {
            var spin = new SpinWait();
            for (long i = 0; i < perProducer; i++)
            {
                var item = (p * 1_000_000_000L) + i;
                while (!q.TryEnqueue(item))
                {
                    spin.SpinOnce();
                }
            }
        })).ToArray();

        var lastSeen = Enumerable.Repeat(-1L, producers).ToArray();
        var received = 0;
        var orderErrors = 0;
        var readSpin = new SpinWait();
        while (received < producers * perProducer)
        {
            if (q.TryDequeue(out var item))
            {
                var p = (int)(item / 1_000_000_000L);
                var i = item % 1_000_000_000L;
                if (i != lastSeen[p] + 1)
                {
                    orderErrors++;
                }

                lastSeen[p] = i;
                received++;
            }
            else
            {
                readSpin.SpinOnce();
            }
        }

        await Task.WhenAll(tasks);
        orderErrors.Should().Be(0);
        lastSeen.Should().AllSatisfy(v => v.Should().Be(perProducer - 1));
    }
}
