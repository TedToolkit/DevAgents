# Whole-Project Architecture Audit & Refactoring Roadmap

- Date: 2026-12-26
- Context: Post-merge architectural audit across `src/` (`DevAgents.Application.Contracts`, `DevAgents.Agents`, `DevAgents.Application`, `DevAgents.Infrastructure`, `DevAgents.Desktop`, `DevAgents`) after Issue #74, #75, #77, and #78.

## 1. Completed Architectural Boundaries (Issue #74)

1. **Unified AI Execution Gateway (`IAgentExecutionGateway` / `AgentWorkflow`)**:
   - All AI calls across `ChatService`, `ManagedIssueService`, `IssueWorkflow`, `TaskPreparationService`, and `TaskWorkflowExecutionCoordinator` depend on `IAgentExecutionGateway` rather than concrete `AgentWorkflow` (enforced by `ArchitectureTests.ApplicationServicesDependOnAgentGatewayInsteadOfConcreteAgentWorkflowAsync`).
   - All `IAgentRuntime` references in `Application` stay strictly inside `Agents/AgentWorkflow.cs` and `Runtimes/RuntimeService.cs` (enforced by `ArchitectureTests.ApplicationAiCommunicationIsCentralizedInAgentWorkflowAndRuntimeServiceAsync`).
   - Three isolated priority pools (`Interactive`, `UserAction`, `Background`), default non-interactive stall timeouts, and multi-candidate / credits fallback are governed in one place.
2. **Non-Blocking `RuntimeService` Lock Splitting & TTL**:
   - Separated fast in-memory `_stateLock` from per-profile `_profileInspectGates` and added a 30-second per-profile dispatch-freshness TTL so AI runs never block UI settings/usage refreshes.
3. **Dual-Channel Workflow Events & UI Coalescing**:
   - `TaskWorkflowChangeKind.StateChanged` (150ms coalesced reload) vs. `TaskWorkflowChangeKind.LiveProgress` (300ms throttled in-memory status text, zero disk reads).
4. **Cohesive `TaskWorkflow` Execution Decomposition (`ITaskWorkflowExecutor`)**:
   - Split the 2,243-line `TaskWorkflowExecutionCoordinator` into focused collaborators: `TaskWorkflowExecutionCoordinator` (scheduling & loop orchestration), `TaskWorkflowStateStore` (durable attempt/revision state & orphan recovery), `TaskWorkflowSliceExecutor` (CodeTdd/Documentation/Investigation slice execution), and `TaskWorkflowDeliveryExecutor` (Draft PR & delivery completion).

## 2. Completed Local-First & Performance Boundaries (Issue #82)

1. **Local-First Task Loading, Control & Non-Blocking UI (`ADR-004`)**:
   - Added `ITaskService.ReadLocalAsync` / `ReadLocalInWorkspaceAsync` (zero remote HTTP calls) and updated Desktop Task loading (`LoadTaskDataAsync`, `PreloadEntryTasksAsync`) to use local-first reads.
   - Removed `IssueSyncState.Fresh`, `Issues.State == Pending`, `IsStartupPreview`, and unrelated `IsBusy` UI gates on local Task operations, Manual Task creation, and Scope Settings.
   - Enabled cross-workspace local manual Task creation, editing, and `Start` without instantiating `CreateCatalogWorkspace()`.
2. **`WorkspaceService._gate` Lock Splitting & Local-First Chat**:
   - Released `_gate` before HTTP, Git CLI, and cross-process file claims across `CaptureTaskReadSnapshotAsync`, `CaptureTaskContextsAsync`, `CaptureManualTaskContextAsync`, `WithChatProjectAsync`, `WithTaskAuthorityAsync`, and `CheckChatTextAsync`, preserving TOCTOU revision fencing.
   - Added `WithLocalChatProjectAsync` for offline-capable `ChatIntent.Discuss` (retaining credential-leak checks).
3. **Persistence, Diffing & Incremental Catalog Refresh**:
   - `FileTaskRepository`: added per-file stat caches (`_indexCache`, `_taskCache`, `_preparationCache`), bounded parallel sharded reads, and `ReferenceEquals` O(1) incremental write skipping while preserving disk tamper detection.
   - `WorkspaceBrowserViewModel`: added O(1) `AreTaskOverviewsEquivalent` fast path in `RetainEquivalentRows`, incremental single-project `RefreshCatalogProjectTasksAsync`, and `BackgroundOperationScope` for lifetime-bound background operations.
