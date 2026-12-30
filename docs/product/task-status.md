# Task status in DevAgents

Use **Backlog** when a Task is worth keeping and you have yet to decide when to run it. Use **Pause** to hold work that has already entered the queue and may continue later. Use **Cancel** when the Task should stop permanently, including before it starts. **Done** and **Cancelled** are treated as **Archived** statuses: by default, the Tasks list shows active Tasks only, and archived Tasks remain accessible through the **Archived** / **All** filter or individual status filters.

| Current status | How the Task gets there | What can happen next |
| --- | --- | --- |
| Needs confirmation | Prepare flagged ambiguities/assumptions, a manual Task was created, or a prerequisite Task was cancelled. | Edit its definition inline, ask AI in Chat for per-field suggestions, and **Validate** to move to Backlog, or **Cancel**. |
| Backlog | Validate succeeded or Prepare only created a complete Task without queuing it. | Edit its definition, select **Start** to request queue admission, **Validate**, or **Cancel**. |
| Queued | Prepare & queue or **Start** records queue admission. | Wait for execution, **Pause**, or **Cancel**. |
| Blocked | Queued work has an unresolved or cancelled prerequisite. The Task shows its blocker and remains editable while waiting. | Resolve or update prerequisites (and re-**Validate** if a prerequisite was cancelled) to enter Queued, or **Cancel**. |
| Waiting for human input | The latest applicable Workflow attempt needs an owner decision or information. | Supply the requested input before work continues. You can also **Pause** or **Cancel**. |
| Paused | The owner pauses a Task that has entered the queue (or an active downstream Task is paused when a prerequisite is cancelled). | Edit its definition, select **Start** to resume to Queued, **Validate**, or **Cancel**. |
| Failed | The latest applicable Workflow attempt failed or was interrupted. | Select **Start** to retry directly, **Pause** to edit its definition first, **Validate**, or **Cancel**. |
| Done | The Task finished execution and its verified delivery/outcome completed. | Viewed in **Archived** / **Done** history. |
| Cancelled | The owner cancels a Task. Dependent active Tasks automatically become **Blocked** (and paused) until dependencies are updated and re-validated. | View the retained record through the **Archived** / **Cancelled** filter. This Task cannot be restarted. |

When a Workspace reopens, DevAgents checks pending starts in each Project's saved queue order. A Task needs a Start for its current definition, no attempt since that Start, and satisfied prerequisites. Pause, cancellation, pending decisions and delivery state prevent automatic execution. A queue position alone does not authorize a run.

If the target changed or startup validation fails, open **Workflow** to read the failure reason. Resolve it before selecting **Start** again. For a changed planning revision, use **Revise Task** in Task Chat and review the proposed definition against the current target.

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
    Queued --> Failed : Startup validation failed
    Queued --> Paused : Pause
    Queued --> Cancelled : Cancel

    Running --> NeedsInput : Needs owner decision
    Running --> Done : Delivery / outcome verified
    Running --> Failed : Attempt failed / interrupted
    Running --> Paused : Pause
    Running --> Cancelled : Cancel

    NeedsInput --> Queued : Owner supplies input
    NeedsInput --> Paused : Pause
    NeedsInput --> Cancelled : Cancel

    Failed --> Queued : Start (retry)
    Failed --> Paused : Pause (to edit first)
    Failed --> Cancelled : Cancel

    Paused --> Queued : Start (resume)
    Paused --> Cancelled : Cancel

    Done --> [*] : Archived
    Cancelled --> [*] : Archived (blocks dependents)
```

The Task control applies to the selected Task. Simply leaving its page or closing the app preserves its current status. For admitted Tasks, **Start** validates the current target and source context both when it queues a Task and when it resumes one. A failed readiness check leaves the request unqueued or paused and shows the reason. Queue admission alone does not establish live agent activity, and a historical attempt cannot establish that a Task is currently running.

The **Tasks** count at the bottom left opens concise Active and Archived status totals (zero-count items are disabled with explanatory tooltips; non-zero items jump directly to the filtered Tasks list), while the interactive status flow diagram is available from the Tasks toolbar status-flow icon and the Task detail top-right status icon.
