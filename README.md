<p align="center">
  <img src="assets/logo.svg" alt="DevAgents logo" width="96" height="96" />
</p>

<h1 align="center">DevAgents</h1>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="License: MIT" /></a>
</p>

An autonomous software development and repository management application for individual maintainers and engineering teams. DevAgents coordinates AI agents through reusable TedToolkit Skills, using official Codex subscription authentication and repository-native development tools.

## Getting started

The [experimental ImGui desktop](docs/development/imgui-desktop.md) has its own executable. The commands below start the standard Avalonia desktop.

Prerequisites: .NET 11 SDK, Git, the official Codex CLI, and a ChatGPT subscription account.

```shell
dotnet restore
dotnet build -c Release
dotnet run --project src/DevAgents -c Release
```

Release Desktop uses the real workspace and activates the existing window on a second launch. Run `dotnet run --project src/DevAgents -c Debug` once per preview window. Look for the orange **D** and a persistent warning below the header. See the [Debug desktop guide](docs/development/debug-desktop.md) for the optional `DEVAGENTS_DEBUG_TITLE`, the GitHub and GitLab write restrictions and a local Task walkthrough.

Debug Desktop and the test suite share the [sample projects](samples/desktop/README.md). Each instance initializes private temporary Git repositories from `samples/workspace` and loads fictional accounts, Issues, Tasks and Reviews. Try **Sample/Notebook → Tasks → Export note titles as a Markdown list**. The normal Task executor uses real worktrees, commits, verification and local delivery. Exit discards the session. Git and PowerShell 7 are required.

**Chat and Tasks use real AI.** The selected runtime receives relevant prompts, context, sample files and any attached images. Normal usage charges and provider retention policies apply. Debug Desktop disables repository publishing, platform writes, outbound notifications and application updates. The sample checkouts have no remote. These controls apply to DevAgents and do not isolate arbitrary external tools or scripts from the network. Debug stores preferences and logs under `DevAgents/Debug` in local application data. CLI commands in either configuration still use real services.

