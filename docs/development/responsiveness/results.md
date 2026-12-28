# Native interaction results

[Method, fixtures and gaps](README.md) · [Build hashes](builds.csv) · [Raw timing series](series.csv) · [Control inventory](surfaces.csv)

Baseline 7b07916c and candidate 750c1d05. Windows x64, .NET 11 Release, 1280 × 800, scale 1.0. The same test assembly ran in both copies. 5484 successful observations across 121 sample names in 3 alternating pairs of fresh processes. All timed predicates held through the marker draw. These numbers describe one system. A later guard for duplicate row keys is outside the measured build. The fixed datasets contain unique row keys.

## Where time went

The order reflects how often a person can hit a delay during a single session and how long it blocks visible feedback. This is a ranking from the scenarios, without user telemetry.

1. **Chat updates.** Replacing a full history for a single changed reply recreated message controls even for equal records. ObservableRows keeps unchanged rows and ChatMessageTemplate builds the applicable message type. Repeated updates fell from 248.7 to 33.7 ms. Of 84 updates, 17 still took over 50 ms, down from 84. The longest went from 365.1 to 65.5 ms. Unchanged polls fell from 329.9 to 33.0 ms. A full 26-message response still needs 132.9 ms on repeat. No candidate typing draw exceeded 50 ms.
2. **Settings dismissal.** The half-second wait recurred on both close and Escape. WorkspaceDialogHost detaches the dialog directly and shares focus handling with confirmations. Repeated close fell from 541.6 to 34.7 ms and Escape from 540.9 to 16.9 ms. Theme switching fell from 100.1 to 51.2 ms on repeat. Panel activation still needs work.
3. **Large jumps in virtualized lists.** With seven realized rows, descendant counts under the panel went from 777 to 630 for Issues and 1099 to 854 for Reviews after simplifying metadata controls. Repeat jumps to the end went from 98.7 to 82.3 ms for Issues, 91.9 to 84.0 ms for Tasks and 149.4 to 132.8 ms for Reviews. All 21 jumps per list still took over 50 ms. Compare maxima as well as medians. Slow and failed refresh checks sample row retention at the endpoints only.
4. **Startup and first opens.** Window construction went from 291.5 to 272.1 ms. Median model-to-draw time went from 1095.1 to 1082.1 ms. The small difference across three processes is insufficient to establish a reliable launch speedup. The first status interactions are included in the sequence below to expose deferred work.

## Time across related actions

Each cell is the median sum of recorded draw latencies per pass in milliseconds. The rows can overlap. The totals omit pauses, simulated service waits and untimed setup. They are useful for identifying work shifted to the next control. They do not measure wall-clock session duration.

| Sequence | Baseline first | Candidate first | Baseline repeat | Candidate repeat |
| --- | ---: | ---: | ---: | ---: |
| Window and first status opens | 2199.5 | 2169.4 | — | — |
| Settings including provider edits | 2860.5 | 2121.0 | 1519.1 | 973.9 |
| Appearance, theme and reset | 844.8 | 643.6 | 210.1 | 155.1 |
| AI and role selection | 568.9 | 611.0 | 330.2 | 340.0 |
| Initial tree search and project | 341.6 | 229.1 | — | — |
| Task list and detail | 856.7 | 921.0 | 896.0 | 863.6 |
| Review list and detail | 882.8 | 874.3 | 910.1 | 890.6 |
| Chat from open through close | 2716.7 | 928.9 | 2838.7 | 935.5 |

