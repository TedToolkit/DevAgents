# Startup and large list follow-up

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) remains open. See the [main audit](../README.md) for clock boundaries, fixture isolation and other unmeasured paths.

## Large lists

The baseline is 6df97e46 and the measured desktop code is 023c5a37. The [build hashes](builds.csv) identify the exact desktop DLLs and shared test binary. Both builds ran with the new large-list probe in three alternating pairs of fresh Windows x64 Release processes at 1280 × 800 DIPs and scale 1.0. The six processes produced 1,284 successful observations. [Raw samples](series.csv) include dispatch time and elapsed time in pass order. [Summary](summary.csv) includes counts, ranges and slow draws.

Run the [paired script](../../../../build/measure-desktop.ps1) as described in the [main audit](../README.md#how-to-reproduce), adding `-LargeLists`. The dedicated mode selects a project with 1,000 issues, 500 fixed task previews and 1,000 reviews. For each visible list it performs eight 96-DIP scroll increments, jumps to the end and returns home, seven times. The probe requires the virtual panel to realize the last item and return to index zero. It waits for the draw marker after each input. It measures discrete stalls and does not simulate a continuous wheel event stream.

Cells show median milliseconds on pass one and passes two through seven. Each step column pools the eight increments per pass. Maxima and counts over 50 ms include all passes. There are 168 increments and 21 jumps in each direction per list per build. The startup row starts at view-model construction. The launch experiment below includes starting the executable.

| Action | First before | First after | Repeat before | Repeat after | Max before | Max after | Over 50 ms before → after |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| startup | 1816.1 | 1773.6 | — | — | 1913.0 | 1928.5 | 3 → 3 |
| project | 327.3 | 331.8 | — | — | 916.1 | 701.1 | 3 → 3 |
| IssueList-step | 65.1 | 66.2 | 49.0 | 33.2 | 207.0 | 161.4 | 72 → 53 |
| IssueList-end | 248.5 | 216.6 | 207.7 | 99.6 | 563.9 | 482.9 | 21 → 21 |
| IssueList-home | 207.7 | 206.7 | 207.9 | 91.7 | 530.0 | 449.5 | 21 → 21 |
| TaskList-step | 16.9 | 16.9 | 16.9 | 16.6 | 85.2 | 48.7 | 13 → 0 |
| TaskList-end | 98.6 | 132.1 | 99.0 | 65.4 | 231.0 | 132.1 | 21 → 18 |
| TaskList-home | 91.9 | 73.7 | 116.3 | 66.2 | 288.8 | 74.0 | 21 → 18 |
| ReviewList-step | 25.1 | 16.9 | 32.2 | 16.7 | 132.5 | 67.0 | 38 → 2 |
| ReviewList-end | 180.9 | 82.3 | 125.0 | 91.0 | 298.7 | 117.2 | 21 → 21 |
| ReviewList-home | 124.5 | 90.4 | 133.2 | 91.0 | 267.1 | 134.0 | 21 → 21 |

The previous virtual panel recycled its outer presenter while clearing the inner row. ProjectRowList uses the fixed template root as the container, so the framework reassigns the current item to the existing controls. Project and aggregate task lists share the implementation. The timed task scenario uses project scope. The separate headless checks exercise recycled review titles, data contexts, tooltips, issue selection and scroll position during refresh.

Across the three pairs, all 21 PNG pairs had identical file hashes. Each process covers the welcome screen and the first end and home captures for all three lists. All 642 paired target rectangles and outcomes matched. Captures are outside the measured interval.

Repeated large jumps improved on all three lists. Draws over 50 ms during incremental scrolling fell from 123 to 55 out of 504. The first task jump to the end took longer, and an issue jump still took 483 ms. First-use timings vary across the three processes. Further work should profile the initial row layout and high-frequency input with deep hierarchies, mixed row heights and live updates. The fixture uses simple, consistently sized rows.

## Process launch

The [pilot](launch-panels.csv) compared 6df97e46 with ab5b6c3e. Deferring the hidden chat panels alone gave inconclusive results. New-profile medians were 1,314 and 1,320 ms, and reopened-profile medians were 1,351 and 1,344 ms. The final version also attaches the chat controls at idle if the user has not opened a session, so disabled tooltips and bindings still initialize. Opening a session attaches the controls immediately. The image viewer stays detached until requested.

The [final trace](launch.csv) compares 6df97e46 with the production changes in 4e705684. The [hashes](launch-builds.csv) identify the instrumented assemblies for this comparison. The launcher now resolves the chat and runtime singletons on a worker while the main thread initializes Avalonia. It sets the saved culture before loading XAML and joins the worker before resolving the workspace view model. Window and tray creation remain on the main thread.

Each experiment used the [isolated executable procedure](../README.md#isolated-executable-launch) with five pairs instead of three. Each pair launched the baseline twice and then the candidate twice. Each build received a new directory on its first launch and reused it on its second. All 40 Release processes exited successfully. Times below run from just before Process.Start to a render-thread draw with the settings button visible. Each cell shows the median and range of five observations in milliseconds.

| Profile | Before | After | Median reduction |
| --- | ---: | ---: | ---: |
| New | 1,432 (1,356–1,450) | 1,243 (1,234–1,364) | 13.2% |
| Reopened | 1,398 (1,312–1,510) | 1,259 (1,223–1,417) | 10.0% |

All five new-profile pairs and four of the five reopened pairs improved. Treat the figures as local observations. The sample size is small, baseline always ran first within each pair, and host load and cache state can affect the measurements. The test uses a framework-dependent Windows executable with a temporary frame marker. It excludes installed-package behavior, a cold OS cache, populated user projects, live providers and time to physical presentation.

A separate native-window smoke comparison completed all 914 observations per build, including the first chat interaction, typing and panels. Its fixture constructs the view model directly and bypasses the executable launcher. A fixture build overlapped part of the baseline, so that run is only a behavior check.
