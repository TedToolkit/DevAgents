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

## Native desktop UI checks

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

GitHub Actions runs three complementary verification surfaces: the shared `TedToolkit/TedToolkit` build and test workflow (`run-build-project`, configured via the `solution` and `test-projects` workflow inputs), a `format` job verifying `dotnet format whitespace` and `dotnet format style` against `TedToolkit.Build.Sdk` rules, and the native `verify` matrix (`ubuntu-latest`, `windows-latest`, `macos-latest`, and `macos-15-intel`) that executes Full and Targeted smoke checks via `./build/verify.ps1`. Each target uploads its available evidence even when verification fails; failed required invocations fail the job. After verification succeeds on a runner, that runner builds, extracts and verifies its release archive.

Feature branches run the complete workflow through their pull requests. Push-triggered runs are reserved for `development`, `main`, and tags; manual dispatch remains available. A newer pull-request revision replaces its superseded native verification jobs per platform, so obsolete changes do not occupy hosted runners. Main release runs continue to queue through version allocation and publication.

The **Retry unscheduled native verification** workflow runs after a completed PR workflow when present on the default branch. For the current revision of an open same-repository PR, it can retry up to two additional attempts when every unsuccessful job is a native verification that was canceled after waiting at least 14 minutes without an assigned runner or executed steps. Retries use a run-specific concurrency group to avoid displacing a newer PR revision. A completed job that failed compilation, tests, or packaging requires the normal failure investigation. The retry workflow uses GitHub's run and job metadata and does not check out pull-request content.

## GitHub Releases

`development` is the integration branch and `main` is the release branch. After successful build, format, cross-platform verification and packaging on the current `development` revision, CI uses TedToolkit's shared `maintain-release-pr` action to open a draft **Release** pull request from `development` to `main` if one is needed. Review and merge that pull request to publish a release. Use a merge commit for promotion so `main` retains the promoted development history.

An administrator must establish `main` from the chosen initial integration baseline before enabling release CI and allow GitHub Actions to create pull requests in the repository's workflow permissions. Subsequent promotions reuse the same branch and shared action.

The workflow verifies the merged `main` revision again, then publishes and smoke-tests the application on each matching native runner. Official `main` releases follow TedToolkit's `yyyy.M.d.N` zero-based UTC daily version convention via `./build/resolve-release-version.ps1`: it reuses an existing non-prerelease release or draft for the current commit, and otherwise allocates the next daily version from existing non-prerelease tags and releases (published or draft) on the current UTC date. Pre-releases (such as `yyyy.M.d.N-nightly` from `development`) are ignored so they never collide with or displace official daily versions. The first official release of a UTC date uses `.0`, then increments the highest suffix, preserving historical gaps such as the legacy `2026.12.21.40` tag without rewriting public release history. All main packages use the same resolved version, and a retry reuses an existing release or draft for that commit (`-ExistingOnly` rechecks before publication). Main workflows queue from allocation through publication. Other CI jobs derive a provisional `.0` version from the checked-out commit's UTC date.

### Nightly pre-releases (`development`)

`.github/workflows/nightly.yml` runs on a daily schedule at `20:00 UTC` (`04:00 UTC+8`, plus manual `workflow_dispatch`) against the `development` branch. It verifies the full test suite across all four platform runners, resolves a daily prerelease version `yyyy.M.d.N-nightly` via `./build/resolve-release-version.ps1 -Nightly` (incrementing `N` past any existing tags or releases on that UTC date), and publishes all verified platform packages as a GitHub **Pre-release** (`--prerelease`). These builds are offered only to installations configured on `UpdateChannel.Prerelease` and are ignored by `build/resolve-release-version.ps1` for `main` releases.

A GitHub Release is published only when all of these verified assets are present, together with `LICENSE`, and generated release notes:

- `DevAgents-<version>-win-x64.exe` and `DevAgents-<version>-win-x64.zip`
- `DevAgents-<version>-linux-x64.tar.gz`
- `DevAgents-<version>-osx-arm64.tar.gz`
- `DevAgents-<version>-osx-x64.tar.gz`

A failed release upload can be retried using the same draft and version. If a workflow failed before creating its draft, re-run all jobs to resolve the current available version again, since another main workflow may have subsequently published the previously allocated number. Publication checks the candidate's existing release again and rejects a conflicting version or tag.

Each archive contains the self-contained application and both repository license files. The Windows ZIP contains `DevAgents.exe`, the Linux archive contains the executable `DevAgents`, and the macOS archives contain an ad-hoc signed `DevAgents.app`. Executables bundle the .NET runtime, application assemblies, and native runtime libraries into one file. Keep Git, Codex and their existing authentication prerequisites installed separately. To inspect the embedded version, pass `--version` to the executable. macOS Developer ID signing and notarization require separate signing credentials.

To build and verify a local package from the same entry point, select the identifier matching your native system (`win-x64`, `linux-x64`, `osx-arm64`, or `osx-x64`) and a new or empty output directory:

```powershell
pwsh -NoProfile -NonInteractive -File ./build/publish.ps1 -RuntimeIdentifier win-x64 -Version 0.1.0.0 -OutputDirectory artifacts/release/local
```

The script fails if publishing does not succeed, the output needs runtime sidecar files, the archive cannot be extracted, or the extracted executable cannot report the expected version. Windows also verifies the direct EXE, and macOS checks the extracted app bundle signature. The portable packages use self-contained managed publishing; Native AOT qualification is covered separately below.

For desktop interaction changes, verify the affected Avalonia views and commands using actual controls.

## Native AOT release verification

The repository targets Native AOT readiness. Validate the Native AOT publish and the resulting executable for the supported release OS and architecture targets before claiming AOT support. Resolve trimming/AOT diagnostics in first-party code and verify the compatibility of runtime dependencies. Retain managed Full verification as regression evidence and record the Native AOT publish and executable smoke results independently.