4. **Git Subprocess Batching, Shared Stat Cache, Secret Caching & Lifecycle Hygiene (Phase 4)**:
   - `FileStatCache<T>`: unified stat-validated persistence caching across `FileTaskRepository` and `FileManagedIssueRepository` (with parallel sharded reads and `ReferenceEquals` write skipping).
   - `GitCheckoutInspector`: replaced per-remote and per-markdown subprocess spawns with single `git remote -v` and `git cat-file --batch` calls.
   - `WorkspaceService`: cached credential secrets per catalog revision in `CheckHostChatCredentialsAsync`.
   - `WorkspaceViewModel.Chat` & `WorkspaceBrowserViewModel`: paused idle `MonitorChatAsync` polling when Chat is hidden and no runs are in flight; unsubscribed singleton events and stopped timers in `Dispose()`.
5. **Authority Deduplication, Tab Constants & Contracts Organization (Phase 5)**:
   - `WorkspaceService`: extracted `VerifiedRepositoryAuthority` and `WithVerifiedRepositoryAuthorityAsync` to eliminate duplicate authority verification boilerplate.
   - `ProjectTabIndex` & `TaskDetailTabIndex`: replaced magic integer tab indices across `WorkspaceBrowserViewModel` and `WorkspaceViewModel`.
   - `DevAgents.Application.Contracts`: grouped 167+ flat `Dtos/` files into 12 domain subfolders (`Activity/`, `Agents/`, `Appearance/`, `Chat/`, `Connections/`, `Desktop/`, `Issues/`, `Projects/`, `Runtimes/`, `Tasks/`, `Updates/`, `Workspaces/`) and moved `AgentActivityStateChangedEventArgs.cs` / `DesktopPreferenceChangedEventArgs.cs` from `Services/` into `Dtos/`.
6. **Standalone Child ViewModels (Phase 6)**:
   - Extracted standalone `ProjectSetupViewModel` and `ScopeSettingsViewModel` out of `WorkspaceBrowserViewModel` with explicit callback wiring and thin delegating facades for backward-compatible XAML binding.
7. **Deep-Audit Store Caching, Lifecycle Completion & Layering Enforcement (Phase 7)**:
   - `RepositoryLocalProjectStore` & `ChatProjectStore`: added `FileStatCache<T>` read caching and write-through/invalidation to eliminate repeated JSON deserialization on hot paths while preserving disk tamper detection.
   - `ProjectSetupViewModel` & `WorkspaceViewModel.StopAsync`: wired `BackgroundOperationScope` into `ProjectSetupViewModel` and called `Browser.Dispose()` on shutdown to guarantee zero dangling singleton subscriptions.
   - `ITaskWorktreeManager.ResolveHeadShaAsync`: moved `Process.Start("git rev-parse HEAD")` out of `DevAgents.Application` (`TaskWorkflowDeliveryExecutor`) into `DevAgents.Infrastructure` (`GitTaskWorktreeManager`), enforced by `ArchitectureTests.ApplicationLayerDoesNotSpawnProcessesDirectlyAsync`.
8. **Crystal-Clear Domain Folder Organization (Phase 8)**:
   - Grouped `src/DevAgents.Application/Tasks/` (`Abstractions/`, `Models/`, `Preparation/`, `Workflow/`), `src/DevAgents.Infrastructure/Workspaces/` (`Git/`, `Providers/`, `Setup/`, `Storage/`), `src/DevAgents.Desktop/{Models,Services,ViewModels,Views}/`, and `tests/DevAgents.Tests/` into clear domain subfolders without breaking namespaces or XAML bindings.

## 3. Prioritized Follow-Up Refactoring Issues

The remaining structural hotspots should be tackled in dedicated follow-up Issues:

| Priority | Hotspot | Current Metrics | Recommended Refactoring |
| --- | --- | --- | --- |
| **P1** | Remaining Desktop Shell God ViewModels (`WorkspaceBrowserViewModel`, `WorkspaceViewModel`) | `ProjectSetupViewModel` and `ScopeSettingsViewModel` extracted; remaining surfaces (`Tasks`, `TaskDetail`, `Issues`, `Reviews`, `ChatPane`) still in partial files | Continue extracting standalone child ViewModels (`TaskListViewModel`, `TaskDetailViewModel`, `ChatPaneViewModel`) with explicit parent-child messaging. |
| **P2** | `WorkspaceService` & `TaskPreparationService` | `WorkspaceService` (4 partials, ~4,500 LOC), `TaskPreparationService` (4 partials, ~3,600 LOC) | Split `WorkspaceService` into `WorkspaceCatalogService`, `WorkspaceScopeSettingsService`, and `WorkspaceSetupService`; split `TaskPreparationService` into `TaskPreparationQueueService`, `TaskValidationService`, and `TaskCrudService`. |
| **P3** | Remaining Unbound Fire-and-Forget Tasks | Remaining `_ = ...Async(...)` calls outside Task/Catalog hot paths | Expand `BackgroundOperationScope` adoption across remaining Desktop ViewModels and `WorkspaceService`. |