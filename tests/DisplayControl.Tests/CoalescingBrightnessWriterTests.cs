using System.IO;
using DisplayControl.Services;

namespace DisplayControl.Tests;

public class CoalescingBrightnessWriterTests
{
    [Fact]
    public async Task Enqueue_RapidBurst_WritesLatestValueAndSurvivesHardwareException()
    {
        var written = new List<(string Id, int Val)>();
        var firstStarted = new TaskCompletionSource();
        var releaseFirst = new TaskCompletionSource();
        var callCount = 0;

        await using var writer = new CoalescingBrightnessWriter(async (id, val, ct) =>
        {
            var idx = Interlocked.Increment(ref callCount);
            if (idx == 1)
            {
                firstStarted.TrySetResult();
                await releaseFirst.Task;
                throw new IOException("Transient DDC I2C NAK");
            }

            lock (written)
            {
                written.Add((id, val));
            }
        }, TimeSpan.FromMilliseconds(10));

        writer.Enqueue("ext-0", 45);
        await firstStarted.Task;

        for (int v = 46; v <= 85; v++)
        {
            writer.Enqueue("ext-0", v);
        }

        releaseFirst.SetResult();
        await writer.FlushAsync();

        Assert.Single(written);
        Assert.Equal(("ext-0", 85), written[0]);
    }
}
