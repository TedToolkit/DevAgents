# Repeated launch and metadata reuse

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) tracks the [desktop audit](../README.md). This follow-up compares the previous [balanced configuration](../startup-scroll/README.md) at 75d9619a with 1b32dc4d on Windows x64. **The final version retains the desktop changes and rolls back the larger image.** See the [packaging decision](#decision-on-additional-compilation) and [final startup recheck](#final-package-and-startup-recheck).

## Application changes

The sticky overlay previously prepared the empty outer template. Binding a real row still created its labels, assignees and custom fields during scrolling. The overlay now measures the first snapshot at idle and clears it. Project lists and metadata use the same visual host. Each metadata group can keep up to four spare controls attached to the logical tree. Removing a control clears its old data, takes it out of layout and keeps it out of hit testing. Returning controls rebind to the new value. Regression tests cover unpinning and clicking after a change of labels.

The launcher now skips binding the same update options a second time when a caller already supplied feed settings. The Windows composite image adds the XML readers used by the installed lifecycle hooks, DataGrid and several small dependencies. The installation hooks still run before provider creation. No trimming or change to the updater policy is involved.

## Experimental package tradeoff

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

The four pairs ran at 77–99% measured host CPU utilization. Pairs 1 and 4 requested the lighter group but remained under heavy contention even after waiting. All four count as busy. The [load samples](load.csv) record the requested group and actual utilization. The light-group label does not establish a low-load run. Each build ran first twice. The [action series](series.csv), [summary](summary.csv) and [draw intervals](draws.csv) include every completed pass.

The following table shows median milliseconds for the first marked inter-draw gap per burst, median total burst duration and the longest inter-draw gap across all passes. The first value in each raw sequence measures time to the initial draw and is excluded from inter-draw calculations.

| List | Build | First gap | Repeat gap | First burst | Repeat burst | Worst gap | Gaps over 50 ms |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Previous | 443.9 | 144.8 | 2,439.4 | 1,040.7 | 1,203.4 | 209 / 368 |
| Issue | Candidate | 176.4 | 97.1 | 1,487.4 | 921.3 | 715.7 | 168 / 407 |
| Task | Previous | 55.4 | 37.6 | 664.5 | 562.6 | 567.6 | 102 / 392 |
| Task | Candidate | 33.8 | 30.6 | 733.1 | 596.6 | 320.6 | 93 / 376 |
| Review | Previous | 32.9 | 32.2 | 1,799.1 | 1,195.9 | 1,138.0 | 218 / 536 |
| Review | Candidate | 76.5 | 26.6 | 1,851.0 | 1,133.6 | 446.4 | 225 / 583 |

The first Issue gap improved in three of four pairs. The median repeat jump to the end fell from 242.7 to 174.5 ms and the return home from 249.4 to 162.2 ms. Task burst medians and the first Review burst got slower. Individual pauses still exceeded 318 ms. Do not compare the maximum directly with earlier experiments under different load. All 28 endpoint capture pairs matched byte for byte. All 268 paired action outcomes and target rectangles matched. The probe does not capture every intermediate frame.

## Lighter scroll comparisons

We ran the same desktop binaries in two additional pairs with initially idle processors and two pairs with normal scheduling. The first two used four processors starting at 0–0.3% utilization. The latter two used all 28, with 15.9–33.7% measured host utilization. All 28 additional capture pairs and 268 action and bounds pairs matched. In these four pairs the largest Issue gap was below 100 ms on the candidate. This is an observation on the test host, not a guarantee.

| Scheduling | Build | First Issue gap | Repeat gap | Longest gap | Over 50 ms |
| --- | --- | ---: | ---: | ---: | ---: |
| Four processors | Previous | 88.5 | 67.6 | 107.8 | 23 / 286 |
| Four processors | Candidate | 52.6 | 35.6 | 98.3 | 12 / 330 |
| Normal | Previous | 130.2 | 67.1 | 150.9 | 28 / 279 |
| Normal | Candidate | 51.5 | 34.0 | 85.2 | 11 / 338 |

See the [lighter processor group](lighter/) and [normal scheduling](normal/) for load, action and draw records. In normal scheduling the processor counter summarizes CPUs 0 through 15 and the host counter covers the entire machine.

## Decision on additional compilation

Runtime tests in this section use the experimental larger image, labeled resume. The primary [fixed-directory recheck](reopen.csv) disabled affinity restrictions. Further comparisons used four initially lightly loaded processors or normal scheduling. All timings are medians in milliseconds.

| Series | Pairs | Fresh previous | Fresh experiment | Reopen previous | Reopen experiment |
| --- | ---: | ---: | ---: | ---: | ---: |
| Fixed directories | 10 | — | — | 2,199.9 | 1,955.6 |
| [Fixed directories on initially lighter processors](lightopen.csv) | 6 | — | — | 551.2 | 555.2 |
| [New directories on initially lighter processors](lightnew.csv) | 4 | 1,218.0 | 2,346.3 | 603.8 | 686.2 |
| [New directories under normal scheduling](free.csv) | 6 | 1,166.5 | 1,227.6 | 569.4 | 601.7 |

Host load varied during the runs. The larger image won only five of ten unrestricted fixed-directory pairs, lost all four lighter first launches and lost five of six normal-scheduling reopens with new directories. The JIT reduction did not justify another 3.17 MB or establish a repeatable latency improvement. Revision 12751b44 therefore restores the 75d9619a compilation list. The single configuration binding and row recycling changes remain.

## Final package and startup recheck

The [final timing builds](shipping-packages.csv) are balanced (75d9619a) and lean (12751b44). Both include the same 273 application paths. The final installer is 92.54 MB versus 92.53 MB and the update is 84.99 MB versus 84.98 MB, a difference of 9,119 bytes in each format. The installed build uses the same compilation list as the baseline. These measurements exclude signing and running the setup UI.

We alternated order with unrestricted Windows scheduling in [eight fresh directory pairs](shipping-launch.csv), then reused the first pair of installed directories for [ten more reopen pairs](shipping-reopen.csv). All 52 processes exited successfully and the Velopack log entries confirmed the installed version. Times are median milliseconds with ranges.

| Scenario | Previous | Final | Faster final pairs |
| --- | ---: | ---: | ---: |
| First launch with new files and profile | 1,219.9 (894.3–1,428.2) | 1,093.5 (1,004.4–2,183.1) | 4 / 8 |
| Immediate reopen | 662.1 (478.4–1,905.2) | 625.9 (537.9–1,256.4) | 4 / 8 |
| Repeated reopen from fixed directories | 662.9 (526.7–972.5) | 639.2 (481.1–1,074.7) | 5 / 10 |

The medians were lower but each version won half the pairs. Load varied, including within pairs. The longest fresh launch and longest fixed-directory reopen increased. These results support retaining the smaller package. They do not establish a reliable speedup or resolve the startup tail. Measurements of the discarded larger image above should not be attributed to the final binary.
