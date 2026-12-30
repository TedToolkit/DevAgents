# Desktop responsiveness audit

These benchmarks open native windows. Run them only on explicit user request. Follow the [verification guide](../verification.md#native-desktop-ui-checks) for routine headless checks.

[Issue #142](https://github.com/TedToolkit/DevAgents/issues/142) remains open. This is a local Windows comparison. The checklist below describes the transitions exercised. [Results](results.md) gives the timings by sample name. [Source inventory](surfaces.csv) indexes declarations under [DevAgents.Desktop](../../../src/DevAgents.Desktop). Lines are relative to the measured revision.

The [large-list and launch follow-up](large-lists/README.md) covers longer project lists, recycled rows and process startup with a new or reopened profile.

The [continuous scrolling and packaged startup measurements](continuous/README.md) cover variable-height issue groups, rich titles and the Windows x64 Velopack installation layout.

The [pinned row and package size follow-up](startup-scroll/README.md) compares repeated scroll bursts and breaks down installed launch time by phase.

[Repeated launch and metadata reuse](row-reuse/README.md) examines spare controls, installed startup dependencies and processor load.

[Inline reuse, first scroll and startup](inline-reuse/README.md) compares native windows under lighter and sustained CPU load.

[Input latency and recycled list templates](handoff/README.md) separates dispatcher delays, draw intervals, allocation and installed launch times.

## What the measurements mean

- The explicit [desktop probe](../../../tests/DevAgents.Tests/Desktop/DesktopInteractionProbe.cs) builds the production App, MainWindow, views, bindings, routing and renderer with disposable workspace, chat, appearance and runtime fixtures. No sign-in, remote mutation or real Agent execution is required. Automation peers invoke buttons, routed events exercise shortcuts and selection, and bound properties drive editors and scroll viewers.
- The startup interval begins immediately before WorkspaceViewModel construction in each fresh process. It includes Avalonia platform and application setup, appearance, main window construction and the first marked frame with the settings button visible. Fixture construction, executable boot, service registration, single-instance acquisition, tray registration and OS presentation are outside this interval. Restore calls the window's tray hide and restore methods.
- [The recorder](../../../tests/DevAgents.Tests/Desktop/NativeInteractionRecorder.cs) timestamps dispatch and a custom render-thread draw with Stopwatch. It checks the target state before arming the marker and again after draw. Markers live in the relevant flyout or main window. Polling can add delay. The marker records a draw after the state becomes observable. It cannot prove pixels reached the monitor, that a transition animation completed or that the GPU presented every intermediate frame. Tooltip samples use a window marker after the open flag, so actual tooltip paint remains unmeasured.
- The runner separates the first pass from six repeats. Startup, initial tree filter/reset and first project selection occur once per process. A 150 ms simulated request hold is outside the release-to-ready time. The offline read returns a transient failure with an expired retry date to permit immediate recovery. Workspace monitoring runs in the normal window. Chat polling is explicitly replayed between the stream and scroll tests so the five-second timer cannot race the scroll reset. Each continuous sample waits for draw before the next input. This detects individual long draws, but cannot estimate dropped frames at unconstrained input rates.
- Captures are taken after measured operations on the first pass. Do not compare themed text pixels across machines. Dynamic timestamps, temporary workspace names, transient hover/focus and status content can change. Use bounds and the saved PNGs together.

## How to reproduce

Use an interactive Windows desktop, the repository SDK, PowerShell 7.2+ and a compatible baseline checkout. Keep power mode, monitor, scale, window size and workload fixed. This comparison substitutes only DevAgents.Desktop.dll in two isolated copies of the same Release test output. Use this method only when the dependencies and test-facing API are compatible. Build the baseline in a separate checkout. Keep all output folders outside the test binary directory.

```powershell
dotnet build ../baseline/src/DevAgents.Desktop/DevAgents.Desktop.csproj -c Release
dotnet build tests/DevAgents.Tests/DevAgents.Tests.csproj -c Release
./build/measure-desktop.ps1 -BaselineDesktop ../baseline/src/DevAgents.Desktop/bin/Release/net11.0/DevAgents.Desktop.dll -OutputDirectory artifacts/desktop-comparison
```

For continuous scrolling add `-ComplexLists` and use a new output directory. Match rows in `input.csv` and `collections.csv` by list, iteration and zero-based input index. The latter records the changes in process-wide GC pause milliseconds and generation 0, 1 and 2 collection counts from just before posting through dispatch. A higher-generation collection may also increment lower-generation counts. These counters bracket the queue interval approximately. A collection that completes during the interval may have started earlier. Several inputs can observe the same pause, so use `pressure.csv` for the total per burst. Check sender lateness and marked draws separately. If a burst times out waiting for the last draw, `timeouts.csv` records its list, iteration, dispatched count, completed draw markers and accumulated pause milliseconds at failure. See the [load and fixture instructions](handoff/README.md).

For discrete actions, `milestones.csv` records elapsed time from the start to the first observed ready state, UI marker recording and render-thread draw. An empty field means the checkpoint was missing when the sample was recorded. Before a draw the recorder retains the first recording attempt. A successful draw identifies the recording it actually used. The original timeouts still apply.

The native scroll probe writes one row to `stages.csv` for each delivered draw marker. Join on list, iteration and zero-based input index. The next columns give milliseconds from callback start through setting the offset, from that point to recording the marker on the UI thread, and from recording to execution of the custom draw. The following columns give the change in total process GC pauses over all three stages in milliseconds, the render thread priority at the marker and the changes in Gen 0, 1 and 2 collection counts since dispatch. A collection can overlap more than one marker. Do not add the counts or pause durations across rows. The intervals include scheduling delays. They do not measure pure CPU time or physical display presentation. Input events can share a frame. Use `input.csv` for all inputs and index 29 in `stages.csv` for the last input of each completed burst.

Run the same comparison with `-ComplexLists -IndependentInput` to put the 30 input posts on a dedicated thread with the same short Windows priority scope as UI work. The default still uses the thread pool. Both target one post every 16 ms, use the same dispatcher callbacks and wait for the last marker. Keep the two series separate. A busy sender can leave a long interval between draws before the next post even reaches the UI queue.

- `response.csv` records list, iteration, input index, first drawn index at or beyond that input, signed lateness of the post relative to its target and milliseconds from posting to that draw. When Avalonia combines offsets, several inputs can share the same later marker. This keeps those waits in the distribution without claiming the intermediate positions appeared on screen.
- `clock.csv` records list, iteration, burst start in Stopwatch ticks and ticks per second. Use it to correlate samples from the same machine. Keep first draw latency separate from gaps between consecutive markers.

For a single candidate run use the following command.

```powershell
dotnet tests/DevAgents.Tests/bin/Release/net11.0/DevAgents.Tests.dll --treenode-filter '/*/*/DesktopInteractionProbe/MeasureDesktopAsync' --minimum-expected-tests 1
```

Each successful pair produces process logs, PNGs, startup.csv, panels.csv and samples.csv. The combined CSV includes the build, process, action, pass, scale, elapsed and synchronous times in milliseconds, target bounds and outcome. A failure stops the runner and leaves the partial TestResults directory. Never mix a failed process with a complete comparison. Use [the separate usage probe](../verification.md#native-desktop-ui-checks) for the five-row, two-provider fixture. Timing checks are opt-in. CI checks behavior without a latency threshold.

## Isolated executable launch

The [separate launch trace](launch.csv) is a local experiment. The native test suite above remains the repeatable fixture for the window interval. To repeat the process experiment on Windows, use disposable source copies of 7b07916c and 750c1d05.

1. Redirect local application data, roaming application data and user profile folder reads in each copy to a fresh test directory per pair and build. Set the corresponding child process environment variables, HOME, CODEX_HOME and GEMINI_CLI_HOME to that directory. Remove account tokens from the child environment. Point the two runtime executables to missing files and the update feed to an unused loopback port. Use a non-installed output with no sq.version.
2. In DesktopLauncher.Run in both copies set MainWindow to 1280 × 800, attach a one-pixel, non-interactive copy of NativeInteractionRecorder.FrameMarker to ChatMotionRoot and arm it at Opened. Use RunContinuationsAsynchronously on the completion source. Invalidate the marker and await the first draw with a ten-second timeout. Check ApplicationSettingsButton for effective visibility and positive width, save the draw timestamp, wait 500 ms and request explicit exit.
3. Build src/DevAgents in Release. Run DevAgents.exe directly with UseShellExecute disabled. Take Stopwatch.GetTimestamp immediately before starting the process and use Stopwatch.GetElapsedTime with the saved render timestamp on the same machine. Require a fresh timestamp and exit code zero within 20 seconds. Pause 300 ms and launch again with the same directory. Alternate the baseline and candidate pairs three times.

The archived release package uses different publish options. Measurements of the signed installed program, startup with saved projects, and a genuinely cold OS cache remain open.

## Transition checklist

Sample names refer to [raw recorded series](series.csv). A paired return action verifies the reset. A row describes a family of controls with the same fixture and visible predicate.

| Area and data | Input and expected result | Samples |
| --- | --- | --- |
| Empty shell, 1280 × 800 DIPs | Fresh shell draws, hidden window restores, width decreases 80 DIPs and returns | startup, restore, resize, resize-back |
| Navigation and chat panes | Toolbar button toggles chat twice. Ctrl+B and Ctrl+J toggle their panes and restore. Ctrl+K focuses navigation | toggle-chat, toggle-back, navigation-key, navigation-back, chat-key, chat-key-back, navigation-focus |
| Header and status bar | Tooltip flag opens and closes. Task, review, session, activity, usage and diagnostics surfaces show and dismiss. Task summary reopens after project selection | tooltip, tooltip-dismiss, named Button rows and their -dismiss rows, task-summary-project and its dismissal |
| Settings | Open via toolbar. Each named section becomes visible. Close detaches. Ctrl+comma reopens and Escape detaches | settings, settings-* |
| Appearance | Choose the opposite light/dark variant, verify the actual window variant, restore original selection | theme, theme-back |
| Simulated providers | Open nested AI and connection editors, change Codex/Gemini and GitHub/GitLab, type a dummy token, reset, dismiss | Ai-*, Connections-*, connection-edit |
| Agent assignments | Load two runtime candidates into the chat role, choose a fallback through ProviderModel and use Ctrl+Left/Right to move and restore it | role-open, role-assign, role-dismiss, role-move, role-move-back |
| Nested confirmation | Show above settings, Escape returns false and leaves the underlying view open | confirmation, confirmation-escape |
| Single project | Type a missing tree name, clear it, select the project. Click the workspace breadcrumb then return via tree selection | tree-filter, tree-clear, project, breadcrumb, tree-project |
| 80 issues with ordered dates | Search 079 then clear, enter updated ascending sort, check first number, clear chip, toggle the assignee filter and select/unselect a preparation checkbox | issue-search, issue-clear, issue-sort, issue-sort-clear, issue-assignee, issue-assignee-clear, issue-select, issue-unselect |
| Issue menu and history | Open More then the author filter and dismiss. Jump end/home. Open title, navigate back/forward via buttons and Alt+arrows, Escape to close | issue-menu, issue-author-filter, issue-filter-dismiss, issue-scroll, issue-top, issue-detail, issue-back, issue-forward, issue-key-back, issue-key-forward, issue-escape |
| Project tabs | Select Tasks, Reviews, project settings and Issues. Verify selected index | tab-1, tab-2, tab-3, tab-0 |
| 16 fixed sample tasks | Jump end/home, filter to no matches and restore, switch canvas/list, open and dismiss status diagram, open a task, switch its detail tab, unwind both history entries | task-scroll, task-top, task-search, task-clear, task-canvas, task-list, task-flow, task-flow-dismiss, task-detail, task-detail-tab, task-tab-back, task-back |
| 40 reviews | End/home, search 039 then restore, click target branch and clear, open/dismiss diagram, title and back | review-scroll, review-top, review-search, review-clear, review-branch, review-branch-clear, review-flow, review-flow-dismiss, review-detail, review-back |
| Slow success on Tasks and failed issue read on Reviews | Start project refresh, verify busy state and rows, release gate and check rows when idle. Endpoint checks do not exclude every intermediate blank frame | refresh-slow-feedback, refresh-slow-ready, refresh-offline-feedback, refresh-offline-ready |
| Ask chat | Open session, type eleven successive prefixes, send via button, see waiting state, release 26-message Markdown history. Four incremental snapshots change the final reply. Poll the unchanged history | chat-start, chat-type, chat-send-feedback, chat-response, chat-update, chat-poll |
| Chat history | Jump home/end, send Continue by Ctrl+Enter, observe waiting and completion at 28 messages, close session | chat-scroll, chat-bottom, chat-send-key, chat-key-response, chat-close |

## Experimental controls

The initial trial used randomly generated sample Tasks. Comparing screenshots revealed different titles and counts across processes. The reported comparison uses the same 16 numbered preview rows as the catalog refresh regression fixture. Earlier calibration runs are excluded.

| Calibration observation | Correction |
| --- | --- |
| A delayed scroll callback tried to resolve a name in the old scope after popup construction became lazy | Resolve the activity scroller inside its own content. Test the opened popup. |
| A second slow refresh completed before the gate because the previous offline response specified a future retry | Use an expired retry time on the fake failure and wait for the provider read to begin. |
| Baseline pass 5 lost the requested scroll position while the periodic chat refresh could still run | Replay a separate unchanged poll and wait for the dispatcher to finish queued scrolling before measuring home/end. |
| Reset by toggling review metadata did not restore the identical query string within eight seconds | Use the visible clear button. Verify removal of the branch expression and the full row count. |
| The replacement settings host moved the navigation rail 27 DIPs upward | Restore the measured content inset. Keep the backdrop over the full window. |
| Reusing equal chat records also kept previously translated bindings | Rebind the rows on culture changes. The rendered-control test checks both an unchanged refresh and a language switch. |

The paired runner produces series.csv and summary.csv via [summarize-desktop.ps1](../../../build/summarize-desktop.ps1). To regenerate them from the raw output, run `./build/summarize-desktop.ps1 -RunDirectory artifacts/desktop-comparison`. The [raw series](series.csv) preserve each sample in pass order. The recorded build hashes identify both binaries. For row counts and screenshots, use the per-process folders generated by the runner. [Pixel comparisons](pixels.csv) summarize the first-pass captures. [Bounds differences](bounds-differences.csv) contain the exceptions to identical paired target geometry.

## Coverage limits and follow-ups

The [inventory](surfaces.csv) lists 852 declarations. Of these, 83 have a directly related sample and 769 have a follow-up category. It is a static checklist of XAML controls and bindings, event hooks, RelayCommand methods and shortcut definitions. A declaration can serve multiple inputs, and a single input can involve several declarations. The related sample identifies one exercised path, never every option. Empty sample entries link to the applicable follow-up below. Additional runtime menus and platform surfaces are listed here. No timing claim applies to these gaps.

### Platform

[Track under #142](https://github.com/TedToolkit/DevAgents/issues/142). Installed executable cold/warm launch with saved state, OS tray menu actions (visibility, decisions, settings, update, exit), notifications, second-instance activation, native close/quit shortcuts, file pickers, repository/browser links, clipboard, shell commands, updater and restart need an isolated OS profile and interceptors for external effects. Include macOS/Linux and high DPI separately.

### Navigation

[Track under #142](https://github.com/TedToolkit/DevAgents/issues/142). Add nested workspaces, group scopes, multiple projects, sticky headers, splitters, keyboard tree navigation, breadcrumb search/pagination, rename/removal, context menus, tooltip rendering, outside clicks, pointer drag, keyboard overrides and status navigation with active work. This fixture has one project and uses programmatic control activation. The main-window marker cannot time separate OS popups.

### Workflow

[Track under #142](https://github.com/TedToolkit/DevAgents/issues/142) with [#82](https://github.com/TedToolkit/DevAgents/issues/82) and [#137](https://github.com/TedToolkit/DevAgents/issues/137). Add contention between live simulated workers, dense task graphs, per-frame row continuity during refresh, large nested task sets with varying row heights, all attribute/time/status filters, diagram nodes, canvas drag, issue annotations, Markdown edits, setup, dependency changes, validation, execution, diff navigation, review triage, publishing, cancellation and cleanup. The prepared fixture lacks the necessary lifecycle states and external write simulator.

### Preferences

[Track under #142](https://github.com/TedToolkit/DevAgents/issues/142). Verify durable save and read-back separately from UI selection, pointer reordering, multiple accounts, custom palettes, shortcut recording, connection validation and removal, device auth, notification tests, additional provider variants and error states. The in-memory providers exercise selection and editing only. External account and credential flows require fake endpoints.

### Conversation

[Track under #142](https://github.com/TedToolkit/DevAgents/issues/142). Cover switching between active scopes, long histories beyond 28 messages, high-frequency streaming under load, stopped/retried turns, pending decisions, structured questions, suggestions, reader transitions, image transfer and annotation, dictation, and activity navigation while work runs. The controlled snapshots omit those message types, device input and live Agent workloads.
