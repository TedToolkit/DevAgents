# Repeated launch and metadata reuse

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) tracks the [desktop audit](../README.md). This follow-up compares the previous [balanced configuration](../startup-scroll/README.md) at 75d9619a with 1b32dc4d on Windows x64.

## Application changes

The sticky overlay previously prepared the empty outer template. Binding a real row still created its labels, assignees and custom fields during scrolling. The overlay now measures the first snapshot at idle and clears it. Project lists and metadata use the same visual host. Each metadata group can keep up to four spare controls attached to the logical tree. Removing a control clears its old data, takes it out of layout and keeps it out of hit testing. Returning controls rebind to the new value. Regression tests cover unpinning and clicking after a change of labels.

The launcher now skips binding the same update options a second time when a caller already supplied feed settings. The Windows composite image adds the XML readers used by the installed lifecycle hooks, DataGrid and several small dependencies. The installation hooks still run before provider creation. No trimming or change to the updater policy is involved.

## Package tradeoff

The [paired test packages](packages.csv) use identical instrumentation. Both have the same 273 application file paths. The unsigned installer grows from 92.53 to 95.70 MB and the full update from 84.98 to 88.15 MB. The installer is still 21.1% smaller than the earlier 121.28 MB full composite build. As in the previous experiment, a separate diagnostic process sampled the JIT summary around the marked draw. The number of recorded compilations fell from 618 to 417. This count depends on scheduling and output buffering.

## Installed launch

The [raw series](launch.csv) uses the [isolated Velopack procedure and phase definitions](../startup-scroll/README.md#launch-distribution) with the same child environment and window size on both builds. The previous build is labeled balanced and the candidate resume. Each pair alternates order. Each build starts once on a fresh unbuffered copy with empty settings and once more with the same files and profile. The 32 processes returned zero and the Velopack logs confirmed the installed version. This tests a fresh path without a reboot or machine-wide cache reset.

The machine was shared with other workloads. We sampled Windows Processor counters for logical CPUs 0 through 15 over 1.5 seconds and selected four with the lowest or highest utilization. Both builds inherited the same affinity mask within a pair. The target was at most 25% or at least 45% busy before starting. After 24 attempts the runner used the last sample and recorded the actual load. Pair 8 requested low load but started at 100% and is counted with the busy pairs. Group and host usage during each process include the half second after the draw. Low utilization before a pair did not guarantee idle cores during startup. We did not change the scheduling of other applications.

Median milliseconds from process start to marked draw, with the range across all eight pairs in the last two rows.

| Pre-run load | Scenario | Previous | Candidate |
| --- | --- | ---: | ---: |
| Up to 25%, three pairs | Fresh | 1,574.9 | 2,083.4 |
| Up to 25%, three pairs | Reopened | 1,211.1 | 858.7 |
| At least 45%, five pairs | Fresh | 3,547.9 | 4,226.3 |
| At least 45%, five pairs | Reopened | 1,342.0 | 1,930.0 |
| All | Fresh | 2,398.8 (1,566.7–7,597.6) | 2,227.5 (1,553.4–7,147.1) |
| All | Reopened | 1,276.6 (727.3–11,422.0) | 1,330.5 (804.3–8,380.7) |

On reopen the median hook interval dropped from 110.4 to 71.4 ms and provider creation from 56.7 to 46.9 ms. Total reopen latency improved in three of eight pairs. The full startup path remains sensitive to load. In particular, the result for three initially lighter pairs cannot establish performance on an idle machine. The longest pauses included delays before managed entry and during window construction and opening. Keep #142 open.

## Native scrolling

Use the [same complex list scenario](../continuous/README.md#continuous-input-with-complex-rows) with the [paired binaries](builds.csv) and alternate baseline-first and candidate-first order. Baseline and candidate share one test assembly. Record measured load for each process and compare endpoint captures, action outcomes and geometry. Timings from a run with CPU saturation should be interpreted separately from an idle desktop.
