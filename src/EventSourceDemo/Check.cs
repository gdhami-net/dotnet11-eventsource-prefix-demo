using System.Diagnostics;

namespace EventSourceDemo;

// Runs every mode as a child process of this same program and asserts the
// claims of the post. Child processes, because a stress run that hits the race
// dies with an unhandled exception and takes its process down with it.
static class Check
{
    static int failures;

    public static async Task<int> Run(int runs, int seconds, int costRuns)
    {
        bool net11 = Environment.Version.Major >= 11;
        const string P = Listeners.ProfilerName;

        // 1. What the prefix listener turns on.
        var prefix = await Child("list", "--listener", "prefix");
        var prefixOn = EnabledNames(prefix.Out);
        Console.WriteLine($"INFO  prefix listener turned on: {string.Join(", ", prefixOn)}");
        Console.WriteLine($"INFO  {Line(prefix.Out, "profiler-active-keywords")}");
        Assert(prefixOn.Contains("System.Runtime"), "prefix listener turns on System.Runtime (the runtime counters)");
        if (net11)
        {
            Assert(prefixOn.Contains(P), $"on .NET 11 the prefix listener also turns on {P}");
            Assert(Line(prefix.Out, "profiler-active-keywords").Contains("callstack-walk(0x8000)=on"),
                "  ...and the profiler's call-stack walk (keyword 0x8000) is on", Line(prefix.Out, "profiler-active-keywords"));
            Assert(Line(prefix.Out, "ON   " + P).Contains("keywords=0x0"),
                "  ...because the listener passed EventKeywords.None (0), which the profiler reads as 'all keywords'", Line(prefix.Out, "ON   " + P));
            var extra = prefixOn.Except(["System.Runtime", P]).ToArray();
            Assert(extra.Length == 0, "nothing else new matches the prefix in a console app", string.Join(", ", extra));
        }
        else
        {
            Assert(!prefix.Out.Contains(P), $"on .NET 10 there is no {P} at all");
            Assert(prefixOn.SequenceEqual(["System.Runtime"]), "on .NET 10 the prefix listener turns on System.Runtime and nothing else", string.Join(", ", prefixOn));
        }

        // 2. The fixes.
        var exact = await Child("list", "--listener", "exact");
        var exactOn = EnabledNames(exact.Out);
        Assert(exactOn.SequenceEqual(["System.Runtime"]), "exact-name listener turns on System.Runtime and nothing else", string.Join(", ", exactOn));
        if (net11)
        {
            Assert(exact.Out.Contains("off  " + P), "  ...the profiler source exists and stays off");
            Assert(Line(exact.Out, "profiler-active-keywords").Contains("callstack-walk(0x8000)=off"), "  ...and the call-stack walk is off");

            var skip = await Child("list", "--listener", "prefix-skip");
            Assert(skip.Out.Contains("off  " + P) && EnabledNames(skip.Out).Contains("System.Runtime"),
                "prefix listener that skips the profiler by name: System.Runtime on, profiler off");

            var mask = await Child("list", "--listener", "prefix-mask");
            Assert(Line(mask.Out, "profiler-active-keywords").Contains("callstack-walk(0x8000)=off") && EnabledNames(mask.Out).Contains(P),
                "explicit keyword mask without 0x8000: profiler on, call-stack walk off", Line(mask.Out, "profiler-active-keywords"));
        }

        // 3. prometheus-net 8.2.1, default adapter and an explicit list.
        var promDefault = await Child("prometheus", "--filter", "default");
        var promOn = EnabledNames(promDefault.Out);
        Console.WriteLine($"INFO  prometheus-net default adapter turned on: {string.Join(", ", promOn)}");
        if (net11)
        {
            Assert(promOn.Contains(P), "prometheus-net's default adapter turns on the profiler source");
            Assert(Line(promDefault.Out, "profiler-active-keywords").Contains("callstack-walk(0x8000)=on"), "  ...with the call-stack walk on");
        }
        else
        {
            Assert(!promOn.Contains(P), "prometheus-net's default adapter on .NET 10: no profiler source");
        }

        var promExact = await Child("prometheus", "--filter", "exact");
        Assert(EnabledNames(promExact.Out).SequenceEqual(["System.Runtime"]),
            "prometheus-net with EventSourceFilterPredicate = exact names: only System.Runtime", string.Join(", ", EnabledNames(promExact.Out)));

        // 4. The stress loop, several runs per listener.
        string[] stressListeners = net11 ? ["prefix", "exact", "prefix-skip", "prefix-mask", "none"] : ["prefix", "none"];
        var crashes = new Dictionary<string, int>();
        foreach (var name in stressListeners)
        {
            int crashed = 0, other = 0;
            var times = new List<string>();
            for (int i = 0; i < runs; i++)
            {
                var r = await Child("stress", "--listener", name, "--seconds", seconds.ToString());
                bool isTheRace = r.Code != 0
                    && r.Err.Contains("System.ArgumentOutOfRangeException")
                    && r.Err.Contains("ResolveAsyncStateMachineBox");
                if (isTheRace) { crashed++; times.Add($"{r.Elapsed.TotalSeconds:F1}s"); }
                else if (r.Code != 0) { other++; Console.WriteLine($"INFO  unexpected exit {r.Code}: {FirstLines(r.Err, 3)}"); }
                if (isTheRace && crashed == 1)
                    Console.WriteLine($"INFO  first crash, {name}:\n{Indent(FirstLines(r.Err, 4))}");
            }
            crashes[name] = crashed;
            Console.WriteLine($"STRESS {name,-12} {crashed}/{runs} runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox"
                + (times.Count > 0 ? $" (after {string.Join(", ", times)})" : $" (each run {seconds}s)"));
            Assert(other == 0, $"  ...no other kind of failure with {name}", other.ToString());
        }

        if (net11)
        {
            Assert(crashes["prefix"] > 0, $"prefix listener on .NET 11: at least one of {runs} runs crashed", crashes["prefix"].ToString());
            Assert(crashes["exact"] == 0, "exact-name listener: no crash", crashes["exact"].ToString());
            Assert(crashes["prefix-skip"] == 0, "prefix listener that skips the profiler: no crash", crashes["prefix-skip"].ToString());
            Assert(crashes["prefix-mask"] == 0, "keyword mask without 0x8000: no crash", crashes["prefix-mask"].ToString());
        }
        else
        {
            Assert(crashes["prefix"] == 0, "prefix listener on .NET 10: no crash", crashes["prefix"].ToString());
        }
        Assert(crashes["none"] == 0, "no listener: no crash", crashes["none"].ToString());

        // 5. Rough cost of the profiler being on (report only, a laptop is noisy).
        string[] costListeners = net11 ? ["none", "exact", "prefix-skip", "prefix"] : ["none", "prefix"];
        foreach (var name in costListeners)
        {
            var samples = new List<string>();
            for (int i = 0; i < costRuns; i++)
            {
                var r = await Child("cost", "--listener", name);
                samples.Add(Line(r.Out, "wall_ms="));
            }
            Console.WriteLine($"COST  {name,-12} {Median(samples)}   (median of {costRuns} by cpu_ms)");
        }

        Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : $"{failures} CHECK(S) FAILED");
        return failures == 0 ? 0 : 1;
    }

    static void Assert(bool ok, string what, string? detail = null)
    {
        if (!ok) failures++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}" + (!ok && detail is { Length: > 0 } ? $"\n      got: {detail}" : ""));
    }

    static string[] EnabledNames(string output) => output
        .Split('\n')
        .Where(l => l.StartsWith("ON   "))
        .Select(l => l[5..].Split("  ")[0].Trim())
        .ToArray();

    static string Line(string output, string start) =>
        output.Split('\n').FirstOrDefault(l => l.StartsWith(start))?.Trim() ?? "";

    static string FirstLines(string s, int n) => string.Join("\n", s.Split('\n').Take(n)).TrimEnd();

    static string Indent(string s) => string.Join("\n", s.Split('\n').Select(l => "      " + l));

    static string Median(List<string> lines)
    {
        static double Cpu(string l) =>
            double.TryParse(l.Split(' ').FirstOrDefault(p => p.StartsWith("cpu_ms="))?[7..], out var v) ? v : double.NaN;
        var sorted = lines.OrderBy(Cpu).ToList();
        return sorted[sorted.Count / 2];
    }

    record Result(int Code, string Out, string Err, TimeSpan Elapsed);

    static async Task<Result> Child(params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(typeof(Check).Assembly.Location);
        foreach (var a in args) psi.ArgumentList.Add(a);

        var clock = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return new Result(p.ExitCode, await stdout, await stderr, clock.Elapsed);
    }
}
