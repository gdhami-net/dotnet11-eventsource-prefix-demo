# dotnet11-eventsource-prefix-demo

An `EventListener` that enables every event source whose name starts with `"System.Runtime"` is a common
pattern: metrics libraries do it to pick up the runtime's counters. On .NET 11 the same filter also catches
a new source, `System.Runtime.CompilerServices.AsyncProfilerEventSource`, and switches on the async profiler.
In 11.0.1 the profiler's call-stack walk has a race that can kill the process
([dotnet/runtime#138883](https://github.com/dotnet/runtime/issues/138883)).

This repo runs the same console app on .NET 10.0.16 and .NET 11.0.1, in Microsoft's official SDK containers,
and checks:

1. **What a prefix listener turns on.** On 11.0.1: `System.Runtime` and the profiler source. On 10.0.16:
   `System.Runtime` only. Nothing else new matches the prefix in a console app.
2. **What the profiler does with "no keywords".** The listener passes `EventKeywords.None` (0). The profiler
   source replaces 0 with all 18 of its async keywords: its internal config reads `0x3FFFF`, so the
   call-stack walk (`0x8000`, `ResumeStateMachineAsyncCallstack`) is on.
3. **The crash.** The stress loop from the issue (cancelled `WaitAsync` calls on one running task) dies with
   `ArgumentOutOfRangeException` in `AsyncProfiler.AsyncCallstack.ResolveAsyncStateMachineBox` with the prefix
   listener on 11.0.1. With exact names, with a prefix that skips the profiler, with a keyword mask without
   `0x8000`, or with no listener at all, it doesn't.
4. **prometheus-net 8.2.1.** Its default `EventCounterAdapter` turns the profiler on (call-stack walk
   included) on 11.0.1. With `EventSourceFilterPredicate` set to exact names, only `System.Runtime` comes on.
5. **A rough cost** of the profiler being on by accident: CPU time and allocations for a fixed async workload.

## Run it

You need Docker and bash (Git Bash on Windows works; the scripts set `MSYS_NO_PATHCONV=1`). Nothing is built
on your machine: `run.sh` mounts this folder read-only into the SDK container, copies it, builds and runs there.

```bash
./check.sh                                  # both runtimes, all checks, about 20 minutes
RUNS=3 STRESS_SECONDS=5 ./check.sh          # a quick pass

./run.sh 11 list --listener prefix          # what the prefix listener turned on, on 11.0.1
./run.sh 10 list --listener prefix          # the same on 10.0.16
./run.sh 11 stress --listener prefix --seconds 20
./run.sh 11 prometheus --filter default     # prometheus-net's default adapter
./run.sh 11 prometheus --filter exact
./run.sh 11 cost --listener prefix
```

Listeners (`--listener`): `none`, `prefix`, `exact`, `prefix-skip` (prefix, but skip the profiler by name),
`prefix-mask` (prefix, profiler kept with an explicit mask that leaves out `0x8000`). They are in
[`src/EventSourceDemo/Listeners.cs`](src/EventSourceDemo/Listeners.cs). Each one enables a source the way a
metrics library does: `EventLevel.Informational`, `EventKeywords.None`, `EventCounterIntervalSec=1`.

Set `NUGET_CACHE=/some/folder` to keep NuGet packages between container runs.

`check.sh` exits 0 only when every check passed on both runtimes. The check itself is
[`src/EventSourceDemo/Check.cs`](src/EventSourceDemo/Check.cs): it runs every mode as a child process of the
same program, because a stress run that hits the race takes its whole process down.

## Versions

| What | Version |
|---|---|
| .NET 11 | `mcr.microsoft.com/dotnet/sdk:11.0`, digest `sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d`: SDK 11.0.101, runtime 11.0.1 (dotnet/dotnet commit `d203efbcc9`), Ubuntu 26.04, linux-x64 |
| .NET 10 | `mcr.microsoft.com/dotnet/sdk:10.0`, digest `sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd`: SDK 10.0.405, runtime 10.0.16, Ubuntu 24.04, linux-x64 |
| prometheus-net | 8.2.1 (newest on nuget.org on 2026-12-13) |
| Host | Docker Desktop, 24 CPUs visible to the container (`Environment.ProcessorCount` = 24) |

Run on 2026-12-13.

## Output of `./check.sh`

Run on 2026-12-13, 15:21 to 15:42 (about 21 minutes), exit code 0:

```text
===== .NET 11: mcr.microsoft.com/dotnet/sdk:11.0 sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d
runtime=.NET 11.0.1 version=11.0.1 cpus=24
INFO  prefix listener turned on: System.Runtime, System.Runtime.CompilerServices.AsyncProfilerEventSource
INFO  profiler-active-keywords=0x3FFFF callstack-walk(0x8000)=on
PASS  prefix listener turns on System.Runtime (the runtime counters)
PASS  on .NET 11 the prefix listener also turns on System.Runtime.CompilerServices.AsyncProfilerEventSource
PASS    ...and the profiler's call-stack walk (keyword 0x8000) is on
PASS    ...because the listener passed EventKeywords.None (0), which the profiler reads as 'all keywords'
PASS  nothing else new matches the prefix in a console app
PASS  exact-name listener turns on System.Runtime and nothing else
PASS    ...the profiler source exists and stays off
PASS    ...and the call-stack walk is off
PASS  prefix listener that skips the profiler by name: System.Runtime on, profiler off
PASS  explicit keyword mask without 0x8000: profiler on, call-stack walk off
INFO  prometheus-net default adapter turned on: System.Runtime, System.Runtime.CompilerServices.AsyncProfilerEventSource
PASS  prometheus-net's default adapter turns on the profiler source
PASS    ...with the call-stack walk on
PASS  prometheus-net with EventSourceFilterPredicate = exact names: only System.Runtime
INFO  first crash, prefix:
      Unhandled exception. System.ArgumentOutOfRangeException: Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')
         at System.Runtime.CompilerServices.AsyncProfiler.AsyncCallstack.ResolveAsyncStateMachineBox(Object continuationObject)
         at System.Runtime.CompilerServices.AsyncProfiler.AsyncCallstack.EmitEvent(AsyncStateMachineDispatcherInfo& info, AsyncThreadContext context, Int64 currentTimestamp, UInt64 dispatcherId)
         at System.Runtime.CompilerServices.AsyncProfiler.ResumeAsyncContext.Resume(AsyncStateMachineDispatcherInfo& info)
STRESS prefix       10/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (after 2.3s, 2.2s, 2.4s, 2.5s, 2.1s, 2.1s, 2.1s, 2.1s, 2.2s, 2.6s)
PASS    ...no other kind of failure with prefix
STRESS exact        0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with exact
STRESS prefix-skip  0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with prefix-skip
STRESS prefix-mask  0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with prefix-mask
STRESS none         0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with none
PASS  prefix listener on .NET 11: at least one of 10 runs crashed
PASS  exact-name listener: no crash
PASS  prefix listener that skips the profiler: no crash
PASS  keyword mask without 0x8000: no crash
PASS  no listener: no crash
COST  none         wall_ms=379 cpu_ms=8632 alloc_mb=1.0 gen0=0 resumes=1280000   (median of 3 by cpu_ms)
COST  exact        wall_ms=357 cpu_ms=8076 alloc_mb=1.0 gen0=0 resumes=1280000   (median of 3 by cpu_ms)
COST  prefix-skip  wall_ms=366 cpu_ms=8261 alloc_mb=0.3 gen0=0 resumes=1280000   (median of 3 by cpu_ms)
COST  prefix       wall_ms=376 cpu_ms=8474 alloc_mb=41.0 gen0=3 resumes=1280000   (median of 3 by cpu_ms)
ALL CHECKS PASSED
===== .NET 10: mcr.microsoft.com/dotnet/sdk:10.0 sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd
runtime=.NET 10.0.16 version=10.0.16 cpus=24
INFO  prefix listener turned on: System.Runtime
INFO  profiler-active-keywords=n/a (no AsyncProfiler in this runtime)
PASS  prefix listener turns on System.Runtime (the runtime counters)
PASS  on .NET 10 there is no System.Runtime.CompilerServices.AsyncProfilerEventSource at all
PASS  on .NET 10 the prefix listener turns on System.Runtime and nothing else
PASS  exact-name listener turns on System.Runtime and nothing else
INFO  prometheus-net default adapter turned on: System.Runtime
PASS  prometheus-net's default adapter on .NET 10: no profiler source
PASS  prometheus-net with EventSourceFilterPredicate = exact names: only System.Runtime
STRESS prefix       0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with prefix
STRESS none         0/10 runs died with ArgumentOutOfRangeException in ResolveAsyncStateMachineBox (each run 20s)
PASS    ...no other kind of failure with none
PASS  prefix listener on .NET 10: no crash
PASS  no listener: no crash
COST  none         wall_ms=375 cpu_ms=8369 alloc_mb=2.0 gen0=0 resumes=1280000   (median of 3 by cpu_ms)
COST  prefix       wall_ms=365 cpu_ms=7047 alloc_mb=1.0 gen0=0 resumes=1280000   (median of 3 by cpu_ms)
ALL CHECKS PASSED
BOTH VERSIONS: ALL CHECKS PASSED
```

## Edge cases the post leaves out

- **The keyword-mask workaround.** The maintainer's suggestion on the issue: keep the profiler source on, but
  pass an explicit mask without `0x8000`. The `prefix-mask` listener does that; the profiler config then reads
  `0x37FFF`, the call-stack walk is off, and the stress loop didn't crash. Useful if you actually want the
  profiler's other events. prometheus-net's `EventSourceSettingsProvider` can set per-source keywords the same way.
- **The profiler source is created lazily.** CoreLib touches `AsyncProfilerEventSource.Log` the first time its
  async instrumentation syncs its flags (`AsyncInstrumentation.SynchronizeFlags`), which in practice is the first
  await that goes asynchronous. A source list printed at the very top of `Main` may not show it yet. `list`
  prints after a `Task.Delay`.
- **`EventListener`'s base constructor calls `OnEventSourceCreated`** for sources that already exist, before the
  derived constructor's body runs. Anything you assign in that body is still `null` there. (C# runs instance
  field initializers before the base constructor, so an initializer is fine; a constructor parameter is not.)
  The exact-name listener uses a `static readonly` set. prometheus-net buffers those early calls instead.
- **Reflection, demo only.** Level and keywords have no public getter on `EventSource`; `Probe.cs` reads the
  private fields `m_level` and `m_matchAnyKeyword`, and `AsyncProfiler+Config.ActiveEventKeywords` from CoreLib.
  The ON/off part uses only public API: `EventSource.GetSources()` and `IsEnabled()`.
- **The stress loop is the issue's own**, with a time limit added. It scales with `Environment.ProcessorCount`
  (twice as many churn tasks as CPUs). How fast it crashes depends on the machine; on this one it took seconds.
- **The crash is an abort.** Exit code 134 on Linux, after `Unhandled exception.` on stderr. The exception is
  thrown on a thread-pool thread inside the runtime, so no `catch` in the app sees it.
- **Cost numbers are rough.** One process per sample, median of three by CPU time. CPU time is process time
  summed over 24 cores, and the thread pool spins, so only the ratio means anything.
- **The fix.** [PR 139112](https://github.com/dotnet/runtime/pull/139112) (open against `main` on 2026-12-13,
  approved, not merged; no `release/11.0` backport found) takes a lock while walking the list. Its author keeps
  "keyword 0 means all keywords" on purpose, so a prefix listener with keywords 0 keeps paying for the profiler
  after the fix.
- **The stack differs a little from the issue's production trace**, which goes through
  `AwaitTaskContinuation.RunOrScheduleAction`. Here it goes through `ResumeAsyncContext.Resume`, like the
  issue's own repro. Same method, same exception.
- **Not tried here:** ASP.NET Core's own event sources (`Microsoft.AspNetCore.*`, Kestrel), `dotnet-counters`,
  `dotnet-monitor`, OpenTelemetry's runtime instrumentation, Windows, and runtime-async code (the profiler's
  "v2" path).

## License

MIT, see [LICENSE](LICENSE).
