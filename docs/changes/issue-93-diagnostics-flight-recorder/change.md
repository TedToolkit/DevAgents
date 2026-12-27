# Add local diagnostics flight recorder and one-click AI-ready feedback snapshot

- Source: [DevAgents Issue #93](https://github.com/TedToolkit/DevAgents/issues/93)
- Baseline: `development`

## Goal

Provide a local-only **Diagnostics Flight Recorder** and one-click **AI-Ready Feedback Snapshot** so that whenever DevAgents behaves unexpectedly during dogfooding or daily development, the maintainer can capture the exact active UI context, linked repository state, recent AI runs, and sanitized logs into a self-contained bundle and paste a concise prompt snippet to an AI coding agent.

## Scope

### Logging & Crash Capture (`DevAgents`, `DevAgents.Desktop`)
- Implement `FileLoggerProvider.BeginScope` with an `AsyncLocal` scope stack so log lines include active scopes.
- Sanitize all log messages and exception strings via `DiagnosticTextSanitizer` before writing to `%LOCALAPPDATA%\DevAgents\logs\`.
- Capture unhandled exceptions via `AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`, and Avalonia `Dispatcher.UIThread.UnhandledException`.
- Log concise workflow stage transitions in `TaskWorkflowExecutionCoordinator`.

### AI Run Flight Recorder (`DevAgents.Application`, `DevAgents.Infrastructure`)
- Inject optional `IAiRunDiagnosticStore` and `TimeProvider` into `AgentWorkflow` (single AI execution gateway).
- Record sanitized `AiRunDiagnosticRecord` JSON files under `%LOCALAPPDATA%\DevAgents\diagnostics\runs\<yyyyMMdd>\<diagnosticRunId>.json` with 7-day automatic retention.
- Propagate optional `AgentDiagnosticContext` from `TaskWorkflowExecutionCoordinator`, `TaskPreparationService`, `ChatService`, and `ManagedIssueService`.

### Feedback Snapshot (`DevAgents.Application.Contracts`, `DevAgents.Application`, `DevAgents.Infrastructure`)
- `IDiagnosticsService.CaptureSnapshotAsync` writes a self-contained bundle under `%LOCALAPPDATA%\DevAgents\diagnostics\snapshots\<snapshotId>\`:
  - `summary.md`: AI-first structured summary (target context, linked `.devagents/` paths, recent AI runs table, recent agent activity, log tail).
  - `snapshot.json`: Source-generated Native AOT JSON payload.
  - `recent.log`: Sanitized log excerpt within the configured time window.
  - `runs/*.json`: Copied matching AI run records.
  - `context/*`: Best-effort sanitized copies of linked `.devagents/` Task, Issue, and Conversation state files (capped at 512 KB per file).
- Returns a copy-ready `PromptSnippet` referencing the exact target, user note, and bundle paths.
- Snapshot directories older than 30 days are cleaned up on write.

### Desktop UI, Shortcut & Localization (`DevAgents.Desktop`)
- Title-bar `CaptureDiagnosticsButton` (`BugOutline` icon) opening a `WorkspaceFlyout` with live context preview, category pills (`Bug`, `AI Quality`, `UI / UX`, `Performance`, `Other`), optional note, **Capture & Copy for AI**, and folder shortcuts.
- Customizable keyboard shortcut (`Ctrl+Shift+D` / `Meta+Shift+D`).
- Localized across all 10 `Localization*.json` files.

## Verification

- Unit, integration, and headless Avalonia UI tests under `tests/DevAgents.Tests/Diagnostics/`.
- `dotnet format whitespace --verify-no-changes` and `dotnet format style --verify-no-changes`.
- Full `./build/verify.ps1` verification.