**Regressions to investigate.** The first Agents section went from 64.5 to 133.8 ms and Notifications from 100.0 to 133.8 ms. The role selection sequence and first task sequence also took longer. On repeat, the review diagram went from 18.4 to 51.2 ms, the populated task summary from 33.7 to 66.5 ms and adding an AI provider from 34.8 to 67.2 ms. Chat scroll to the top went from 16.3 to 33.2 ms, with a candidate maximum under 34 ms. The timing includes frame scheduling and marker overhead. Multiple changes were measured together, so these data cannot isolate the cause of each regression. See the [open coverage items](README.md#coverage-limits-and-follow-ups).

## Visual checks

All 57 [paired captures](pixels.csv) matched in dimensions. In each pair of builds the welcome screen, six status and diagnostic surfaces, and populated task summary matched pixel for pixel. Other captures differ. Visual inspection of the list, chat and summary examples showed small inline alignment shifts without obvious clipping. The over16 column counts pixels with a maximum channel difference greater than 16. The bounding box uses inclusive zero-based coordinates.

Of 2742 paired target rectangles, 2703 matched. The [39 differences](bounds-differences.csv) include 21 breadcrumb measurements with variable temporary names, 15 appearance and two theme positions around the old dialog transition, and one navigation focus measurement. The probe samples bounds at draw time and does not guarantee identical animation or focus visuals at every point.

## Process launch through draw

A separate [12-launch trace](launch.csv) measured the framework-dependent Release executable with the same two source revisions. Each build used one new profile per pair, followed by a second launch against that profile. The clock started immediately before Process.Start. The first render marker armed at Opened supplied the end timestamp. The settings button was visible with nonzero width at verification. Each process exited normally.

| Profile | Baseline median [range] ms | Candidate median [range] ms |
| --- | ---: | ---: |
| New empty profile | 1399.9 [1398.6–1440.4] | 1382.4 [1381.1–1427.8] |
| Same profile reopened | 1432.0 [1397.4–1434.5] | 1373.7 [1367.2–1374.1] |

These measurements include runtime startup, composition, logging, the single-instance lease, tray setup and first window draw. They exclude installer hooks, a live account and a populated workspace. The OS file cache was left intact. The small sample and fixed baseline-first order limit conclusions. See the [launch procedure](README.md#isolated-executable-launch) for the changes made only to disposable copies.

## Window startup breakdown in milliseconds

| Build | Process | Model | App | Window | Show through draw | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| baseline | 1 | 82.7 | 405.1 | 298.7 | 390.5 | 1177.1 |
| candidate | 1 | 77.5 | 346.8 | 272.1 | 385.6 | 1082.1 |
| baseline | 2 | 75.7 | 340.1 | 291.5 | 386.0 | 1093.2 |
| candidate | 2 | 80.0 | 338.8 | 270.8 | 392.5 | 1082.1 |
| baseline | 3 | 78.3 | 343.3 | 289.0 | 384.6 | 1095.1 |
| candidate | 3 | 78.2 | 342.2 | 282.7 | 386.1 | 1089.3 |

## Continuous input and scrolling

Cells show draws over 50 ms / draws observed / maximum milliseconds. The threshold describes this trace only. Scroll tests jump between extremes. The chat fixture uses eleven text prefixes and four successive snapshots per pass.

| Input | Baseline | Candidate |
| --- | ---: | ---: |
| resize | 1/21 / 63.4 | 0/21 / 47.2 |
| resize-back | 0/21 / 49.4 | 0/21 / 49.7 |
| issue-scroll | 21/21 / 248.3 | 21/21 / 181.6 |
| issue-top | 21/21 / 167.3 | 21/21 / 133.8 |
| task-scroll | 21/21 / 234.2 | 21/21 / 167.3 |
| task-top | 21/21 / 199.5 | 21/21 / 166.5 |
| review-scroll | 21/21 / 286.1 | 21/21 / 249.0 |
| review-top | 21/21 / 233.0 | 21/21 / 233.1 |
| chat-type | 1/231 / 66.3 | 0/231 / 34.1 |
| chat-update | 84/84 / 365.1 | 17/84 / 65.5 |
| chat-scroll | 0/21 / 35.3 | 0/21 / 33.7 |
| chat-bottom | 0/21 / 16.9 | 0/21 / 34.1 |

## Latencies in milliseconds

Median [minimum–maximum]. First means pass 1 of each process. Repeats pool passes 2–7. Startup and initial navigation each have one observation per process and no repeats. For chat-type and chat-update each column includes every step of the corresponding passes. The series file stores all elapsed and dispatch measurements in order, grouped by process and sample, with the number of actions per pass. No timeouts or failed attempts were dropped from these six processes.

| Sample | Baseline first | Candidate first | Baseline repeat | Candidate repeat |
| --- | ---: | ---: | ---: | ---: |
| startup | 1095.1 [1093.2–1177.1] | 1082.1 [1082.1–1089.3] | — | — |
| restore | 21.8 [15.6–23.4] | 29.3 [19.8–32.0] | 31.8 [20.2–46.9] | 32.5 [17.6–47.6] |
| resize | 33.9 [30.2–45.4] | 30.9 [30.1–46.0] | 31.4 [27.9–63.4] | 31.9 [30.5–47.2] |
| resize-back | 33.8 [30.4–34.4] | 32.4 [32.3–49.7] | 32.5 [23.8–49.4] | 33.5 [32.2–49.7] |
| toggle-chat | 16.6 [15.6–18.6] | 16.7 [16.3–17.7] | 16.1 [15.5–17.1] | 16.4 [11.0–17.2] |
| toggle-back | 32.5 [29.0–32.8] | 33.3 [33.2–33.4] | 33.1 [31.2–33.7] | 33.1 [32.3–34.1] |
| navigation-key | 33.4 [33.2–33.7] | 33.3 [33.2–33.3] | 33.3 [32.7–33.7] | 33.2 [32.2–34.4] |
| navigation-back | 33.1 [32.9–33.2] | 33.2 [32.9–33.5] | 32.9 [31.7–34.0] | 33.0 [31.2–35.2] |
| chat-key | 32.8 [32.8–33.2] | 33.2 [33.2–33.5] | 32.9 [32.3–33.8] | 32.7 [30.1–33.3] |
| chat-key-back | 33.2 [33.0–33.9] | 32.8 [32.2–33.3] | 33.3 [32.1–33.9] | 33.6 [33.0–34.3] |
| navigation-focus | 31.3 [30.7–31.5] | 31.3 [30.9–31.7] | 32.7 [32.0–33.2] | 32.8 [31.7–33.1] |
| tooltip | 32.8 [32.1–33.1] | 33.0 [32.9–33.1] | 16.8 [15.2–17.3] | 16.9 [16.1–49.2] |
| tooltip-dismiss | 39.0 [38.2–39.1] | 38.7 [37.4–39.7] | 30.6 [29.9–31.8] | 30.5 [29.9–31.4] |
| TaskStatusSummaryButton | 201.0 [200.2–218.5] | 201.0 [184.6–202.5] | 34.9 [33.9–68.4] | 50.9 [33.5–101.8] |
| TaskStatusSummaryButton-dismiss | 22.0 [21.9–22.3] | 36.2 [22.0–36.4] | 30.3 [29.4–31.3] | 30.5 [29.7–31.9] |
| ReviewStatusSummaryButton | 117.9 [117.7–134.0] | 117.8 [117.6–118.0] | 35.1 [18.0–100.7] | 43.2 [18.5–84.6] |
| ReviewStatusSummaryButton-dismiss | 22.7 [21.8–22.8] | 23.0 [22.5–23.2] | 30.7 [30.1–63.1] | 30.5 [30.0–30.9] |
| StatusBarAgentSessionsButton | 50.3 [48.0–50.6] | 50.3 [50.3–50.5] | 34.2 [17.8–51.5] | 18.1 [15.5–34.2] |
| StatusBarAgentSessionsButton-dismiss | 30.3 [29.2–32.1] | 30.1 [29.5–30.3] | 30.8 [29.6–31.4] | 30.7 [30.0–31.1] |
| AgentActivityButton | 50.4 [50.2–50.5] | 50.7 [50.5–52.0] | 18.1 [17.5–34.6] | 26.3 [17.6–51.0] |
| AgentActivityButton-dismiss | 29.0 [29.0–29.1] | 28.3 [23.7–29.1] | 30.7 [30.1–31.6] | 30.7 [30.3–31.2] |
| RuntimeUsageButton | 33.0 [32.7–33.1] | 33.1 [32.6–33.2] | 33.3 [31.9–33.9] | 33.3 [32.6–33.7] |
| RuntimeUsageButton-dismiss | 46.9 [46.3–47.0] | 47.0 [46.0–47.2] | 33.1 [32.5–33.5] | 33.0 [31.6–33.4] |
| CaptureDiagnosticsButton | 67.2 [66.6–83.8] | 82.6 [67.1–83.8] | 17.7 [16.7–50.7] | 25.6 [17.4–67.6] |
| CaptureDiagnosticsButton-dismiss | 26.3 [24.3–26.7] | 26.6 [24.7–26.7] | 30.6 [29.2–32.4] | 30.7 [29.0–47.4] |
| settings | 247.2 [246.4–247.4] | 197.5 [197.3–198.1] | 66.5 [48.1–149.6] | 50.3 [33.9–99.8] |
| settings-Appearance | 75.3 [72.0–78.5] | 57.2 [54.8–76.9] | 27.7 [19.8–39.7] | 30.8 [13.1–71.7] |
| theme | 378.9 [376.6–473.2] | 291.3 [289.5–327.3] | 100.1 [82.1–151.0] | 51.2 [49.6–285.6] |
| theme-back | 392.9 [383.4–397.2] | 295.1 [284.9–333.5] | 81.8 [65.8–147.0] | 65.8 [49.5–223.5] |
| settings-Shortcuts | 185.0 [177.2–193.5] | 166.2 [164.3–169.1] | 65.9 [48.8–115.5] | 74.3 [33.1–123.7] |
| settings-Ai | 53.2 [49.8–62.8] | 86.9 [70.0–86.9] | 32.8 [27.2–37.3] | 33.7 [32.8–66.3] |
| Ai-add | 195.6 [191.6–196.0] | 154.2 [154.0–154.7] | 34.8 [31.4–94.5] | 67.2 [32.9–116.1] |
| Ai-provider | 31.1 [31.1–31.4] | 30.3 [29.9–30.8] | 30.8 [13.6–48.8] | 15.3 [10.3–30.6] |
| Ai-reset | 14.9 [14.8–15.2] | 14.6 [14.2–14.8] | 15.3 [13.5–15.8] | 15.3 [13.1–16.2] |
| Ai-cancel | 31.3 [30.8–32.5] | 30.3 [30.2–30.5] | 31.3 [30.1–64.4] | 30.9 [29.9–31.4] |
| settings-Agents | 64.5 [63.4–66.7] | 133.8 [133.4–134.2] | 33.8 [32.9–50.3] | 36.8 [33.5–50.7] |
| role-open | 47.5 [41.2–49.2] | 38.0 [33.5–44.7] | 20.9 [12.0–27.2] | 25.8 [13.8–68.4] |
| role-assign | 31.3 [31.2–31.6] | 31.7 [30.6–31.8] | 14.7 [14.2–19.7] | 15.4 [14.9–31.0] |
| role-dismiss | 31.3 [31.1–31.5] | 31.0 [29.7–31.5] | 31.2 [26.2–31.5] | 31.3 [30.0–31.8] |
| role-move | 33.3 [33.1–33.4] | 33.6 [33.3–34.8] | 33.3 [31.9–35.2] | 33.5 [33.0–34.4] |
| role-move-back | 33.1 [33.1–33.2] | 32.9 [32.5–33.6] | 33.2 [29.8–34.0] | 33.2 [32.6–33.6] |
| settings-Connections | 33.0 [32.8–33.2] | 33.4 [32.5–33.9] | 33.0 [31.0–33.8] | 33.3 [32.6–33.9] |
| Connections-add | 90.0 [89.9–106.2] | 72.6 [72.4–72.8] | 50.8 [33.6–81.7] | 17.4 [16.5–83.6] |
| Connections-provider | 17.3 [15.9–31.0] | 31.1 [15.1–31.6] | 15.6 [14.3–39.1] | 15.7 [15.3–31.8] |
| connection-edit | 14.1 [13.2–15.6] | 14.7 [14.7–14.8] | 15.3 [14.6–16.1] | 15.6 [12.6–16.3] |
| Connections-reset | 15.8 [15.7–15.9] | 16.1 [15.3–16.8] | 16.3 [15.8–16.9] | 16.3 [14.4–16.7] |
| Connections-cancel | 31.3 [31.1–31.3] | 38.0 [29.5–46.7] | 31.4 [30.6–31.9] | 31.0 [30.0–31.7] |
| settings-Notifications | 100.0 [99.9–100.6] | 133.8 [126.9–150.0] | 33.7 [33.1–35.0] | 47.6 [33.7–84.1] |
| settings-General | 20.0 [19.9–20.5] | 20.3 [20.3–21.1] | 32.8 [31.3–33.3] | 32.8 [21.6–34.2] |
| confirmation | 21.1 [20.9–21.4] | 21.3 [20.0–21.3] | 33.4 [32.6–33.7] | 33.4 [32.4–33.5] |
| confirmation-escape | 29.8 [29.5–30.3] | 30.8 [30.5–31.0] | 31.9 [31.0–32.4] | 31.8 [30.3–32.4] |
| settings-close | 617.6 [617.3–633.8] | 84.2 [84.2–84.5] | 541.6 [532.6–566.6] | 34.7 [34.5–50.7] |
| settings-key | 181.8 [181.2–182.3] | 114.9 [98.0–115.1] | 50.1 [49.0–83.9] | 47.7 [31.2–98.2] |
| settings-escape | 532.8 [532.3–533.4] | 16.8 [16.6–18.2] | 540.9 [531.9–549.7] | 16.9 [16.6–18.3] |
| tree-filter | 142.2 [139.3–173.5] | 21.5 [16.0–23.0] | — | — |
| tree-clear | 32.0 [31.7–32.1] | 23.8 [17.8–176.8] | — | — |
| project | 167.7 [167.3–168.1] | 183.7 [167.5–183.8] | — | — |
| breadcrumb | 118.1 [100.7–120.1] | 95.3 [94.6–102.4] | 132.0 [131.1–233.4] | 115.1 [82.0–148.2] |
| tree-project | 132.5 [130.3–133.1] | 100.3 [100.2–166.4] | 132.9 [115.6–233.1] | 115.9 [99.4–183.0] |
| task-summary-project | 34.7 [34.6–37.5] | 34.5 [34.1–34.9] | 33.7 [32.9–79.8] | 66.5 [33.5–77.2] |
| task-summary-project-dismiss | 25.8 [25.2–26.1] | 25.7 [25.3–75.9] | 30.5 [29.7–31.6] | 30.7 [20.4–62.9] |
| issue-search | 46.6 [46.4–46.7] | 63.6 [46.3–63.7] | 41.7 [33.4–50.8] | 49.0 [33.4–50.0] |
| issue-clear | 82.9 [82.5–83.1] | 65.8 [65.2–66.0] | 82.1 [50.4–232.6] | 66.3 [49.1–149.3] |
| issue-menu | 35.2 [35.0–36.0] | 35.7 [35.3–36.3] | 18.6 [17.9–84.9] | 18.7 [17.8–52.2] |
| issue-author-filter | 49.1 [49.0–49.8] | 49.7 [49.4–82.3] | 49.7 [49.0–65.7] | 57.7 [48.3–82.9] |
| issue-filter-dismiss | 30.0 [29.7–30.3] | 29.9 [29.1–30.8] | 30.5 [29.8–31.6] | 30.4 [29.5–63.0] |
| issue-sort | 149.8 [83.5–150.9] | 100.7 [99.1–101.1] | 100.0 [82.9–183.8] | 83.3 [66.8–149.8] |
| issue-sort-clear | 100.4 [84.0–164.5] | 101.0 [100.7–199.8] | 100.4 [83.4–238.0] | 99.7 [82.3–184.1] |
| issue-scroll | 98.8 [98.7–99.9] | 81.9 [81.4–82.4] | 98.7 [81.8–248.3] | 82.3 [66.6–181.6] |
| issue-top | 133.2 [99.5–133.3] | 83.9 [83.2–133.8] | 99.7 [82.2–167.3] | 83.0 [82.5–100.2] |
| issue-assignee | 16.5 [16.5–16.8] | 16.1 [15.7–16.3] | 16.6 [15.8–50.1] | 16.7 [16.1–17.3] |
| issue-assignee-clear | 33.0 [32.9–33.1] | 33.3 [33.2–33.4] | 33.1 [32.3–42.4] | 33.2 [32.5–33.5] |
| issue-select | 16.0 [15.9–16.1] | 16.0 [15.9–16.1] | 16.6 [15.7–33.0] | 16.4 [15.5–16.9] |
| issue-unselect | 33.4 [33.1–33.6] | 33.3 [33.2–33.4] | 33.2 [32.1–33.4] | 33.2 [32.7–33.6] |
| issue-detail | 33.5 [32.9–34.0] | 33.8 [33.0–33.9] | 33.4 [32.7–34.8] | 33.4 [32.9–34.4] |
| issue-back | 32.2 [31.4–32.7] | 32.0 [32.0–32.6] | 32.5 [31.8–33.2] | 32.7 [30.6–50.1] |
| issue-forward | 33.1 [33.1–33.2] | 33.0 [32.9–33.3] | 33.6 [32.9–34.2] | 33.7 [32.9–35.8] |
| issue-key-back | 33.0 [32.1–33.0] | 33.0 [31.6–33.1] | 32.7 [32.1–33.5] | 32.8 [16.3–50.1] |
| issue-key-forward | 16.6 [16.2–34.2] | 16.9 [16.7–35.2] | 33.2 [16.1–50.0] | 16.9 [15.1–34.0] |
| issue-escape | 49.9 [49.7–50.4] | 49.1 [49.1–49.8] | 32.9 [15.7–49.9] | 16.9 [16.1–50.0] |
| tab-1 | 85.4 [83.0–116.8] | 83.6 [83.3–84.1] | 67.8 [66.7–116.3] | 82.8 [66.0–149.6] |
| refresh-slow-feedback | 31.3 [30.0–31.9] | 31.2 [31.1–31.4] | 32.3 [31.7–33.4] | 32.4 [31.7–36.3] |
| refresh-slow-ready | 33.2 [32.4–40.5] | 45.5 [39.1–47.6] | 41.5 [35.6–48.0] | 42.5 [33.2–49.4] |
| task-scroll | 119.2 [102.9–141.1] | 102.9 [102.3–167.1] | 91.9 [82.6–234.2] | 84.0 [81.9–167.3] |
| task-top | 94.5 [82.7–99.3] | 83.5 [82.8–132.6] | 99.8 [82.4–199.5] | 83.5 [66.3–166.5] |
| task-search | 33.5 [33.0–34.0] | 33.2 [33.1–33.7] | 33.4 [29.3–34.6] | 33.5 [32.9–73.5] |
| task-clear | 66.3 [66.2–66.7] | 66.6 [66.4–133.3] | 66.9 [65.5–149.9] | 66.7 [49.0–83.3] |
| task-canvas | 116.3 [116.1–116.8] | 116.0 [115.7–132.1] | 116.4 [82.1–166.0] | 99.8 [82.1–120.5] |
| task-list | 33.9 [33.1–34.2] | 34.1 [34.1–34.3] | 34.0 [33.2–67.1] | 33.8 [29.9–89.0] |
| task-flow | 49.0 [48.9–49.4] | 33.4 [33.3–65.5] | 33.8 [33.2–34.7] | 34.0 [32.5–61.1] |
| task-flow-dismiss | 26.8 [26.4–27.1] | 25.2 [24.6–25.5] | 30.1 [28.3–31.1] | 30.4 [29.5–31.0] |
| task-detail | 33.6 [32.3–33.9] | 50.2 [34.5–100.0] | 34.4 [33.2–51.2] | 34.4 [33.1–84.8] |
| task-detail-tab | 31.9 [30.8–32.3] | 32.5 [31.6–32.7] | 48.7 [24.5–92.8] | 32.8 [16.7–99.0] |
| task-tab-back | 49.2 [49.1–66.5] | 49.4 [32.9–49.8] | 33.7 [32.8–81.8] | 33.4 [32.7–120.5] |
| task-back | 33.3 [33.1–33.6] | 33.5 [33.4–33.7] | 33.6 [33.0–34.4] | 33.5 [13.5–45.1] |
| tab-2 | 133.3 [133.2–134.4] | 133.8 [133.4–134.0] | 141.5 [116.1–216.9] | 132.7 [100.4–233.9] |
| refresh-offline-feedback | 32.2 [31.1–32.2] | 32.6 [32.1–32.9] | 32.5 [31.1–48.6] | 32.3 [27.0–48.4] |
| refresh-offline-ready | 39.9 [34.1–46.0] | 45.0 [39.7–47.5] | 39.5 [32.8–78.6] | 41.5 [33.0–49.2] |
| review-scroll | 115.3 [99.7–182.0] | 99.7 [99.0–99.7] | 149.4 [132.1–286.1] | 132.8 [99.4–249.0] |
| review-top | 115.6 [99.6–116.0] | 99.9 [99.8–116.2] | 183.5 [115.7–233.0] | 165.6 [116.2–233.1] |
| review-search | 68.5 [65.1–68.8] | 49.6 [34.9–49.6] | 64.6 [48.4–65.5] | 48.3 [32.8–114.7] |
| review-clear | 116.5 [100.1–184.1] | 166.6 [99.6–184.0] | 116.4 [66.8–183.2] | 100.2 [66.2–117.5] |
| review-branch | 32.2 [32.2–32.9] | 33.4 [33.1–33.6] | 21.9 [15.4–66.0] | 32.7 [15.8–33.5] |
| review-branch-clear | 33.4 [33.3–33.5] | 33.3 [32.2–33.7] | 33.0 [32.4–33.4] | 32.9 [32.1–33.5] |
| review-flow | 34.6 [34.0–35.4] | 67.9 [67.2–68.0] | 18.4 [18.0–35.4] | 51.2 [18.1–118.7] |
| review-flow-dismiss | 31.0 [29.7–31.1] | 30.7 [30.3–31.4] | 31.6 [29.9–32.2] | 31.0 [30.0–64.5] |
| review-detail | 50.3 [49.8–93.6] | 33.9 [32.9–34.2] | 17.6 [16.2–34.3] | 33.9 [33.5–50.6] |
| review-back | 32.7 [32.4–55.6] | 31.6 [31.5–32.0] | 33.4 [32.8–34.2] | 33.1 [32.3–33.8] |
| tab-3 | 67.3 [66.8–67.4] | 67.3 [67.0–67.4] | 89.8 [49.1–149.3] | 49.8 [33.0–133.0] |
| tab-0 | 113.8 [82.7–115.7] | 117.1 [116.9–117.3] | 104.6 [66.3–133.2] | 99.7 [65.3–181.9] |
| chat-start | 33.0 [30.9–47.2] | 30.9 [30.6–31.0] | 31.9 [23.0–48.6] | 32.0 [31.4–33.3] |
| chat-type | 33.1 [32.3–33.6] | 33.0 [32.1–33.7] | 33.1 [16.5–66.3] | 33.1 [25.8–34.1] |
| chat-send-feedback | 33.4 [33.2–33.6] | 33.6 [17.1–33.7] | 33.9 [17.0–82.8] | 33.6 [16.9–34.4] |
| chat-response | 252.1 [251.2–264.8] | 100.1 [99.6–183.3] | 311.3 [216.1–340.8] | 132.9 [82.7–199.3] |
| chat-update | 226.5 [207.3–327.9] | 41.3 [32.1–65.5] | 248.7 [216.6–365.1] | 33.7 [32.2–63.4] |
| chat-poll | 356.7 [202.9–359.5] | 32.5 [32.4–49.5] | 329.9 [219.9–359.5] | 33.0 [31.9–49.8] |
| chat-scroll | 29.3 [22.6–31.9] | 33.1 [32.8–33.2] | 16.3 [4.1–35.3] | 33.2 [32.9–33.7] |
| chat-bottom | 16.0 [15.9–16.6] | 32.6 [32.3–32.8] | 16.4 [16.0–16.9] | 33.1 [31.1–34.1] |
| chat-send-key | 334.9 [247.6–352.1] | 21.7 [21.7–22.1] | 277.9 [233.7–373.6] | 33.7 [32.4–34.1] |
| chat-key-response | 374.5 [283.4–378.5] | 49.4 [33.9–49.8] | 279.2 [233.2–393.7] | 40.9 [32.7–49.2] |
| chat-close | 37.9 [32.8–40.5] | 33.7 [32.8–34.4] | 40.8 [28.0–115.0] | 33.8 [32.9–51.0] |
