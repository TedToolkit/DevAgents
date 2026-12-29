# Shared desktop samples

Edit a project JSON file here, then rebuild Debug to try the same scenario in the app and in automated tests. The four projects cover 24 Issues, 24 Tasks and four Reviews. The Release application excludes this directory. Release tests load it independently.

- Give each project a unique positive `id`, a `name` such as `Sample/Notebook` and an `area`. Group and project names accept ASCII letters, digits, hyphens and underscores. Each checkout uses the project name as its directory.
- Each entry in `examples` defines a linked Issue and Task. Set `title`, `outcome`, `state` and an optional `note`. The array order determines local Issue and Task numbers. The last example belongs to a teammate so the default assignee filter has a useful contrast.
- Available states are `Backlog`, `Queued`, `Running`, `Blocked`, `Paused`, `Confirm`, `NeedsInput`, `Failed`, `Done` and `Cancelled`. A blocked Task depends on Task 1. A confirmation needs a question in `note`.
- Keep the examples fictional. The app uses the real AI connection for Chat. Session changes stay in the temporary workspace and never update these files.

Run the shared data checks from the repository root with `pwsh -File ./build/verify.ps1 -Mode Targeted -Filter '/*/*/(DesktopSampleDataTests)/*'`. Debug also checks navigation and real service wiring in `DesktopBuildTests`. Those tests use a controlled runtime for Chat requests.
