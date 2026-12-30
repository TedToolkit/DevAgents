# Debug desktop

Use Debug to develop DevAgents while the installed Release instance continues managing real projects. Debug runs the normal desktop and Task workflow against a disposable local workspace. **Chat and Task execution use the selected live AI runtime and consume real quota.** Only the automated checks below substitute agent replies.

## Start a preview

From the repository root, use the .NET SDK selected by `global.json`, Git and PowerShell 7. Launch each preview in its own terminal or start another Debug process from the IDE.

```powershell
$env:DEVAGENTS_DEBUG_TITLE = 'Notebook | Check Markdown export and local delivery'
dotnet run --project src/DevAgents -c Debug
```

The optional title belongs to the launch environment. Use a dedicated terminal or clear it with `Remove-Item Env:DEVAGENTS_DEBUG_TITLE` after exit. Keep personal test descriptions out of source files, launch profiles and localization resources. With no description the warning reads **Debug**.

In **Sample/Notebook**, select **Skip blank note titles** or **Trim note titles** and choose **Prepare only** to try Issue preparation without starting execution. The other sample Issues already have Tasks. Select both new Issues together. The active work popup shows one preparation for two Issues. Compare **Auto**, **One per Issue** and **Merge into one** across fresh sessions. Restart Debug for fresh sample data.

## What must stay the same

Keep the Release title, breadcrumbs, back and forward navigation, commands, filters, AI connection and usage indicators. Reuse the same application services for Chat, Issue preparation, Task execution, review and verification. Check UI changes against the shared views. Do not add a separate mock Chat or a second Task executor.

| Behavior | Debug desktop | Release desktop |
| --- | --- | --- |
| Launch | Multiple independent processes | One instance per user. A second launch activates the existing window. |
| Identification | Orange **D** on the app, window, header and tray icons. A left-aligned, non-dismissible warning with an alert icon sits below the header. | Production icons and the normal header. Ignores the test title. |
| Workspace | Fictional account, projects, Issues, Tasks and Reviews. Private Git repositories per process. | Registered workspaces and normal provider connections. |
| Task changes | Real local worktrees, edits, verification and commits. Delivery stays local. | Existing project policies, approvals and delivery settings. |
| Side effects | No provider publication, remote branch operations, outbound email or application updates. | Existing behavior. |

These rules apply to the desktop entry point. **CLI commands use real services in both configurations.** Keep the Delivery UI, packaging, approval and feedback flows independent of the Debug launcher.

## Data and write boundaries

- Edit [shared scenario files](../../samples/desktop/README.md) and the [starter checkout](../../samples/workspace/README.md) in the repository. Rebuild to pick up changes. Each process copies the template to new local repositories and seeds linked records through the normal validation and storage paths. Never write session changes back to the fixtures or use a real project as a fallback.
- Keep the sample workspace, worktrees, conversation history and Task state private to the process. Use **Exit** to end it. Closing the window can leave the process running in the tray. Debug preferences and logs persist under `DevAgents/Debug` in local application data. Files still held open or left by a crash can survive in the temporary directory.
- **A sample Task must never change GitHub or GitLab.** Do not push, create or delete remote branches, publish a PR or MR, post comments, assign Issues, submit reviews, merge or change provider records. The sample account has no real project credentials. The repositories start without a remote, Git transport is disabled and the desktop omits provider publishers. Adding an origin must not enable publication.
- AI calls can send prompts, attachments and relevant context to the runtime. Use fictional inputs and a workspace sandbox. Keep external tools with provider write access disconnected. DevAgents controls its own integrations and cannot enforce a network policy on arbitrary external tools. A sandbox startup failure must stop the check until the sandbox works.
- Repository maintenance has a separate authorization path. A maintainer can update a real DevAgents Issue or PR outside the sample workflow. A sample Task never inherits that authority.

## Test feedback with Debug alone

