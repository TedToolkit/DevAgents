# Register GitHub projects and synchronize native Issues

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

- Priority: P0
- Source: [Issue #6](https://github.com/TedToolkit/DevAgents/issues/6), B03 in the [self-development roadmap](../../development-plan.md).
- Baseline: `development` at `e6f568c5206a8a86d2821698cae77fee13beb300`.
- Governing records: [Product design](../../product/design.md), [engineering principles](../../principles/README.md), [project and task architecture](../../architecture/project-task-orchestration.md), and [ADR-001](../../adr/ADR-001-application-contracts-and-composition.md).
<!-- approval-source: maintainer 2026-12-21: approved the independently reviewed Issue #6 design and explicitly requested TDD development on its branch, three-platform CI and a PR for review -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

A maintainer can register an existing GitHub checkout inside a file-based Workspace and inspect its real, correctly classified native Issues in Desktop. Currently repository inspection and Issue listing exist through typed providers, but there is no durable project registration, authenticated connection identity, native Issue revision contract, or real Issues view. Establish these foundations so later Task preparation can consume a verified Project and current Issue snapshots.

<!-- section: scope -->
## Scope and non-goals

- In scope: welcome and recent Workspace navigation, single-action folder opening and deterministic Git checkout discovery, create/open a minimal Workspace, connect/reconnect GitHub accounts via PAT, stable Project and Issue identities, verify existing checkouts and target revisions, register/reopen/relink/remove local Project registrations, native Issue synchronization and configurable intake, real namespace navigation and project Issues/Settings/Setup views.
- GitHub public service is the first real registration provider. Model provider and endpoint identity explicitly so custom GitLab registration can follow. Preserve existing typed GitHub/GitLab inspection, Issue listing and creation and their legacy CLI/presentation entry points, including documented credential-variable compatibility. Newly registered projects use host-held references and explicit PAT entry without environment-variable configuration.
- Non-goals: repository creation/cloning, moving existing checkouts, changing Git refs or remotes, authoring project documents, running verification scripts, creating Task Definitions, queueing or executing Tasks, new Issue/PR mutations, review synchronization, full GitLab registration, multi-workspace coordinator/tray lifecycle, persistent Issue cache or shared history. Keep the approved prototype separate. The first real Workspace opens from the Welcome screen; later P04 adds concurrent workspace windows, activation and recent-workspace switching.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
<!-- behavior-change: OB-02 -->
<!-- behavior-change: OB-03 -->
<!-- behavior-change: OB-04 -->
<!-- behavior-change: OB-05 -->
<!-- behavior-change: OB-06 -->
<!-- behavior-change: OB-07 -->
<!-- behavior-change: OB-08 -->
<!-- behavior-change: OB-09 -->
| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Workspace registration | No durable Workspace | One portable, versioned manifest opens or creates explicitly; existing registrations reopen | Existing files and independent Git checkouts |
| OB-02 | GitHub Connection | Credential variable names | Verified native account, secure host reference, reconnect and session-only option | Legacy provider behavior |
| OB-03 | Project identity and checkout | Repository path strings | Native repository ID plus endpoint and verified relative checkout; duplicate, rename and relink handling | User files, branches and remotes |
| OB-04 | Engineering guidance | Illustrative setup status | Deterministic presence at the selected target commit | Ordinary repository-owned Markdown and script |
| OB-05 | Native Issues | Limited snapshot | Complete, paginated, revision-bearing native data | PR/MR kept separate |
| OB-06 | Intake | Prototype filters | Actual candidate evaluation from configurable Project rules | Native Issue authority |
| OB-07 | Synchronization | No registered Project sync | Immediate, periodic and manual refresh; stale/failed/backoff status | Last complete in-memory result |
| OB-08 | Desktop | Empty Projects and Issues placeholders | Actual Workspace, namespace, Project, Issues, Settings and Setup surfaces | Persistent Chat, collapsible navigation, empty future task/review surfaces |
| OB-09 | Compatibility | Five-project graph and legacy provider/CLI | Reuse typed SDKs and validate existing behavior | Runtime safety, GitHub/GitLab operations and prototype |

### Persisted Workspace and identity contract

The owner chooses an existing folder in the Welcome screen. Open or create the manifest automatically and discover Git checkouts. Opening a Git checkout root stores the single-Project manifest in its Git metadata directory. A Workspace contains independent checkouts and can be copied as a folder. Store only durable non-secret registration and operational configuration, retaining the original relative checkout paths even when they differ from the provider's namespace hierarchy. The namespace tree is derived from native ownership. A stable workspace UUID distinguishes its local records; Project identity is the tuple of provider, canonical API endpoint and positive 64-bit native repository ID. A Connection has an independent UUID, canonical endpoint and verified native account ID. Multiple Connections can use the same native account and endpoint with different authorized PAT scopes. Each Project binds one Connection whose provider and endpoint match its identity. Changing a Project binding affects only that Project. One Connection may be selected for several projects; credential rotation at a shared Connection applies to its linked projects, identified in the connection surface.

Version 1 example (illustrative identifiers and values):

```json
{
  "schemaVersion": 1,
  "workspaceId": "3263c56d-4847-45cb-925f-2170792eddcd",
  "connections": [
    {
      "id": "f360ae18-a9a6-4f93-a9d7-f4de423c3f7c",
      "provider": "github",
      "apiBaseUri": "https://api.github.com/",
      "accountId": 1001,
      "lastKnownLogin": "owner"
    }
  ],
  "projects": [
    {
      "identity": {
        "provider": "github",
        "apiBaseUri": "https://api.github.com/",
        "repositoryId": 2001
      },
      "connectionId": "f360ae18-a9a6-4f93-a9d7-f4de423c3f7c",
      "lastKnownOwnerId": 3001,
      "lastKnownFullName": "TedToolkit/DevAgents",
      "lastKnownDefaultBranch": "development",
      "checkoutPath": "DevAgents",
      "remoteName": "origin",
      "targetBranchOverride": null,
      "issueIntake": {
        "assigneeMode": "connectedAccount",
        "assigneeId": null,
        "requiredLabelIds": [],
        "milestoneId": null
      },
      "issueSyncIntervalSeconds": 60
    }
  ]
}
```

The connection ID is the stable non-secret vault lookup reference, namespaced to DevAgents and the provider endpoint. Copying a Workspace preserves its logical workspace and Connection IDs. On the same host a copied manifest therefore refers to the same logical vault entries; a credential rotation affects all references to that Connection. On another host the reference may require reconnection. Removing a Project or local Workspace registration does not delete a shared vault entry. Independent credential deletion is a separately explicit action; this slice does not implicitly delete credentials. Runtime status, issue bodies, account secrets, task data, checkout contents and Agent evidence are excluded from the manifest. Last-known display metadata supports reopen while reconnecting and never substitutes for currently verified account or repository authority. Relative paths use portable separators and resolve physically within the selected Workspace, including when recreated at a different absolute path. The exact relative path "." represents the selected Git checkout in a single-Project Workspace. Reject rooted paths, traversal, escaping junctions/symlinks, duplicate native repository identities, duplicate verified checkout roots and malformed or unsupported schema versions. Validate before applying state; serialize updates and use atomic same-directory replacement with conflict detection under a short exclusive mutation claim. A failed write preserves the last valid manifest; concurrent/external edits are reloaded or reported for explicit resolution. No automatic repair of an invalid manifest.

### Connection and checkout registration

Enter a masked GitHub PAT in the Workspace connection surface and verify the native account through the typed client before saving. The new path uses the canonical HTTPS GitHub API endpoint. Use the platform's secure credential store (Windows Credential Manager, macOS Keychain, Linux Secret Service) via an appropriate maintained adapter; where a vault is unavailable, permit explicitly indicated session-only use and request a token again after restart. There is no plaintext token file. New Connection PATs never enter the workspace manifest, ordinary DTO responses, logs, Agent prompts, environment or tool arguments. Pass the secret to the trusted provider/vault only, and clear the UI entry after handling. A reconnect verifies the same native account for that Connection; changing accounts requires a new explicit Connection and Project binding. Failed credential replacement leaves prior valid state intact. Select a fine-grained PAT with the registered repository's metadata and Issues read access for this slice; broader write permissions are governed separately.

Discover Git checkout roots inside the opened Workspace before authenticating a provider connection. Open a selected checkout root as a single-Project Workspace with its manifest in the Git metadata directory. Inspect Git metadata, validate a non-bare repository root inside the Workspace, detect GitHub HTTPS or SSH remotes (prefer origin where applicable), and offer explicit remote selection if ambiguous. Normalize a supported remote URL and resolve it through Octokit to its repository ID, owner identity, current full name and default branch. Accept only a verified native repository and Connection pairing; reject mismatches and unsafe/unverifiable paths/URLs, including embedded HTTP credentials, without echoing credentials. A dirty checkout is valid for registration. Verified repository metadata and checkout identity are sufficient to register. If Issues are disabled or the Connection lacks Issue-read access, preserve the registered Project with an explicit unavailable Issues status and no candidate data; reconnect or enable access to obtain a complete observation. The selected remote name is retained for later revalidation. A repeated native ID opens the existing Project; a different checkout path requires an explicit relink to the same verified repository. Removing from Workspace only updates registration and discards local observation state; the checkout, native repository and any shared Connection remain intact.

Refresh repository metadata by native ID, preserving Project identity across native rename/transfer, updating the last-known navigation metadata and namespace; validate the checkout's selected remote against the same native ID before describing it as verified. A missing local checkout or changed remote has an actionable local status; native Issue inspection by the original verified ID can remain available independently. Never checkout, fetch, reset, push, clone, rewrite remotes or modify repository contents during registration or reopen.

Resolve the effective target branch from the current native default or an explicit Project Settings override validated against native branches. Obtain its current commit SHA via the typed provider and inspect that exact committed tree in the local checkout. Five required Markdown paths and `build/verify.ps1` are mechanically reported as Present or Missing if the target commit exists locally; if the revision cannot be acquired from native metadata or is absent locally, show Needs verification with the reason. A symlink, directory or non-file entry is not a verified required file. Display the examined revision. Neither an uncommitted local file nor another branch counts as verified guidance. Disable Git replacement objects and implicit promisor-object fetching during local inspection (for example, Git's --no-replace-objects and --no-lazy-fetch flags, scoped to the subprocess). Use explicit repository and revision arguments, literal paths, and prevent inherited repository-selection overrides from changing the inspected checkout. If the Git installation cannot guarantee local-only, unreplaced inspection, or an object/tree is missing, report Needs verification. See [Git global options](https://git-scm.com/docs/git) and [partial clone](https://git-scm.com/docs/partial-clone). Missing guidance permits registration/read-only inspection; no setup generation or script execution in this delivery.

### Native Issue observation, candidate rules and polling

Use the maintained typed Octokit methods for authenticated user, repository, branches, Issue list, and applicable assignee/label/milestone choices. Current package supports repository and Issue access by numeric repository ID. Synchronize all pages of open and closed Issues, excluding every record with the native pull-request marker. Each complete observation carries Project identity, native Issue ID, human-facing issue number and URL, exact title/body, native state, assignees (native account IDs and display logins), labels (native IDs and display properties), optional milestone (native ID, number and display title), native updated timestamp and a versioned revision fingerprint. The observed revision is the provider updated timestamp (UTC when present) plus a v1 SHA-256 digest of compact, explicitly ordered UTF-8 canonical JSON of the native repository and Issue IDs, display Issue number, exact title/body, open/closed state (and reason where supplied), assignee IDs/logins, label IDs/names/colors and nullable milestone ID/number/title/state. Sort collections by native ID; represent missing optional values as explicit null, distinguish null from empty strings, preserve source text exactly, use invariant decimal strings for native IDs and fixed state tokens, and exclude derived display links and observation times from the fingerprint. Fix the v1 JSON property order and escaping with golden encoding and digest cases. Reordering source collections leaves the digest stable, while a changed included field changes it. Record observation start and completion times. Preserve exact Issue identity across updates and reuse the Project-scoped native Issue ID when looking up future source revisions. Display number is not the durable identity. A complete synchronization denotes successful retrieval of all pages. The provider can change during retrieval: deduplicate identical observations by native ID, reject contradictory duplicates and reconcile in a bounded retry or the next poll. Do not present a contradictory or partially retrieved list as Current. The downstream Task preparation delivery must revalidate exact selected source revisions before admitting work.

Default candidates are Open Issues assigned to the verified connected account, compared by native ID. Project Settings can select another assignee by stable native ID or explicitly remove the assignee restriction, require all selected labels by stable ID, and optionally require one milestone by stable ID. All enabled predicates are ANDed; candidate state remains Open. Keep missing selection IDs visible with an actionable status rather than silently broadening intake. A disconnected account cannot establish current matching; stale results stay visibly stale. Provide Candidates and All issues views, native state and metadata, search/sort/status filtering, and a read-only description/link. Rule edits take effect deterministically and save immediately.

On open/register, perform an immediate complete sync; schedule subsequent syncs per Project at the configured interval (default 60 seconds), editable in Project Settings and persisted as a positive interval in seconds. Provide manual Refresh. Apply writes immediately and reschedule without concurrent duplicate syncs. Coalesce requests for a Project, cancel workspace-owned work on close, isolate project failures and bound requests/timeouts. Respect provider rate-limit reset/retry hints and apply bounded backoff to transient failures. A failed or canceled partial pagination never replaces a previous complete result. Within one process only, retain the latest complete snapshot with Stale and diagnostic/last-success time on transient failure under the same verified authority; on restart fetch from GitHub anew. Bind asynchronous provider observations, branch/guidance checks and manifest metadata writes to the active Workspace instance, Project registration generation, selected checkout/target context, bound Connection identity and credential generation. Closing/reopening a Workspace, removal, relink, rebind, credential rotation or authority invalidation fences prior operations, cancels them when possible and discards obsolete results even when cancellation is ignored. Revalidate affected registrations and observations; no old-authority Issue data is exposed under a changed binding, rotated or invalid credential. The same-account rotation of a shared Connection fences every linked Project. Target-branch edits invalidate obsolete guidance checks; ordinary intake-rule or poll-interval edits recalculate or reschedule against the current context. No Issue content cache or database. A new disconnected registration has no fabricated Issue list.

### Desktop and layering

Reuse the confirmed shell, native namespace group nodes, workspace header and per-Project tabs. Show Welcome and recent Workspaces with one Open Folder action. Automatically discover local Git checkouts and provide GitHub access on demand from Issues or repository settings. Use native folder selection, masked token input, visible verification and explicit credential status. Do not use the executable's current directory as an implicit Workspace. The first implementation opens/reopens one Workspace per window; multi-workspace coordination remains P04. Issues and Settings are real, Setup displays deterministic guidance presence/revision; Tasks, Reviews and execution preparation use honest empty/unavailable states until their own deliveries. Keep Chat present when a Workspace is open and existing authorized legacy entry points usable. The new registered Project view exposes read-only Issue operations; selecting a registered Project does not silently retarget a legacy Issue-creation command.

Keep Application.Contracts service interfaces and typed DTOs in their respective folders; Application owns Workspace, Connections, Project registration, Issue intake and synchronization policy, with outbound credential-store, manifest, checkout-inspection and provider ports. Infrastructure implements file persistence, secure vault and native GitHub/GitLab/Git inspection. Prefer typed maintained libraries and the native Git implementation for read-only checkout/revision checks. Desktop binds commands/results only. The executable remains composition and entry-point selection.

Relevant external behavior: [GitHub repository API](https://docs.github.com/en/rest/repos/repos), [authenticated user](https://docs.github.com/en/rest/users/users), [Issues and PR distinction](https://docs.github.com/en/rest/issues/issues), [fine-grained token permissions](https://docs.github.com/en/rest/authentication/permissions-required-for-fine-grained-personal-access-tokens).

<!-- acceptance-case: AC-01 -->
### AC-01 — Portable Workspace and safe manifest
```gherkin
Scenario: Create, persist and reopen a workspace
  Given an ordinary existing folder with independent repository checkouts
  When the owner creates a Workspace and reopens or copies the folder
  Then the versioned manifest restores the same identities and relative checkout registrations without secrets or native Issue data, and invalid or failed writes preserve the prior valid state
```

<!-- acceptance-case: AC-02 -->
### AC-02 — Native account and host-held Connection
```gherkin
Scenario: Connect and reconnect with a GitHub PAT
  Given a chosen GitHub connection and a secure vault or explicitly permitted session-only mode
  When the supplied PAT is verified against the native authenticated account
  Then the verified reference supports authorized project reads, same-account reconnect and shared or separate Project bindings, and invalid, changed-account or unavailable credentials produce actionable status without leaking secrets
```

<!-- acceptance-case: AC-03 -->
### AC-03 — Verified local checkout and durable Project
```gherkin
Scenario: Register an existing repository
  Given a connected account and a GitHub checkout within the selected Workspace
  When the owner registers, re-registers or relinks the verified checkout and later refreshes repository metadata
  Then the one Project retains the native repository identity across duplicate requests and renames/transfers, exposes verified metadata, checkout mismatch or unavailable Issues status, and leaves the checkout untouched
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Target revision readiness evidence
```gherkin
Scenario: Inspect repository engineering context
  Given the effective native target branch and a locally available or missing target commit
  When the project Setup view requests required path presence
  Then the five Markdown files and build/verify.ps1 are evaluated at the exact target commit with a visible revision, or explicitly reported Needs verification, without modifying or executing the checkout
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Complete and revision-bearing native Issue snapshots
```gherkin
Scenario: Retrieve current native Issues through the typed provider
  Given a registered native repository with paginated open and closed Issues and pull requests
  When the read-only synchronization succeeds
  Then each native Issue retains its stable identity and canonical revision, title/body, state, assignees, labels and milestone; consistent duplicates appear once, conflicting duplicates invalidate the observation and pull requests are excluded
```

<!-- acceptance-case: AC-06 -->
### AC-06 — Configurable deterministic intake rules
```gherkin
Scenario: Evaluate the matching Issues independently of Tasks
  Given current native Issue metadata and verified connection identity
  When the user views candidates or updates and reopens Project intake settings
  Then Open issues assigned to the connected account match by default, enabled assignee/label/milestone requirements are applied by native identities, and nonmatching or closed Issues remain inspectable
```

<!-- acceptance-case: AC-07 -->
### AC-07 — Reliable polling and stale observations
```gherkin
Scenario: Refresh a registered project during normal and failed provider operations
  Given initial synchronization, configured Project interval and a previous complete result
  When a periodic or manual refresh succeeds, fails, overlaps, is canceled, encounters provider limits, or completes after its Workspace, Project or Connection context changes
  Then only complete observations from the current context are published, obsolete responses are discarded, current/stale/failed state and last success are accurate, backoff is honored, settings reschedule, and a restart reads from the provider
```

<!-- acceptance-case: AC-08 -->
### AC-08 — Actual registration and Issue presentation
```gherkin
Scenario: Operate a registered project in Desktop
  Given an empty or reopened Workspace and controlled native repository data
  When the owner opens a folder, discovers its Git checkouts, connects GitHub on demand, and opens the discovered Project and its Issues, Settings and Setup
  Then the visible real records, connection errors, candidate rules, configured interval, metadata and guidance status reflect application state while future Tasks/Reviews remain honest empty or unavailable surfaces
```

<!-- acceptance-case: AC-09 -->
### AC-09 — Existing behavior and layer compatibility
```gherkin
Scenario: Exercise unchanged repository capabilities and build boundaries
  Given the integrated GitHub registration implementation
  When existing GitHub and GitLab provider and legacy CLI/workflow tests run on the supported platforms
  Then existing repository inspection, Issue listing/creation, runtime policy and approved five-project dependency direction continue to work
```

## Constraints and risks

- Preserve the user's checkout and repository ownership. Validate paths, provider identity, account, endpoint and selected remote independently; never trust display names as keys. Registration can succeed with missing guidance; dispatch is outside scope.
- Credential handling is host-local and endpoint-scoped. Use an appropriate provider and vault adapter, validate inputs and sanitize diagnostics; no credential output, automatic permission broadening, replacement by a different account or secret-bearing URL. Session-only mode is explicit. Atomic credential/manifest handling must leave prior usable state on failure and avoid orphaned usable credentials where recoverable.
- GitHub's repository ID remains the authority through display-name changes. Preserve a trustworthy previous observation during temporary failure; report inaccessible/removed or checkout mismatches explicitly. Permit no Task authority from Stale or unverified evidence. B03 performs registration and provider reads only; existing explicitly authorized legacy operations retain their behavior.
- Unsupported schema versions or corruption block mutation and preserve the original file for recovery. A failed validation/registration leaves previous manifest and registered checkout unchanged. Multiple Project/connection edits remain isolated. No workspace paths outside the selected root; malformed Git URL, incorrect remote, inaccessible provider, disabled Issues, expired credentials and rate limiting require actionable outcomes.
- Escalate before implementation if the intended portable manifest, account-binding security, verified target SHA, typed library/provider contract, secure storage behavior or read-only boundary requires a material change, or if a new provider/feature must be added. Preserve the intended cross-platform adapter contracts; prove platform vault integration on hosts with functioning native vaults and session-only fallback when unavailable.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

Issue #6 is standalone. The integrated baseline already supplies the five-project dependency layout and verification entry point. The deferred real model-turn evidence for Issue #5 supplies no prerequisite because this delivery does not dispatch an Agent. A functioning local Git installation and access to a controlled GitHub response fixture are required for proof. Native read-only proof needs an operator-authorized GitHub PAT and the existing DevAgents checkout; the owner enters the credential through the application.

<!-- section: delivery-brief -->
## Delivery brief

- One Controlled behavior-change delivery on the Issue #6 branch, covering registration through actual Issue presentation. Use vertical TDD slices: portable manifest/open, authenticated Connection and credential storage, native Project registration and target checks, complete Issue snapshots and intake, polling plus real Desktop binding. Keep previously verified behavior green at each stage.
- Likely touchpoints: Application.Contracts service interfaces and DTOs, Application Workspaces/Connections/Projects/Issues/Repositories, Infrastructure manifest/credential/Git and Octokit adapters, Desktop Workspace/project view models and native namespace navigation. Reuse .NET JSON, Avalonia/SukiUI, generated DI, Octokit and existing provider tests. Prefer maintained Git and OS-authorized credential adapters; keep SDK and platform-specific types inside Infrastructure.
- Exact internal service names, library implementation, locking mechanisms, view-model organization and test file arrangement remain private choices subject to feasibility and proof. Persisted version 1 fields, native identity, relative-path semantics, credential boundary, revision and intake behavior above are the contract.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=boundary shape=integration -->
<!-- primary-proof: AC-02 purpose=boundary shape=component -->
<!-- primary-proof: AC-03 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-04 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-05 purpose=boundary shape=integration -->
<!-- primary-proof: AC-06 purpose=acceptance shape=component -->
<!-- primary-proof: AC-07 purpose=acceptance shape=component -->
<!-- primary-proof: AC-08 purpose=journey shape=integration -->
<!-- primary-proof: AC-09 purpose=regression shape=integration -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Actual temporary folders and manifest writes prove reopen, relative-path relocation, duplicate/path/schema rejection, conflicting and failed write preservation. | TUnit filesystem integration, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/WorkspaceManifestTests/*'` |
| AC-02 | Primary | Controlled vault/provider responses prove valid native account, shared/copied Workspace refs, reconnect/rotation, session-only fallback, missing/invalid credentials and no leaked token in serialized state or diagnostics. | TUnit component cases, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/GitHubConnectionTests/*'` |
| AC-03 | Primary | Temporary Git repos with clean/dirty, HTTPS/SSH, ambiguous, duplicate, renamed and mismatched remotes and unavailable Issues access prove identity/checkout verification and actionable registration status without modifying Git refs/files. | TUnit Git and controlled SDK integration, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/ProjectRegistrationTests/*'` |
| AC-04 | Primary | Local Git fixtures with missing, uncommitted and wrong-branch files, replaced Git objects and missing/partial-clone target objects prove exact target SHA results, no implicit fetch, checkout unchanged and no script execution. | TUnit Git integration, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/ProjectGuidanceTests/*'` |
| AC-05 | Primary | Typed SDK responses across complete and contradictory paginated data, reordered metadata and changed/null source fields verify mapping, deduplication, v1 golden encoding and digest stability, and open/closed/PR exclusions. | TUnit controlled HTTP integration, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/NativeIssueSyncTests/*'` |
| AC-06 | Primary | Known Issue fixtures and manifest reopen demonstrate assignment by ID, optional required labels/milestone, all conditions, closed/missing selections and All issues. | TUnit component cases, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/IssueIntakeTests/*'` |
| AC-07 | Primary | Controlled clock, failures and delayed providers prove cadence/rescheduling, single-flight/backoff, stale complete results, and discard of late results after removal, relink, rebind, shared credential rotation or close/reopen even if cancellation is ignored. | TUnit component cases, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/IssueSynchronizationTests/*'` |
| AC-08 | Primary | Controlled native data, real headless Avalonia workspace/registration/project/settings/Issues bindings prove navigation, empty and failed states, changes saved and reopen. | TUnit headless journey, `./build/verify.ps1 -Mode Targeted -Filter '/*/*/WorkspaceDesktopTests/*'` |
| AC-09 | Primary | Existing provider, repository workflow, CLI and project-reference tests pass with no new dependency direction. | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` on Windows, macOS, Linux |
| AC-02, AC-03, AC-04, AC-05, AC-08 | Conditional | Actual secure vault set/read/delete of isolated test credentials where a native vault is available; owner-authorized read-only GitHub path registers the existing DevAgents checkout, obtains its real stable identities/default target, actual guidance status, authenticated account and native candidates in Desktop. | Local controlled proof and native read-only operator journey; record unavailable vaults, re-enter session credentials if required; no native or working-tree mutations. |
| AC-01, AC-02, AC-03, AC-05, AC-07 | Conditional | Security and recovery inspection of stored files, exposed DTOs, redacted diagnostics, atomicity, failure/path validation and stale states; ensure no token or Issue cache persistence beyond the explicit host vault. | Independent design/implementation review and targeted failure cases. |

<!-- section: completion-criteria -->
## Completion

All nine acceptance cases have candidate-bound proof. The fixed repository verification entry point passes the complete suite on Windows, macOS and Linux. The native read-only journey registers the actual DevAgents checkout and displays the real GitHub account, repository, target revision and Issues; missing credentials or inaccessible native proof must be identified rather than claimed. The source checkout and native Issues remain untouched by registration and synchronization. Transfer the accepted durable manifest, identity, credential, intake and synchronization conventions into the governing architecture/product documentation before integration. Supply an independently reviewed draft PR to development with explicit proof and any unresolved native adapter limitation. The maintainer approved implementation on the independent branch. Conditional native proof remains open until the authorized operator completes the actual GitHub journey.

## Implementation evidence

- The focused Workspace manifest test run initially failed to compile against the baseline because the new registration contract did not exist. The manifest, deterministic Issue intake and native remote behavior were then implemented against their tests.
- Added actual Git checkout/committed-tree integration, version 1 fingerprint and contradictory native Issue evidence, typed Octokit pagination over a controlled HTTP fixture, portable manifest relocation and conflict cases, connection and rotation regression tests, shared-credential authority invalidation, settings persistence and coalesced/stale synchronization, and Avalonia Headless registration/Issue presentation.
- Independent implementation review identified authority fencing, credential mode, Git object presence, failure classification, background scheduling, physical path containment and UI workspace-generation concerns. Corrections were applied and regression tests were added for the affected paths.
- The Windows Full verification entry point passed 115/115 tests with zero failures or skipped tests and zero build diagnostics in the isolated final output. Local evidence: artifacts/verification/issue6-full-local-5/verification.json and tests.trx.
- The native GitHub account and repository journey requires the maintainer to enter their own PAT in the application. Controlled tests use synthetic credentials and provider responses. Native vault availability and operator-authenticated read-only proof are pending; no live PAT or private Issue response has been captured or persisted in the evidence.
- Cross-platform CI results and the reviewed candidate identity are recorded on the draft pull request.

## Approved interaction refinement

The maintainer reviewed the initial production opening flow and approved automatic Git discovery with on-demand GitHub access. A double-click launch without a Workspace shows a Welcome screen with Open Folder and recent Workspaces. Tasks, Reviews and Chat remain unavailable until opening. Open Folder automatically opens or establishes the manifest and deterministically discovers Git checkout roots. Local repositories appear before authentication. An already authorized GitHub connection automatically verifies and registers accessible, unambiguous repositories; otherwise Issues provides a connection action. Explicit remote selection remains available for ambiguous remotes and relinking. Opening a checkout itself uses "." as its relative path and puts the manifest in its Git metadata directory so source files remain untouched. Recent Workspace history is host-local and independent of the portable manifest. Removing a verified registration does not exclude an existing Git checkout from discovery. An independently opened checkout requires its Git metadata to resolve within the selected folder; a linked worktree with metadata outside it may be opened through its containing Workspace. Chat status occupies the existing status bar.

The opening behavior has dedicated regression tests for discovery before authentication, automatic binding and current remote reinspection, root-checkout metadata placement, containment of linked-worktree metadata, and recent Workspace history. Headless Desktop tests exercise actual welcome and Project surfaces plus delayed Chat responses across Workspace transitions. Headless dispatch uses an awaited serialized task to settle all test operations before cleaning their fixtures.

The refined candidate passed the awaited Headless Desktop run (3/3) and Windows Full verification (122/122, zero warnings and errors). The independent review of the interaction refinement confirmed the corrected Git containment, automatic binding, startup gating, reconnect/relink and Chat scope boundaries. Evidence: artifacts/verification/issue6-welcome-desktop-green-2 and artifacts/verification/issue6-welcome-full-final.
Closing an open Workspace from Reviews also returns to the Welcome state and clears the selected workspace navigation. The final isolated Windows Full run again passed 122/122 (artifacts/verification/issue6-welcome-final-ui).
The macOS matrix exposed checkout paths reached through the operating system temporary-folder alias after the Workspace root was canonicalized. Both root and checkout now resolve physically before deriving the relative path. The additional regression passed with the Windows Full suite (123/123, artifacts/verification/issue6-welcome-final-paths).

## Approved Local Git connection refinement

A discovered checkout without a verified provider Project presents only a repository-link screen. Task, Review, Setup and Chat execution for that checkout become available after identity verification and registration. The maintainer explicitly approved setting a Git remote when the user selects a hosting provider, enters an existing repository HTTPS or SSH address, and clicks Connect. That action adds origin only when the checkout has no configured remote. Preserve existing remotes and verify the physical Git metadata boundary before writing local Git configuration. Reject credential-bearing addresses and avoid fetch, push or checkout operations. GitHub can complete native registration through a matching authorized Token; GitLab remote configuration is available while the full GitLab provider integration remains a later delivery.

Fine-grained GitHub authorization is scoped to the token's resource owner and selected repositories. Support multiple verified Connections belonging to the same account with different resource scopes. Preserve prior usable credentials when adding a separate token. Distinguish the failing API operation (account, repository metadata, target branch, issue list or settings choices), insufficient repository authorization and rate limits. Guide the operator to the appropriate repository owner, repository selection, approval and Metadata/Issues/Contents read permissions without exposing the credential.

The welcome screen centers the Open Folder action when the recent-workspace history is empty. Show the history panel and search field only when at least one recent Workspace exists. A search with no matches retains the panel and search field; removing the last recent Workspace hides them.

The independent review prompted verification of the selected remote name and repository identity for new credentials, reconnect and existing-connection registration, validation of the current Workspace before Git mutation, and pinning Git operations to the verified metadata directory. Actual Git tests exercise remote addition, credential-bearing URL rejection and preservation of existing remotes. Controlled HTTP tests verify permission diagnostics. The welcome regression tests cover empty and nonempty history, no search results and removing the last entry. Windows Full verification passed 131/131 with zero failures, skips or build diagnostics (artifacts/verification/issue6-recents-full-final). The authenticated operator journey remains pending.

The operator reported HTTP 404 for repository metadata while using a fine-grained token scoped to a different organization. GitHub's documented behavior conceals inaccessible private repositories. The explicit connection flow verifies the selected repository before storing or replacing its credential and registration. It returns after successful registration, while Issue synchronization proceeds as tracked background work. Authorization errors identify the requested repository and expected Resource owner; network failures and timeouts identify the attempted operation. Registration uses the same initial project defaults in all entry paths. The maintainer approved integration and deferred verification of the actual newly scoped token.

Controlled tests reproduce both the delayed connection and the misleading success on repository denial (artifacts/verification/issue6-connection-response-red). The corrected candidate passed Windows Full verification with 136/136 tests and zero build warnings, errors, failures or skips, including delayed synchronization, denied new credentials, preservation of a previous credential on rejected reconnection, and HTTP 403/404 diagnostics (artifacts/verification/issue6-connection-response-final-3).

Integration with development at a7179761c1856347db38d6dd93683e06be381ee9 resolved the MainWindow title conflict by preserving the title-free Workspace header and adopting the official application icon and logo. The Welcome screen also uses the official logo; the incoming branding test constructs the current Workspace-backed model and uses the shared headless dispatcher. The controlled HTTP tests run serially to avoid observed contention for loopback listen ports. The merged Windows Full verification passed all 138 tests without failures, skips or build diagnostics (artifacts/verification/issue6-merged-full-3).
