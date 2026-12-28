// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionTests.Pause.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Agents.Planning;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed partial class TaskWorkflowExecutionTests
{
    private static readonly byte[] _binaryPayload = [0, 1, 255, 4, 128, 0,];

    [Test]
    public async Task MidStagePausePreservesMixedChangesAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);

        await run.PauseAsync().ConfigureAwait(false);

        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseWorksAfterClosingWorkspaceAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        await run.Workspace.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        await run.PauseAsync().ConfigureAwait(false);

        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseIgnoresUnwritablePatchPathAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        Directory.CreateDirectory(run.Patch);

        await run.PauseAsync().ConfigureAwait(false);

        await Assert.That(Directory.Exists(run.Patch)).IsTrue();
        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseBlocksResumeWithUnmergedEntriesAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        await CreateConflictAsync(run.Tree).ConfigureAwait(false);

        const string warning = "Resolve unmerged entries";
        await run.PauseAsync(warning).ConfigureAwait(false);
        await run.AssertResumeBlockedAsync(warning).ConfigureAwait(false);
        await AssertMixedChangesAsync(run.Tree).ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseBlocksResumeWhenGitStatusFailsAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        await run.BreakGitAsync().ConfigureAwait(false);

        await run.PauseAsync("Git status failed").ConfigureAwait(false);
        await run.AssertResumeBlockedAsync("Git status failed").ConfigureAwait(false);
        await run.RestoreGitAsync().ConfigureAwait(false);
        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseStillProtectsWorkAfterDefinitionEditAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        await run.BreakGitAsync().ConfigureAwait(false);
        await run.PauseAsync("Git status failed").ConfigureAwait(false);

        await run.EditDefinitionAsync().ConfigureAwait(false);

        await run.AssertResumeBlockedAsync("Git status failed").ConfigureAwait(false);
        await run.RestoreGitAsync().ConfigureAwait(false);
        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseRecoversUnsettledAttemptAfterStorageFailureAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);

        await run.PauseAsync(failStorage: true).ConfigureAwait(false);
        await Assert.That(run.Coordinator.LastError!).Contains("Check task storage");
        await Assert.That(run.Coordinator.LastError!).Contains(run.Tree);

        // A direct retry after storage recovers can still see a Running attempt.
        Directory.Delete(run.StatePath);
        await run.BreakGitAsync().ConfigureAwait(false);
        await run.AssertResumeBlockedAsync("Git status failed").ConfigureAwait(false);
        var recovered = await run.ReadInterruptedAttemptAsync().ConfigureAwait(false);
        await Assert.That(recovered.Summary!).Contains("pause");
        await Assert.That(recovered.Summary!).DoesNotContain("DevAgents stopped");
        await run.RestoreGitAsync().ConfigureAwait(false);
        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseProtectsSupersededRunningAttemptAfterStorageFailureAsync()
    {
        using var run = new PauseFixture();
        await run.StartWithMixedChangesAsync().ConfigureAwait(false);
        await run.PauseAsync(failStorage: true).ConfigureAwait(false);
        Directory.Delete(run.StatePath);
        var previous = (await run.ReadTaskAsync().ConfigureAwait(false)).WorkflowRevisions![^1];
        var running = previous.Slices[0].Stages[0].Attempts[^1];
        await Assert.That(running.State).IsEqualTo(TaskWorkflowAttemptState.Running);
        await Assert.That(running.AttemptId).IsNotNull();

        await run.BreakGitAsync().ConfigureAwait(false);
        await run.EditDefinitionAsync().ConfigureAwait(false);
        await run.AssertResumeBlockedAsync("Git status failed").ConfigureAwait(false);

        var revisions = (await run.ReadTaskAsync().ConfigureAwait(false)).WorkflowRevisions!;
        await Assert.That(revisions[^1].Revision).IsGreaterThan(previous.Revision);
        var original = revisions.Single(item => item.Revision == previous.Revision).Slices[0].Stages[0].Attempts[^1];
        await Assert.That(original.AttemptId).IsEqualTo(running.AttemptId);
        await Assert.That(original.State).IsEqualTo(TaskWorkflowAttemptState.Running);
        await run.RestoreGitAsync().ConfigureAwait(false);
        await run.AssertMixedWorkPreservedAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task MidStagePauseResumesWithoutPublishingDraftOrReadingLegacyPatchAsync()
    {
        using var run = new PauseFixture();
        await run.StartAsync().ConfigureAwait(false);
        await RunGitAsync(run.Tree, ["add", "docs/guide.md",]).ConfigureAwait(false);
        await File.WriteAllTextAsync(run.Patch, "legacy-only-copy").ConfigureAwait(false);
        await run.PauseAsync().ConfigureAwait(false);
        await Assert.That(await File.ReadAllTextAsync(run.Patch).ConfigureAwait(false)).IsEqualTo("legacy-only-copy");

        // The draft push failed offline. Neither retry may publish staged work before the writer resumes.
        var head = await RunGitAsync(run.Tree, ["rev-parse", "HEAD",]).ConfigureAwait(false);
        await RunGitAsync(run.Workspace.Root, ["init", "--bare", run.Origin,]).ConfigureAwait(false);
        await RunGitAsync(run.Tree, ["remote", "add", "origin", run.Origin,]).ConfigureAwait(false);
        await run.ResumeAsync().ConfigureAwait(false);
        await Assert.That(run.Coordinator.LastError).IsNull();
        await run.AssertResumedDraftAsync(2, head).ConfigureAwait(false);
        await run.ResumeAsync().ConfigureAwait(false);
        await run.AssertResumedDraftAsync(3, head).ConfigureAwait(false);

        await Assert.That(await File.ReadAllTextAsync(run.Patch).ConfigureAwait(false)).IsEqualTo("legacy-only-copy");
        await Assert.That(run.PlanCalls).IsEqualTo(1);
        var resumed = await run.ReadTaskAsync().ConfigureAwait(false);
        var verification = resumed.WorkflowRevisions![^1].Stages.Single(s => s.Kind == TaskWorkflowStageKind.Verification);
        await Assert.That(verification.Attempts[^1].State).IsEqualTo(TaskWorkflowAttemptState.Passed);
    }

    [Test]
    public async Task WorktreeStatusCountsEntriesAndDetectsOnlyUnmergedRecordsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await InitializeRealGitRepoAsync(fixture.Checkout).ConfigureAwait(false);
        var manager = new GitTaskWorktreeManager();
        const string branch = "task/inspect";
        var tree = await manager.EnsureWorktreeAsync(fixture.Checkout, 1, branch, "main", "HEAD", false, CancellationToken.None)
            .ConfigureAwait(false);

        var clean = await InspectAsync().ConfigureAwait(false);
        await Assert.That(clean.StatusEntryCount).IsEqualTo(0);
        await Assert.That(clean.HasConflicts).IsFalse();

        var blob = (await RunGitAsync(tree.WorktreePath, ["rev-parse", "HEAD:README.md",]).ConfigureAwait(false)).Trim();
        const int count = 1024;
        var paths = Enumerable.Range(0, count).Select(i => $"100644 {blob}\tu file {i}.md\n");
        await RunGitAsync(tree.WorktreePath, ["update-index", "--index-info",], string.Concat(paths)).ConfigureAwait(false);
        var staged = await InspectAsync().ConfigureAwait(false);
        await Assert.That(staged.StatusEntryCount).IsEqualTo(count);
        await Assert.That(staged.HasConflicts).IsFalse();

        await CreateConflictAsync(tree.WorktreePath).ConfigureAwait(false);
        var unmerged = await InspectAsync().ConfigureAwait(false);
        await Assert.That(unmerged.StatusEntryCount).IsEqualTo(count + 1);
        await Assert.That(unmerged.HasConflicts).IsTrue();

        Task<TaskWipSnapshot> InspectAsync()
        {
            return manager.InspectWipAsync(fixture.Checkout, branch, CancellationToken.None);
        }
    }

    private static async Task CreateConflictAsync(string tree)
    {
        var blob = (await RunGitAsync(tree, ["rev-parse", "HEAD:README.md",]).ConfigureAwait(false)).Trim();
        await RunGitAsync(tree, ["update-index", "--index-info",],
            $"0 {blob}\tREADME.md\n100644 {blob} 1\tREADME.md\n100644 {blob} 2\tREADME.md\n").ConfigureAwait(false);
    }

    private static async Task PrepareMixedChangesAsync(string tree)
    {
        await File.WriteAllTextAsync(Path.Combine(tree, "delete.md"), "remove me\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, "old.md"), "rename me\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, ".gitignore"), "credentials.local\n").ConfigureAwait(false);
        await RunGitAsync(tree, ["add", "old.md", "delete.md", ".gitignore",]).ConfigureAwait(false);
        await RunGitAsync(tree, ["commit", "-m", "test: seed tracked files",]).ConfigureAwait(false);

        await RunGitAsync(tree, ["mv", "old.md", "new.md",]).ConfigureAwait(false);
        File.Delete(Path.Combine(tree, "delete.md"));
        var readme = Path.Combine(tree, "README.md");
        await File.WriteAllTextAsync(readme, "staged\n").ConfigureAwait(false);
        await RunGitAsync(tree, ["add", "README.md",]).ConfigureAwait(false);
        await File.WriteAllTextAsync(readme, "unstaged\n").ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(tree, "image.bin"), _binaryPayload).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, "credentials.local"), "ignored secret").ConfigureAwait(false);
    }

    private static async Task AssertMixedChangesAsync(string tree)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(tree, "image.bin")).ConfigureAwait(false);
        await Assert.That(bytes.SequenceEqual(_binaryPayload)).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "README.md")).ConfigureAwait(false)).IsEqualTo("unstaged\n");
        await Assert.That(File.Exists(Path.Combine(tree, "delete.md"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(tree, "old.md"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "new.md")).ConfigureAwait(false)).IsEqualTo("rename me\n");
        var ignored = await File.ReadAllTextAsync(Path.Combine(tree, "credentials.local")).ConfigureAwait(false);
        await Assert.That(ignored).IsEqualTo("ignored secret");
    }

    private sealed class PauseFixture : IDisposable
    {
        private readonly RuntimeFixture _agent = new();

        private readonly RuntimeService _runtime;

        private readonly FileTaskRepository _store = new();

        private readonly TaskPreparationService _tasks;

        private readonly TaskCompletionSource<string> _enteredWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _allowWriteFinish = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly string _draft = "# Draft WIP\n" + new string('x', 20000) + "\nlast line\n";

        private Guid _projectStateId;

        private RepositoryIdentity _project = null!;

        private PreparedTask _created = null!;

        private string _pointer = "";

        private byte[] _originalIndex = [];

        private string? _resumedHead;

        private string? _remoteRefs;

        private string? _resumedPrompt;

        private string? _resumedDraft;

        public WorkspaceFixture Workspace { get; } = new() { SetupTreePaths = ["README.md",], };

        public TaskWorkflowExecutionCoordinator Coordinator { get; }

        public string Tree { get; private set; } = "";

        public int PlanCalls { get; private set; }

        public string Origin
        {
            get
            {
                return Path.Combine(Workspace.Root, "origin.git");
            }
        }

        public string Patch
        {
            get
            {
                return Path.Combine(Workspace.Checkout, ".devagents", "tasks", "runs", $"task-{_created.Id}-wip.patch");
            }
        }

        public string StatePath
        {
            get
            {
                return Path.Combine(Workspace.Checkout, ".devagents", "tasks", "state.json");
            }
        }

        private string GitFile
        {
            get
            {
                return Path.Combine(Tree, ".git");
            }
        }

        private string Index
        {
            get
            {
                return Path.Combine(_pointer["gitdir: ".Length..].Trim(), "index");
            }
        }

        public PauseFixture()
        {
            _agent.RunHook = (request, _) => Task.FromResult(Respond(request.Prompt));
            _agent.WriteRunHook = WriteAsync;
            _runtime = _agent.CreateService();
            var agents = _agent.CreateWorkflow(_runtime);
            Coordinator = new(
                Workspace.Service, _store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(),
                TimeProvider.System, deliveryPublisher: new FakeTaskDeliveryPublisher());
            _tasks = new(Workspace.Service, _store, agents, TimeProvider.System, null, null, null, null, Coordinator);
        }

        public void Dispose()
        {
            _allowWriteFinish.TrySetResult();
            Coordinator.Dispose();
            _runtime.Dispose();
            Workspace.Dispose();
        }

        public async Task StartAsync()
        {
            await InitializeRealGitRepoAsync(Workspace.Checkout).ConfigureAwait(false);
            _project = await Workspace.RegisterAsync().ConfigureAwait(false);
            _projectStateId = Workspace.Service.State.Projects.Single().Registration.ProjectStateId;
            _created = await CreateAndValidateManualDocTaskAsync(
                _tasks, Workspace.Root, _projectStateId, _project, TaskDeliveryMode.PullRequest).ConfigureAwait(false);
            await _tasks.ControlAsync(_project, _created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
            Tree = await _enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            _pointer = await File.ReadAllTextAsync(GitFile).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(Patch)!);
        }

        public async Task StartWithMixedChangesAsync()
        {
            await StartAsync().ConfigureAwait(false);
            await PrepareMixedChangesAsync(Tree).ConfigureAwait(false);
        }

        public async Task PauseAsync(string? warning = null, bool failStorage = false)
        {
            _originalIndex = await File.ReadAllBytesAsync(Index).ConfigureAwait(false);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var pause = _tasks.ControlInWorkspaceAsync(
                Workspace.Root, _projectStateId, _project, _created.Id, TaskControlAction.Pause, deadline.Token);
            try
            {
                await _stopping.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (failStorage)
                {
                    // The request is durable, but settlement cannot open the task store.
                    Directory.CreateDirectory(StatePath);
                }

                await Assert.That(pause.IsCompleted).IsFalse();
                await Assert.That(Coordinator.IsRunning(_projectStateId, _created.Id)).IsTrue();
            }
            finally
            {
                _allowWriteFinish.TrySetResult();
            }

            if (failStorage)
            {
                await Assert.That(() => pause).Throws<InvalidOperationException>();
            }
            else
            {
                await pause.ConfigureAwait(false);
                var paused = await ReadInterruptedAttemptAsync().ConfigureAwait(false);
                await Assert.That(paused.Summary!).Contains(Tree);
                if (warning is not null)
                {
                    await Assert.That(paused.Summary!).Contains(warning);
                }
            }

            await Coordinator.PauseAsync(_projectStateId, _created.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(Coordinator.IsRunning(_projectStateId, _created.Id)).IsFalse();
            await AssertWriterAndIndexUnchangedAsync().ConfigureAwait(false);
        }

        public Task BreakGitAsync()
        {
            File.SetAttributes(GitFile, FileAttributes.Normal);
            return File.WriteAllTextAsync(GitFile, "invalid gitfile");
        }

        public Task RestoreGitAsync()
        {
            return File.WriteAllTextAsync(GitFile, _pointer);
        }

        public async Task EditDefinitionAsync()
        {
            var current = _created.Current;
            await _tasks.EditDefinitionAsync(Workspace.Root, _projectStateId, _project, _created.Id, current.Revision,
                new TaskDefinitionEdit(current.Title, "Updated objective", "Updated documentation.",
                    ["docs/guide.md",], ["Keep concise",], current.AcceptanceCriteria, "Updated deliverable"),
                CancellationToken.None).ConfigureAwait(false);
            await _tasks.ValidateTaskAsync(Workspace.Root, _projectStateId, _project, _created.Id, CancellationToken.None)
                .ConfigureAwait(false);
        }

        public async Task ResumeAsync()
        {
            await _tasks.ControlAsync(_project, _created.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
            await Coordinator.WaitForIdleAsync(_projectStateId, _created.Id, CancellationToken.None).ConfigureAwait(false);
        }

        public async Task AssertResumeBlockedAsync(string warning)
        {
            await ResumeAsync().ConfigureAwait(false);
            await Assert.That(Coordinator.LastError!).Contains(warning);
            await AssertWriterAndIndexUnchangedAsync().ConfigureAwait(false);
        }

        public async Task AssertMixedWorkPreservedAsync()
        {
            await Assert.That(File.Exists(Patch)).IsFalse();
            await Assert.That(await RunGitAsync(Tree, ["show", ":README.md",]).ConfigureAwait(false)).IsEqualTo("staged\n");
            await AssertMixedChangesAsync(Tree).ConfigureAwait(false);
        }

        public async Task AssertResumedDraftAsync(int expectedCalls, string head)
        {
            await Assert.That(_agent.WriteRunCalls).IsEqualTo(expectedCalls);
            await Assert.That(_resumedHead).IsEqualTo(head);
            await Assert.That(_remoteRefs).IsEqualTo("");
            await Assert.That(_resumedDraft).IsEqualTo(_draft);
            await Assert.That(_resumedPrompt!).Contains("Resumed Interrupted Work Summary");
            await Assert.That(_resumedPrompt!).DoesNotContain("legacy-only-copy");
            await Assert.That(_resumedPrompt!).DoesNotContain("last line");
        }

        public async Task<PreparedTask> ReadTaskAsync()
        {
            return await _store.FindTaskAsync(_projectStateId, _project, Workspace.Checkout, _created.Id, CancellationToken.None)
                .ConfigureAwait(false) ?? throw new InvalidOperationException("Task missing after pause.");
        }

        public async Task<TaskWorkflowAttempt> ReadInterruptedAttemptAsync()
        {
            var stored = await ReadTaskAsync().ConfigureAwait(false);
            var attempt = stored.WorkflowRevisions![^1].Slices[0].Stages[0].Attempts[^1];
            await Assert.That(attempt.State).IsEqualTo(TaskWorkflowAttemptState.Interrupted);
            return attempt;
        }

        private async Task AssertWriterAndIndexUnchangedAsync()
        {
            await Assert.That(_agent.WriteRunCalls).IsEqualTo(1);
            var draft = await File.ReadAllTextAsync(Path.Combine(Tree, "docs", "guide.md")).ConfigureAwait(false);
            await Assert.That(draft).IsEqualTo(_draft);
            var currentIndex = await File.ReadAllBytesAsync(Index).ConfigureAwait(false);
            await Assert.That(currentIndex.SequenceEqual(_originalIndex)).IsTrue();
        }

        private AgentRunResult Respond(string prompt)
        {
            if (prompt.Contains("Task Completeness Validation", StringComparison.OrdinalIgnoreCase))
            {
                return CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}");
            }

            if (prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}");
            }

            PlanCalls++;
            var plan = new TaskWorkflowPlanPayload(
                "Documentation", "Doc plan", ["docs/guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author guide", "Write docs/guide.md", ["c1",], ["docs/guide.md",]),]);
            return CompletedResult(JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload));
        }

        private async Task<AgentRunResult> WriteAsync(AgentRunRequest request, CancellationToken cancellationToken)
        {
            var docPath = Path.Combine(request.WorkingDirectory, "docs", "guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(docPath)!);
            if (_agent.WriteRunCalls == 1)
            {
                await File.WriteAllTextAsync(docPath, _draft, cancellationToken).ConfigureAwait(false);
                _enteredWrite.TrySetResult(request.WorkingDirectory);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _stopping.TrySetResult();
                    await _allowWriteFinish.Task.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
                }
            }

            _resumedHead = await RunGitAsync(request.WorkingDirectory, ["rev-parse", "HEAD",]).ConfigureAwait(false);
            _remoteRefs = await RunGitAsync(Origin, ["for-each-ref",]).ConfigureAwait(false);
            _resumedPrompt = request.Prompt;
            _resumedDraft = await File.ReadAllTextAsync(docPath, cancellationToken).ConfigureAwait(false);
            if (_agent.WriteRunCalls == 2)
            {
                return CompletedResult("") with { Status = AgentRunStatus.Failed, Diagnostic = "Retry before checkpoint.", };
            }

            await File.WriteAllTextAsync(docPath, "# Final Guide\n\nSee [README](../README.md).\n", cancellationToken)
                .ConfigureAwait(false);
            return CompletedResult("Completed final guide.");
        }
    }
}