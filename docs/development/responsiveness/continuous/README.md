# Continuous scrolling and packaged startup

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) covers the [whole desktop audit](../README.md). This follow-up compares ebbeab7b with the next optimizations on Windows x64. The timing samples come from local, interactive Release processes. Keep comparisons within each pair of builds. Machine load, JIT compilation and file caching vary between runs.

## Scrolling

A .NET sampling trace of the complex scenario showed the UI thread repeatedly attaching recycled controls to the logical tree and applying styles during measurement. The virtualizing panel now moves a lightweight visual host. A row used again during the same layout pass retains its logical parent. After layout the list releases unused rows and clears both data contexts. Small metadata lists reuse their template controls by position and remove surplus controls. Pinned issue headers retain unchanged ancestors.

The simple scenario measured 2f8c6f89. The complex scenario measured 8ad714d4, which also clears unused host data and reuses the project row implementation for the pinned overlay. Tests check that a recycled label displays the current text and command parameter. The launcher runs in a separate experiment. Use the [paired runner](../../../../build/measure-desktop.ps1) following the [audit instructions](../README.md#how-to-reproduce). Run once with `-LargeLists` and once with `-ComplexLists`, with fresh output directories. Each scenario uses three baseline/candidate pairs with the same Release test assembly, 1280 × 800 DIPs at 100% scale, 1,000 issues, 500 tasks and 1,000 reviews. The fixture uses disposable workspaces and simulated external services.

Each list has one first pass and six repeats per process. All times are milliseconds. The first and repeat columns are medians. Maxima pool all passes. End and home require realization of the last and first rows respectively. The captures taken after those transitions and at welcome matched byte for byte across all 42 pairs. All 843 paired target bounds and outcomes matched across 1,686 observations. These checks cover endpoints and do not establish visual equality of every intermediate frame.

### Simple lists

Each pass starts with eight 96-DIP increments. Each waits for a marked draw before sending the next input. See [assembly hashes](simple-builds.csv), [raw timings](simple-series.csv) and [sample counts and ranges](simple-summary.csv).

| Action | First before | First after | Repeat before | Repeat after | Max before | Max after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| project | 809.7 | 765.9 | — | — | 833.5 | 945.7 |
| IssueList-step | 86.8 | 21.2 | 49.4 | 17.8 | 189.9 | 126.9 |
| IssueList-end | 413.9 | 48.1 | 173.4 | 49.3 | 530.9 | 112.1 |
| IssueList-home | 399.0 | 54.7 | 157.5 | 62.8 | 449.8 | 109.8 |
| TaskList-step | 17.2 | 16.8 | 16.7 | 17.2 | 82.4 | 114.6 |
| TaskList-end | 198.3 | 46.8 | 82.2 | 47.3 | 215.6 | 81.3 |
| TaskList-home | 87.0 | 62.0 | 83.5 | 49.8 | 116.5 | 116.0 |
| ReviewList-step | 23.5 | 16.3 | 30.7 | 16.7 | 117.9 | 83.6 |
| ReviewList-end | 132.9 | 84.3 | 148.3 | 35.2 | 182.1 | 99.6 |
| ReviewList-home | 153.3 | 42.4 | 149.6 | 32.6 | 215.4 | 79.2 |

The first task jump improved in all three pairs. Repeated incremental task scrolling stayed close to one 60 Hz refresh period. Task increments over 50 ms increased from 1 to 7 out of 168. Issue increments over that threshold fell from 88 to 49 and review increments from 25 to 6. First project selection still has a long tail.

### Continuous input with complex rows

The [complex fixture](../../../../tests/DevAgents.Tests/Desktop/DesktopInteractionProbe.cs) includes three-level issue groups, one to four labels, two assignees, alternating custom fields, mixed row heights and Markdown titles of varied lengths across all lists. The [recorder](../../../../tests/DevAgents.Tests/Desktop/NativeInteractionRecorder.cs) schedules 30 absolute 36-DIP steps at 16 ms intervals from a worker, independently of rendering. It posts to the UI dispatcher at input priority. The final requested offset is 1,080 DIPs. Each burst includes the scheduled 464 ms input window and waits for the final marked draw. Zero dispatch time in the burst rows indicates no separate synchronous dispatch measurement. The probe drives the real ScrollViewer without generating OS wheel events.

| Action | First before | First after | Repeat before | Repeat after | Max before | Max after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| project | 809.8 | 872.1 | — | — | 1130.5 | 999.6 |
| IssueList-burst | 1627.9 | 722.7 | 691.6 | 549.2 | 2811.6 | 734.4 |
| IssueList-end | 348.0 | 98.6 | 240.4 | 116.8 | 1659.5 | 165.3 |
| IssueList-home | 289.6 | 122.3 | 240.5 | 98.7 | 612.6 | 219.6 |
| TaskList-burst | 489.3 | 486.3 | 499.2 | 499.5 | 530.3 | 512.9 |
| TaskList-end | 97.5 | 62.0 | 95.3 | 44.2 | 115.6 | 104.7 |
| TaskList-home | 105.5 | 57.2 | 84.3 | 33.3 | 116.1 | 65.7 |
| ReviewList-burst | 497.7 | 504.5 | 505.1 | 500.5 | 1133.6 | 549.8 |
| ReviewList-end | 131.9 | 30.9 | 148.5 | 31.5 | 915.6 | 66.5 |
| ReviewList-home | 156.7 | 30.6 | 150.0 | 33.2 | 538.5 | 82.9 |

[Per-burst draw intervals](draws.csv) include time to first draw as the first number. Subsequent numbers are elapsed times between distinct marked draws, excluding input updates coalesced before a draw. Counts of long intervals and maxima below exclude the first draw. These measurements cannot establish physical display timing or the number of dropped GPU frames.

| List | Build | First draw median | Median draws per burst | Intervals over 50 ms | Longest interval |
| --- | --- | ---: | ---: | ---: | ---: |
| IssueList | baseline | 17.3 | 14.0 | 127 / 290 | 1167.7 |
| IssueList | candidate | 16.3 | 15.0 | 62 / 321 | 251.9 |
| TaskList | baseline | 15.1 | 27.0 | 10 / 540 | 84.3 |
| TaskList | candidate | 16.7 | 28.0 | 3 / 562 | 85.9 |
| ReviewList | baseline | 16.9 | 23.0 | 39 / 463 | 181.8 |
| ReviewList | candidate | 16.7 | 24.0 | 33 / 468 | 99.1 |

[Assembly hashes](complex-builds.csv), [raw timings](complex-series.csv) and [sample counts and ranges](complex-summary.csv) include all completed pairs. Complex issue scrolling shows fewer long gaps, though jumping across groups with variable heights can still take hundreds of milliseconds. Task and review burst durations mostly track the input schedule. The longest task interval increased slightly, and first project selection was slower at the median. The baseline included a 1,168 ms gap, so use the distribution alongside the maximum. Recheck these paths under simultaneous live refresh and worker contention as part of [#142](https://github.com/TedToolkit/DevAgents/issues/142).

### Earlier complex run

A separate three-pair comparison with 2f8c6f89 preceded the switch to shared row containers in the pinned overlay. Median repeated jumps to the end of the complex issue list took 272 ms before and 230 ms after. The maximum inter-draw gap in that candidate was 252 ms, similar to the later result. The final comparison shows faster jumps, but still has stalls during continuous input. The runs used different processes and baseline performance varied, so they do not isolate the cost of a single change. See the earlier [builds](pilot-builds.csv), [raw timings](pilot-series.csv), [summary](pilot-summary.csv) and [draw intervals](pilot-draws.csv).

## Windows x64 installed layout

The [pilot trace](launch-pilot.csv) uses ebbeab7b for both builds and switches the candidate to composite ReadyToRun. In three pairs the median first launch fell from 889 to 810 ms and the median reopen fell from 612 to 419 ms. The [final comparison](launch.csv) pairs ebbeab7b with f4007f46. In addition to the publish setting, the latter loads desktop preferences, agent activity and the persisted updater state on the existing service initialization worker. Installation hooks still run before service creation. The launcher joins the worker before resolving the workspace view model. The updater still reconciles prior installation state and honors disabled updates.

| Profile | Before | After | Reduction |
| --- | ---: | ---: | ---: |
| new | 884.5 (858.7–997.7) | 788.5 (773.4–2357.3) | 10.9% |
| reopened | 614.6 (603.8–950.2) | 421.0 (408.6–719.8) | 31.5% |

Times are medians with ranges, in milliseconds, from starting the process to the first marked render-thread draw with the settings button visible. Six pairs used each build first three times. A first launch uses a new unbuffered copy of the package payload and empty user data. Reopening uses the same files and profile. This exercises installed startup with an initially untouched executable path. It cannot guarantee an OS-wide cold cache. The host was neither rebooted nor subjected to system cache purges.

The sixth pair included a 2,357 ms candidate first launch. The cause is unresolved. A [four-pair recheck](launch-recheck.csv) with the same packages and alternating order yielded 762–842 ms for the candidate. Including the outlier, across all ten pairs the first-launch medians were 883.9 and 788.5 ms and reopen medians were 611.8 and 421.1 ms. Both comparisons improved in nine of ten pairs. All 40 processes returned zero and all 40 Velopack log entries confirmed the installed test version.

To reproduce on an interactive Windows x64 desktop, use the [isolated launch procedure](../README.md#isolated-executable-launch) with these adjustments.

1. In both disposable source copies, use the same timing marker, isolated directory reads and child environment. Build with `build/publish.ps1 -RuntimeIdentifier win-x64 -Version 0.1.0 -OutputDirectory dist` in the respective copy. Set the test profile root for the version check too. The timing builds disable analyzers, signing and shortcuts and use the test package ID DevAgentsTiming142. Do not distribute them.
2. Check the full package SHA-256 against the feed. Extract the Velopack package to a staging directory. For each build and pair, copy lib/app into an empty app/current directory with `robocopy /E /J` and place the bundled Squirrel.exe at app/Update.exe. Launch app/current/DevAgents.exe directly with its own working directory. Confirm that the Velopack log recognizes the manifest and installed version. Keep the first and second timestamps separate and require exit code zero.
3. Alternate which build starts each pair. Use the [package hashes](packages.csv) to identify the measured binaries. The pilot candidate is labeled composite. The production release jobs independently package and smoke-test uninstrumented binaries.

The Windows x64 timing package grew from 87.5 to 113.7 MB, about 30%. Composite compilation also costs more build time and memory. Other release targets retain their original compilation settings. These samples exclude setup UI, shell registration, signing and antivirus reputation, reboot-cold system files, real accounts and populated workspaces. [#142](https://github.com/TedToolkit/DevAgents/issues/142) remains open for those conditions and the other gaps in the audit.
