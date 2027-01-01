# State transitions and recovery

DevAgents records commands, immutable attempts, observations, delivery phases and publication receipts. The Application layer uses TedToolkit.Orchestration.StateMachine declarations for lifecycle decisions. Delivery, preparation, attempts and Chat decisions use static transition graphs. Each graph declares allowed destinations and their sources. Generated checks validate direct changes without allocating a machine or scanning metadata. The caller handles unchanged snapshots and legacy records. Analysis uses the requested analysis state as the command for `Fire`. Its guards read the previous and updated snapshots. The updater uses `TransitionWhen` for prepared and unavailable downloads and sends other outcomes to `Failed`. The existing repository claim, command lock or attempt handle protects the write. No machine object or extra status column is stored.

[TaskMachine](../../src/DevAgents.Application.Contracts/Dtos/Lifecycle/TaskMachine.cs) and [ReviewMachine](../../src/DevAgents.Application.Contracts/Dtos/Lifecycle/ReviewMachine.cs) are static graphs that share the `LifecycleTrigger` enum. Each `TransitionOn` binds a command to a destination and its allowed sources. Use `GetDestination` for required transitions and `TryGetDestination` when a stale command can be ignored. Both queries and the diagram metadata come from the same declarations. Review retries track progress locally until the snapshot is ready to persist. Static validation rejects guards, fallbacks and lifecycle hooks at compile time. Diagram highlighting remains a presentation choice.

[TaskTransitions](../../src/DevAgents.Application.Contracts/Dtos/Lifecycle/TaskTransitions.cs) and [ReviewTransitions](../../src/DevAgents.Application.Contracts/Dtos/Lifecycle/ReviewTransitions.cs) contain the public edges used by the desktop diagrams and the Application layer. An edge describes an allowed event. The service also checks prerequisites, ownership, current revision and evidence. A repeated notification can refresh metadata without firing an event. An old attempt cannot settle a new one.

## Task

| Current state | Event and destination |
| --- | --- |
| NeedsConfirmation | Successful validation returns to Backlog or queues an authorized start. Cancel ends the Task. |
| Backlog | Start records queue position and policy. An outstanding prerequisite gives Blocked, otherwise Queued. |
| Blocked | Satisfying dependencies releases a pending Start to Queued. A cancelled prerequisite requires editing the dependency and validating again. |
| Queued | Synchronization, transient reads, backoff and capacity waits keep the same position. Dispatch enters Running. A changed source gives NeedsInput. A permanent startup error gives Failed with the provider or validation reason. |
| Running | Clarification gives NeedsConfirmation, a decision gives NeedsInput, a candidate enters Delivering and an execution error gives Failed. An interruption retains the checkpoint and gives Paused. |
| Delivering | Verification completes the Task, rework returns to Running, and approval or a blocked merge gives NeedsInput. |
| NeedsInput | Supply the requested input, approval or explicit retry to continue. Start alone cannot grant approval. |
| Failed | Start makes a fresh queued request. Pause permits edits first. Previous failures remain visible in Workflow. |
| Paused | Start resumes with the saved position and checks prerequisites again. |
| Done, Cancelled | Archived. Neither permits another Start. |

Cancel is available for all nonterminal Tasks. Pause applies to Queued, Running, Delivering, NeedsInput and Failed. [Task status](../product/task-status.md) includes the diagram.

At startup, a current Start, a position, satisfied prerequisites and a runnable definition are required. A successful validation alone is safe to reuse. A running or completed writer, existing delivery, later stop command or failed attempt prevents automatic execution. A retry uses evidence at the time of its own Start. Newer Workflow revisions cannot invalidate a historical retry.

The dispatcher releases execution capacity during provider backoff. It honors the provider deadline or waits 30 seconds and rechecks. Pause and Cancel interrupt the wait. Movement of the same target branch requires verification at the new SHA. A changed Issue, discussion or definition requires a decision. Workflow contains the startup reason even if no agent was launched. A failure to save the local command goes to Diagnostics.

## Review round

| Current state | Event and destination |
| --- | --- |
| Idle | Start creates a Queued round. |
| Queued | Dispatch enters Running. Pause and Cancel stop the request. A permanent preflight error gives Failed. |
| Running | A transient snapshot read releases the slot and returns to Queued. Success enters ReadyForTriage. Pause, Cancel and Fail stop the run. |
| Paused, Failed | Resume or Retry queues a compatible round. A changed head starts a new round. Cancel archives the round. |
| ReadyForTriage | Edit selections, publish, cancel or start a new review. A manually synchronized snapshot can be triaged without an AI run. |
| Publishing | The intent is durable before the remote write. A confirmed review enters Published. An uncertain outcome enters Failed with the reason and instructions to verify the remote. |
| Published, Cancelled | History is read-only. Re-review creates a new Queued round. |