1. Start Debug directly. Open **Sample/Notebook → Tasks → Try Notebook delivery feedback → Delivery**. Select **Request changes** to open the inline editor. The menu offers **Approve and deliver**. The warning in a standalone Debug window has no feedback shortcut.
2. To test the return trip, choose **Run this build** in the overview. Keep the first window open. In the second Debug window, choose **← Delivery**. It should restore the first window and focus the original Task’s inline Delivery composer. A stale link must never fall back to a different Task.
3. Type a change such as “Change the prefix to Notes.” and select **Request changes** to submit it. To collect several notes first, press Enter or use the send arrow for each note. Saving a note uses no AI. Submitting changes runs a real local rework with the configured AI and may consume quota. The seeded first round has no live AI conversation to resume. Subsequent rounds use normal session handling.

The sample Task has a genuine local Git worktree and a pending approval. Its runnable example is a snapshot of the current Debug desktop. The revision in this example identifies the local Notebook commit. Changes made by its agent affect the sample PowerShell project, not the DevAgents application binaries. Use a real DevAgents Task to test a newly compiled application change.

## Try a Delivery candidate

For a DevAgents Task, enable manual approval and use the repository's full `build/verify.ps1` verifier. After the Release checks pass, a Task-provided `DEVAGENTS_DELIVERY_ARTIFACTS_DIR` triggers a framework-dependent Debug publish for the current platform. Ordinary verification and distribution builds do not request a trial. The clean checkout must still match the verified commit. The staged inventory covers the app host, runtime dependencies and shared samples. A failed publish leaves the verification result intact.

1. In the originating window, open **Delivery** and choose **Run this build**. Each click creates a separate verified copy. Check the warning for the platform, revision and Task title. Neither staging nor launching updates the installed app.
2. Use **← Delivery** in the trial warning to return, or choose **Request changes** in the originating window’s Delivery tab. Enter and save notes there. The Debug Chat stays in the sample workspace. Only **Request changes** starts rework. The return action never sends a message or approves a build.
3. Leave A running and start B after rework. A remains usable. An old approval, replaced bundle or restarted owner invalidates its return link. Open the latest candidate explicitly to provide feedback there. Direct Debug launches use the local Notebook scenario above.

The originating process retains the workspace, project, Task and approval mapping in memory. A same-user local pipe accepts only proof of the per-launch handle and returns a success flag. The child receives a display label and the handle, with no project paths, chat messages or approval commands. Run only trusted code. A separate process under the same OS account is not a security sandbox.

## Verify a change

1. Launch two Debug instances. Confirm that navigation, Task changes and Chat history are independent. Check the warning with and without a test title. Ensure the Release instance remains active.
2. In **Sample/Notebook → Tasks**, start **Export note titles as a Markdown list**. The Red stage writes assertions in `tests/Items.Tests.ps1`. The implementation changes `src/Items.ps1`. The existing `build/verify.ps1` runs the assertions. Confirm a behavioral failure first, a passing implementation, independent review and `DeliveredLocal`. Check that no provider URL was created. A fresh process must start with the original example.
3. Use the local regression checks below for repeatable coverage without spending AI quota. They cover both provider kinds using a local path. Never point the test at a hosted repository.

```powershell
dotnet build tests/DevAgents.Tests -c Debug
dotnet tests/DevAgents.Tests/bin/Debug/net11.0/DevAgents.Tests.dll --treenode-filter '/*/*/(DesktopBuildTests)|(DesktopSampleDataTests)|(DesktopSampleWorkflowTests)/*' --minimum-expected-tests 1
pwsh -NoProfile -File ./build/verify.ps1 -Mode Targeted -Filter '/*/*/(DesktopBuildTests)|(DesktopSampleDataTests)|(BrandAssetsTests)/*'
```

Release tests load the JSON independently. Keep sample types, seed data, Debug-only service overrides, local Git restrictions, warning controls and marked icons out of the Release application. Inspect a fresh Release publish directory when changing build inputs. Shared sample scenarios cover UI states and local execution. Keep separate tests for authentication, provider failures and real repository layouts.
