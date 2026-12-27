# ADR-004: Local-First, Non-Blocking Frontend & Lock Hygiene

- Status: Accepted ([Issue #82](https://github.com/TedToolkit/DevAgents/issues/82)).
- Date: 2026-12-27.
- Decision owner: DevAgents maintainer.
- Scope: UI availability, read/write separation, concurrency boundaries across `Desktop`, `Application`, and `Infrastructure`.
- Related decisions: [ADR-001](ADR-001-application-contracts-and-composition.md), [ADR-002](ADR-002-agent-behavior-constraints.md).

## Context

Prior to Issue #82, local operations (reading/creating/editing/starting local Tasks, editing local Scope Settings, and discussing local code in Chat) were blocked by remote synchronization state (`IssueSyncState.Fresh` / `Pending`), single-active-workspace loading (`IsProjectLoading` / `IsStartupPreview`), and a coarse `WorkspaceService._gate` mutex held across HTTP requests, Git CLI subprocesses, and cross-process file locks. Additionally, `TaskPreparationService.ReadAsync` issued `4+N` remote API calls on every local Task reload, and `FileTaskRepository` performed sequential reads and `O(2N)` JSON serialization on every commit.

## Decision

Adopt four architectural principles governing frontend responsiveness and backend concurrency:

1. **Local-First Data & Actions**:
   - Local entities (`.devagents/tasks/`, manual Tasks, Scope Settings, local code Chat) are readable, editable, and executable immediately from local workspace state without waiting for remote Issue synchronization (`IssueSyncState.Fresh`), active single-workspace selection, or `IsStartupPreview` completion.
2. **Read/Write Separation & Async Remote Reconciliation**:
   - UI read paths (`ITaskService.ReadLocalInWorkspaceAsync`) read only local persistence and in-memory state with zero remote HTTP calls.
   - Remote verification, branch drift, and Issue sync run asynchronously in the background or at explicit remote admission/delivery gates (preserving ADR-002 proof-carrying invariants).
3. **Action-Scoped UI Availability**:
   - Avoid coarse global flags (`IsBusy`, `IsProjectLoading`) from disabling unrelated local controls. Gate each command only on the preconditions that actually apply to that action.
4. **Lock Hygiene (Never Hold Mutexes Across External I/O)**:
   - Process-wide in-memory locks such as `WorkspaceService._gate` must only protect short-lived in-memory state reads/transitions. Capture immutable snapshots under the lock, release it before any HTTP call, Git CLI execution, or cross-process file claim, and re-verify invariants (TOCTOU fencing) before committing.

## Consequences

- Desktop UI remains responsive during network latency, offline periods, and background workspace discovery.
- Local-first Chat discussions (`ChatIntent.Discuss` without remote Issue sources) work offline while retaining credential-leak protection (`CheckChatTextAsync`).
- Persistence (`FileTaskRepository`) uses per-file stat caches, bounded parallel sharded reads, and `ReferenceEquals` skip-serialization on unmodified records while preserving tamper detection.
- Remote mutations (`PrepareIssue`, `PublishIssue`, `CommitTaskContextAsync` for Issue-derived Tasks) retain full online authority and revision fencing per ADR-002.
