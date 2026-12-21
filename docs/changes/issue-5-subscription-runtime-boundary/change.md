# Introduce the subscription runtime boundary and discover Codex capabilities

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

- Priority: P0
- Source: [DevAgents Issue #5](https://github.com/TedToolkit/DevAgents/issues/5), B02 in the [roadmap](../../development-plan.md). The maintainer additionally directed the project dependency restructuring as part of this delivery.
- Baseline: `development` at `afc16b33c3d065bd366d3f52c7c298a36edeafd4`.
- Governing decision: [ADR-001: Separate application contracts and composition](../../adr/ADR-001-application-contracts-and-composition.md).
<!-- approval-source: maintainer 2026-12-20: approved reviewed design and requested TDD implementation, three-platform CI and draft PR -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

Expose the first working subscription runtime through a provider-neutral application contract, actual account/model/usage discovery, and usable Desktop settings. Subsequent Task preparation and execution need this boundary. The baseline leaks Codex SDK types into Application and Desktop, the real UI has only a connection check, and the illustrative prototype uses sample model names and usage values. The delivery also enforces the maintainer's requested compile-time dependency direction so frontend callers use only client-facing contracts and core business logic depends on no external runtime implementation.

<!-- section: scope -->
## Scope and non-goals

- In scope: the five-project dependency layout, runtime-neutral application and adapter contracts, existing Codex/Passenger adapter migration, native browser sign-in, actual capability and model discovery, subscription usage observation and dispatch readiness, local model/effort preferences, and real Desktop runtime settings and usage status, plus the maintainer-approved production shell migration using the prototype workspace layout.
- Preserve the current repository inspection, read-only analysis, structured Issue planning/creation and deterministic duplicate reuse, old CLI command names and meanings, and separate illustrative prototype. The executable project path changes as part of the approved architecture; update invocation documentation.
- Non-goals: writable Task execution, scheduler, Task persistence, multi-runtime adapters beyond Codex, per-project/per-role overrides, provider parity changes, account management beyond native sign-in and detected changes, or automated paid-credit actions. The real main window uses the prototype shell layout. Unimplemented project/task/review and voice features remain empty or unavailable; the separate prototype retains its illustrative data.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
<!-- behavior-change: OB-02 -->
<!-- behavior-change: OB-03 -->
<!-- behavior-change: OB-04 -->
<!-- behavior-change: OB-05 -->
<!-- behavior-change: OB-06 -->
| ID | Boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Architecture | Desktop references implementations; Application references Codex SDK | Dedicated client contracts and executable, core-owned adapter interfaces, provider-neutral values | Generated DI, one process, English .NET 11/Avalonia/SukiUI solution |
| OB-02 | Subscription authentication | Connection check requires existing native login | Actual native availability and browser sign-in with automatic refresh | Installed Codex, native ChatGPT subscription and Passenger required for analysis |
| OB-03 | Model and effort | Runtime defaults; examples in prototype | Discover actual selectable options, persist preferences and validate before dispatch | Runtime default remains available when entitled |
| OB-04 | Usage and safety | Illustrative usage, no actual application readiness observation | Accurate reported quota windows, freshness, account scope and deterministic dispatch decision | Subscription-only execution and no credential disclosure |
| OB-05 | Read-only runtime | Native result and MCP items escape the adapter | Neutral run request, progress, structured result, session identity and tool evidence | Read-only Passenger scoping, cancellation, issue safeguards and CLI behavior |
| OB-06 | Real desktop | Minimal connection card; settings prototype only | Real prototype-style shell, Agents settings and usage presentation using application services | Thin MVVM, SukiUI, separate prototype, immediate settings |

### Project and runtime boundaries

The five production projects follow ADR-001. The executable `TedToolkit.DevAgents` is the composition root and hosts CLI commands and the Desktop in one process. `Desktop` references only `Application.Contracts`; public application service interfaces and client-facing DTOs belong there. `Application` implements public services, owns domain rules and outbound interfaces such as `IAgentRuntime` and repository providers, and references Application.Contracts. `Infrastructure` references Application and implements the ports with native libraries. An application-owned value that is meaningful at both boundaries is reused; implementation-only and outbound-only objects stay in the core or adapter. No separate Domain or Infrastructure.Contracts project is required.

The runtime contract provides a stable runtime identity, inspection and native sign-in capabilities, availability and model catalog, normalized quota and observation metadata, and read-only execution requests with working directory, selected model/effort, prompt, optional structured output schema, scope and cancellation. Observable run events and terminal outcomes include normalized status, text/progress, provider/session/turn identifiers when available, partial/failure information, and structured tool-call evidence sufficient to enforce existing Passenger-based Issue planning. Retain the SDK's typed protocol models only in Infrastructure. Application owns the decision to run or accept evidence; Desktop renders application state and invokes its commands.

### Authentication and capability discovery

- Use the installed official `codex app-server` through the existing `JKToolKit.CodexSDK` library. Confirm ChatGPT subscription authentication and the official OpenAI provider for every execution. Do not select key-based or custom usage-billed providers. Missing executable, missing Passenger, logged-out, unsupported auth and connection failure are distinguishable. Discovery and login can report Codex independently of Passenger; read-only engineering execution still requires Passenger.
- Settings offers Sign in when authentication is absent or unsuitable. The adapter starts the supported native ChatGPT browser login, the presentation opens the returned official URL, and completion or cancellation is correlated with that attempt. Keep the native login alive until completion/cancellation. On successful sign-in, re-read the account and refresh models and quota automatically. Reuse the native signed-in account; neither save nor expose authentication tokens. Detect external account changes; invalidate account-bound observations before showing data for another account. Do not silently sign out the shared existing account.
- Discover picker-visible models using the supported model catalog with pagination, stable native selection identifiers, display names, supported and default reasoning efforts, and provider-advertised default when available. Display only options actually advertised for this runtime/account, with a Runtime default preference. An explicit saved model or effort that disappears stays visible as unavailable and blocks new agent dispatch until corrected. Never replace an explicit preference silently. For Runtime default, leave selection to the supported runtime default; resolve and record actual selection when observed.
- Persist only non-secret application-level runtime, model and effort preference in a small host-local settings file. Apply settings immediately without an Apply button. An absent settings file uses Runtime default on first launch. Corrupt/unreadable preferences or failed persistence are actionable errors; retain the last valid preference where available and prevent dispatch with a silently substituted profile until the error is resolved. Publish successful changes durably without leaving partial preferences. Existing runs retain their resolved profile; subsequent read-only analysis and Issue planning use the selected profile. Project/role overrides follow later work.

### Usage, refresh and dispatch

- Read supported subscription telemetry, including named quota buckets/windows, reported usage fraction, window duration, reset timestamp, and ordinary included-usage permission when provided. Use native observational endpoints and updates, without model requests. Display native windows dynamically; missing fields or failed reads are unknown, never a fabricated zero or quota estimate.
- Refresh on startup, settings entry, explicit refresh, successful login, observed account/capability change and bounded periodic polling (initial default 60 seconds). Consume supported native usage/account events when available. Track observation time and source account/runtime, prevent stale results from overwriting newer or different-account data, and distinctly present current, stale, or unknown observations. Keep a prior observation only if its identity remains valid. A time-based stale threshold is two polling intervals for the initial periodic policy; errors are surfaced immediately. A refresh failure must not masquerade as successful observation.
- Decide eligibility in Application before any dispatch. Confirm authentication, required runtime/tool availability, compatible selected model and effort, and subscription entitlement using the current native evidence. Immediately before dispatch, revalidate account/provider, profile compatibility, and the included-only route against the actual native session and effective workspace configuration. A capability snapshot from a different account, route, or earlier configuration cannot authorize the turn. The adapter must also establish a verified account or native route that prevents paid fallback for the entire dispatched run, including multi-request turns that cross an included quota boundary. An affirmative ordinary-usage flag proves current entitlement only; it does not establish a paid-fallback prohibition. Confirmed exhaustion or a native usage-limit failure blocks new execution until native evidence permits included usage again; reaching the predicted reset time alone is insufficient. Unknown/stale quota display pauses automatic dispatch readiness but permits an explicitly user-initiated interaction if the adapter can separately establish that the route is subscription-only and will not use additional paid usage. If included-only execution cannot be established, including an ambiguous or preconfigured paid-credit fallback or an unsupported native enforcement/observation capability, block the attempt and prompt the user to inspect the native account's billing settings. Do not treat an observed percentage, estimated reset, or current ordinary-usage permission as a guarantee for the whole turn. Do not automatically change provider/model, enable paid usage, purchase or redeem credits, or use API keys. The current delivery supplies these decisions for read-only manual entry points and future automatic dispatch without implementing the scheduler.
- Use existing scoped read-only execution, bounded timeout and cancellation, Passenger read-oriented tool allowlist, and exact solution selection for DevAgents. Remove API and repository credential variables from the agent child process as currently required, including the caller-specified credential variable. Prevent native raw authentication and secret values from entering application-facing result/diagnostic data or UI. A failed, partial or unvalidated structured result cannot authorize Issue creation; a completed Passenger inspection remains required. Maintain deduplication.

### Desktop interaction

Use the confirmed prototype main-window structure in production: the header and breadcrumb, collapsible project navigation, central workspace/task list, persistent right-hand Chat, and icon-based status bar. Reuse the prototype shell styles across both windows. Render an honest empty workspace until repository registration and tasks are implemented, and retain the actual repository inspection, analysis, and Issue preparation entry points. Then expose an application Agents settings section/dialog with the actual installed runtime and subscription state, Sign in/refresh actions, dynamic model and effort pickers, and quota availability/details. Use the runtime icon/status indicator and English tooltip to expose usage and reset information, with access to the detailed observations and freshness. Unsupported runtimes may be shown explicitly unavailable; only Codex is selectable/operational in this delivery. No mock model names or usage appear in real views. Existing analysis and issue commands remain usable through the same application contract. Views and view models contain presentation and input binding only, and the `--prototype` mode remains clearly illustrative.

<!-- acceptance-case: AC-01 -->
### AC-01 — Enforced project dependencies

```gherkin
Scenario: The executable composes a contract-only client and replaceable adapters
  Given the integrated solution
  When the solution builds and the composition root creates the application
  Then Desktop only references Application.Contracts, Application owns business decisions and outbound ports, Infrastructure implements those ports, and the executable assembles them without provider SDK types escaping Infrastructure
```

<!-- acceptance-case: AC-02 -->
### AC-02 — Native subscription sign-in

```gherkin
Scenario: Codex is installed and the user signs in
  Given Codex reports no usable ChatGPT session
  When the user chooses Sign in and completes the native browser flow
  Then the application verifies the native subscription account and refreshes its real model and quota capabilities; cancellation or failure is observable without a false connected state
```

<!-- acceptance-case: AC-03 -->
### AC-03 — Actual model settings

```gherkin
Scenario: The account advertises changing model capabilities
  Given the runtime model catalog and a saved application preference
  When the user selects a supported model and effort or the catalog is refreshed
  Then the selected profile is persisted and used for subsequent runs, Runtime default is supported, and an unavailable explicit selection remains visible and prevents dispatch
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Observed usage state

```gherkin
Scenario: Runtime usage changes or becomes unavailable
  Given a subscription account and supported telemetry
  When initial, manual, periodic or native-event refresh occurs
  Then current account-scoped quota windows, resets and observation time are exposed, with stale or unknown data and account changes distinguished from successful new observations
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Subscription-safe dispatch

```gherkin
Scenario: A new run is requested under a changing account or quota state
  Given the runtime's authentication, selection and included usage evidence
  When the user initiates read-only execution or automatic readiness is evaluated
  Then unsafe, exhausted or incompatible routes are blocked with a diagnostic, unknown quota pauses automatic readiness, and explicitly initiated interactions can proceed only if included-only usage is established without activating paid fallback
```

<!-- acceptance-case: AC-06 -->
### AC-06 — Preserved read-only engineering and Issue behavior

```gherkin
Scenario: The owner requests native read-only analysis or structured Issue planning
  Given a valid scoped workspace, approved subscription and Passenger
  When the provider-neutral workflow dispatches and observes execution
  Then a normalized result, progress and actual tool evidence are available, cancellation and failures remain visible, and Issue publication requires the existing validated completed structured proposal with Passenger inspection and deterministic duplicate checks
```

<!-- acceptance-case: AC-07 -->
### AC-07 — Real runtime settings presentation

```gherkin
Scenario: The owner opens the real Desktop Agents settings and usage status
  Given runtime observations and saved preferences supplied by Application
  When the user views or changes the settings
  Then the production shell follows the confirmed prototype layout, can collapse navigation while retaining Chat, and its real controls reflect actual account/model/effort and quota state without prototype sample data; settings take effect immediately, and stale/unavailable values are understandable
```

<!-- acceptance-case: AC-08 -->
### AC-08 — Verified executable entry points

```gherkin
Scenario: The candidate is verified on supported development environments
  Given the new five-project solution and executable
  When Full and relevant Targeted verification run and the maintainer exercises a real authenticated read-only Codex/Passenger session
  Then existing and new tests pass on Windows, Ubuntu and macOS, the native result demonstrates the neutral boundary, and the moved executable retains its documented CLI and prototype entry points
```

## Constraints and risks

- The approved public and persisted contracts must be neutral and sufficiently expressive for later callers; do not design a speculative writable Task lifecycle. Preserve existing provider behavior through the moved service interfaces and composition. Use `TedToolkit.DependencyInjection`, .NET 11 and existing TUnit, Avalonia, SukiUI and MVVM libraries. Update the solution, README, CLAUDE and enduring architecture descriptions for the new executable and references. The current architecture decision is described by ADR-001; the code must not be claimed compliant before verification.
- Current SDK XML exposes `ReadAccountAsync`, `StartAccountLoginAsync`, `ListModelsAsync`, and `ReadAccountRateLimitsAsync`. Validate the installed SDK/runtime version, model-provider routing and native login/usage behavior against the documented [App Server protocol](https://learn.chatgpt.com/docs/app-server) and [authentication](https://learn.chatgpt.com/docs/auth). Native `ordinaryUsageAllowed` is authoritative for current ordinary usage when present; absent or ambiguous evidence does not prove included usage or prevent future extra-credit fallback. [Native protocol definition](https://github.com/openai/codex/blob/main/codex-rs/app-server-protocol/src/protocol/v2/account.rs). Do not bypass unsupported operations by scraping account UI, prompting AI, or reading private credential files.
- A failure or disconnect must not promote outdated auth, models, or billing evidence to a new account or silently dispatch. No real GitHub or GitLab Issue publication is needed for verification; use controlled provider tests, preserve credentials and host side effects. Native browser sign-in needs an operator if the local test profile is signed out; use an isolated or already signed-out profile with operator participation, preserve any existing shared login. No CI subscription secrets or real billable model calls.
- Escalate material contract changes, need for another runtime or paid service, changes to logout/credential ownership, inability to establish subscription-only behavior on the actual runtime, any new delivery boundary, or proposed weakening of the architectural dependency constraints. Rollback restores the prior executable and adapter against the integrated baseline; settings are isolated local non-secret preferences.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

None. B02 is an independent delivery. The integrated baseline supplies the solution and verification entry point. Local proof requires installed official Codex, a ChatGPT subscription account, and Passenger. Native authentication capability is verified using operator-authorized local execution rather than CI credentials.

<!-- section: delivery-brief -->
## Delivery brief

A single cohesive Issue migrates the current application and provider adapters to the approved five-project layout and completes the first live runtime settings and read-only path. Establish regression characterization of current analysis, Issue deduplication and provider behavior, then use vertical TDD slices for the project dependency contract, native account connection/sign-in, catalog/preference resolution, usage and dispatch safety, normalized execution, and real presentation. Keep the whole candidate in this isolated branch and one reviewed PR. Likely areas include solution/project references, the service interfaces, the existing Codex adapter and Passenger scoping, generated DI and new executable entry point, real Desktop settings/view models, the existing TUnit project, and repository architecture and launch documentation. Private names, file layout, synchronization mechanisms and adapter internals remain open within the contract.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=contract -->
<!-- primary-proof: AC-02 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-03 purpose=acceptance shape=component -->
<!-- primary-proof: AC-04 purpose=acceptance shape=component -->
<!-- primary-proof: AC-05 purpose=acceptance shape=contract -->
<!-- primary-proof: AC-06 purpose=acceptance shape=component -->
<!-- primary-proof: AC-07 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-08 purpose=acceptance shape=end-to-end -->

| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Exact allowed project-reference graph, no native SDK dependency/API types in Application.Contracts, Application or Desktop, and executable DI resolves frontend services and native provider adapters. | TUnit structural dependency assertions and composition component proof; Full verification. |
| AC-02 | Primary | Missing runtime/Passenger, unsuitable or absent login, supported native browser login start/completion/cancel/failure and refresh are correctly mapped without tokens. | Controlled app-server/adapter protocol or equivalent component responses; inspect actual native account and demonstrate native sign-in on a disposable or signed-out profile with operator participation, without logging out the existing shared account. |
| AC-03 | Primary | Paged visible model catalog, stable IDs and supported efforts, defaults, immediate settings persistence/reopen, missing versus unreadable/corrupt preference, failed writes, unavailable saved preference and dispatch mapping. | TUnit catalog/preference component cases with changing controlled snapshots and observed launch request; exercise actual catalog in local Desktop. |
| AC-04 | Primary | Native multi-window usage, missing fields, failed and delayed refresh, account changes, timestamps and stale states remain deterministic and do not replace current data with older data. | TUnit time-controlled refresh and adapter mapping cases, plus real subscription telemetry read. |
| AC-05 | Primary | Subscription identity/provider and model validation, known exhausted/unknown/entitlement cases and recovery, paid fallback denial, retained explicit manual interaction boundary, and no credential leakage. | TUnit data-driven dispatch policy and controlled adapter launch/environment boundary checks; prove no run or paid operation is invoked in blocked scenarios, and actual permitted run in AC-08. Simulate account/provider or effective workspace route changes between discovery and launch to establish that stale capability snapshots cannot authorize dispatch. Cover current ordinary usage permitted while paid fallback remains possible and an in-run quota crossing; an affirmative entitlement observation alone must not admit such an unverified route. |
| AC-06 | Primary | Scoping, prompt/schema/result/progress, actual completed Passenger evidence, cancellation/partial/failure, valid and invalid proposal handling, and duplicate Issue reuse. | TUnit workflow and controlled adapter/provider component cases, preserve existing GitHub/GitLab coverage; use actual scoped read-only run in AC-08. |
| AC-07 | Primary | Real controls bind to live application states and allow sign-in/refresh/model/effort with immediate effect; status icon/tooltip reflects actual quota or unknown/stale. | Exercise the actual Avalonia shell, navigation toggle, persistent Chat, runtime status and Settings controls on a local verified build with observed runtime data. Verify the dynamic model picker, usage details and quota bars for observed percentages, honest empty list/canvas/review states, appearance and orchestration placeholders and unavailable execution state. Verify no production use of prototype sample values. |
| AC-08 | Primary | Full compatibility suite and real authenticated read-only execution via new executable, including actual Passenger MCP evidence on a verified included-only account/route; prototype and existing CLI options remain reachable. | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` locally and three-platform CI; documented Targeted TDD filters; run the new executable with `--check-codex` and `--analyze` against `TedToolkit.DevAgents.slnx` and exercise `--prototype`. Before starting native execution, prove the real test account or route cannot fall back to additional paid usage over the turn. If this cannot be established, do not dispatch or assert AC-08 passed; report the native capability blocker for a maintainer decision. Validate native outcome, provider/model provenance and absence of writes; exercise `--create-issue` only with controlled provider responses. |

<!-- section: completion-criteria -->
## Completion

All eight cases have candidate-bound evidence, including real subscription-native capability discovery and read-only execution, a verified sign-in flow, actual selectable model/effort and quota views, and the enforced project reference graph. GitHub Actions Full/Targeted verification passes on Windows, Ubuntu and macOS; the executable launch instructions and architecture guide reflect the five-project layout, with public settings and availability behavior documented for subsequent Issue preparation and Task orchestration. Review the exact candidate independently and create a draft PR to `development` for maintainer integration. Implementation begins only after the reviewed contract receives explicit human approval.

## Maintainer-authorized verification disposition

On 2026-12-20, local native preflight confirmed ChatGPT subscription access, Passenger installation, actual model discovery and quota telemetry. The current account also reports available extra Credits; the verified native protocol does not establish an included-only turn on that account. The maintainer explicitly retained the strict paid-fallback rule and authorized completion of implementation, controlled-protocol verification and three-platform CI with the real model turn blocked until a verified included-only account is supplied. Keep AC-08's real-turn proof outstanding and do not claim merge readiness or a completed delivery on that basis. The draft PR may be prepared for maintainer review with the unresolved local acceptance evidence identified.

The maintainer additionally approved migrating the production main-window shell in this same PR after reviewing the initial runtime-only UI. The production shell follows the confirmed prototype Header, collapsible Projects navigation, central workspace, persistent Chat and status bar, without inventing project or task data. After reviewing the first shell, the maintainer requested explicit empty states or placeholders for the remaining functionality and a clearer Agents settings layout. The Tasks list and dependency canvas, Reviews list, and workspace menu are accessible without sample entities; project-specific and Task-specific views require their corresponding real entities. Application settings includes Agents, Engineering tools and Appearance. The maintainer subsequently requested that the settings surface be hosted as an in-window modal overlay, using SukiUI dialog hosting. It can be closed with its close control or by clicking the backdrop, and changes continue to take effect immediately. The Agents view separates runtime connections, default runtime/model/reasoning, observed subscription usage, and orchestration settings. The future runtime adapters, orchestration settings and appearance preferences are marked unavailable until their application services exist.

## Implementation-context evidence

- The architecture contract ran Red against the original layout (four of five cases failed). The runtime-service, native protocol, and preference/billing regression runs exposed failures before correction. The revised local Full run passed 81/81 with no failing or skipped tests.
- The actual local native `--check-codex` verified a connected subscription account, nine selectable models, Passenger availability and native quota windows. Execution is blocked because an included-only route cannot be established for this account.
- Exercised the production shell and real SukiUI settings on Windows. Confirmed the header, projects/tasks empty state, collapsible navigation, Chat remaining visible, status bar with actual usage, the actual model picker populated from the native catalog, and the blocked dispatch indication. The test window closed without leaving the candidate process running.
- The controlled native App Server tests cover actual SDK request/response shapes for login success/failure/cancel, model pagination, quota mapping, credential scrubbing, included-only dispatch, contradictory cap data, provider/account changes, native usage-limit failures, in-turn billing updates, exact Passenger solution scoping and normalized result evidence. Actual browser sign-in requires operator participation in an isolated or signed-out profile and is not claimed by the controlled tests.
- The subsequent presentation-only refinement built successfully on Windows and passed all 81 local Full tests. The running production UI was exercised to switch between Tasks list, empty dependency canvas and Reviews; verified persistent Chat, native account and Passenger status, the live model menu, quota bars with native reset information, and unavailable role/orchestration and appearance settings.
- The in-window settings overlay compiled successfully and passed all 81 Full tests in a separate output directory. Its interactive appearance remains for maintainer observation.
- After the maintainer reported that Sign in appeared unresponsive, the desktop startup environment was reproduced using the Windows user and machine PATH. The original candidate failed to find the installed desktop CLI in that environment. The runtime now uses the SDK installation resolver and the registered Windows package as a fallback; an explicit executable continues to take precedence. Missing installations are reported consistently by inspection and sign-in. The settings view displays native connection diagnostics, browser sign-in progress and an action to reopen the current login in the browser. The missing-executable regression reproduced the original Failed state and then passed; the 16 controlled protocol cases passed, and the previously failing native desktop environment connected to the existing subscription and retrieved the actual model catalog and usage. Browser completion on a signed-out profile remains open for maintainer verification.
- Full verification passed 82/82 on Windows after a retry. The first Full attempt passed 81/82 and reported an existing local HTTP listener port collision in the GitHub repository metadata case; the retry passed that case as well.
- At the maintainer's request, Application.Contracts was organized into Services and Dtos with matching namespaces. Application, Infrastructure, Desktop, the composition root and tests were updated together; the project-reference graph is unchanged. The complete Release verification passed 82/82.
- At the maintainer's request, Application was organized by capability into Agents, Runtimes, Repositories, Issues and EntryPoints, with matching namespaces. The command-line entry-point coordinator invokes the application services and writes results to supplied streams. The executable owns host configuration, composition and entry-point selection. The six CLI compatibility tests and all 88 Full tests passed; the native --check-codex command retained connected subscription, model catalog and usage reporting under the ordinary desktop environment.
- The maintainer reported an Unknown account state with Passenger incorrectly marked Missing in the initial settings view. Engineering tools now owns independent, deterministic Passenger discovery and displays its installation path. The desktop renders checking progress, runs the initial runtime observation away from the UI thread, and avoids duplicating that observation when settings opens. A controlled Avalonia Headless regression verifies live settings bindings without a visible window. A separate local headless probe used the actual installed Codex and Passenger with the normal Windows desktop PATH and no executable override variables; it confirmed Connected, Available and populated model options in the real settings view. The engineering principles now prefer explicit settings and platform discovery over environment-variable configuration.
- The complete Windows Release verification, including the headless settings test and engineering-tool dependency registration, passed 89/89.
