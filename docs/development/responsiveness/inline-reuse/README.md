# Inline reuse, first scroll and startup

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) remains open. The [previous series](../row-reuse/README.md) included a 716 ms gap at about 94% host utilization. This follow-up measures delays between draws, launch to the first usable frame and the cost of reopening the same files. It includes both successful changes and the earlier attempt that still had a 685 ms gap. Compare builds **within** a series. A measured maximum is neither a bound nor an estimate of the frequency of rare stalls.

## Integrated desktop

Both builds use the compact pinned Issues, persistent native scrollbars and updated usage presentation from development. The pairedBusy and pairedQuiet series use ca6d0fa2. The fixed-processor tests and the installed builds include the subsequent Debug preview merge at 98f46d0d. It changes the bootstrap of the executable and adds Debug-only controls. To make Before, start at the corresponding revision and restore `ProjectRowList.cs`, `DesktopLauncher.cs`, `MainWindow.ChatInput.cs`, `MainWindow.axaml`, `MainWindow.axaml.cs` and `MarkdownTitle.cs` from 28090097. Remove `Deferred.cs` and `UiWorkScope.cs`, and restore just the IssueDepthMarker ItemsControl in WorkspaceBrowserView.axaml. Each scroll pair uses identical test assemblies and dependencies. The fixed-processor check reuses the earlier Before desktop DLL with the newer test harness. All desktop code added to the window and logo by the second merge is Debug-only. The [procedure below](#native-input-and-draws) describes each column. For these scrolling runs, try up to 80 samples before each pair, targeting host utilization at or below 65% with workers or 40% without, and 25% or less on the chosen processors. The compression workers stop after 115 seconds even if the process runs longer.

On Windows, the UI thread goes from Normal to AboveNormal during synchronous Avalonia setup and construction of the main window. The initial experiments also adjusted it during list measurement. A disposable scope restores the priority on return or exception. It leaves other priorities, non-Windows platforms and the CLI alone. No worker or processor affinity changes ship with the app. The final implementation keeps [Markdown title reuse, Issue markers and deferred layout](#what-changed). Only the pinned overlay reserves spare rows. The other lists build rows on demand.

### On-demand rows at 6a8d1ed3

The final version removes both the per-measurement priority changes and speculative row creation. The Release desktop DLL used here was built from 98f46d0d with the original ProjectRowList.cs restored, identical in production source to 6a8d1ed3. The shared test harness is from 98f46d0d. The fixed mask is 170 on both versions. These runs use up to ten load samples before each pair and proceed even if the target is missed. Busy here means the four processors have four extra compression workers. The baseline uses the same integrated UI without this follow-up's optimizations.

The [initial attempt](partial-actions.csv) stopped during the second Issue burst in the second baseline process. The first burst took 7,463 ms. Its [draw intervals](partial-draws.csv) include two gaps above 1,500 ms. The full series below restarted at pair 1. The third baseline timed out waiting for the fourth Issue burst and was retried on the same processor group. The [partial actions](retry-actions.csv) and [draws](retry-draws.csv) are separate. All reported distributions are conditional on completing the interaction. Neither failure is a zero-latency sample.

[Hashes](repeatBusy/builds.csv), [load](repeatBusy/load.csv), [draws](repeatBusy/draws.csv), [actions](repeatBusy/series.csv) and [summary](repeatBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 123.0 | 64.5 | 107.0 | 351.1 | 100 / 456 | 696.9 | 582.0 |
| Issue | After | 166.7 | 80.2 | 398.0 | 2206.9 | 209 / 504 | 1423.1 | 961.4 |
| Task | Before | 25.7 | 33.1 | 52.4 | 199.0 | 27 / 463 | 548.1 | 522.8 |
| Task | After | 24.2 | 19.7 | 142.3 | 355.2 | 63 / 534 | 867.9 | 513.0 |
| Review | Before | 27.0 | 30.2 | 233.9 | 1114.8 | 133 / 575 | 1361.8 | 899.9 |
| Review | After | 27.9 | 22.6 | 199.2 | 1225.8 | 157 / 543 | 944.8 | 640.5 |

All 268 paired action outcomes and target rectangles matched, as did all 28 paired screenshots. Actual host load ranged from 26 to 98%, with large changes within pairs. The fourth candidate started with the host at 98% and outlasted the 115 second workers. It took 17.4 seconds to reach the probe startup marker and 12.3 seconds to display the project. This is the test process with fixtures, separate from the installed launch measurement.

Repeated Task and Review bursts finished sooner at the median. Repeated jumps to the end fell from 99.5 to 75.8 ms and 108.0 to 57.8 ms respectively. Repeated Issue jumps rose from 152.8 to 201.4 ms. Issue and Task P95 were worse. Review P95 fell, but the longest Review gap increased. The Issue maximum of 2,207 ms came from pair 4. This exercise did not establish a reliable fix for long stalls under processor saturation.

### On-demand rows without extra workers

On the same four processors, without extra load, host utilization was 50–59%. All 268 action pairs and 28 paired images matched. Issue's first gap fell from 169 to 74 ms. The worst Issue and Review gaps decreased. Task's maximum grew by 3 ms and the first Review gap by 2.7 ms. All three P95 values changed by less than 1.3 ms.

[Hashes](simpleQuiet/builds.csv), [load](simpleQuiet/load.csv), [draws](simpleQuiet/draws.csv), [actions](simpleQuiet/series.csv) and [summary](simpleQuiet/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 168.9 | 51.5 | 67.1 | 219.4 | 56 / 513 | 563.8 | 511.3 |
| Issue | After | 73.5 | 34.6 | 68.4 | 136.5 | 46 / 571 | 503.1 | 502.5 |
| Task | Before | 16.9 | 16.6 | 31.7 | 113.7 | 7 / 720 | 491.6 | 500.0 |
| Task | After | 16.6 | 16.7 | 30.9 | 116.5 | 9 / 726 | 492.5 | 499.0 |
| Review | Before | 15.4 | 17.9 | 67.8 | 276.1 | 53 / 584 | 666.6 | 503.4 |
| Review | After | 18.1 | 17.3 | 68.0 | 183.3 | 49 / 600 | 593.0 | 510.9 |

See [default Windows scheduling and packaged startup](windows/README.md) for the same application code without the four-processor restriction on scrolling. The [PR](https://github.com/TedToolkit/DevAgents/pull/159) tracks subsequent checks after integrating #153. The integrated launch measurements below used the previous list policy. Test builds do not alter the user's installation.

## Intermediate measurements

### Lighter desktop

Host usage was 8.7–11.4% except for the last baseline process at 38.1%. All 268 action pairs and 28 paired captures matched. P95 fell on each list but the first Task and Review gaps rose by about 8 ms. Review's first burst took 38 ms longer. The repeated Issue end and home actions fell from 64.5 and 65.8 ms to 48.7 and 49.4 ms. Repeated Task and Review jumps stayed within 0.5 ms of their original medians.

[Hashes](pairedQuiet/builds.csv), [load](pairedQuiet/load.csv), [draws](pairedQuiet/draws.csv), [actions](pairedQuiet/series.csv) and [summary](pairedQuiet/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 48.9 | 34.5 | 44.7 | 146.0 | 22 / 666 | 500.2 | 499.8 |
| Issue | After | 50.9 | 34.0 | 34.5 | 100.5 | 20 / 709 | 504.4 | 499.2 |
| Task | Before | 17.3 | 16.6 | 33.6 | 142.8 | 15 / 710 | 500.4 | 500.1 |
| Task | After | 25.0 | 16.5 | 25.6 | 57.4 | 3 / 758 | 495.6 | 499.2 |
| Review | Before | 16.5 | 16.7 | 50.6 | 126.3 | 38 / 638 | 498.6 | 499.9 |
| Review | After | 24.5 | 16.4 | 33.7 | 54.8 | 6 / 715 | 536.7 | 499.5 |

As a sensitivity check, the first three pairs alone give P95 values of 39.8 to 35.2 ms for Issue, 32.9 to 30.0 ms for Task and 36.7 to 33.7 ms for Review. The worst Task gap in those three pairs increased from 52.3 to 57.4 ms. The table includes all four pairs.

### Varying host load with four busy processors

The first attempt [timed out](timeout.csv) on the new build while waiting for the startup frame. The 26,986 ms elapsed value includes test setup, dispatch and a failed wait. It is not a measured installed launch. There were no candidate scroll samples from this attempt. The repeated test kept the same interaction timeout and waited longer for a lighter host before each pair.

The selected processors averaged 97–100% busy in the completed runs. The host utilization differed between builds by 47.5 percentage points in pair 1 and by 22.5 in pair 2. The first baseline outlasted the compression workers. The worst Issue gap came from that run. The worst new Task and Review gaps came from pair 2. Task and Review P95 increased in this series. The first Issue gap also grew. These results do not show that the earlier 716 ms stalls have been eliminated.

[Hashes](pairedBusy/builds.csv), [load](pairedBusy/load.csv), [draws](pairedBusy/draws.csv), [actions](pairedBusy/series.csv) and [summary](pairedBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 53.0 | 49.8 | 329.3 | 2478.7 | 146 / 555 | 505.9 | 525.9 |
| Issue | After | 86.2 | 35.2 | 79.7 | 201.1 | 57 / 488 | 556.0 | 515.1 |
| Task | Before | 19.4 | 18.2 | 59.0 | 364.9 | 42 / 562 | 502.6 | 508.6 |
| Task | After | 19.5 | 18.6 | 142.2 | 1001.4 | 103 / 447 | 539.9 | 508.9 |
| Review | Before | 26.8 | 18.3 | 90.3 | 771.5 | 96 / 610 | 555.1 | 532.0 |
| Review | After | 19.0 | 18.6 | 224.7 | 1237.1 | 150 / 524 | 634.9 | 579.1 |

All 268 action pairs matched in outcome and target geometry. Of 28 paired captures, 26 matched byte for byte. On pair 2 the Issue 5 title showed hover colors at the end of the list on the new build. The scrollbar thumb also differed in both Issue images, confined to x=567–574 at home. Neither the pointer nor the scrollbar animation is synchronized by the probe.

### Fixed processors with per-measurement priority changes

To test the mixed results, the next series holds the mask at 170 (logical processors 1, 3, 5 and 7). It targets at most 38% host usage before adding the four workers. During the first three pairs host utilization varied between 22 and 35%. Pair 4 overlapped compilation on the host. All 268 pairs of actions and 28 paired images matched.

[Hashes](steadyBusy/builds.csv), [load](steadyBusy/load.csv), [draws](steadyBusy/draws.csv), [actions](steadyBusy/series.csv) and [summary](steadyBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 62.2 | 50.5 | 97.9 | 264.7 | 74 / 498 | 594.6 | 547.7 |
| Issue | After | 49.3 | 51.6 | 192.7 | 787.0 | 96 / 430 | 610.7 | 542.0 |
| Task | Before | 15.2 | 17.9 | 49.4 | 131.1 | 20 / 540 | 504.3 | 505.4 |
| Task | After | 50.4 | 33.4 | 238.7 | 976.7 | 117 / 382 | 877.4 | 617.4 |
| Review | Before | 19.5 | 17.9 | 69.1 | 152.3 | 58 / 567 | 770.9 | 528.2 |
| Review | After | 29.6 | 32.5 | 283.0 | 1131.9 | 253 / 568 | 3101.8 | 1411.5 |

Even excluding the fourth pair, P95 increased on all three lists. The higher priority during every list measurement did not consistently help the delays between draws. The next test removes that override while retaining the brief startup scopes.

### Retaining only the extra row

The normalBusy and normalQuiet series use 98f46d0d without the ProjectRowList.MeasureOverride priority change. They still create one extra offscreen row on idle. The fixed processor mask and workload are unchanged. For the busy run, both builds inherited DOTNET_PROCESSOR_COUNT=5 from the local build shell. Each process still had four logical processors. Both settings matched on every action and target rectangle. All busy captures matched. In the group without extra workers, 27 of 28 matched, with 48 changed pixels in the Review scrollbar thumb at home in pair 1.

With workers, Task and Review P95 were higher than Before and Review still had an 817 ms delay.

[Hashes](normalBusy/builds.csv), [load](normalBusy/load.csv), [draws](normalBusy/draws.csv), [actions](normalBusy/series.csv) and [summary](normalBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 64.5 | 51.2 | 93.3 | 370.4 | 81 / 484 | 640.8 | 547.7 |
| Issue | After | 56.5 | 46.9 | 88.7 | 624.9 | 63 / 516 | 568.0 | 539.2 |
| Task | Before | 16.6 | 20.4 | 69.9 | 178.1 | 55 / 464 | 552.6 | 512.6 |
| Task | After | 17.0 | 18.0 | 93.5 | 396.0 | 65 / 437 | 505.4 | 523.6 |
| Review | Before | 22.3 | 18.3 | 100.3 | 353.3 | 81 / 517 | 742.7 | 546.4 |
| Review | After | 17.4 | 33.5 | 216.4 | 816.7 | 201 / 578 | 960.0 | 565.3 |

Without workers, the host was 34–47% busy for the first three pairs and 88–89% in the last pair. The group is labeled light in the raw data because no workers ran. There is no consistent first-gap improvement from reserving the additional row. The final implementation removes that reservation too.

[Hashes](normalQuiet/builds.csv), [load](normalQuiet/load.csv), [draws](normalQuiet/draws.csv), [actions](normalQuiet/series.csv) and [summary](normalQuiet/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 57.9 | 35.5 | 50.8 | 164.4 | 34 / 623 | 517.9 | 499.6 |
| Issue | After | 59.7 | 35.4 | 52.6 | 172.3 | 38 / 619 | 497.9 | 501.3 |
| Task | Before | 18.1 | 16.6 | 32.4 | 86.4 | 5 / 746 | 499.1 | 499.7 |
| Task | After | 30.3 | 17.3 | 32.8 | 117.9 | 9 / 729 | 493.1 | 500.6 |
| Review | Before | 17.4 | 17.9 | 53.4 | 144.1 | 40 / 624 | 549.7 | 502.9 |
| Review | After | 17.2 | 16.6 | 50.1 | 189.2 | 33 / 644 | 528.7 | 500.0 |

### Installed startup at 98f46d0d

Both [unsigned timing packages](merged-packages.csv) use the original smaller composite compilation list and exactly the same 273 application file paths. Setup changed from 92,559,112 to 92,558,791 bytes. The full update changed from 85,014,792 to 85,014,471 bytes. A 321 byte change is negligible. There are no new shipped dependencies or changes to packaging or signing.

The [launch method](#windows-x64-package-and-launches) below applies to the [new paths and immediate reopens](merged-launch.csv) and [fixed installation directories](merged-reopen.csv). The additional [default affinity series](default-launch.csv) leaves Windows free to schedule the app across the original process mask without load workers. Its group readings cover processors 0–15 only. All timings use the first marked draw with the settings control visible. These launches use installed files and isolated profiles, with no system reboot or cache purge.

| Group | Launch type | Before median (range), ms | After median (range), ms | Faster after |
| --- | --- | ---: | ---: | ---: |
| No added load | Fresh | 887.9 (846–989) | 877.1 (804–1115) | 3 / 4 |
| No added load | Immediate reopen | 530.1 (468–941) | 453.2 (441–604) | 4 / 4 |
| No added load | Fixed directories | 480.3 (477–490) | 450.6 (441–461) | 4 / 4 |
| Busy | Fresh | 1339.6 (1266–1585) | 1209.4 (1188–1300) | 4 / 4 |
| Busy | Immediate reopen | 1061.0 (921–1237) | 845.4 (772–933) | 4 / 4 |
| Busy | Fixed directories | 1010.7 (982–1057) | 858.1 (765–1004) | 3 / 4 |
| Default affinity | Fresh | 843.5 (771–1015) | 849.9 (771–929) | 3 / 8 |
| Default affinity | Immediate reopen | 466.2 (434–576) | 490.2 (421–549) | 3 / 8 |
| Default affinity | Fixed directories | 517.6 (447–893) | 492.8 (435–849) | 12 / 16 |

All 112 integrated launches exited successfully and reported the installed test version in Velopack logs. Within the four-processor runs, immediate reopens improved in eight out of eight pairs. In the busy group the platform and window construction phases on reopen fell from 264 to 160 ms and 181 to 113 ms. One initially light reopen used 87% of the selected processors.

At default affinity, the new immediate reopen median increased by 24 ms. Median host utilization during these reopens was 12.8% before and 19.4% after. To check repeatability, the [16 additional pairs](default-reopen.csv) used the same first installation directories from the default series and waited up to eight 1.5 second samples targeting less than 19% host load. The new version won 12 pairs, this time at lower median host utilization (17.1% vs 21.5%). Neither series establishes a guaranteed speedup. The earlier 2.18 second launch did not recur in these installed runs. Much longer delays occurred in the earlier contention tests below.

## Scheduling check before integration

The second pass compares 28090097 with 4d1553b5, which includes the scheduling scope. These builds still have the original pinned layout. All 56 paired captures were identical, and all 536 pairs of actions matched in outcome and target geometry.

### Four compression workers

Selected processors averaged 97–100% busy. The previous build had a 2,077 ms Issue gap on the third pair. Task and Review P95 also fell. The durations of repeated Task bursts were within 3 ms of each other.

[Hashes](scopeBusy/builds.csv), [load](scopeBusy/load.csv), [draws](scopeBusy/draws.csv), [actions](scopeBusy/series.csv) and [summary](scopeBusy/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 68.4 | 36.3 | 306.2 | 2077.0 | 134 / 494 | 613.6 | 524.4 |
| Issue | After | 54.4 | 37.9 | 66.6 | 131.2 | 58 / 543 | 516.6 | 506.8 |
| Task | Before | 20.6 | 17.9 | 48.1 | 155.0 | 24 / 604 | 509.0 | 504.7 |
| Task | After | 18.7 | 18.0 | 37.4 | 134.0 | 18 / 644 | 502.5 | 506.9 |
| Review | Before | 22.9 | 18.4 | 86.5 | 480.5 | 76 / 536 | 577.8 | 548.0 |
| Review | After | 16.9 | 17.9 | 58.4 | 164.7 | 43 / 598 | 523.4 | 518.3 |

### Concurrent builds

No additional compression threads ran in this group. The host was 71–97% busy during the tests despite the four selected processors starting at 3–20%. Treat this as a separate contention check. Review's first gap increased even as the overall P95 fell.

[Hashes](scopeQuiet/builds.csv), [load](scopeQuiet/load.csv), [draws](scopeQuiet/draws.csv), [actions](scopeQuiet/series.csv) and [summary](scopeQuiet/summary.csv).

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Before | 82.5 | 85.7 | 308.0 | 1099.8 | 158 / 418 | 706.0 | 695.2 |
| Issue | After | 63.7 | 38.8 | 80.8 | 252.1 | 49 / 523 | 510.5 | 520.2 |
| Task | Before | 24.1 | 38.0 | 132.8 | 585.9 | 81 / 445 | 728.4 | 529.4 |
| Task | After | 17.7 | 18.2 | 38.3 | 210.2 | 22 / 628 | 515.0 | 502.7 |
| Review | Before | 30.5 | 27.3 | 177.6 | 650.4 | 144 / 556 | 1521.0 | 814.7 |
| Review | After | 35.6 | 19.2 | 90.6 | 314.8 | 75 / 553 | 629.3 | 595.5 |

### Startup before integration

[Timing packages](setup-packages.csv), [launch and reopen](setup-launch.csv) and [fixed directories](setup-reopen.csv). The builds are lean and scope. The host was busy even without added workers. High contention improved the median platform initialization time from 1,366 to 486 ms on fresh paths. Immediate reopen slowed on all four pairs without added workers. In the slowest fixed-directory example (pair 4), 2,002 ms passed before entry to managed code. The immediate reopen in busy pair 7 took 8,700 ms at 96% host load, including 3,104 ms from tray setup to the window opening. These outliers remain in the data.

| Group | Launch type | Before median (range), ms | After median (range), ms | Faster after |
| --- | --- | ---: | ---: | ---: |
| No added load | Fresh | 2036.0 (1622–2434) | 1915.8 (1574–2671) | 3 / 4 |
| No added load | Immediate reopen | 1105.8 (812–1584) | 1474.0 (937–1617) | 0 / 4 |
| No added load | Fixed directories | 1366.9 (806–3230) | 1739.8 (873–7154) | 2 / 4 |
| Busy | Fresh | 3619.0 (3334–4507) | 2674.2 (2094–7826) | 3 / 4 |
| Busy | Immediate reopen | 3740.9 (2757–6234) | 1890.0 (1545–8700) | 3 / 4 |
| Busy | Fixed directories | 1691.9 (1492–1996) | 1253.8 (1134–1390) | 4 / 4 |

## First attempt before the scheduling change

This section compares 28090097 with 6900082d. The four workers in this first scroll test had a 75 second safety limit.

## What changed

- Each Markdown title still parses its current value with Markdig. It updates runs and nested spans in place where their types match, clears obsolete formatting and discards a changed suffix. No document or row cache grows with the number of items.
- The Issue depth markers use the same bounded set of metadata controls as labels. In this intermediate version, the first time a virtualized project list creates row zero, it schedules one more row at idle if the list is still visible at home and has another item. It measures the template and clears its data. Emptying a normal list, changing its template or detaching the list releases any outstanding reservation. The separate sticky header limit is unchanged.
- Chat content, the composer and the image viewer are still constructed in the window's XAML namescope. A panel attaches its named child once at the existing activation point. This eliminates the initial add and remove cycle. Active chats attach immediately, inactive chats still attach at idle, and image detail attaches on demand.
- Regression checks cover title reuse, changed formatting, escaped text, stale filters, attachment on an active session and releasing rows after the list is emptied.

## Native input and draws

Follow the [complex scroll procedure](../continuous/README.md#continuous-input-with-complex-rows). Use one Release test assembly for both builds and replace only the baseline desktop DLL. Run `build/measure-desktop.ps1 -ComplexLists -Pairs 4` with the baseline DLL and a new output directory for each setting. The timings here use these additional controls around the same native probe.

1. Sample logical CPUs 0–15 for 1.5 s. Select the four least busy and let both child processes inherit the same affinity mask. Wait for up to 24 samples targeting 25% or less before each pair and record actual load. Run the old binary first on odd pairs, the new one first on even pairs.
2. For the additional load series run four threads on that mask compressing an in-memory copy of DevAgents.Application.dll to a null stream using Deflate at Fastest. Start 1.4 s before launching each process and stop on exit, with a 75 s safety limit. The group and host averages include the entire process. This machine was shared with other workloads.
3. Drive the actual ScrollViewer in a 1280 × 800 window at 100% scaling. Each process exercises 1,000 Issues, 500 Tasks and 1,000 Reviews with seven bursts per list and end/home jumps between bursts. Each burst schedules 30 updates at 16 ms intervals. The harness sends offsets through the UI dispatcher and measures render callbacks, so input can be coalesced. It does not simulate a physical wheel driver.
4. The first value in each draw sequence is latency to the initial draw. Exclude it from inter-draw gaps. First and repeat are medians of the first inter-draw gap in the first and remaining bursts. P95 uses nearest rank across every inter-draw gap. Burst times include the 464 ms scheduled input. Times are in milliseconds. Check both burst duration and gaps, since a lower number of long gaps can also mean fewer frames were drawn.

### Initially lighter processors

[Binary hashes](edgeLight/builds.csv), [load](edgeLight/load.csv), [draws](edgeLight/draws.csv), [actions](edgeLight/series.csv) and [summary](edgeLight/summary.csv). Group utilization before each pair was 0–9.4%. Host utilization during these runs was 22–39%.

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Previous | 43.2 | 34.7 | 48.5 | 103.0 | 22 / 666 | 495.1 | 500.3 |
| Issue | New | 50.6 | 34.3 | 40.7 | 84.2 | 17 / 671 | 489.8 | 499.7 |
| Task | Previous | 17.6 | 16.7 | 22.5 | 82.0 | 1 / 760 | 491.7 | 499.7 |
| Task | New | 24.8 | 16.8 | 32.5 | 100.1 | 3 / 742 | 491.2 | 499.4 |
| Review | Previous | 24.7 | 17.0 | 33.9 | 66.9 | 7 / 689 | 493.5 | 500.0 |
| Review | New | 17.1 | 16.8 | 38.2 | 83.3 | 10 / 682 | 497.9 | 499.6 |

Repeated jumps to the end of Issues fell from 65.8 to 48.6 ms. The first Issue and Task gaps rose, and both Task and Review had longer maximum gaps. Repeated jumps to the end of Tasks rose from 32.2 to 40.0 ms. The first Review jump rose from 31.2 to 47.0 ms. Repeat burst times changed by less than 1 ms on all lists.

### Sustained processor contention

[Binary hashes](busy/builds.csv), [load](busy/load.csv), [draws](busy/draws.csv), [actions](busy/series.csv) and [summary](busy/summary.csv). Selected processors averaged 99.4–100% busy, with 22–59% host usage. Other tasks, including local verification during the early pairs, ran on the same machine. The longest process ran close to the worker limit.

| List | Build | First | Repeat | P95 | Worst | Over 50 ms | First burst | Repeat burst |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Issue | Previous | 56.8 | 37.3 | 65.6 | 151.0 | 47 / 547 | 576.8 | 518.7 |
| Issue | New | 89.7 | 57.0 | 161.8 | 684.9 | 108 / 471 | 602.2 | 631.1 |
| Task | Previous | 13.7 | 32.5 | 134.1 | 718.9 | 88 / 458 | 505.0 | 522.3 |
| Task | New | 35.5 | 33.5 | 134.0 | 451.8 | 78 / 438 | 512.6 | 520.5 |
| Review | Previous | 24.5 | 33.2 | 277.6 | 1,130.4 | 208 / 534 | 1,770.0 | 590.9 |
| Review | New | 27.8 | 17.2 | 85.3 | 234.3 | 97 / 549 | 973.7 | 547.6 |

Issue scrolling regressed in this series. The worst new gap came from pair 3, second burst. The worst previous Task and Review gaps both came from pair 4. The shared machine changed load substantially during some pairs, so the maxima alone cannot establish a reliable change in either direction.

Across both groups all 48 list endpoint comparisons matched byte for byte. The 536 pairs of actions also matched in outcome and target geometry. Seven of eight welcome captures matched. In the first busy pair only the Ask card differed, within x=910–1260 and y=110–165. The baseline showed its hover colors. The native probe does not control the physical pointer or compare intermediate frames.

## Windows x64 package and launches

The [unsigned timing packages](packages.csv) both have the same 273 application file paths and use the same compilation list. Setup changed from 92,536,635 to 92,531,340 bytes. The full update changed from 84,992,315 to 84,987,020 bytes. The small differences are for these instrumented binaries. There is no change to the signing, installer or release policy.

Use the [installed launch procedure](../startup-scroll/README.md#launch-distribution) on both builds with the same isolated child environment. The baseline is labeled lean and the new build edge. A timer starts before process creation and ends at the first marked draw with the settings button visible. New launches use unbuffered copies and empty profiles. The immediate reopen reuses those files and settings. The fixed-directory series uses the first pair of installed directories. These checks do not simulate an OS reboot, purge the disk cache or use live accounts.

For [new files and immediate reopens](launch.csv), alternate build order within each group and use the same four logical processors within a pair. For the busy condition start the four compression threads 1.4 s before each build and stop them after its reopen. In the [fixed-directory series](reopen.csv) the workers run for both versions of a pair. Busy means contention on those four processors. Host and group load during each launch includes the post-draw wait before exit.

All 48 processes exited successfully and reported the installed version. The scheduling group describes the requested load and pre-run measurement. Even without synthetic load the selected processors reached 84% on one reopen. The busiest runs also had long delays before entering managed code. The version with the UI changes ran at higher median host load on fresh paths. Some fixed-directory runs had lower contention on the new build. The medians below cannot establish a general launch speedup.

| Group | Launch type | Previous median (range), ms | New median (range), ms | Faster new pairs |
| --- | --- | ---: | ---: | ---: |
| Initially lighter | Fresh | 1,472.8 (1,182–1,891) | 1,649.2 (1,190–3,170) | 1 / 4 |
| Initially lighter | Immediate reopen | 1,074.5 (799–3,027) | 756.0 (615–1,914) | 3 / 4 |
| Initially lighter | Fixed directories | 736.7 (680–941) | 670.6 (637–1,183) | 3 / 4 |
| Busy | Fresh | 2,449.8 (1,683–3,503) | 3,813.0 (2,161–5,692) | 1 / 4 |
| Busy | Immediate reopen | 1,657.3 (1,187–2,217) | 1,862.2 (1,551–3,580) | 2 / 4 |
| Busy | Fixed directories | 1,323.8 (1,077–1,845) | 1,125.4 (618–1,434) | 3 / 4 |
