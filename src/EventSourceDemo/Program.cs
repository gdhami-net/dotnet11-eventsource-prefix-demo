using System.Runtime.InteropServices;
using EventSourceDemo;
using Prometheus;

// Modes (each one is also run as a child process by `check`):
//   list       --listener <name>      which sources the listener turned on
//   stress     --listener <name> --seconds N   the issue's loop; a crash kills the process
//   cost       --listener <name>      CPU and allocations for a fixed async workload
//   prometheus --filter default|exact what prometheus-net 8.2.1's adapter turns on
//   check      [--runs N] [--seconds N] [--cost-runs N]  runs all of the above and asserts
string mode = args.Length > 0 ? args[0] : "list";
string Opt(string name, string fallback)
{
    int i = Array.IndexOf(args, "--" + name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

Console.WriteLine($"runtime={RuntimeInformation.FrameworkDescription} version={Environment.Version} cpus={Environment.ProcessorCount}");

switch (mode)
{
    case "list":
    {
        using var listener = Listeners.Create(Opt("listener", "prefix"));
        Console.WriteLine($"listener={Opt("listener", "prefix")}");
        // A little ordinary async work, the way any app starts.
        await Task.Delay(100);
        await Task.Yield();
        Probe.PrintSources(Console.Out);
        return 0;
    }

    case "stress":
    {
        using var listener = Listeners.Create(Opt("listener", "prefix"));
        var seconds = int.Parse(Opt("seconds", "20"));
        Console.WriteLine($"listener={Opt("listener", "prefix")} seconds={seconds}");
        int rounds = await Stress.Run(TimeSpan.FromSeconds(seconds));
        Console.WriteLine($"survived rounds={rounds}");
        return 0;
    }

    case "cost":
    {
        using var listener = Listeners.Create(Opt("listener", "none"));
        Console.WriteLine($"listener={Opt("listener", "none")}");
        Console.WriteLine(await Cost.Measure());
        return 0;
    }

    case "prometheus":
    {
        var filter = Opt("filter", "default");
        if (filter == "exact")
        {
            // Hand the adapter the names you chart, instead of its prefix list.
            string[] wanted = ["System.Runtime"];
            Metrics.ConfigureEventCounterAdapter(options =>
                options.EventSourceFilterPredicate = name => wanted.Contains(name, StringComparer.Ordinal));
        }

        // The default adapter starts before the first collection (the first scrape).
        await Metrics.DefaultRegistry.CollectAndExportAsTextAsync(Stream.Null);
        await Task.Delay(100);
        await Task.Yield();
        Console.WriteLine($"prometheus-net filter={filter}");
        Probe.PrintSources(Console.Out);
        return 0;
    }

    case "check":
        return await Check.Run(
            runs: int.Parse(Opt("runs", "10")),
            seconds: int.Parse(Opt("seconds", "20")),
            costRuns: int.Parse(Opt("cost-runs", "3")));

    default:
        Console.Error.WriteLine($"unknown mode '{mode}'");
        return 2;
}