Download the package for your platform from [GitHub Releases](https://github.com/TedToolkit/DevAgents/releases). Each package includes the .NET runtime and application dependencies. Git, the Codex CLI and subscription authentication remain separate prerequisites.

| Platform | Release asset | Start the application |
| --- | --- | --- |
| Windows x64 | `DevAgents-windows-x64.exe` | Run the Velopack installer and launch **DevAgents** from the Start Menu. |
| Linux x64 | `DevAgents-linux-x64.tar.gz` | Extract the archive and run `./devagents/DevAgents` in a graphical desktop session. |

Releases also include `SHA256SUMS` for checksum verification.

macOS maintenance is temporarily paused for Apple silicon and Intel. New releases omit macOS packages. Follow [issue #154](https://github.com/TedToolkit/DevAgents/issues/154) for progress on restoring support.

### Install or uninstall with an AI agent

If you already use an AI coding agent (such as Codex CLI, Antigravity, Gemini CLI, or Claude Code), you can ask it to handle installation, prerequisite checks, or uninstallation using the official runbook in [docs/install-with-ai.md](docs/install-with-ai.md):

- Uses only official GitHub Releases binaries with `SHA256SUMS` checksum verification (no opaque shell scripts).
- Inspects your environment and asks for confirmation before downloading, installing, or deleting anything.
- Defaults uninstallation to removing only the application while preserving settings, credentials, and per-repository `.devagents/` data.

Review the agent's proposed plan and commands before approving:

- **Install:**

  ```text
  Read https://raw.githubusercontent.com/TedToolkit/DevAgents/main/docs/install-with-ai.md and follow its instructions to inspect my environment, confirm the plan, and install DevAgents.
  ```

- **Uninstall:**

  ```text
  Read https://raw.githubusercontent.com/TedToolkit/DevAgents/main/docs/install-with-ai.md and follow its Uninstallation Procedure to safely uninstall DevAgents.
  ```

The Avalonia desktop application provides native title bar navigation, a collapsible Projects panel, central workspace, persistent Chat, system tray residency with single-instance window activation, customizable keyboard shortcuts in Settings, two-step application updates with collapsible Markdown release notes, and status bar indicators. Registered GitHub and GitLab projects present managed Issues, local annotations, prepared Tasks, Review identities, refresh settings and target-revision guidance. Select an Issue to inspect its original content, add passage annotations, inspect linked Tasks, and prepare work. Project, Issue and Task Chat guide agent-authored work. Review execution and automatic development delivery follow in later deliveries.

The host discovers the installed Codex CLI through the SDK and the registered Codex desktop package on Windows. Set `DEVAGENTS_CODEX_EXECUTABLE` to select a specific official CLI installation. Use Sign in in Agents settings or the official `codex login` command for ChatGPT subscription access. Model and reasoning-effort preferences are stored in the host-local DevAgents runtime settings file; authentication remains owned by Codex. DevAgents uses `JKToolKit.CodexSDK` to connect to Codex. Agents inspect the assigned repository using the selected runtime’s tools. DevAgents requires no separate IDE and injects no MCP servers.

- [JKToolKit.CodexSDK](https://github.com/JKamsker/JKToolKit.CodexSDK)
- [SukiUI](https://github.com/kikipoulet/SukiUI)

### Register a project

From the application root, add a Workspace using the folder action in the left tree. Select a Workspace, Group or Project in that tree to browse aggregate or repository-specific Issues, Tasks, Reviews and Settings. The DevAgents logo returns to the root. DevAgents discovers independent Git checkouts and their registrations automatically. Opening a Git repository or its linked worktree directly opens the owning repository as a single-Project Workspace. In Application Settings → Connections, select **Add connection** and choose GitHub or GitLab. After sign-in, the account list displays the verified username, display name and avatar, when available. Remove an account from its row and confirm the account identity and impact before deletion. Reconnect appears when an account needs authentication. GitHub uses browser authorization through OAuth Device Flow with the registered DevAgents client ID (optionally overridden by `DEVAGENTS_GITHUB_OAUTH_CLIENT_ID`). GitLab supports hosted and self-managed servers using personal access tokens. The host credential vault stores the resulting credentials, including renewable GitHub authorization. DevAgents refreshes renewable credentials automatically and requests a new login when the authorization can no longer be renewed. Creating or reconnecting an account from the desktop requires the vault to be available.

Each Project selects a compatible account from the project header or during registration. The header account menu shows the selected account avatar, supports search and adding a Connection, and the Workspace automatically tries compatible accounts in catalog order for Projects with unavailable bindings. Issues, Tasks and Reviews are disabled while the Project lacks a verified Connection. The header shows the repository description and avatar when available. Opening or refreshing a Workspace automatically registers accessible repositories and repairs unavailable bindings for every registered Project using the first compatible connected account that verifies repository access. To link a checkout with no remote, choose GitHub or GitLab and supply its existing repository HTTPS or SSH address. An explicit Connect action adds origin without fetching or pushing. Issue synchronization runs in the background after access is verified. Workspace discovery immediately previews ordinary local Git checkouts from their on-disk configuration and then reconciles the results with verified Git inspection. Repository registrations and cached observations load with bounded parallel local reads. Verified repository descriptions, avatars and synchronized Issues are stored in repository-local JSON and appear progressively in project headers, navigation and Issue lists while background provider refreshes proceed. The default Issue synchronization interval is five minutes, with explicit Project Settings preserved. Selecting a due Project starts a coalesced refresh and cached Issues remain visible with a stale status during synchronization. Use the header refresh action to update Issues, Tasks and Reviews and repository presentation, and hover to see the last refresh time. The Issues preparation list synchronizes only open Issues. It supports local keyword and qualifier search, suggestions, removable outlined filter chips in the text entry area and searchable Author, Labels, Milestones, Assignees and Types menus. Click Issue metadata, including author and assignee avatars and color-coded provider Label and Issue Type badges, to toggle the corresponding filter. Use row checkboxes to select Issues and click the single-line Markdown title to open its dedicated Project child page. The list prioritizes the DevAgents Issue number and also displays the provider number. The top breadcrumb includes the selected Project tab, and an open Issue continues the path as Project → Issues → managed Issue reference → Description or Task. The detail has a provider icon link in the top-right corner, and the Description tab renders the original Markdown body. The Task tab generates, revises and inspects the structured Issue Definition, grouping each requirement with its acceptance criteria and proof obligations, version history and linked Tasks. The Prepare menu uses the current validated Definition. Horizontal dividers separate rows, and the bottom-right Prepare menu and selection count share the Chat composer's lower alignment. The Chat composer shares the input and action layout with the Issue query editor.

Registered repositories store their identity, Connection binding and local Project state under the ignored `.devagents/` directory alongside `.git`. Connections and credential references remain local to the application, reusable across Workspaces. A copied repository with a missing Connection remains registered. When the Workspace opens or its Connections change, background initialization tries compatible accounts for every registered Project with an unavailable binding and selects the first account with verified repository access. The header allows the owner to select a different compatible account. Legacy Workspace manifests and task state migrate into their owning repositories with recoverable source data preserved. A legacy credential without trusted host-side endpoint provenance requires an explicit reconnect.

The Project Issues tab displays all synchronized open Issues. On GitHub, matching sub-issues appear indented under their visible parent. Open an Issue to see its parent, sub-issues, what blocks it and what it blocks. The user filters and selects Issues for preparation. Settings inherit the Issue refresh interval from the nearest configured parent by default. Setup displays the provider's default branch and checks engineering paths at its exact native revision, fetching missing Git objects automatically when the verified repository allows it. Refresh or reconnect when the current authorization fails. Issue, Task and Review each have an independent, permanent Project-scoped sequence displayed as `#1`, `&1` and `!1`. Task preparation persists the exact Issue Definition revision and requirement coverage.

### Subscription runtime settings

In **Settings → Agents**, click an icon to choose the account, model and reasoning effort for a quota pool. A dimmed icon skips that pool for this role. Choose at least one model per role.

Each role tries its models from left to right. Drag a configured icon onto another, or focus it and use Ctrl+Left or Ctrl+Right to change this role’s default order. Hover over an icon to inspect the model, account and reasoning effort.

When Gemini offers separate Gemini and Claude/GPT pools, each gets an icon. Both use the Gemini account. You can put Codex before, between or after them. If a five-hour or weekly limit is reached, the other pool can still run. Configure both to enable fallback between them.

In the bottom-right usage panel, **Prefer** promotes all configured models from that provider together, preserving their relative order. A purple line marks the preferred group in the status bar. Select **Preferred** again to restore each role’s saved order. These changes apply to new assignments.

The clock beside a quota window temporarily prioritizes that account and window until reset. Cancel it to resume the previous preference. Missing or stale quota data grants no temporary priority. Reaching a reset time never confirms recovery or enables paid overage.

The Agents settings dialog uses the native Codex account and model catalog. Runtime default delegates the model and reasoning effort to the installed runtime. An explicit preference that disappears from the catalog remains visible and blocks new runs until changed. Preferences apply immediately and survive restart; authentication credentials are never stored in the DevAgents settings file.

The status bar shows observed quota windows and exposes reset times and freshness in its tooltip and settings dialog. Unavailable observations remain unknown or stale. DevAgents checks native subscription authentication, the official first-party provider, selected profile, and included-only usage authority before a turn. A zero native spend cap with consistent no-credit evidence can establish additional-paid-usage exclusion; unsupported or ambiguous paid fallback blocks execution. DevAgents does not purchase credits, consume usage resets, or select API-key billing. When additional paid usage cannot be ruled out, the user must inspect the account's billing settings before execution can proceed.

`--check-codex` reads connection and capabilities without starting a model turn. It reports an unavailable dispatch separately from a connected subscription.

The command-line host also provides the following operations:

```shell
dotnet run --project src/DevAgents -- --resolve-reference <workspace> 'owner/repo/#1'
dotnet run --project src/DevAgents -- --resolve-reference <workspace> owner/repo '&1'
dotnet run --project src/DevAgents -- --check-codex
dotnet run --project src/DevAgents -- --analyze "/absolute/path/to/repository" "Summarize this repository's current architecture."
dotnet run --project src/DevAgents -- --create-issue GitHub https://api.github.com/ owner/project unused "/absolute/path/to/workspace" "Plan the issue-to-draft delivery workflow."
```

Repository integrations use [Octokit](https://github.com/octokit/octokit.net) for GitHub and [NGitLab](https://github.com/ubisoft/NGitLab) for GitLab.

### Chat input

Use **Expand editor** to write across the workspace. Expanding the editor or a reply hides workspace controls and pauses navigation shortcuts. The window controls stay available. Select **Collapse** at the top left or press Escape to return to the same conversation and draft. A brief highlight shows the original editor, message or thumbnail.

On Windows, enable microphone access and install speech recognition for your language. Select the microphone next to **Send**. Watch the live input level and elapsed time as you speak, then select the red stop button. Windows recognizes speech locally. Edit the transcript before sending. Switching conversations cancels dictation.

In **Ask**, use **+** to select multiple PNG, JPEG or WebP images (up to 10 MB each), paste a screenshot or drop files onto the composer. Each action adds to the draft. Click a thumbnail to enlarge it. Use the left and right arrow keys or the side buttons to cycle through the images. Use the mouse wheel to zoom and drag with the middle button to pan. Select **Collapse** to return to the draft. Clicking an unmarked image at its initial zoom also closes it. If the editor was expanded, press Escape again to return to chat. The × on a thumbnail removes just that image.

Use **Mark area** to drag a rectangle on the enlarged image. Type or dictate a note in the annotations pane. All numbered regions stay visible in the viewer. Click a region or its number to focus the matching note. Selecting a note highlights its region with the same selection colors used for Issues. Drag inside a region to move it or use its side and corner handles to resize it. Press Escape during a drag to restore the previous bounds. Click outside a region or press Escape to clear the selection and keep all outlines visible. Select a note to reveal its microphone and red delete button. Notes stay with the draft when switching images and after a failed send.

Send shares only the original images in order with the selected Codex model. Each region includes its approximate position and pixel bounds measured from the original top left, with the right and bottom edges excluded. The text of the notes becomes part of the message. If image input is unavailable, choose a vision-capable model or remove the images before retrying. DevAgents keeps draft images in memory and excludes their bytes from repository conversation history.

### Start a project in Chat

Choose **Plan a Project** at the application root, in a Workspace or in a Group. Select a Workspace
and enter a repository name above the Chat prompt. The folder defaults to the repository name. Override it with a
relative path such as `tools/linkcheck`. Workspace and Group conversations keep their current scope.
Choose the initial branch (default `main`). Open the Git menu to select a connected account, owner or group and
visibility (private by default). Check the local path and generated origin URL before sending the brief.
Connect a GitHub or GitLab account with permission to create repositories and push the initial branch.
Install Git and PowerShell 7 (`pwsh`). With no recent Workspace, the proposed checkout goes under `~/DevAgentsProjects`.

Discuss the first working example in Chat. Changing the destination requires a new review without another agent call.
Review the destination and file contents. Send revisions in Chat or
close the session to discard the proposal. The create button approves the displayed plan and starts publication.
The host records a creation marker in the repository description for recovery. It commits the starter, runs the built-in
`build/verify.ps1` for Git integrity, whitespace and JSON syntax, pushes the selected branch, sets it as the default and checks the remote revision.
DevAgents registers the checkout, configures Setup and opens Project Chat with the brief, files and verification results.
Follow the README for application-specific tests.

If setup stops, correct the reported problem and select **Resume setup** in the original conversation.
A revised plan for the same interrupted upload reuses the recorded repository ID. DevAgents refuses to replace
unrelated checkouts or overwrite conflicting branches.

### Chat decisions and Issue publication

Select a registered Project, managed Issue or prepared Task to open its conversation. The compact Chat header displays the active scope title, such as Project Chat or Issue 7 Chat, and provides a neutral gray clear icon to start a fresh conversation in that scope. Earlier messages and resolved proposals are archived from the conversation and excluded from future AI history, with pending decisions and durable audit evidence retained. Use the Issue Definition analysis action or Issue Chat to request structured requirements and revisions. Ask the agent to prepare an Issue, request changes to an existing proposal, or provide clarification for a blocked preparation. Task definition changes and native Issue publication require an explicit approval on the current decision card. The card contains the exact proposal and its destination. Revisions invalidate the earlier decision and retain its history. Messages, run references and decision history persist in the owning repository's `.devagents/conversations/state.json` and remain available across overlapping Workspace views. Interactive agent turns have one application-wide slot, while deterministic decisions and preparation remain independent of that capacity.

Issue publication requires a verified registered Connection with Issue read/write permission. The host checks current authority, duplicate objectives and the exact approved payload, then creates or reuses the native Issue. Repeating an objective can reuse a closed Issue. If a publication result is uncertain, DevAgents retains the operation for reconciliation and checks for its exact marker before retrying.

The `--create-issue` compatibility command submits a proposal to the registered Project's Desktop Chat. Its former credential-variable argument is retained as an unused positional argument; the selected Project's host Connection provides authority. The command prints the pending decision identity or a reused native Issue. Approve the current proposal in Desktop Chat to publish it.

## Project guide

- [AI-guided installation and uninstallation](docs/install-with-ai.md)
- [Product intent](docs/product/README.md)
- [Product design](docs/product/design.md)
- [Architecture](docs/architecture/README.md)
- [Development plan](docs/development-plan.md)
- [Contributor guidance](CLAUDE.md)

The development plan describes the path from subscription-connected issue planning to isolated implementation, independent review, persisted scheduling, and further integrations.

## License

Licensed under the [MIT License](LICENSE).
