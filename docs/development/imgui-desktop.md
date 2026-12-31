# ImGui desktop

The optional ImGui executable shares the application and infrastructure services with the Avalonia desktop. The default desktop entry point and installer still launch Avalonia.

## Run locally

Use the .NET 11 SDK, Git and PowerShell 7. Start from the repository root.

```sh
dotnet run --project src/DevAgents.ImGuiHost -c Debug
```

Debug opens the [sample workspace](../../samples/desktop/README.md). The orange bar identifies this mode. Debug uses the existing sample provider and real agent runtimes. AI actions can send prompts, context and attachments to the configured provider and consume usage. Choose **Recent Digest** with an empty composer for a local result.

```sh
dotnet run --project src/DevAgents.ImGuiHost -c Release
```

Release uses the real DevAgents profile, credentials and workspaces. Close the other Release desktop first. The two hosts share the single-instance coordinator. A second launch can activate the existing desktop.

## Icons and typography

The SDL renderer loads the checked-in [icon atlas](../../src/DevAgents.ImGui.Controls/icons.png) once. The atlas uses Material.Icons paths and the desktop runtime logos. To update the icons, edit the Glyph mapping in [export-imgui-icons.ps1](../../build/export-imgui-icons.ps1) and run the script with PowerShell 7 after restoring the desktop project. Commit the new atlas with the mapping. The exporter uses SkiaSharp from the desktop package cache. The ImGui host does not need SkiaSharp at runtime. Icons use an exact pixel size between 10 and 40 pixels. The font loader uses 3 × 2 oversampling for IBM Plex Sans SC and Maple Mono CN.

## Navigation and chat

- Use **Ctrl+O** to pick a folder, **Ctrl+K** to search, **Ctrl+B** for navigation and **Ctrl+J** for Chat. **Alt+Left** and **Alt+Right** navigate history. **Ctrl+,** opens preferences.
- Drag a vertical divider to resize a side pane. Select a project, open Issues, Tasks, Reviews, Settings or Setup, then open a row. The chat scope follows the selection. The status bar chat icon opens **Sessions**. The bug icon opens **Activity**. Hover over an icon to see its command.
- Choose a mode card to start a session. Quick presets can run immediately. Hover over a lightning icon to distinguish a local command from an AI request. Scopes with one mode open the composer directly. **Finish** asks for confirmation before archiving a conversation.
- **Enter** sends the message and **Shift+Enter** inserts a line break. SDL displays the composition text during IME input. Use the expand icon in the composer to edit a longer draft. **Esc** returns to the side pane.
- Choose an image with **+** or drop files onto the composer. PNG previews use SDL textures, released when no longer displayed. Click a thumbnail to inspect it. JPEG and WebP files have attachment tiles. Each attachment can be removed individually. Image support depends on the mode and model.
- **Read full message** opens long Markdown in a separate reading view. **Copy** copies the original Markdown. Markdown links copy the destination to the clipboard. Scrolling up pauses following the response. Use **Jump to latest** to resume.
- Click the workspace chevron to collapse the tree. Right-click its name to close the workspace. The issue list supports status, label, assignee, milestone and date filters. It honors the scope’s default assignee filter for the connected account.
- The preview is cumulative and transient. Project and aggregate conversational modes forward runtime deltas if the runtime emits them. The application extracts the top-level reply field, checks the current authority and credentials, and withholds trailing credential prefixes. Only the final service snapshot updates history. Deterministic commands, project planning, some specialized modes and providers with final-only responses can complete without a preview.

## Project boundaries

| Project | Responsibility |
| --- | --- |
| DevAgents.ImGuiHost | Composes generated DI modules, shared configuration and sample services. Owns single-instance activation. |
| DevAgents.ImGui | Depends on Application.Contracts and ImGui.Controls. Owns navigation, presentation models, chat scopes, command handlers and the frame loop coordinator. |
| DevAgents.ImGui.Controls | Owns SDL3 window and renderer resources, Hexa.Raii scopes, typography, palettes, controls and cached ktsu Markdown and code rendering. |
| DevAgents.Desktop | Existing Avalonia implementation. Its font files are linked as assets in the ImGui build. |

The SDL thread pumps presentation continuations through UiJobs. Long-running operations carry a cancellation token. Closing the window cancels work and drains continuations before disposing the application services. The application owns repository writes, task execution, authorization and stored decisions.

## SDL window frame

