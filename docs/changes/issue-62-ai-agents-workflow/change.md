# Configure AI Agents and implement the end-to-end Issue-to-Task execution and delivery workflow

- Source: [DevAgents Issue #62](https://github.com/TedToolkit/DevAgents/issues/62)
- Baseline: `development`

## Goal

Introduce configurable AI Agent profiles across Application, Workspace, Group, and Project scopes, activate real AI-driven `Issues + Annotations → Prepare → Tasks` planning in production Desktop, and build out the end-to-end Task execution, verification, review, delivery, and completion workflow.

## Delivered in this PR

1. **Modular AI Agent & Eval Architecture**:
   - Added `src/DevAgents.Agents` (referencing only `DevAgents.Application.Contracts`) for output language resolution (`OutputLanguageResolver`), prompt builders (`PreparePromptBuilder`, `TaskValidationPromptBuilder`), schemas, and deterministic evaluators (`LanguageComplianceEvaluator`, `TaskCompletenessEvaluator`, `GranularityComplianceEvaluator`, `PrepareEvaluationRunner`).
   - Added `tests/DevAgents.Evals` with offline golden-dataset evals (`PrepareOfflineEvalTests`) and an opt-in live runtime eval harness (`PrepareLiveEvalTests`, enabled via `DEVAGENTS_RUN_LIVE_EVALS=1`).
2. **Scope-Inheritable Output Language & Role-Specific Agent Assignments**:
   - Extended `WorkspaceScopeOverrides` and `WorkspaceService.ScopeSettings` with 3-level inherited `OutputLanguage` (defaulting to `AppearanceLanguage.System` = follow interface language) and per-role `AgentAssignments` (`Chat`, `Prepare`, `Validation`, `Developer`, `Reviewer` — removing the redundant `Default` role).
   - Added `AgentRole.Chat` configuration in Application Settings (`AI`) and Workspace/Group/Project Settings, and wired `ChatService` and `RuntimeService` to honor per-role provider/account, model, and reasoning-effort overrides through `RuntimeDispatchPolicy`.
3. **Per-Entity Repository Storage & Windows Atomic Write Hardening**:
   - Replaced monolithic JSON files with repository-pattern per-entity storage under `.devagents/issues/` and `.devagents/tasks/` with Windows atomic write retry handling.
4. **Real Prepare Agent, Manual Tasks, `NeedsConfirmation` & Chat-Routed AI Validation**:
   - Switched `DevAgentsComposition.CreateDefault()` to `previewTasks: false` so production Desktop runs `TaskPreparationService`.
   - Grouped Prepare requests per Project and target branch, added `TaskPreparationGranularity` (`Auto`, `OnePerIssue`, `MergeIntoOne`), non-blocking async Prepare queueing (`EnqueuePreparation`, `CancelQueuedPreparation`, `PreparationQueueChanged`), and disabled re-selecting Issues already being prepared.
   - Added manual Task creation (`+ New Task`), editable `Dependencies` and `Related Issues`, `Target branch` dropdown selection, `MarkdownEditableField` (auto-saving, Escape-to-exit, Markdown preview / plain-text editing), and inline field validation badges (`TaskFieldValidationBadge`) that route AI fix suggestions into Task Chat.
   - Added `PreparedTaskStatus.NeedsConfirmation` (`TaskDisplayStatus.NeedsConfirmation`), `Done` + `Cancelled` **Archived** grouping (excluded from the default Active view), downstream dependency blocking when a prerequisite Task is cancelled, and a unified primary split action (`Validate` when confirmation is needed, `Start`/`Pause` otherwise).
5. **Desktop Status Bar, Activity Broadcasts, Tray & Shared Controls**:
   - Standardized the single-window footer layout (`Tasks | AI Sessions` on the left, centered `Agent Activity`, `Update | AI Usage` on the right) using shared `StatusPopupCard` and `SearchFilterComposer` controls.
   - Added always-on `Tasks` status summary (with disabled 0-count rows/headers), `AI Sessions` indicator with unread Chat reply badges and click-to-jump navigation, **Clear updates** (`ClearCompletedActivity`) and Prepare/Validation activity broadcasts, unified `ToggleChatButton` icon, and red Tray `Exit DevAgents` menu text.
6. **Minimal Disabling Policy, Disabled-Button Tooltips & Unified Opaque Input System**:
   - Applied minimal UI disabling (Chat input stays enabled during `IsChatBusy`, AI numeric settings stay editable during `IsRuntimeBusy`, per-task validation/control locks, non-blocking background Project refresh).
   - Enabled `ToolTip.ShowOnDisabled="True"` globally for `:is(Button), :is(SplitButton)` and wired `DisabledTooltip.Reason` across all Desktop views with 10-language localization parity and an architecture guard test (`DisabledButtonsDefineDisabledTooltipReasonAsync`).
   - Replaced SukiUI's translucent `GlassCard` wrappers on `TextBox` and `ComboBox` with DevAgents' opaque native `ControlTemplate`s (`PART_BorderElement`), shared `InputSurface*` / `InputBorder*` tokens, reusable `Border.inputSurface` (`.readonly`) and `Border.composer` styles, updated `docs/principles/README.md`, and verified visual parity across Light & Dark themes (`DesktopInputSurfaceTests`).
