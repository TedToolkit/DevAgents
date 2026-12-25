# Task status in DevAgents

Use **Backlog** when a Task is worth keeping and you have yet to decide when to run it. Use **Pause** to hold work that has already entered the queue and may continue later. Use **Cancel** when the Task should stop permanently, including before it starts. A cancelled Task leaves the default list and remains available through the **Cancelled** status filter. Its source Issues, definition and history stay available.

| Current status | How the Task gets there | What can happen next |
| --- | --- | --- |
| Backlog | Prepare only creates the Task without queuing it. | Edit its definition, select Start to request queue admission, or Cancel. |
| Queued | Prepare & queue or Start records queue admission. | Wait for execution, Pause, or Cancel. |
| Blocked | Queued work has an unresolved prerequisite. The Task shows its blocker and remains editable while waiting. | Resolve the prerequisite to enter Queued, edit its definition, or Cancel. |
| Waiting for human input | The latest applicable Workflow attempt needs an owner decision or information. | Supply the requested input before work continues. You can also Pause or Cancel. |
| Paused | The owner pauses a Task that has entered the queue. The queue position and evidence are retained. | Edit its definition, select Start to resume to Queued, or Cancel to end the Task. |
| Failed | The latest applicable Workflow attempt failed or was interrupted. | Select Start to retry directly, Pause to edit its definition first, or Cancel. |
| Cancelled | The owner cancels a Task. | View the retained record through the status filter. This Task cannot be restarted. |

```mermaid
stateDiagram-v2
    [*] --> Backlog : Prepare only
    [*] --> Queued : Prepare & queue (ready)
    [*] --> Blocked : Prepare & queue (prerequisite)

    Backlog --> Queued : Start (ready)
    Backlog --> Blocked : Start (prerequisite)
    Backlog --> Cancelled : Cancel

    Blocked --> Queued : Prerequisites resolved
    Blocked --> Cancelled : Cancel

    Queued --> Running : Dispatch agent
    Queued --> Paused : Pause
    Queued --> Cancelled : Cancel

    Running --> NeedsInput : Needs owner decision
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

    Cancelled --> [*] : Retained in history
```

The Task control applies to the selected Task. Simply leaving its page or closing the app preserves its current status. For admitted Tasks, Start validates the current target and source context both when it queues a Task and when it resumes one. A failed readiness check leaves the request unqueued or paused and shows the reason. Queue admission alone does not establish live agent activity, and a historical attempt cannot establish that a Task is currently running.

The Tasks count at the bottom left opens concise status totals for the current scope, while the interactive status flow diagram is available from the Tasks toolbar status-flow icon and the Task detail top-right status icon. The local sample Prepare mode saves drafts and status changes and simulates queue admission for UI review. It does not dispatch an agent.
