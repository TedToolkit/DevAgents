# Development verification

Use acceptance tests to define the overall observable outcome of behavior changes and bug fixes. For each planned vertical slice, establish relevant failing unit or integration tests, implement the correction, and retain the passing evidence. Keep earlier slice tests green and run the overall acceptance checks on the integrated candidate. Behavior-preserving maintenance uses relevant characterization and regression checks. Review applies to the exact final candidate and its governing requirements.

## Verification entry point

Install PowerShell 7 and the .NET SDK selected by `global.json`. Windows x64 and Linux x64 are the maintained targets. [Issue #154](https://github.com/TedToolkit/DevAgents/issues/154) tracks restoring macOS maintenance, native CI and release packages. The macOS code and local packaging helpers remain available for that work.

```powershell
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1 -Mode Targeted -Filter '/*/*/AgentWorkflowTests/InvalidWorkspaceDoesNotDispatchCodexAsync'
pwsh -NoProfile -NonInteractive -File ./build/verify.ps1 -OutputDirectory artifacts/verification/candidate
```

The script resolves the repository root from its own location, including when called by absolute path from another directory.

| Parameter | Contract |
| --- | --- |
| `-Mode Full\|Targeted` | Full is the default. It restores and builds the solution in Release and runs the entire TUnit test project. Targeted restores and builds the test project and its references in Release and runs the selected tests. Both explicitly restore, build with `--no-restore`, and test with `--no-build`. |
| `-Filter` | Required and nonblank in Targeted mode; prohibited in Full mode. Passed unchanged as one TUnit treenode filter argument. A selection with zero executed tests fails. |
| `-MaximumParallelTests` | Limits concurrent TUnit tests. Defaults to clamping host CPU cores between four and eight to scale throughput while avoiding child-process oversubscription. |
| `-OutputDirectory` | A new or empty directory, either absolute or relative to the repository root. By default, each invocation allocates a unique ignored directory under `artifacts/verification/`. One invocation exclusively claims each directory. Use a fresh directory for retries. |

## Native desktop UI checks

See the [desktop responsiveness audit](responsiveness/README.md) for the cross-window checklist, timing boundaries, paired Release runs and remaining coverage gaps.

Use the usage popup as a worked example. Run this explicit test alone on an interactive Windows desktop. Avalonia's native and headless backends need separate processes.

```powershell
dotnet build tests/DevAgents.Tests/DevAgents.Tests.csproj -c Release
dotnet tests/DevAgents.Tests/bin/Release/net11.0/DevAgents.Tests.dll --treenode-filter '/*/*/DesktopUsagePopupProbe/MeasureUsagePopupAsync' --minimum-expected-tests 1
```

The [probe](../../tests/DevAgents.Tests/Desktop/DesktopUsagePopupProbe.cs) opens its own window with two simulated providers and five usage rows. Each run writes `samples.csv` and PNGs of the usage popup, three footer states and a three-icon assignment row under `TestResults/usage-*` beside the test assembly.

1. Reproduce the interaction through the real control. Wait for populated data. Start a monotonic timer immediately before invoking the button. Stop at the first render-thread draw inside the popup. This measures invoke-to-draw latency. Physical input and monitor presentation are outside that interval. An `Opened` event alone can fire before rendering.
2. Keep the first open separate from six reopens. Check that content appears and actually hides between samples. Take screenshots outside the timed loop. For comparisons, alternate baseline and candidate across at least three fresh processes each. Keep fixtures, build configuration, window size and display scale fixed. Report medians, ranges and the build identities with the raw samples.
3. Compare normal and selected images at native resolution. Find the bounding box of changed pixels. At 100% scale only the bottom three rows should change here. Compare the marker center `(minX + maxX + 1) / 2` with the midpoint of the outer ring edges measured using `TranslatePoint` in footer coordinates. For other scales, convert layout units to pixels first.
4. Preserve stable layout invariants such as centers, gaps and clipping in [headless tests](../../tests/DevAgents.Tests/Desktop/DesktopRuntimeSettingsTests.cs). Keep machine-dependent timings out of CI assertions.

## Verification evidence (schema version 1)

The script streams native diagnostics, preserves the first nonzero native exit code, and publishes `verification.json` atomically on orderly completion or failure. A successful test step requires a valid TRX with at least one executed and passed test and no reported failures, errors, timeouts, or aborted tests. The script returns a nonzero exit code for failed commands, failed launches, unusable test evidence, or failure to publish the summary.

| JSON field | Type and meaning |
| --- | --- |
| `schemaVersion` | Integer, currently `1`. |
| `mode` | String, `Full` or `Targeted`. |
| `filter` | String containing the supplied filter, or null for Full. |
| `status` | String, `passed` or `failed`. |
| `exitCode` | Integer, the script's process exit code. |
| `steps` | Ordered array of restore, build, and test step objects. |
| `reports` | Array of available native report descriptors. |

Each step contains `name` (`restore`, `build`, or `test`), `status` (`passed`, `failed`, or `notRun`), `exitCode` (actual native exit code or null if the step did not run or launch), and `command` (array containing the executable name and arguments). A step may include a `diagnostic` string for launch or evidence failures.

An available native report has `kind: "test-results"`, `format: "trx"`, `path: "tests.trx"` relative to the output directory, and Boolean `valid`. Validity describes the parseable TRX counter structure; the test step's status determines whether the test passed. An unusable report is retained with `valid: false`; an absent report has no entry. Invalid invocation arguments, unusable output paths, interrupted runs, and failed summary publication may leave no completed summary. A retained claim or partial file cannot serve as completed verification evidence.

For a Red TDD step, assess the native nonzero result and the identity of the expected failed assertion in the TRX. The script preserves that failure so the later Harness can make this determination from evidence.

GitHub Actions runs three complementary verification surfaces: the shared `TedToolkit/TedToolkit` build and test workflow (`run-build-project`, configured via the `solution` and `test-projects` workflow inputs), a `format` job verifying `dotnet format whitespace` and `dotnet format style` against `TedToolkit.Build.Sdk` rules, and the native `verify` matrix (`ubuntu-latest` and `windows-latest`, with macOS paused under [issue #154](https://github.com/TedToolkit/DevAgents/issues/154)) that executes Full and Targeted checks via `./build/verify.ps1`, uploads available evidence even on failure, and builds and smoke-tests its package after successful verification.

Feature branches run the complete workflow through their pull requests. Push-triggered runs are reserved for `development` and `main`; manual dispatch remains available. A newer pull-request revision replaces its superseded native verification jobs per platform, so obsolete changes do not occupy hosted runners.

The **Retry unscheduled native verification** workflow runs after a completed PR workflow when present on the default branch. For the current revision of an open same-repository PR, it can retry up to two additional attempts when every unsuccessful job is a native verification that was canceled after waiting at least 14 minutes without an assigned runner or executed steps. Retries use a run-specific concurrency group to avoid displacing a newer PR revision. A completed job that failed compilation, tests, or packaging requires the normal failure investigation. The retry workflow uses GitHub's run and job metadata and does not check out pull-request content.

## GitHub Releases

`development` is the default integration branch and `main` is the official release branch. Official releases are driven by SemVer (`X.Y.Z`) GitHub Milestones through `.github/workflows/release.yml` (`Release from Milestone`), without scheduled Nightly builds or shared `TedToolkit/TedToolkit` release-PR automation.

When a target Milestone (for example `v0.1.0`) is ready, dispatch `.github/workflows/release.yml` with the Milestone title and source branch (`development` by default, or `hotfix/vX.Y.Z` for an out-of-band patch). The workflow:

1. Validates the Milestone title as SemVer (`X.Y.Z`, with optional prerelease label such as `v0.2.0-rc.1`), checks that the Milestone exists and has no remaining open Issues (unless `allow_open_issues` is enabled), and checks for tag/release conflicts via `./build/resolve-release-version.ps1`.
2. Runs `./build/test-release-version.ps1`, `./build/test-hdiutil-retry.ps1`, `dotnet format` checks, and full verification and packaging across the maintained runners (`ubuntu-latest` and `windows-latest`; macOS targets are temporarily paused under [issue #154](https://github.com/TedToolkit/DevAgents/issues/154)).
3. Promotes the verified source commit into `main` via a merge commit (never squash), creates annotated tag `vX.Y.Z`, generates release notes grouped from the Milestone's closed Issues, publishes the GitHub Release (with `SHA256SUMS`), and closes the Milestone as the final step (so a failed build or upload never leaves a Milestone closed prematurely).

### How to trigger a release

- **Option 1 — GitHub Web UI**:
  1. Confirm all Issues in the target SemVer Milestone (for example `v0.1.0`) are closed.
  2. Open **Actions** → **Release from Milestone** → **Run workflow** (keep branch `development`).
  3. Enter `milestone` (e.g. `v0.1.0`), adjust optional inputs only if needed, and click **Run workflow**.
- **Option 2 — GitHub CLI**:

  ```powershell
  gh workflow run release.yml -R TedToolkit/DevAgents -f milestone=v0.1.0
  ```

| Input | Default | Purpose |
| --- | --- | --- |
| `milestone` | *(required)* | SemVer Milestone title (e.g. `v0.1.0` or `v0.2.0-rc.1`). |
| `source_ref` | `development` | Source branch to promote into `main` (`development` or `hotfix/vX.Y.Z`). |
| `allow_open_issues` | `false` | Allow releasing even if the Milestone still has open Issues. |
| `close_milestone` | `true` | Automatically close the Milestone after the GitHub Release is published. |

A GitHub Release is published only when all maintained verified assets are present, together with `LICENSE`, `SHA256SUMS`, and generated release notes:

- `DevAgents-windows-x64.exe`, `releases.win-x64.json`, and the Velopack `.nupkg`
- `DevAgents-linux-x64.tar.gz`

A failed release upload can be retried on the same revision using the same draft and tag. Publication checks the candidate's existing tag and release again and rejects conflicting revisions.

The Windows installer and Linux archive include the .NET runtime and application dependencies. Install Git, Codex and their authentication prerequisites separately. To inspect the embedded version, pass `--version` to the executable.

To build and verify a local package, select the identifier matching your native system (`win-x64` or `linux-x64`) and a new or empty output directory.

```powershell
pwsh -NoProfile -NonInteractive -File ./build/publish.ps1 -RuntimeIdentifier win-x64 -Version 0.1.0 -OutputDirectory artifacts/release/local
```

The script verifies the published application version and package contents. These packages use self-contained managed publishing. Native AOT qualification is covered separately below.

For desktop interaction changes, verify the affected Avalonia views and commands using actual controls.

## Native AOT release verification

The repository targets Native AOT readiness. Validate the Native AOT publish and the resulting executable for the supported release OS and architecture targets before claiming AOT support. Resolve trimming/AOT diagnostics in first-party code and verify the compatibility of runtime dependencies. Retain managed Full verification as regression evidence and record the Native AOT publish and executable smoke results independently.
