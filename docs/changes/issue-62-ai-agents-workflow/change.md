# Configure AI Agents and implement the end-to-end Issue-to-Task execution and delivery workflow

- Source: [DevAgents Issue #62](https://github.com/TedToolkit/DevAgents/issues/62)
- Baseline: `development`

## Goal

Introduce configurable AI Agent profiles across Application, Workspace, Group, and Project scopes, activate real AI-driven `Issues + Annotations → Prepare → Tasks` planning in production Desktop, and build out the end-to-end Task execution, verification, review, delivery, and completion workflow.

## Phase 1 Delivered

1. **Modular AI Agent & Eval Architecture**:
   - Added `src/DevAgents.Agents` (referencing only `DevAgents.Application.Contracts`) for output language resolution (`OutputLanguageResolver`), prompt builders (`PreparePromptBuilder`, `TaskValidationPromptBuilder`), schemas, and deterministic evaluators (`LanguageComplianceEvaluator`, `TaskCompletenessEvaluator`, `GranularityComplianceEvaluator`, `PrepareEvaluationRunner`).
   - Added `tests/DevAgents.Evals` with offline golden-dataset evals (`PrepareOfflineEvalTests`) and an opt-in live runtime eval harness (`PrepareLiveEvalTests`, enabled via `DEVAGENTS_RUN_LIVE_EVALS=1`).
2. **Scope-Inheritable Output Language & Agent Role Assignment**:
   - Extended `WorkspaceScopeOverrides` and `WorkspaceService.ScopeSettings` with 4-level inherited `OutputLanguage` (defaulting to `AppearanceLanguage.System` = follow interface language) and `AgentAssignments` (`AgentRole.Default`, `AgentRole.Prepare`, and future roles).
   - Wired `RuntimeService.PrepareRunAsync` and `AgentWorkflow.AnalyzeAsync` to honor per-role provider/account, model, and reasoning-effort overrides through `RuntimeDispatchPolicy`.
   - Exposed `OutputLanguage` and `Default Agent` / `Prepare Agent` selectors in Desktop Scope/Project Settings.
3. **Real Prepare Agent, `NeedsConfirmation`, Non-blocking Queue & Completeness Validation**:
   - Switched `DevAgentsComposition.CreateDefault()` to `previewTasks: false` so production Desktop runs `TaskPreparationService` instead of `SampleTaskService`.
   - Added `TaskPreparationGranularity` (`Auto`, `OnePerIssue`, `MergeIntoOne`) to `ITaskService`, `PreparePromptBuilder`, and the Issues footer UI.
   - Added `PreparedTaskStatus.NeedsConfirmation` (`TaskDisplayStatus.NeedsConfirmation`) and `TaskDefinition.ConfirmationItems` so imperfect/ambiguous Tasks are emitted with inline confirmation items, blocked from auto-queueing, surfaced in Task Details with a **Confirm & save** action, and included in `TaskStatusDiagramView`.
   - Added non-blocking async Prepare queueing (`EnqueuePreparation`, `CancelQueuedPreparation`, `PreparationQueueChanged`) with live running/waiting indicators in Issues footer, Tasks tab, and MainWindow status bar.
   - Added `TaskWorkflowStageKind.Validation` and `ITaskService.ValidateTaskAsync` (Harness Layer 1 deterministic checks + revision-bound proof cache + AI Layer 2 completeness check).
