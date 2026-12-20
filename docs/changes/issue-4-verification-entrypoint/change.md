# Establish the repository verification entry point

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: implemented -->
<!-- delivery-shape: single -->

- Priority: P0
- Source: [DevAgents Issue #4](https://github.com/TedToolkit/DevAgents/issues/4), B01 in the [approved roadmap](../../development-plan.md).
- Baseline: `development` at `02b195c923a1ce20806465de2ad06ca1094d6997`.
<!-- approval-source: maintainer 2026-12-20: approved the reviewed Issue 4 design and explicitly requested TDD implementation, three-platform CI, and a PR -->
<!-- candidate-binding: commit:abb3819377ebdf8e73b97ce1faccf86b5dc2c740 -->

<!-- section: goal-rationale -->
## Goal and rationale

Provide one deterministic, cross-platform entry point for repository verification that future DevAgents Harness stages and maintainers can invoke. The repository currently documents and runs separate Release build and TUnit commands and lacks the required `build/verify.ps1`. This delivery supplies an executable interface and versioned evidence contract consumed by later Task preparation, execution and review. The maintainer selected two verification modes, structured summary plus native test reports, and Windows, macOS and Linux CI verification.

<!-- section: scope -->
## Scope and non-goals

- In scope: `build/verify.ps1`, contract-oriented TUnit tests in the existing test project, the repository verification documentation and developer guidance, and the existing GitHub workflow updated to use a three-platform matrix.
- Non-goals: implement the DevAgents Harness, runtime adapters or Task coordinator; alter application behavior; add unrelated build or test systems.
- Preserve the required Release build and complete existing TUnit suite, deterministic dependency restoration, native process failures, and the existing `development` integration policy.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
<!-- behavior-change: OB-02 -->
<!-- behavior-change: OB-03 -->
| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Verification invocation | Separate build and test commands | One PowerShell 7 entry point supports Full and Targeted execution | Release configuration and the repository's TUnit runner |
| OB-02 | Evidence and outcome | Native console and TUnit output; no shared summary | Per-run versioned JSON, actual native exit codes and raw TRX | Actual test outcomes and diagnostic visibility |
| OB-03 | CI | Ubuntu executes commands separately | Windows, macOS and Linux invoke the same entry point and retain run evidence | CI remains a required build/test verification surface |

### Invocation and evidence contract

Run on PowerShell 7 with the installed .NET SDK selected by `global.json`. Resolve the repository root from the script's location, so invocation does not depend on the caller's working directory. Use portable path operations, PowerShell argument arrays and the native `dotnet` executable; execute no user-provided command text.

```powershell
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1 -Mode Targeted -Filter '/*/*/AgentWorkflowTests/InvalidWorkspaceDoesNotDispatchCodexAsync'
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1 -Mode Full -OutputDirectory ./artifacts/verification/candidate
```

- `-Mode Full|Targeted` defaults to Full. Full rejects a supplied Filter; Targeted requires a nonblank `-Filter`, forwarded unchanged as one TUnit treenode-filter argument.
- Restore and build the solution for Full; restore and build the existing test project and its references for Targeted. Use Release, explicit restore, build with `--no-restore` and run the test project with `--no-build`.
- In both modes, configure the installed runner with `--minimum-expected-tests 1`, `--zero-tests-policy strict`, `--report-trx`, `--report-trx-filename tests.trx` and the run's absolute results directory. Targeted adds `--treenode-filter <Filter>`. Existing runner evidence confirms a known test produces one passing result and TRX, and a nonmatching filter returns a nonzero exit code even if TRX exists.
- `-OutputDirectory` is the run's output directory, relative to the repository root or absolute. By default allocate a unique directory under ignored `artifacts/verification/`. Accept a new or empty explicit directory and atomically claim it for one invocation before any native command; reject a nonempty or already claimed directory without altering its evidence. Concurrent callers cannot share a result directory. An interrupted invocation retains its claim or artifacts; retry uses a new directory. Stream native diagnostics normally.
- A valid invocation with a writable run directory writes `verification.json` for orderly completion or failure, including steps that never ran. The version-1 object has integer `schemaVersion` (1), `mode` (Full or Targeted), nullable `filter`, `status` (passed or failed), integer process `exitCode`, ordered `steps`, and `reports`. Each step records `name` (restore, build or test), `status` (passed, failed or notRun), nullable actual native `exitCode`, and the command argument array. Each available report records `kind` (test-results), `format` (trx), relative `path` (tests.trx) and Boolean `valid` (parseable TRX with the expected run counters); absent reports have no list entry. Preserve invalid raw reports with `valid: false` for diagnostics. A diagnostic may describe launch or evidence failure. Publish the completed JSON atomically for that invocation.
- Stop at the first failed native step and preserve its actual nonzero exit code. If a required command cannot start, record the attempted step as failed with null native exitCode, a diagnostic and later steps notRun; return nonzero. A zero-exit test step qualifies as passed only with a parseable TRX containing at least one actually executed and passed test and zero reported failures, errors, timeouts or aborted tests. Zero executed tests, contradictory results, absent or unusable TRX fail verification even when the native test command returned zero; retain the actual native code and return a nonzero wrapper exit code. Failure to publish the final summary also fails the invocation. Invalid arguments, unusable output paths or interruptions may lack a summary; missing/incomplete evidence cannot establish verification. Never reinterpret a failing test as a successful Red stage; the later Harness evaluates expected failure against the native report.

<!-- acceptance-case: AC-01 -->
### AC-01 — Full verification

```gherkin
Scenario: Default execution verifies the full repository
  Given a valid DevAgents checkout with its required SDK and tools
  When the maintainer invokes the verification entry point without a mode
  Then it restores and builds the solution in Release and runs the complete existing TUnit suite from the script's repository root with observable success or failure
```

<!-- acceptance-case: AC-02 -->
### AC-02 — Targeted verification

```gherkin
Scenario: The selected test is verified
  Given an existing TUnit test identified by a valid treenode filter
  When Targeted is invoked with that filter
  Then the required test project is restored and built and the selected tests alone are executed with the filter passed unchanged
```

<!-- acceptance-case: AC-03 -->
### AC-03 — Invalid or empty selection

```gherkin
Scenario: The requested selection is invalid or empty
  Given a missing, incompatible or nonmatching filter
  When the corresponding verification invocation is attempted
  Then invalid parameters prevent native execution and zero executed tests fail even if a native process returns zero or writes TRX
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Actual failures remain observable

```gherkin
Scenario: Restore, build or test encounters a failure
  Given a native step returns a controlled nonzero exit code
  When verification executes that step
  Then subsequent steps are not run and the process and summary expose the failed step and actual exit code; missing launch or result evidence also prevents successful verification
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Isolated structured evidence

```gherkin
Scenario: Verification runs with an independent output directory
  Given a fresh output directory or the default unique directory
  When verification produces its result
  Then its versioned summary and available native test report describe that invocation and repeated or simultaneous requests cannot overwrite or share the same run evidence
```

<!-- acceptance-case: AC-06 -->
### AC-06 — Cross-platform CI

```gherkin
Scenario: Candidate verification runs in GitHub Actions
  Given the matrix of Windows, macOS and Linux hosted runners with the required SDK
  When CI invokes Full and, on its success, an actual Targeted smoke check through the same entry point
  Then each platform records its outcome independently, collects available evidence even on failure, and any failing required invocation fails its job
```

## Constraints and risks

- The new CLI parameters and JSON format are the versioned verification contract for this repository and the initial downstream Harness integration. This Issue establishes no mandatory TRX format for other managed languages. Changes affecting its semantics require agreement with downstream consumers; the implementation details and private helper structure remain open.
- The script operates on its own checkout; it uses no Windows-only modules, credentials, repository mutations or model calls. Concurrent test fixtures own distinct directories and child-process environments. Exit status records native failures; a partly written or stale report cannot establish proof.
- CI matrix expansion and the change from separate commands to the shared script are explicitly approved. Retain the existing SDK setup and hosted verification; use distinct per-platform/mode evidence artifacts. Matrix fail-fast is disabled so each platform is observed. Upload available run evidence even when a required verification step fails. The Targeted smoke runs after successful Full; Full failure makes the job fail and leaves its evidence available. Rollback can restore the previously working CI command sequence while the new contract is repaired. Escalate a change that requires new system dependencies, alters existing required checks, adds a new public mode or changes the report compatibility contract.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

None. The selected `development` baseline contains the real test project, GitHub workflow and verification documentation. The execution environment requires PowerShell 7 and the repository's .NET SDK.

<!-- section: delivery-brief -->
## Delivery brief

Implement the single Issue in an isolated branch/worktree. First establish executable contract tests in the existing TUnit project (use child-process fixtures with controlled native command behavior, no recursive real invocation of the full test suite from inside itself). Prove the new observable behavior in Red before implementing each vertical slice. Then implement the PowerShell entry point, document its versioned interface in `docs/development/verification.md`, update repository contributor verification guidance and switch CI to the script. Review the exact final candidate and retain the run evidence. Likely touchpoints are the fixed script, TUnit verification-contract tests, `.github/workflows/`, `CLAUDE.md` and the verification guide; private file organization and fixture implementation remain open.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-02 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-03 purpose=acceptance shape=contract -->
<!-- primary-proof: AC-04 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-05 purpose=acceptance shape=contract -->
<!-- primary-proof: AC-06 purpose=acceptance shape=end-to-end -->

| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Full executes the prescribed solution restore/build/test sequence and returns actual outcome. | Invoke the script using its absolute path from outside the fixture checkout with a fresh controlled executable fixture; run the real Full command. |
| AC-02 | Primary | Targeted forwards one filter unchanged, runs the test scope and produces one known passing test. | TUnit child-process argument observation with a literal filter and a spaced repository path, plus the actual AgentWorkflowTests Targeted command above. |
| AC-03 | Primary | Invalid combinations run no native commands; zero executed tests returns nonzero. | TUnit cases for missing/blank filter, Full+Filter, invalid mode, native zero-match failure and zero-exit/zero-execution TRX; actual nonmatching TUnit filter smoke. |
| AC-04 | Primary | Controlled restore, build and test failures preserve each native exit code, stop later steps and record them as notRun. A missing required report cannot yield success. | Data-driven TUnit isolated child-process fixtures for restore/build/test failures, failed launch, missing/malformed/contradictory report and summary-write failure. In a disposable copy exercise a real deliberately failing TUnit assertion and inspect its failure identity in TRX and native nonzero exit; discard the temporary failing change. |
| AC-05 | Primary | Parse the versioned summary, relative report path and actual step outcomes; fresh directories preserve earlier results. | TUnit contract tests using exact relative and absolute spaced output paths, default uniqueness, explicit nonempty directory rejection and a concurrent claim of the same fresh directory. Parse summary and raw report. |
| AC-06 | Primary | Each Windows, macOS and Linux CI job executes real Full and Targeted checks and retains JSON/TRX evidence. | GitHub Actions matrix on the exact draft PR candidate; inspect all three job outcomes and per-mode result artifacts. Verify the CI workflow also collects available evidence if a verification step fails. |
| AC-01 | Conditional | Existing application/provider behavior and tests remain passing. | Full entry point from the candidate; existing TUnit suite plus added contract tests. |

<!-- section: completion-criteria -->
## Completion

All acceptance cases have candidate-bound evidence, including a real local Windows Full and Targeted run and a nonzero zero-match result. The GitHub three-platform matrix verifies the same script, records actual reports, and passes for the exact candidate. The documented invocation, version-1 result schema and evidence policy are extracted to the durable repository verification guide for subsequent Harness designers. Independent implementation review and owner-directed integration use a draft PR targeting `development`. Implementation begins only after the maintainer approves this reviewed design.

## Delivery evidence

The reviewed implementation candidate is `abb3819377ebdf8e73b97ce1faccf86b5dc2c740`. The initial test-only run compiled and failed all 21 new contract cases because the entry point did not exist. After implementation and review corrections, the Windows Full run passed 30 tests. The real Targeted selection passed one test; a zero-match selection returned native exit code 9. A temporary, deliberately failing TUnit assertion produced native exit code 2 and identified the failing test in its TRX before the temporary source was removed. The contradictory-result regression failed before its correction and passed afterward.

The [candidate CI run](https://github.com/TedToolkit/DevAgents/actions/runs/50600220712) passed Full (30/30) and Targeted (1/1) on Windows, Ubuntu, and macOS. All six JSON summaries and TRX reports were inspected and showed successful outcomes, exit code 0, and valid test evidence.

Independent implementation review of the bound candidate concluded Ready to merge, with all six acceptance cases covered and no blocking or important findings remaining. The maintainer retains the final PR approval and integration decision.
