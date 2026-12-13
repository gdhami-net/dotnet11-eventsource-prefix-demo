using System.Diagnostics;

namespace EventSourceDemo;

// The stress loop from dotnet/runtime issue 138883: many tasks attach a
// WaitAsync continuation to the same running task and cancel it at once.
// Cancelling leaves a null in the task's continuation list; a later
// registration compacts the list while the profiler may be walking it.
static class Stress
{
    public static async Task<int> Run(TimeSpan duration)
    {
        var clock = Stopwatch.StartNew();
        int rounds = 0;

        while (clock.Elapsed < duration)
        {
            using var stop = new CancellationTokenSource();
            var target = Worker(stop.Token);

            var awaiters = Enumerable
                .Range(0, Environment.ProcessorCount * 2)
                .Select(_ => Task.Run(() => Churn(target, stop.Token)))
                .ToArray();

            await Task.Delay(200);
            stop.Cancel();
            await target;
            await Task.WhenAll(awaiters);
            rounds++;
        }

        return rounds;
    }

    static async Task Worker(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
            await Task.Yield();
    }

    static async Task Churn(Task target, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            using var cancel = new CancellationTokenSource();
            var wait = target.WaitAsync(cancel.Token);
            cancel.Cancel();
            try
            {
                await wait;
            }
            catch (OperationCanceledException) { }
        }
    }
}
