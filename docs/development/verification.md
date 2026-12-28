# Development verification

Use acceptance tests to define the overall observable outcome of behavior changes and bug fixes. For each planned vertical slice, establish relevant failing unit or integration tests, implement the correction, and retain the passing evidence. Keep earlier slice tests green and run the overall acceptance checks on the integrated candidate. Behavior-preserving maintenance uses relevant characterization and regression checks. Review applies to the exact final candidate and its governing requirements.

## Verification entry point

Install PowerShell 7 and the .NET SDK selected by `global.json`. Use the same entry point on Windows, macOS, and Linux:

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

GitHub Actions runs three complementary verification surfaces: the shared `TedToolkit/TedToolkit` build and test workflow (`run-build-project`, configured via the `solution` and `test-projects` workflow inputs), a `format` job verifying `dotnet format whitespace` and `dotnet format style` against `TedToolkit.Build.Sdk` rules, and the native `verify` matrix (`ubuntu-latest`, `windows-latest`, `macos-latest`, and `macos-15-intel`) that executes Full and Targeted smoke checks via `./build/verify.ps1`. Each target uploads its available evidence even when verification fails; failed required invocations fail the job. After verification succeeds on a runner, that runner builds, extracts and verifies its release archive.

Feature branches run the complete workflow through their pull requests. Push-triggered runs are reserved for `development`, `main`, and tags; manual dispatch remains available. A newer pull-request revision replaces its superseded native verification jobs per platform, so obsolete changes do not occupy hosted runners. Main release runs continue to queue through version allocation and publication.

The **Retry unscheduled native verification** workflow runs after a completed PR workflow when present on the default branch. For the current revision of an open same-repository PR, it can retry up to two additional attempts when every unsuccessful job is a native verification that was canceled after waiting at least 14 minutes without an assigned runner or executed steps. Retries use a run-specific concurrency group to avoid displacing a newer PR revision. A completed job that failed compilation, tests, or packaging requires the normal failure investigation. The retry workflow uses GitHub's run and job metadata and does not check out pull-request content.

## GitHub Releases

`development` is the default integration branch and `main` is the official release branch. Official releases are driven by SemVer (`X.Y.Z`) GitHub Milestones through `.github/workflows/release.yml` (`Release from Milestone`), without scheduled Nightly builds or shared `TedToolkit/TedToolkit` release-PR automation.

When a target Milestone (for example `v0.1.0`) is ready, dispatch `.github/workflows/release.yml` with the Milestone title and source branch (`development` by default, or `hotfix/vX.Y.Z` for an out-of-band patch). The workflow:

1. Validates the Milestone title as SemVer (`X.Y.Z`, with optional prerelease label such as `v0.2.0-rc.1`), checks that the Milestone exists and has no remaining open Issues (unless `allow_open_issues` is enabled), and checks for tag/release conflicts via `./build/resolve-release-version.ps1`.
2. Runs `./build/test-release-version.ps1`, `./build/test-hdiutil-retry.ps1`, `dotnet format` checks, and full cross-platform verification and packaging across all four runners (`ubuntu-latest`, `windows-latest`, `macos-latest`, `macos-15-intel`).
3. Promotes the verified source commit into `main` via a merge commit (never squash), creates annotated tag `vX.Y.Z`, generates release notes grouped from the Milestone's closed Issues, publishes the GitHub Release (with `SHA256SUMS`), and closes the Milestone.

A GitHub Release is published only when all of these verified assets are present, together with `LICENSE`, `SHA256SUMS`, and generated release notes:

- `DevAgents-windows-x64.exe`, `releases.win-x64.json`, and the Velopack `.nupkg`
- `DevAgents-linux-x64.tar.gz`
- `DevAgents-macos-arm64.dmg`
- `DevAgents-macos-x64.dmg`

A failed release upload can be retried on the same revision using the same draft and tag. Publication checks the candidate's existing tag and release again and rejects conflicting revisions.

Each archive contains the self-contained application and both repository license files. The Windows ZIP contains `DevAgents.exe`, the Linux archive contains the executable `DevAgents`, and the macOS archives contain an ad-hoc signed `DevAgents.app`. Executables bundle the .NET runtime, application assemblies, and native runtime libraries into one file. Keep Git, Codex and their existing authentication prerequisites installed separately. To inspect the embedded version, pass `--version` to the executable. macOS Developer ID signing and notarization require separate signing credentials.

To build and verify a local package from the same entry point, select the identifier matching your native system (`win-x64`, `linux-x64`, `osx-arm64`, or `osx-x64`) and a new or empty output directory:

```powershell
pwsh -NoProfile -NonInteractive -File ./build/publish.ps1 -RuntimeIdentifier win-x64 -Version 0.1.0 -OutputDirectory artifacts/release/local
```

The script fails if publishing does not succeed, the output needs runtime sidecar files, the archive cannot be extracted, or the extracted executable cannot report the expected version. Windows also verifies the direct EXE, and macOS checks the extracted app bundle signature. The portable packages use self-contained managed publishing; Native AOT qualification is covered separately below.

For desktop interaction changes, verify the affected Avalonia views and commands using actual controls.

## Native AOT release verification

The repository targets Native AOT readiness. Validate the Native AOT publish and the resulting executable for the supported release OS and architecture targets before claiming AOT support. Resolve trimming/AOT diagnostics in first-party code and verify the compatibility of runtime dependencies. Retain managed Full verification as regression evidence and record the Native AOT publish and executable smoke results independently.