Summary loading restores a queued round only for the same open native request, project and round after checking the latest stored state. An interrupted AI run becomes Paused. An orphaned Publishing record requires remote verification. The client never repeats a publication automatically. A stale head stops publication before any write. Failed thread resolutions are recorded on the published receipt. Worktree cleanup is independent of publication success.

## Attempt

A Running attempt can finish once as Passed, ChangesRequested, NeedsInput, Interrupted or Failed. Rework appends an attempt. Human decisions and startup errors can be recorded as complete evidence in one write. A failed test inside a repair loop remains part of that attempt's evidence. Only current evidence controls the Task.

## Delivery

| Phase | Next decision |
| --- | --- |
| InProgress, LocalBranch, DraftCreated | Prepare a candidate, request approval, begin integration or finish local work or an investigation. |
| AwaitingApproval | Approval for the current candidate gives Approved. Requested changes return to InProgress. |
| Approved | Queue or begin integration, complete local work, or request fresh approval if the candidate changed. |
| QueuedForIntegration, Integrating | Integrate, obtain fresh approval after a changed tree, deliver directly or move to provider checks. Interrupted integration gives MergeBlocked. |
| WaitingForChecks, ReadyForReview | Reconcile checks and the remote result. A merged request gives Merged. A closed request gives ClosedUnmerged. |
| ConflictRework, FunctionalConflictEscalated, MergeBlocked, ClosedUnmerged | Follow the recorded rework or owner decision. Recheck approval and branch ownership before writing. |
| Merged, DeliveredDirect, DeliveredLocal, CompletedInvestigation | Terminal. Evidence can be refreshed without reopening delivery. |

[DeliveryLifecycle](../../src/DevAgents.Application/Tasks/DeliveryLifecycle.cs) maps the exact persisted phase names to internal enum values and checks phase changes. Unphased legacy records may acquire a first phase. Repeated values preserve existing metadata refresh behavior. The coordinator still verifies the actual commit, tree and approval request.

## Preparation

Preparing can settle as Prepared, NoAction, NeedsInput, Interrupted or Failed. A clarification, retry or resume can reenter Preparing. The final admission combines the eligible plan and outstanding questions before checking the transition. A selection can yield Tasks and still require an answer. Changed input or an interrupted provider read preserves the preparation as Interrupted.

## Managed Issue analysis

Missing means there is no definition. A valid definition yields NeedsInput for open questions and Ready otherwise. Changed observation, annotation or discussion evidence gives Stale. A current diagnostic gives Failed. Staleness takes precedence. A successful analysis appends a version and clears the diagnostic. Restored evidence can make a previous definition current again.

## Chat decisions

[ChatDecisionMachine](../../src/DevAgents.Application.Contracts/Dtos/Chat/ChatDecisionMachine.cs) limits owner approval and rejection to pending proposals. The same routes validate persisted changes and identify operations that can still complete. A failed publication can be retried. An uncertain publication enters Reconcile and can only look up the exact operation marker. Repeated failure and reconciliation can refresh diagnostics. Approval time, proposal identity, immutable payloads and publication evidence remain separate checks.

## Application updates

[ApplicationUpdateMachine](../../src/DevAgents.Application/Updates/ApplicationUpdateMachine.cs) binds installation to the release in a Ready or Restarting snapshot. A recheck of the same version preserves the verified package. If a different version is offered, discard the old package and require a new download before restart or installation on exit. A failed recheck leaves a verified release intact. Once restart begins, repeated requests cannot initiate a second shutdown.

## Retry limits and verification

Dispatch resolves verification settings for the owning checkout, target branch and base commit. Red checks for a verification script before starting a Developer. A missing script requests input without spending a Developer turn. After Retry, the timeline shows pending work until the next attempt appears. A sandbox startup failure retains its diagnostic. Only a clean worktree and a turn with no tool calls permit a single fresh session at the same permissions.

An interrupted attempt is settled in the latest workflow and the Task is paused. A later Start can survive another restart while waiting for capacity. A definition edit invalidates the previous approval request. The delivery record stays available for cleanup, and the new candidate needs its own approval.


[ReadRetry](../../src/DevAgents.Application/Projects/ReadRetry.cs) limits standalone reads to three attempts. It handles timeouts, transport errors, HTTP 408, 429 and 5xx responses, and transient provider errors. Backoff starts at 250 ms and then 500 ms. A later provider deadline takes precedence. A deadline beyond 30 seconds is returned to the caller. The Task queue owns its longer wait separately. Revoked authority, cancellation, writes, agent execution and publication never enter this standalone retry loop.

[LifecycleTests](../../tests/DevAgents.Tests/Tasks/LifecycleTests.cs) exercise every Task and Review state/trigger pair. IssueDefinitionPlanningTests, ReviewWorkflowServiceTests, ReviewProviderClientTests and TaskDeliveryManagementTests cover persistence, HTTP failures, duplicate publication, partial success, branch authority and renewed approval.
