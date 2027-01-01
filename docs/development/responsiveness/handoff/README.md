# Scroll input, row recycling and installed startup

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) remains open. Compare the PR at d1894d71 with the changes in this directory's revision. Both sides contain development through e50ee4f3, including the approval UI and the same Debug sample projects.

## What caused the delays

When a row moves off screen one layout pass before its host is needed again, releasing its logical child immediately throws away the attached styles. The virtualizing panel can still reuse the host, so counting new hosts alone misses this work. The Review fixture loses 30 direct logical children per typical burst (including hosts) before and 15 after. A single empty styled row bridges that gap. The UI thread allocated about 38.5 MB per burst before and 5.8 MB after. The median process-wide GC pause time per burst under four-worker load fell from 51.6 ms to zero. Individual pauses remain. These counters show recurring costs and do not assign every draw interval to GC.

The list now queues cleanup below input priority and retains at most one cleared template in a nonempty ordinary list. The pinned Issue overlay retains its existing separate limit. The tests exercise a clear and rebind across separate passes, correct title and click data, and removal on empty. No speculative row creation, scroll input throttling or process-wide priority changes are involved.

The [previous extreme run](../inline-reuse/repeatBusy/draws.csv) included a 2,207 ms draw gap in the first Issue burst followed by 1,366 and 1,535 ms gaps in that burst. The [load trace](../inline-reuse/repeatBusy/load.csv) gives 96.7% on four processors and 79.4% host-wide over the process. That trace lacked independent dispatch timestamps. The [8,143 ms installed reopen](prior-launch.csv) at 100% host CPU spent 3,313 ms between tray construction and Opened, 730 ms in tray setup, 777 ms before managed entry and 519 ms after Opened until the marked draw. Several stages slowed together. This is consistent with CPU contention but does not prove a single cause or a deadlock. Windows previously restored the UI thread to Normal at the end of the window constructor, before the initial show. The startup scope now covers view-model resolution through the first Opened event. It restores the previous Normal priority once, even on startup failure, and does not boost render workers or subsequent tray restores.

## Method

The Release probe drives the actual Avalonia ScrollViewer in a native Windows window with isolated rich-text and metadata fixtures. It schedules 30 offsets 36 pixels apart over 464 ms, then jumps to end and home. Each process repeats this seven times on 1,000 Issues, 500 Tasks and 1,000 Reviews. Each condition alternates order over three process pairs. The paired windows use the same test binary. They compare 67 actions and seven untimed captures per pair.

- Queue measures the time from a background post to the start of its input-priority callback. Worst late send measures lateness relative to the intended 16 ms cadence. Timer wakeups can bunch several inputs together. Each input array contains 30 values in order.
- Draws are render-thread callbacks, excluding physical input and display presentation. The first interval in each raw series starts at burst origin. First and Repeat are medians of the first draw-to-draw gap in each burst. P95 and Worst pool the draw-to-draw intervals only. Coalesced draws reduce the denominator. The two burst columns include the scheduled input duration. A shorter input queue can coexist with an unchanged burst median.
- UI MB uses the allocation counter on the dispatcher thread and GC pause uses the process counter during each burst. The pressure file counts removals from the list's direct logical children, including the hosts. All times are milliseconds. CPU percentages in the load file are measured during each process. The tests constrain only their own processes. Four busy logical processors on this machine do not imply a saturated host.

## Four logical processors without added load

