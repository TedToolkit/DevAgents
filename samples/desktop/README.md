# Shared desktop samples

Edit a project JSON file here, then rebuild Debug to try the same scenario in the app and in automated tests. The four projects cover 25 Issues, 25 Tasks and four Reviews. Release tests load the JSON independently. The Release app excludes both sample directories.

- Give each project a unique positive `id`, a `name` such as `Sample/Notebook` and an `area`. Group and project names accept ASCII letters, digits, hyphens and underscores. Each checkout uses the project name as its directory.
- Each entry in `examples` defines a linked Issue and Task. Set `title`, `outcome`, `state` and an optional `note`. The array order determines local Issue and Task numbers. The last example belongs to a teammate so the default assignee filter has a useful contrast.
- Available states are `Backlog`, `Queued`, `Running`, `Blocked`, `Paused`, `Confirm`, `NeedsInput`, `Failed`, `Done` and `Cancelled`. A blocked Task depends on Task 1. A confirmation needs a question in `note`.
- Keep the examples fictional. Chat and Tasks use the selected AI runtime. Each Debug instance works on temporary copies. Exiting discards local changes.

For an executable example, start **Export note titles as a Markdown list** in Sample/Notebook. Each project starts from the same small [PowerShell project](../workspace/README.md). Other entries illustrate UI states and may describe features outside this project. A seeded Running attempt has no live agent and can be reconciled as interrupted.

Run the shared data checks from the repository root with `pwsh -File ./build/verify.ps1 -Mode Targeted -Filter '/*/*/(DesktopSampleDataTests)/*'`. Debug also checks navigation and service wiring in `DesktopBuildTests`. `DesktopSampleWorkflowTests` supplies deterministic agent replies and uses the real local Task pipeline. Keep separate provider and workflow tests for authorization, synchronization failures, publishing and real-world repository layouts.

For the 1,000-Issue, 500-Task and 1,000-Review stress scenario, use the [native Release probe](../../docs/development/responsiveness/handoff/README.md). It generates isolated data without changing the four interactive Debug projects.
