# Pinned rows and Windows package size

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) follows up on the [continuous input and launch measurements](../continuous/README.md). These comparisons use a47600fa as baseline and 88e3e396 as the desktop candidate. The final packaging revision is 7f166ee6. Local Windows x64 Release runs use .NET SDK 11.0.101. Compare builds within an experiment. Background work and file caching vary between runs.

## Pinned rows

The previous 251.9 ms gap occurred between the first two marked draws of an Issue scroll burst. Scrolling from home can create multiple full interactive header rows at once. Reusing a styled row within one layout pass still left work when returning to the top and pinning the same rows again.

The overlay now keeps up to three styled templates while attached. It releases the old data and removes the rows from the visual tree when unpinned. At the top of a scrollable list, it can prepare one unbound template per idle callback for consecutive leading parent issues. Immediate input does not wait for these callbacks. The virtualizing panel can still request an unprepared row. Task, Review and the main Issue list do not reserve rows.

We ran the [same complex scenario](../continuous/README.md#continuous-input-with-complex-rows) with `build/measure-desktop.ps1 -ComplexLists -Pairs 3` and the baseline desktop assembly. The probe drives the live ScrollViewer in a 1280 × 800 window at 100% scaling. Each process scrolls each list seven times with 30 scheduled inputs over 464 ms per burst, jumping to the end and back home between bursts. The fixture includes nested groups, varied metadata and mixed row heights. It allows 200 ms after the list becomes available before the first burst. Results do not characterize input arriving before idle.

In the [draw records](draws.csv), the first number is latency to the first marked draw. Subsequent numbers are intervals between distinct marked draws. First and repeat gap columns show the median interval between the first two draws for the first burst and the six repeats respectively. Long counts and maxima include every inter-draw interval. All timings are milliseconds. These are render markers, not physical display timings.

| List | Build | Median first draw | Median draws per burst | First gap | Repeat gap | Over 50 ms | Longest gap |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| IssueList | baseline | 16.1 | 14.0 | 271.1 | 150.8 | 95 / 271 | 464.2 |
| IssueList | candidate | 15.6 | 16.0 | 139.7 | 117.2 | 67 / 320 | 281.3 |
| ReviewList | baseline | 31.4 | 21.0 | 23.1 | 16.8 | 62 / 417 | 131.3 |
| ReviewList | candidate | 30.7 | 22.0 | 28.9 | 18.3 | 83 / 435 | 535.7 |
| TaskList | baseline | 32.3 | 27.0 | 28.6 | 18.0 | 23 / 462 | 254.7 |
| TaskList | candidate | 21.9 | 27.0 | 22.2 | 16.9 | 27 / 478 | 154.6 |

The median first Issue burst fell from 832.4 to 637.5 ms and repeat bursts from 631.3 to 558.0 ms. First project selection was similar at 1,051.1 and 1,050.2 ms. The Issue gap exceeded the previous 251.9 ms in one candidate process. The candidate also had a 535.7 ms Review interval in pair two. Task and Review showed more long intervals in this run. There is no general frame-time guarantee.

A second set of three pairs used [the same binaries](recheck/builds.csv). See [intervals](recheck/draws.csv), [action times](recheck/series.csv) and [summary](recheck/summary.csv).

| List | Build | Median first draw | Median draws per burst | First gap | Repeat gap | Over 50 ms | Longest gap |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| IssueList | baseline | 16.0 | 14.0 | 196.4 | 159.4 | 71 / 282 | 294.0 |
| IssueList | candidate | 15.1 | 16.0 | 131.1 | 100.6 | 71 / 326 | 318.4 |
| ReviewList | baseline | 28.6 | 20.0 | 20.5 | 16.9 | 62 / 419 | 154.9 |
| ReviewList | candidate | 30.1 | 21.0 | 16.0 | 17.3 | 58 / 418 | 185.3 |
| TaskList | baseline | 17.8 | 27.0 | 19.4 | 17.3 | 6 / 536 | 99.4 |
| TaskList | candidate | 18.0 | 28.0 | 16.1 | 16.8 | 7 / 537 | 129.5 |

Median first Issue burst time went from 819.0 to 508.2 ms and repeats from 586.6 to 565.9 ms. The worst candidate gap was 318.4 ms. The first two draws were closer together on the median run in both sets, but isolated pauses remain. Task and Review results vary across pairs. All 42 pairs of welcome, end and home captures matched byte for byte. Bounds and outcomes matched across 402 pairs of observations. Intermediate frames were not compared pixel by pixel.

See [assembly hashes](builds.csv), [individual action times](series.csv) and [medians and ranges](summary.csv). The automated tests also check the selected issue after unpinning and re-pinning, clearing both data contexts, visual removal, reuse of the title control and nested header placement.

## Selective Windows compilation

The [package measurements](packages.csv) include both download formats and the uncompressed composite image. Sizes are decimal MB.

| Build | Setup EXE | Full update | Native image |
| --- | ---: | ---: | ---: |
| Full composite baseline | 121.28 | 113.74 | 171.52 |
| Size preference only | 120.86 | 113.31 | 166.99 |
| Smaller root set | 86.95 | 79.41 | 89.86 |
| Selective (CSV label `final`) | 89.05 | 81.51 | 94.69 |
| Balanced (shipping configuration) | 92.53 | 84.98 | 102.13 |

The [pilot](launch-pilot.csv) rotated three builds of a47600fa. The compiler size preference (`--Os`) saved less than 0.5 MB in the full package. The smaller root set kept the desktop, application, infrastructure, contracts, CoreLib, SukiUI and selected Avalonia assemblies. Its median new-profile launch was 1,027 ms versus 982 ms for the baseline. The selective configuration spends another 2.1 MB on DevAgents.Agents, Velopack, JSON and selected Microsoft.Extensions assemblies to cover more of the initialization path.

The [project](../../../../src/DevAgents/DevAgents.csproj) limits composite roots only for win-x64. Other code can still be JIT compiled when needed, so first use of less common features may cost more. No IL trimming is enabled. SDK 11.0.101 leaves duplicate publish items for unrooted component inputs. The target removes the originals before the SDK includes the generated component files. Duplicate detection stays enabled. All five builds contained the same 273 relative file paths under lib/app. Use clean publish intermediates for comparison. Recheck the SDK target and the payload after SDK changes, especially if reusing intermediates after changing only a non-root dependency.

## Launch distribution

We used the [isolated installed layout](../continuous/README.md) with freshly extracted, SHA-256 checked Velopack packages, separate instances of app/current, temporary profiles and no credentials or live providers. The package ID, draw marker and timestamp probes exist only in the disposable timing builds. We disabled signing, shortcuts and analyzers in those copies. Setup UI, OS cache flushing, reboot, shell registration and real workspaces are outside the measurement.

The [initial comparison](launch.csv) and [recheck](launch-recheck.csv) alternate which build starts first. New means an unbuffered copy and an empty profile. Reopened uses the same files and profile. The timer starts before process creation and ends at a marked render-thread draw with the settings button visible. The columns between elapsedMs and draw inclusive are consecutive durations through managed entry, installation hooks, provider creation, desktop entry after primary instance acquisition, platform setup including the service join, model resolution and appearance, window construction, tray wiring, Opened and the draw.

| Scenario | Baseline median (range) | Selective median (range) | Faster selective pairs |
| --- | ---: | ---: | ---: |
| New, 10 pairs | 1,791.9 (1,118.3–3,984.2) | 1,332.8 (927.3–2,296.7) | 6 |
| Reopened, 10 pairs | 856.9 (629.8–2,031.7) | 837.9 (585.4–3,204.1) | 4 |
| New, 6-pair recheck | 1,403.8 (943.5–2,035.1) | 1,088.0 (754.6–2,126.1) | 3 |
| Reopened, 6-pair recheck | 667.9 (433.8–1,121.8) | 804.2 (450.8–1,404.3) | 0 |

The previous 2,357 ms launch had no phase breakdown. In this comparison, the slowest candidate new profile spent 603 ms in platform setup and service joining, 417 ms in window construction and 408 ms reaching Opened. The slowest candidate reopen spent 1,420 ms in the platform interval alone. Variation spans multiple phases, including time before managed entry. These observations do not isolate the original cause or demonstrate a startup bound.

Across the six-pair recheck, all six reopens were slower with the selective build. For this and the subsequent experiment, hostBusyPercent measures overall CPU usage via Windows GetSystemTimes from immediately before starting the process until exit. This includes the 500 ms delay after the marked draw. It is a coarse measure of load, not the CPU time of the measured process. The two slowest reopens in this recheck occurred in the last pair with the highest CPU utilization for each build. That does not establish causality.

### Recovering startup performance

For diagnostic runs outside the timing series we enabled `DOTNET_JitDisasmSummary=1` and captured `DOTNET_JitStdOutFile` after the frame marker appeared. The snapshots contained 361 JIT compilation entries with the full composite image, 1,557 with the selective build and 618 with the balanced build. Sampling and output buffering can affect these counts. We used the extra entries in HTTP and sockets, graphics, LINQ, configuration and other startup paths to select 25 additional roots. The setup executable grew by 3.48 MB compared with the selective build. It is still 23.7% smaller than the full composite baseline. The full update is 25.3% smaller.

The [last eight pairs](launch-balanced.csv) use the original baseline and the balanced build, with four pairs starting each build first.

| Scenario | Baseline median (range) | Balanced median (range) | Faster balanced pairs |
| --- | ---: | ---: | ---: |
| New | 3,006.0 (1,718.5–9,041.8) | 2,242.9 (1,792.0–4,969.9) | 5 |
| Reopened | 1,314.1 (1,013.8–4,228.5) | 1,519.4 (1,040.7–7,041.4) | 2 |

This series ran under heavier load than the six-pair recheck. Median host CPU utilization was about 51% for both builds. In pair four the baseline needed 1,159 ms to reach managed entry on first launch. The balanced reopen needed 2,064 ms in the platform interval and 2,161 ms reaching Opened. The smaller image improved the median first launch in this comparison. Reopens regressed, and both builds had multi-second stalls. The JIT counts alone do not predict wall-clock time.

All 114 timed launches, including the pilots, returned zero and logged the installed test version.

The offline CLI checks on the extracted payloads also produced matching diagnostics and expected exit code 1 for a missing Codex executable and an invalid reference in a disposable empty workspace. These checks do not cover live provider calls. [#142](https://github.com/TedToolkit/DevAgents/issues/142) remains open.
