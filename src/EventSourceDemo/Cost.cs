using System.Diagnostics;

namespace EventSourceDemo;

// A fixed amount of ordinary async work: 64 tasks, each four awaits deep,
// each resuming 20,000 times. Measured once after a warm-up, in its own process.
static class Cost
{
    const int Tasks = 64;
    const int Depth = 4;
    const int Resumes = 20_000;

    public static async Task<string> Measure()
    {
        await Workload(Tasks / 8, Resumes / 10); // warm-up: JIT, thread pool, sources created

        var process = Process.GetCurrentProcess();
        process.Refresh();
        var cpuBefore = process.TotalProcessorTime;
        long allocBefore = GC.GetTotalAllocatedBytes(precise: true);
        int gen0Before = GC.CollectionCount(0);
        var wall = Stopwatch.StartNew();

        await Workload(Tasks, Resumes);

        wall.Stop();
        process.Refresh();
        double cpuMs = (process.TotalProcessorTime - cpuBefore).TotalMilliseconds;
        double allocMb = (GC.GetTotalAllocatedBytes(precise: true) - allocBefore) / (1024.0 * 1024.0);
        int gen0 = GC.CollectionCount(0) - gen0Before;

        return $"wall_ms={wall.Elapsed.TotalMilliseconds:F0} cpu_ms={cpuMs:F0} alloc_mb={allocMb:F1} gen0={gen0} resumes={Tasks * Resumes}";
    }

    static Task Workload(int tasks, int resumes) =>
        Task.WhenAll(Enumerable.Range(0, tasks).Select(_ => Task.Run(() => Nested(Depth, resumes))));

    static async Task Nested(int depth, int resumes)
    {
        if (depth > 1)
        {
            await Nested(depth - 1, resumes);
            return;
        }

        for (int i = 0; i < resumes; i++)
            await Task.Yield();
    }
}