The toolbar combines navigation, page actions and window controls in a single 44-unit row. Drag its empty middle area to move the window. Resize from any edge or corner while restored. The right-hand buttons minimize, maximize or restore, and close. Under SDL hit testing, double-click and snapping behavior in the drag area belongs to the desktop window manager and may vary by platform.

The host starts hidden and presents the first frame before showing the window. SdlWindowChrome registers an SDL hit-test callback and keeps it alive through window destruction. It uses the layout bounds in window coordinates to exclude both groups of buttons from the drag area. The maximized window gives its edges back to the client. Backends that reject hit testing keep system decorations and omit the custom caption buttons.

## Rendering and shared controls

The desktop host registers a single `RenderScheduler` per SDL loop. UI continuations posted to `UiJobs`, task progress, workspace updates, service notifications and single-instance activation signal it. The first request pushes an SDL event. Further requests share that event until the UI thread acknowledges it. Acknowledgement precedes draining the queue. If the 128-callback budget runs out, the queue schedules the next pass.

The loop waits for input between updates. The one-second safety timeout checks for a missed wakeup without redrawing. An active text field receives a 400 ms caret tick. Keyboard holds, mouse drags and queued input can request follow-up frames. A minimized window continues to dispatch jobs without submitting rendering commands. The chat reader requests one additional layout pass when its content height changes while following the conversation.

When adding a view, reuse the controls in `DevAgents.ImGui.Controls`. The `Widgets` partials group navigation, fields, icons and list rows. The icon renderer selects a pre-rendered atlas cell for the current scale. Buttons keep native ImGui interaction and focus behavior. Views supply domain data, command enablement and confirmation logic. Use `UiJobs` for asynchronous work. If a background service updates a snapshot independently, subscribe to its change notification during the desktop session and detach on shutdown.

## Workspace status bar

The 35-unit footer shares task and review filters with the corresponding lists. Open either summary and choose an active or archived state to filter the current project, group or workspace. The sessions button shows running work and active conversations. Selecting a conversation restores its project and chat context. The activity button pauses on hover and opens a searchable feed. A one-shot timer wakes the renderer for queued messages and relative timestamps.

The right edge shows remaining quota per connected account and bucket. A provider icon without a ring indicates that no quota percentage is available. A red marker indicates exhausted quota. The usage popup supports refresh, provider preference, reconnect and settings. Update notices open release information. Right-click a notice for settings.

## Verification

Track the evaluation in [#180](https://github.com/TedToolkit/DevAgents/issues/180). Compare both hosts with the same sample data, window size and display scale. Use the [Chat Lab](../../samples/ChatLab/README.md) only for isolated rendering comparisons. Its measurements exclude most of the desktop.

For a quick visual review, start with `workspace-06.png` for the initial workspace, `workspace-65.png` for a simulated incremental reply, `Plan-project.png` for the destination editor and `Usage-preview.png` for the fictional quota data. These files are generated locally by the following check.

```sh
dotnet run --project src/DevAgents.ImGuiHost -c Debug -- --check artifacts/desktop-check
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1
```

The Debug check uses hidden SDL windows and software rendering. It first captures `Empty-workspace.png` with no open workspace or recent folders in an isolated profile. It then opens the populated sample and checks the drag area, client controls and all eight resize directions when SDL hit testing is available. It posts a burst of 300 continuations after a delay, captures the main pages, injects Chinese UTF-8 input, checks draft isolation across navigation and requests a local digest. It expands and closes the editor, previews the bundled logo, renders a local two-stage Markdown fixture, then checks the digest reader and Escape navigation. The four aggregate tabs are captured as Issues.png, Tasks.png, Reviews.png and Settings.png. The check captures the five status popups, omits account names from the usage preview, then uses mouse input to open both summaries and select Failed tasks and All active reviews. It then captures the Plan a Project form and a separate usage popup with fictional profiles and quota windows. The check times out after one minute. It never submits an AI prompt. A physical IME candidate window, real provider streaming, native pickers and remote writes require separate interactive verification.

## Parity work remaining

The alternate frontend is experimental. It uses an English interface. It does not yet reproduce all Avalonia icons, transitions, localization, custom themes, shortcut editing, accessibility or tray behavior. Its search controls, setup editor, task workflow, review diff viewer and account settings expose a subset of the original controls. Email configuration, image region annotation and delivery artifact previews remain in Avalonia. The ImGui host is outside the default installer and update pipeline.
