# Task status in DevAgents

Use **Backlog** when a Task is worth keeping and you have yet to decide when to run it. Use **Pause** to hold work that has already entered the queue and may continue later. Use **Cancel** when the Task should stop permanently, including before it starts. **Done** and **Cancelled** are treated as **Archived** statuses: by default, the Tasks list shows active Tasks only, and archived Tasks remain accessible through the **Archived** / **All** filter or individual status filters.

| Current status | How the Task gets there | What can happen next |
| --- | --- | --- |
| Needs confirmation | Prepare flagged ambiguities/assumptions, a manual Task was created, or a prerequisite Task was cancelled. | Edit its definition inline, ask AI in Chat for per-field suggestions, and **Validate** to move to Backlog, or **Cancel**. |
| Backlog | Validate succeeded or Prepare only created a complete Task without queuing it. | Edit its definition, select **Start** to request queue admission, **Validate**, or **Cancel**. |
| Queued | Prepare & queue or **Start** records queue admission. | Wait for execution, **Pause**, or **Cancel**. |
| Blocked | Queued work has an unresolved or cancelled prerequisite. The Task shows its blocker and remains editable while waiting. | Resolve or update prerequisites (and re-**Validate** if a prerequisite was cancelled) to enter Queued, or **Cancel**. |
| Running | The coordinator is validating or executing the current Task. | Continue to delivery, request a decision, **Pause**, **Cancel**, or report failure. |
| Delivering | A candidate is in integration, checks or review. | Wait for a verified outcome, respond to an approval request or return to execution for rework. |
| Waiting for human input | The latest applicable Workflow attempt needs an owner decision or information. | Supply the requested input before work continues. You can also **Pause** or **Cancel**. |
| Paused | The owner paused the Task or a running attempt was interrupted. Workflow retains its checkpoint. | Edit its definition, select **Start** to resume to Queued, **Validate**, or **Cancel**. |
| Failed | The latest applicable Workflow attempt failed. Workflow shows the original reason. | Select **Start** to retry directly, **Pause** to edit its definition first, **Validate**, or **Cancel**. |
| Done | The Task finished execution and its verified delivery/outcome completed. | Viewed in **Archived** / **Done** history. |
| Cancelled | The owner cancels a Task. Dependent active Tasks automatically become **Blocked** (and paused) until dependencies are updated and re-validated. | View the retained record through the **Archived** / **Cancelled** filter. This Task cannot be restarted. |

When a Workspace reopens, DevAgents checks pending starts in each Project's saved queue order. A Task needs a Start for its current definition, no execution since that Start beyond successful validation, and satisfied prerequisites. Pause, cancellation, pending decisions and delivery state prevent automatic execution. A queue position alone does not authorize a run.

See the [six lifecycle tables and restart rules](../architecture/lifecycle.md) for the relationships between Task, execution and delivery.

## How Start is resolved

The eleven statuses above describe one lifecycle. A queue order preserves position. The latest control for this definition records owner intent. Current prerequisites, live execution, the latest applicable Workflow attempt and delivery evidence determine what the user sees. A historical failure before the latest Start cannot override a new retry.

| Event | Status and action |
| --- | --- |
| Start from Backlog, resume from Paused or retry from Failed | Save Start and delivery policy locally. Reuse any existing queue position. |
| Issue synchronization in progress, a provider retry deadline or no free execution slot | Stay Queued. Wait automatically and keep Pause and Cancel available. |
| Pending prerequisite | Show Blocked. Recheck saved starts when delivery finishes, on delivery refresh and on reopening. Completed prerequisites no longer block the Task. |
| The same target branch advanced before execution | Fetch the exact commit if absent, verify authority and sources, and validate against the new base. If it moves during the check, repeat the check. The original definition and Prepare receipt remain intact. Existing delivery work keeps its recorded base. |
| A source closed or its content, discussion or definition changed | Stop before planning and show **Waiting for human input** in Workflow. Review the changed scope before continuing. |
| A non-retryable provider or execution error | Show **Failed** with the original reason in Workflow. Select Start to retry. |
| Pause, Cancel or a different definition wins a race | Discard the obsolete dispatch. A paused Task requires another Start. |
| The local command itself cannot be saved | Retain the prior state and report the command error in Diagnostics. Only editing uses the definition editor message. |

```mermaid
stateDiagram-v2
    [*] --> NeedsConfirmation : Prepare (incomplete) / Manual New Task
    [*] --> Backlog : Prepare only (complete)
    [*] --> Queued : Prepare & queue (ready)
    [*] --> Blocked : Prepare & queue (prerequisite)

    NeedsConfirmation --> Backlog : Validate
    NeedsConfirmation --> Cancelled : Cancel

    Backlog --> Queued : Start (ready)
    Backlog --> Blocked : Start (prerequisite)
    Backlog --> Cancelled : Cancel

    Blocked --> Queued : Prerequisites resolved
    Blocked --> Cancelled : Cancel

    Queued --> Running : Dispatch agent
    Queued --> Queued : Synchronization or provider backoff
    Queued --> Blocked : Prerequisite outstanding
    Queued --> NeedsInput : Source changed
    Queued --> Failed : Non-retryable startup error
    Queued --> Paused : Pause
    Queued --> Cancelled : Cancel

    Running --> NeedsInput : Needs owner decision
    Running --> Delivering : Candidate ready
    Delivering --> Running : Rework
    Delivering --> NeedsInput : Approval or decision
    Delivering --> Done : Verified delivery
    Delivering --> Paused : Pause
    Delivering --> Cancelled : Cancel
    Running --> NeedsConfirmation : Clarify definition
    Running --> Failed : Attempt failed
    Running --> Paused : Pause or interrupted execution
    Running --> Cancelled : Cancel

    NeedsInput --> Queued : Owner supplies input
    NeedsInput --> Paused : Pause
    NeedsInput --> Cancelled : Cancel

    Failed --> Queued : Start (retry)
    Failed --> Paused : Pause (to edit first)
    Failed --> Cancelled : Cancel

    Paused --> Queued : Start (resume)
    Paused --> Blocked : Start (prerequisite)
    Paused --> Cancelled : Cancel

    Done --> [*] : Archived
    Cancelled --> [*] : Archived (blocks dependents)
```

The Task control applies to the selected Task. Leaving its page preserves its status. Reopening restores pending starts and pauses interrupted work. **Start** authorizes a queued request. The coordinator verifies readiness before execution. Only live execution can establish Running.

The **Tasks** count at the bottom left opens concise Active and Archived status totals (zero-count items are disabled with explanatory tooltips; non-zero items jump directly to the filtered Tasks list), while the interactive status flow diagram is available from the Tasks toolbar status-flow icon and the Task detail top-right status icon.