[Hashes](replyLight/builds.csv), [load](replyLight/load.csv), [draws](replyLight/draws.csv), [actions](replyLight/series.csv) and [summary](replyLight/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 77.7 | 34.0 | 49.6 | 112.6 | 22 / 474 | 499.4 | 500.1 |
| Issue | After | 68.4 | 33.8 | 33.8 | 72.6 | 9 / 539 | 491.0 | 499.4 |
| Task | Before | 17.4 | 16.7 | 33.7 | 54.9 | 8 / 522 | 498.8 | 499.6 |
| Task | After | 16.5 | 17.2 | 32.4 | 52.5 | 2 / 570 | 493.9 | 499.8 |
| Review | Before | 16.9 | 17.0 | 49.0 | 83.4 | 19 / 475 | 553.8 | 500.3 |
| Review | After | 16.7 | 16.8 | 48.9 | 52.4 | 17 / 486 | 503.8 | 500.4 |

[Input samples](replyLight/input.csv) and [allocations, GC and logical removals](replyLight/pressure.csv).

| List | Build | Queue P95 | Worst queue | Worst late send | Median UI MB | Median GC pause | Median removals |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 26.74 | 94.83 | 50.61 | 11.3 | 20.5 | 13.0 |
| Issue | After | 3.54 | 24.47 | 41.99 | 7.9 | 0.0 | 12.0 |
| Task | Before | 1.86 | 28.38 | 40.56 | 9.2 | 12.8 | 18.0 |
| Task | After | 1.59 | 12.55 | 37.85 | 4.5 | 0.0 | 15.0 |
| Review | Before | 8.59 | 64.47 | 36.81 | 38.5 | 42.3 | 30.0 |
| Review | After | 2.20 | 38.52 | 32.37 | 5.8 | 0.0 | 15.0 |

## Four workers on four logical processors

[Hashes](replyBusy/builds.csv), [load](replyBusy/load.csv), [draws](replyBusy/draws.csv), [actions](replyBusy/series.csv) and [summary](replyBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 68.8 | 34.1 | 49.2 | 128.8 | 19 / 495 | 503.9 | 499.2 |
| Issue | After | 50.8 | 34.9 | 34.5 | 82.6 | 9 / 532 | 506.5 | 497.9 |
| Task | Before | 18.7 | 19.7 | 32.2 | 82.4 | 5 / 543 | 502.3 | 498.9 |
| Task | After | 8.7 | 18.5 | 31.9 | 53.8 | 4 / 564 | 504.3 | 499.2 |
| Review | Before | 14.8 | 17.4 | 43.9 | 83.3 | 16 / 493 | 514.6 | 498.6 |
| Review | After | 16.8 | 17.4 | 31.7 | 60.5 | 3 / 561 | 496.2 | 497.8 |

[Input samples](replyBusy/input.csv) and [allocations, GC and logical removals](replyBusy/pressure.csv).

| List | Build | Queue P95 | Worst queue | Worst late send | Median UI MB | Median GC pause | Median removals |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 37.38 | 105.72 | 69.43 | 11.3 | 16.5 | 13.0 |
| Issue | After | 11.97 | 31.10 | 56.69 | 7.9 | 9.5 | 12.0 |
| Task | Before | 15.06 | 60.85 | 46.89 | 9.2 | 15.9 | 18.0 |
| Task | After | 9.94 | 21.65 | 33.04 | 4.5 | 0.0 | 15.0 |
| Review | Before | 20.40 | 85.81 | 50.48 | 38.5 | 51.6 | 30.0 |
| Review | After | 9.38 | 25.91 | 54.03 | 5.8 | 0.0 | 15.0 |

## Interpretation

All paired action outcomes, control bounds and captured images matched in the four-worker and lighter groups. Review repeat medians were effectively flat in both. Under four-worker load, Review produced more draws, fewer gaps over 50 ms and a shorter queue. The first Review gap increased by about 2 ms. The first Issue and Task burst medians increased by about 3 and 2 ms. See [PR #159](https://github.com/TedToolkit/DevAgents/pull/159) for the installed timings and additional extreme-load runs.

The [timing installers](packages.csv) have the same 273 application paths. Setup and full update each shrank by 401 bytes. The ReadyToRun image size stayed constant. The timed binaries precede a style-only inversion of the priority restoration guard and test-only edits.

## Reproduce the native comparison

Use a Windows desktop session. Save the baseline desktop assembly outside the output directory before rebuilding the candidate. Run the following from the repository root with a compatible baseline at the indicated path.

```powershell
dotnet build tests/DevAgents.Tests -c Release
./build/measure-desktop.ps1 -BaselineDesktop ./artifacts/before/DevAgents.Desktop.dll -OutputDirectory ./artifacts/native-replay -ComplexLists -Pairs 3
```

Each process directory contains raw samples, input.csv (list, iteration, step, sent ms, queued ms), pressure.csv (list, iteration, UI bytes, GC pause ms, removal count), draws.csv and captures. The external three-minute timeout protects the opt-in runner if a dispatcher stops processing callbacks. It is independent of the app. No timing threshold runs in CI.

For the load runs, select the same four lightly loaded logical processors for both sides of each pair. Run zero, four or twelve background threads on that mask compressing DevAgents.Application.dll into a null stream with DeflateStream at Fastest. Begin 1.4 seconds before launch and stop after each process. The standard script leaves scheduling unchanged. See the previous [installed startup method](../inline-reuse/README.md) for the isolated Velopack layout and phase markers. The timing installers redirect local state, use a separate app ID and report a marked frame with Settings visible. They are unsigned, and exclude the Debug projects. A fresh directory uses an unbuffered payload copy and new profile without flushing OS caches or rebooting.

Real keyboard and mouse latency, physical monitor presentation, whole-host resource exhaustion and live provider traffic remain outside this comparison. The measurements provide no hard upper bound on stalls. See [the full coverage checklist](../README.md) for other interactions.
