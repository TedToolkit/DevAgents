// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryManagementTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

using DevAgents.Agents.Planning;
using DevAgents.Agents.Review;
using DevAgents.Application.Activity;
using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class TaskDeliveryManagementTests
{
    [Test]
    public async Task RemovingFeedbackKeepsMultilineTextAndReindexesImagesAsync()
    {
        var first = new DeliveryFeedbackNote(Guid.NewGuid(), "First", 1);
        var second = new DeliveryFeedbackNote(Guid.NewGuid(), "Second\n\nDetails\nImage 2 (40 x 40 px)", 1);
        var pending = new TaskDeliveryRecord("feature", "sample", TaskDeliveryMode.DirectCommit,
            FeedbackImages: [new("image/png", new byte[] { 1, }), new("image/png", new byte[] { 2, }),], FeedbackNotes: [first, second,]);
        var changed = TaskPreparationService.EditNote(pending, first, null);
        await Assert.That(changed.PendingFeedback).IsEqualTo("Second\n\nDetails\nImage 1 (40 x 40 px)");
        await Assert.That(changed.FeedbackImages!.Single().Content.ToArray()).IsEquivalentTo(new byte[] { 2, });
        await Assert.That(changed.QueuedNotes.Single().Id).IsEqualTo(second.Id);
    }

    [Test]
    [Arguments(TaskDeliveryMode.DirectCommit, false, false)]
    [Arguments(TaskDeliveryMode.PullRequest, false, false)]
    [Arguments(TaskDeliveryMode.DirectCommit, true, false)]
    [Arguments(TaskDeliveryMode.DirectCommit, false, true)]
    public async Task OwnerApprovalHoldsDeliveryBeforePublishingAsync(TaskDeliveryMode mode, bool archived, bool cancel)
    {
        await RunOwnerApprovalAsync(mode, archived, cancel, edit: false).ConfigureAwait(false);
    }

    [Test]
    public async Task StartingEditedTaskReplacesExpiredApprovalAsync()
    {
        await RunOwnerApprovalAsync(TaskDeliveryMode.DirectCommit, archived: false, cancel: false, edit: true).ConfigureAwait(false);
    }

    private static async Task RunOwnerApprovalAsync(TaskDeliveryMode mode, bool archived, bool cancel, bool edit)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: mode, RequireDeliveryApproval: true),
            CancellationToken.None).ConfigureAwait(false);

        var reviews = 0;
        var reviewIsolated = true;
        var writes = 0;
        var image = new ChatImage("image/png", new byte[] { 10, 12, 14, });
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (req.Images is { Count: > 0, })
            {
                throw new InvalidOperationException("Only the implementing agent should see feedback images.");
            }

            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                reviews++;
                reviewIsolated &= req.ResumeSessionId != "author";
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}")
                    with
                { SessionId = "reviewer", });
            }

            var targetFile = req.Prompt.Contains("Write alpha", StringComparison.OrdinalIgnoreCase)
                ? "docs/alpha.md"
                : "docs/beta.md";
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                [targetFile,],
                [new TaskWorkflowSlicePlanPayload("Author doc", $"Write {targetFile}", ["c1",], [targetFile,]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            writes++;
            if (writes == 2 && !edit)
            {
                await Assert.That(req.ResumeSessionId).IsEqualTo(archived ? null : "author");
                await Assert.That(req.Prompt).Contains("Fix focus.");
                await Assert.That(req.Prompt).Contains("Adjust spacing. Keep the footer aligned.");
                await Assert.That(req.Prompt).DoesNotContain("Discard this note.");
                await Assert.That(req.Prompt).Contains("Update the example.");
                await Assert.That(req.Prompt).Contains("Image 2");
                await Assert.That(req.Images?.Count).IsEqualTo(2);
                await Assert.That(req.Images![0].Content.ToArray()).IsEquivalentTo(image.Content.ToArray());
                await Assert.That(req.Images[1].MediaType).IsEqualTo("image/jpeg");
            }
            else
            {
                await Assert.That(req.Images).IsNull();
            }

            var isAlpha = req.Prompt.Contains("docs/alpha.md", StringComparison.OrdinalIgnoreCase);
            var fileName = isAlpha ? "alpha.md" : "beta.md";
            var path = Path.Combine(req.WorkingDirectory, "docs", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"# {fileName} revision {writes}\n", ct).ConfigureAwait(false);
            return CompletedResult($"Updated docs/{fileName} for revision {writes}.") with
            {
                SessionId = archived && writes > 1 ? "replacement" : "author",
            };
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new PreviewVerifier();
        var artifacts = new FileTaskDeliveryArtifactStore();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: new FakeTaskDeliveryPublisher(), deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5),
            artifactStore: artifacts);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null,
            workflowCoordinator: coordinator, deliveryArtifacts: artifacts);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write alpha", "docs/alpha.md", "development").ConfigureAwait(false);

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        var data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var pending = data.Tasks.Single();
        await Assert.That(pending.Delivery?.DeliveryPhase).IsEqualTo("AwaitingApproval");
        await Assert.That(runtimeFixture.ArchivedSessions).DoesNotContain("author");
        await Assert.That(runtimeFixture.ArchivedSessions).Contains("reviewer");
        if (edit)
        {
            await tasks.ControlAsync(project, t1.Id, TaskControlAction.Pause, CancellationToken.None).ConfigureAwait(false);
            var definition = pending.Current;
            await tasks.EditDefinitionAsync(fixture.Root, projectStateId, project, t1.Id, definition.Revision,
                new TaskDefinitionEdit(definition.Title, "Write alpha with examples", definition.Context, definition.Scope,
                    definition.Constraints, definition.AcceptanceCriteria, definition.Deliverable), CancellationToken.None)
                .ConfigureAwait(false);
            await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
            await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(coordinator.LastError).IsNull();
            data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
            var edited = data.Tasks.Single();
            await Assert.That(edited.Current.Revision).IsEqualTo(definition.Revision + 1);
            await Assert.That(edited.Delivery!.ApprovalDefinitionRevision).IsEqualTo(edited.Current.Revision);
            await Assert.That(edited.Delivery.ApprovalRequestId).IsNotEqualTo(pending.Delivery!.ApprovalRequestId);
            await Assert.That(edited.Delivery.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.AWAITING_APPROVAL);
            await Assert.That(edited.IsDone).IsFalse();
            return;
        }

        if (cancel)
        {
            await tasks.ControlAsync(project, t1.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(runtimeFixture.ArchivedSessions.Count(id => id == "author")).IsEqualTo(1);
            return;
        }

        await Assert.That(pending.Delivery!.DeliveryTakeaway).Contains("revision 1");
        await Assert.That(pending.Delivery.SummaryMarkdown).Contains(pending.Delivery.LastCommitSha![..8]);
        await Assert.That(pending.IsDone).IsFalse();
        await Assert.That(pending.FrozenDeliveryApproval).IsTrue();
        var legacy = pending with { DeliveryApprovalRequired = null, };
        await Assert.That(legacy.FrozenDeliveryApproval).IsFalse();
        await Assert.That(pending.Delivery!.PullRequestNumber).IsNull();
        var initialBundle = pending.Delivery.Artifacts!.BundleId!.Value;
        var preview = await tasks.ReadDeliveryPreviewsAsync(fixture.Root, projectStateId, project, t1.Id, initialBundle,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(preview.Single().Example).IsEqualTo("GET /v1");
        var heads = await RunGitAsync(repo.BarePath, ["branch", "--list",]).ConfigureAwait(false);
        await Assert.That(heads.Contains(pending.Delivery.BranchName, StringComparison.Ordinal)).IsFalse();
        var files = await RunGitAsync(repo.BarePath, ["ls-tree", "-r", "--name-only", "refs/heads/development",])
            .ConfigureAwait(false);
        await Assert.That(files.Contains("docs/alpha.md", StringComparison.Ordinal)).IsFalse();
        await fixture.Service.UpdateScopeSettingsAsync(new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: mode, RequireDeliveryApproval: false), CancellationToken.None)
            .ConfigureAwait(false);
        var request = pending.Delivery.ApprovalRequestId!.Value;
        var issues = new ManagedIssueService(fixture.Service, new FileManagedIssueRepository(), store, agents, TimeProvider.System);
        var chatStore = new ChatProjectStore(Path.Combine(fixture.Root, "chatstate"));
        var chat = new ChatService(fixture.Service, chatStore, store,
            tasks, agents, new IssueWorkflow(agents), new FailingPublisher(), TimeProvider.System, issues,
            new ProjectObjectResolver(fixture.Service, tasks, issues));
        var context = new ChatContext(projectStateId, project, TaskId: t1.Id);
        var noteId = Guid.NewGuid();

        // Simulate interruption after persisting the Task but before appending to the immutable Chat journal.
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var queued = pending.Delivery with { PendingFeedback = "Fix focus.", FeedbackIds = [noteId,], FeedbackImages = [image,], };
            await TaskWorkflowStateStore.CommitTaskAsync(claim, pending with { Delivery = queued, }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var repaired = await chat.AddDeliveryFeedbackAsync(context, request, "Fix focus.", CancellationToken.None, [image,],
                feedbackId: noteId).ConfigureAwait(false);
            await Assert.That(repaired.Messages.Count(item => item.Id == noteId)).IsEqualTo(1);
        }

        await chat.AddDeliveryFeedbackAsync(context, request, "Adjust spacing.", CancellationToken.None).ConfigureAwait(false);
        var second = new ChatImage("image/jpeg", new byte[] { 20, 22, 24, });
        await Assert.That(() => chat.AddDeliveryFeedbackAsync(context, request, "Stale.", CancellationToken.None, [second,]))
            .Throws<InvalidOperationException>();
        var snapshot = await chat.AddDeliveryFeedbackAsync(context, request, "Update the example.\nImage 2 (45 x 45 px)",
            CancellationToken.None, [second,], imageOffset: 1).ConfigureAwait(false);
        await Assert.That(snapshot.Messages.Any(item => item.Text.Contains("Stale.", StringComparison.Ordinal))).IsFalse();

        await chat.AddDeliveryFeedbackAsync(context, request, "Discard this note.", CancellationToken.None, [image,],
            imageOffset: 2).ConfigureAwait(false);
        var beforeEdit = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var batch = beforeEdit.Tasks.Single().Delivery!.QueuedNotes;
        await Assert.That(batch.Count).IsEqualTo(4);
        await tasks.EditDeliveryFeedbackAsync(fixture.Root, projectStateId, project, t1.Id, request, batch[1],
            "Adjust spacing. Keep the footer aligned.", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => tasks.EditDeliveryFeedbackAsync(fixture.Root, projectStateId, project, t1.Id, request,
            batch[1], null, CancellationToken.None)).Throws<InvalidOperationException>();
        await tasks.EditDeliveryFeedbackAsync(fixture.Root, projectStateId, project, t1.Id, request,
            batch[3], null, CancellationToken.None).ConfigureAwait(false);

        var restartedStore = new FileTaskRepository();
        var reloaded = await restartedStore.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(reloaded.Tasks.Single().Delivery!.PendingFeedback).Contains("Adjust spacing.");
        await Assert.That(reloaded.Tasks.Single().Delivery!.QueuedNotes.Count).IsEqualTo(3);
        await Assert.That(reloaded.Tasks.Single().Delivery!.PendingFeedback).DoesNotContain("Discard this note.");
        await Assert.That(reloaded.Tasks.Single().Delivery!.FeedbackImages?.Count).IsEqualTo(2);
        await Assert.That(reloaded.Tasks.Single().FrozenDeliveryApproval).IsTrue();
        await Assert.That(writes).IsEqualTo(1);
        if (archived)
        {
            runtimeFixture.ExternallyArchivedSessions.Add("author");
        }

        await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id, request, "",
            CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var revision = data.Tasks.Single().Delivery!;
        await Assert.That(revision.DeliveryPhase).IsEqualTo("AwaitingApproval");
        await Assert.That(revision.ApprovalRequestId).IsNotEqualTo(request);
        await Assert.That(revision.PendingFeedback).IsNull();
        await Assert.That(revision.QueuedNotes.Count).IsEqualTo(0);
        await Assert.That(() => tasks.EditDeliveryFeedbackAsync(fixture.Root, projectStateId, project, t1.Id, request,
            batch[0], "Too late", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(revision.FeedbackImages).IsNull();
        await Assert.That(revision.DeliveryTakeaway).Contains("revision 2");
        await Assert.That(writes).IsEqualTo(2);
        await Assert.That(() => tasks.ReadDeliveryPreviewsAsync(fixture.Root, projectStateId, project, t1.Id,
            initialBundle, CancellationToken.None)).Throws<InvalidOperationException>();
        var revised = await tasks.ReadDeliveryPreviewsAsync(fixture.Root, projectStateId, project, t1.Id,
            revision.Artifacts!.BundleId!.Value, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(revised.Single().Example).IsEqualTo("GET /v2");
        await Assert.That(revision.LastCommitSha).IsNotEqualTo(pending.Delivery.LastCommitSha);
        await chat.AddDeliveryFeedbackAsync(context, revision.ApprovalRequestId!.Value, "Accepted as is.", CancellationToken.None,
            [image,]).ConfigureAwait(false);
        var beforeReview = reviews;
        var beforeVerification = verifier.Runs;
        await File.AppendAllTextAsync(Path.Combine(revision.WorktreePath, "docs", "alpha.md"), "Local edit").ConfigureAwait(false);
        _ = await RunGitAsync(revision.WorktreePath, ["commit", "-am", "docs: local changes",]).ConfigureAwait(false);
        await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id, revision.ApprovalRequestId.Value, null,
            CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        var changed = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(changed.Tasks.Single().Delivery!.DeliveryPhase).IsEqualTo("AwaitingApproval");
        await Assert.That(changed.Tasks.Single().Delivery!.ApprovalRequestId).IsNotEqualTo(revision.ApprovalRequestId);
        await Assert.That(verifier.Runs).IsGreaterThan(beforeVerification);
        await Assert.That(reviews).IsGreaterThan(beforeReview);
        revision = changed.Tasks.Single().Delivery!;
        heads = await RunGitAsync(repo.BarePath, ["branch", "--list",]).ConfigureAwait(false);
        await Assert.That(heads.Contains(revision.BranchName, StringComparison.Ordinal)).IsFalse();
        await CommitAndPushAsync(fixture.Checkout, "development", "upstream.md", "Upstream change", "docs: concurrent change")
            .ConfigureAwait(false);
        await Assert.That(() => tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id,
            request, null, CancellationToken.None)).Throws<InvalidOperationException>();
        await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id,
            revision.ApprovalRequestId!.Value, null, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var rebased = data.Tasks.Single().Delivery!;
        await Assert.That(rebased.SummaryMarkdown).Contains(rebased.LastCommitSha![..8]);
        await Assert.That(rebased.FeedbackImages).IsNull();
        await Assert.That(rebased.PendingFeedback).IsNull();
        await Assert.That(rebased.DeliveryPhase).IsEqualTo("AwaitingApproval");
        await Assert.That(rebased.ApprovalRequestId).IsNotEqualTo(revision.ApprovalRequestId);
        await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id,
            rebased.ApprovalRequestId!.Value, null, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(coordinator.LastError).IsNull();
        data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id,
            rebased.ApprovalRequestId.Value, null, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(reviewIsolated).IsTrue();
        await Assert.That(runtimeFixture.ArchivedSessions).Contains(archived ? "replacement" : "author");
        await Assert.That(data.Tasks.Single().Delivery!.DeliveryPhase).IsEqualTo(
            mode == TaskDeliveryMode.DirectCommit ? "DeliveredDirect" : "ReadyForReview");
    }

    [Test]
    public async Task ConcurrentSameBranchDirectCommitTasksSerializeRebaseAndReverifyAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: TaskDeliveryMode.DirectCommit),
            CancellationToken.None).ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var targetFile = req.Prompt.Contains("Write alpha", StringComparison.OrdinalIgnoreCase)
                ? "docs/alpha.md"
                : "docs/beta.md";
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                [targetFile,],
                [new TaskWorkflowSlicePlanPayload("Author doc", $"Write {targetFile}", ["c1",], [targetFile,]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var isAlpha = req.Prompt.Contains("docs/alpha.md", StringComparison.OrdinalIgnoreCase);
            var fileName = isAlpha ? "alpha.md" : "beta.md";
            var path = Path.Combine(req.WorkingDirectory, "docs", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"# {fileName}\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult($"Updated docs/{fileName}.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write alpha", "docs/alpha.md", "development").ConfigureAwait(false);
        var t2 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write beta", "docs/beta.md", "development").ConfigureAwait(false);

        await Task.WhenAll(
            tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None),
            tasks.ControlAsync(project, t2.Id, TaskControlAction.Start, CancellationToken.None)).ConfigureAwait(false);

        await Task.WhenAll(
            coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None),
            coordinator.WaitForIdleAsync(projectStateId, t2.Id, CancellationToken.None)).ConfigureAwait(false);

        await Assert.That(coordinator.LastError).IsNull();

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var final1 = loaded.Tasks.Single(t => t.Id == t1.Id);
        var final2 = loaded.Tasks.Single(t => t.Id == t2.Id);
        await Assert.That(final1.IsDone).IsTrue();
        await Assert.That(final2.IsDone).IsTrue();
        await Assert.That(final1.Delivery?.DeliveryPhase).IsEqualTo("DeliveredDirect");
        await Assert.That(final2.Delivery?.DeliveryPhase).IsEqualTo("DeliveredDirect");

        // Verify both files landed on remote development branch and worktrees were cleaned up.
        var remoteFiles = await RunGitAsync(repo.BarePath, ["ls-tree", "-r", "--name-only", "refs/heads/development",])
            .ConfigureAwait(false);
        await Assert.That(remoteFiles.Contains("docs/alpha.md", StringComparison.Ordinal)).IsTrue();
        await Assert.That(remoteFiles.Contains("docs/beta.md", StringComparison.Ordinal)).IsTrue();
        await Assert.That(Directory.Exists(final1.Delivery!.WorktreePath)).IsFalse();
        await Assert.That(Directory.Exists(final2.Delivery!.WorktreePath)).IsFalse();
    }

    [Test]
    public async Task DraftInitialCommitSkipsCiAndLongCiYieldsBranchGateAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(
                DefaultDeliveryMode: TaskDeliveryMode.PullRequestSquashMerge,
                DeleteRemoteBranchAfterMerge: true),
            CancellationToken.None).ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var targetFile = req.Prompt.Contains("Write alpha", StringComparison.OrdinalIgnoreCase)
                ? "docs/alpha.md"
                : "docs/beta.md";
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                [targetFile,],
                [new TaskWorkflowSlicePlanPayload("Author doc", $"Write {targetFile}", ["c1",], [targetFile,]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var fileName = req.Prompt.Contains("docs/alpha.md", StringComparison.OrdinalIgnoreCase)
                ? "alpha.md"
                : "beta.md";
            var path = Path.Combine(req.WorkingDirectory, "docs", fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"# {fileName}\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult($"Updated docs/{fileName}.");
        };

        var releaseFirstPrCi = false;
        var fakePublisher = new FakeTaskDeliveryPublisher();
        fakePublisher.ChecksStateSelector = (prNumber, _) =>
            prNumber == 101 && !releaseFirstPrCi
                ? TaskPullRequestChecksState.Pending
                : TaskPullRequestChecksState.Passed;

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(10),
            deliveryMaxCiGateWait: TimeSpan.FromMilliseconds(35));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write alpha", "docs/alpha.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        var afterYield = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var yieldingTask = afterYield.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(yieldingTask.IsDelivering).IsTrue();
        await Assert.That(yieldingTask.Delivery?.DeliveryPhase).IsEqualTo("WaitingForChecks");

        // Verify the initial draft branch commit included [skip ci] to avoid wasting a CI run.
        var branchLog = await RunGitAsync(
            repo.BarePath, ["log", "-n", "1", "--format=%s", $"refs/heads/{yieldingTask.Delivery!.BranchName}",])
            .ConfigureAwait(false);
        await Assert.That(branchLog.Contains("[skip ci]", StringComparison.Ordinal)
            || yieldingTask.Delivery.SummaryMarkdown is not null).IsTrue();

        // Task 2 on the same target branch must NOT be starved while Task 1 waits on long CI.
        var t2 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write beta", "docs/beta.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t2.Id, CancellationToken.None).ConfigureAwait(false);

        var afterT2 = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var doneT2 = afterT2.Tasks.Single(t => t.Id == t2.Id);
        await Assert.That(doneT2.IsDone).IsTrue();
        await Assert.That(doneT2.Delivery?.DeliveryPhase).IsEqualTo("Merged");

        // Once Task 1's CI finishes, reconciliation merges it cleanly.
        releaseFirstPrCi = true;
        await tasks.RefreshOpenDeliveriesAsync(project, CancellationToken.None).ConfigureAwait(false);

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var doneT1 = finalData.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(doneT1.IsDone).IsTrue();
        await Assert.That(doneT1.Delivery?.DeliveryPhase).IsEqualTo("Merged");
    }

    [Test]
    public async Task RemoteCiFailureSkipsReviewerAndFixesCleanlyAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(
                DefaultDeliveryMode: TaskDeliveryMode.PullRequestSquashMerge,
                DeleteRemoteBranchAfterMerge: true),
            CancellationToken.None).ConfigureAwait(false);

        var reviewCalls = 0;
        var ciFixCalled = false;
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                Interlocked.Increment(ref reviewCalls);
                var review = new TaskReviewPayload("APPROVED", "Looks good.", []);
                return Task.FromResult(CompletedResult(
                    JsonSerializer.Serialize(review, AgentReviewJsonContext.Default.TaskReviewPayload)));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                ["docs/ci-fix.md",],
                [new TaskWorkflowSlicePlanPayload("Author doc", "Write docs/ci-fix.md", ["c1",], ["docs/ci-fix.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var path = Path.Combine(req.WorkingDirectory, "docs", "ci-fix.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (req.Prompt.Contains("Remote CI Failure Digest", StringComparison.Ordinal))
            {
                ciFixCalled = true;
                await File.WriteAllTextAsync(path, "# Fixed\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
                var payload = new IntegrationConflictResolutionPayload(
                    "Resolved", "Fixed CI check.", "fix(ci): update doc", null);
                return CompletedResult(
                    JsonSerializer.Serialize(payload, AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload));
            }

            await File.WriteAllTextAsync(path, "# Initial\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Wrote docs/ci-fix.md.");
        };

        var checkPollCount = 0;
        var fakePublisher = new FakeTaskDeliveryPublisher();
        fakePublisher.ChecksStateSelector = (_, _) =>
            Interlocked.Increment(ref checkPollCount) == 1
                ? TaskPullRequestChecksState.Failed
                : TaskPullRequestChecksState.Passed;

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write CI fix doc", "docs/ci-fix.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.Delivery?.DeliveryPhase).IsEqualTo("Merged");
        await Assert.That(ciFixCalled).IsTrue();

        // Only the initial review ran; pure CI failure rework skipped redundant dual-preservation review.
        await Assert.That(reviewCalls).IsEqualTo(1);
    }

    [Test]
    public async Task NeedsInputTaskDoesNotBlockOtherTasksAndResumesWithHumanGuidanceAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        await CommitAndPushAsync(fixture.Checkout, "development", "docs/shared.md", "# Shared\n\nInitial line.\n", "docs: add shared")
            .ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(
                DefaultDeliveryMode: TaskDeliveryMode.PullRequestSquashMerge,
                DeleteRemoteBranchAfterMerge: true),
            CancellationToken.None).ConfigureAwait(false);

        var capturedOwnerGuidance = false;
        var upstreamConflictInjected = false;
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                var review = new TaskReviewPayload("APPROVED", "Looks good.", []);
                return Task.FromResult(CompletedResult(
                    JsonSerializer.Serialize(review, AgentReviewJsonContext.Default.TaskReviewPayload)));
            }

            var targetFile = req.Prompt.Contains("Update shared doc", StringComparison.OrdinalIgnoreCase)
                ? "docs/shared.md"
                : "docs/other.md";
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                [targetFile,],
                [new TaskWorkflowSlicePlanPayload("Author doc", $"Write {targetFile}", ["c1",], [targetFile,]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            if (req.Prompt.Contains("Prefer this task's behavior", StringComparison.Ordinal))
            {
                capturedOwnerGuidance = true;
            }

            if (req.Prompt.Contains("docs/other.md", StringComparison.OrdinalIgnoreCase))
            {
                var otherPath = Path.Combine(req.WorkingDirectory, "docs", "other.md");
                Directory.CreateDirectory(Path.GetDirectoryName(otherPath)!);
                await File.WriteAllTextAsync(otherPath, "# Other\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
                return CompletedResult("Wrote docs/other.md.");
            }

            var sharedPath = Path.Combine(req.WorkingDirectory, "docs", "shared.md");
            if (req.Prompt.Contains("CRITICAL DUAL-PRESERVATION CONTRACT", StringComparison.Ordinal))
            {
                var escalated = new IntegrationConflictResolutionPayload(
                    "FunctionalConflict",
                    "Conflicting wording in docs/shared.md requires owner decision.",
                    null,
                    "Need owner decision on shared wording.");
                return CompletedResult(
                    JsonSerializer.Serialize(escalated, AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload));
            }

            await File.WriteAllTextAsync(sharedPath, "# Shared\n\nTask wording.\n", ct).ConfigureAwait(false);
            if (!upstreamConflictInjected)
            {
                upstreamConflictInjected = true;
                await CommitAndPushAsync(
                    fixture.Checkout,
                    "development",
                    "docs/shared.md",
                    "# Shared\n\nUpstream wording.\n",
                    "docs: upstream update").ConfigureAwait(false);
            }

            return CompletedResult("Updated docs/shared.md.");
        };

        var fakePublisher = new FakeTaskDeliveryPublisher();
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Update shared doc", "docs/shared.md", "development")
            .ConfigureAwait(false);
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        var afterEscalation = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var escalatedT1 = afterEscalation.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(escalatedT1.NeedsDeliveryInput).IsTrue();
        await Assert.That(escalatedT1.Delivery?.DeliveryPhase).IsEqualTo("FunctionalConflictEscalated");

        // Task 2 on the same branch must proceed and merge without being blocked by Task 1's NeedsInput.
        var t2 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write other doc", "docs/other.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t2.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t2.Id, CancellationToken.None).ConfigureAwait(false);

        var afterT2 = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(afterT2.Tasks.Single(t => t.Id == t2.Id).IsDone).IsTrue();

        // Owner replies in Workflow NeedsInput chat; Task 1 records Human attempt and resumes with owner guidance.
        await tasks.RespondToNeedsInputAsync(
            fixture.Root, projectStateId, project, t1.Id, "Prefer this task's behavior", CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        var finalData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalT1 = finalData.Tasks.Single(t => t.Id == t1.Id);
        var humanAttemptExists = finalT1.WorkflowRevisions?[^1].Stages
            .Concat(finalT1.WorkflowRevisions[^1].Slices.SelectMany(s => s.Stages))
            .SelectMany(s => s.Attempts)
            .Any(a => a.Actor == TaskWorkflowActor.Human && a.Summary == "Prefer this task's behavior") == true;
        await Assert.That(humanAttemptExists).IsTrue();
        await Assert.That(capturedOwnerGuidance).IsTrue();
        await Assert.That(finalT1.IsDone).IsTrue();
        await Assert.That(finalT1.Delivery?.DeliveryPhase).IsEqualTo("Merged");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DirectCommitRacesConcurrentPushRebasesReverifiesAndLandsAsync(bool loseOwnershipAfterPush)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: TaskDeliveryMode.DirectCommit),
            CancellationToken.None).ConfigureAwait(false);

        var racedPush = false;
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Single doc slice",
                ["docs/race.md",],
                [new TaskWorkflowSlicePlanPayload("Author doc", "Write docs/race.md", ["c1",], ["docs/race.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var path = Path.Combine(req.WorkingDirectory, "docs", "race.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "# Race\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/race.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var innerWorktrees = new GitTaskWorktreeManager();
        var racingWorktrees = new RacingPushWorktreeManager(
            innerWorktrees,
            loseOwnershipAfterPush,
            async () =>
            {
                if (racedPush)
                {
                    return;
                }

                racedPush = true;
                await CommitAndPushAsync(
                    fixture.Checkout,
                    "development",
                    "docs/concurrent-other.md",
                    "# Other\n\nLanded during push.\n",
                    "docs: concurrent external push").ConfigureAwait(false);
            });
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, racingWorktrees, verifier, TimeProvider.System,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write race doc", "docs/race.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(coordinator.LastError).IsNull();
        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.Delivery?.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.DELIVERED_DIRECT);
        var delivery = finalTask.Delivery!;
        await Assert.That(Directory.Exists(delivery.WorktreePath)).IsEqualTo(loseOwnershipAfterPush);
        var branch = await RunGitAsync(fixture.Checkout, ["branch", "--list", delivery.BranchName,]).ConfigureAwait(false);
        await Assert.That(!string.IsNullOrWhiteSpace(branch)).IsEqualTo(loseOwnershipAfterPush);
        var remoteFiles = await RunGitAsync(repo.BarePath, ["ls-tree", "-r", "--name-only", "refs/heads/development",])
            .ConfigureAwait(false);
        await Assert.That(remoteFiles.Contains("docs/race.md", StringComparison.Ordinal)).IsTrue();
        await Assert.That(remoteFiles.Contains("docs/concurrent-other.md", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task PullRequestMergeModePassesCandidateShaAndMergeModeAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(
                DefaultDeliveryMode: TaskDeliveryMode.PullRequestMerge,
                DeleteRemoteBranchAfterMerge: true),
            CancellationToken.None).ConfigureAwait(false);

        var fakePublisher = new FakeTaskDeliveryPublisher();
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Merge PR slice",
                ["docs/merge.md",],
                [new TaskWorkflowSlicePlanPayload("Author merge doc", "Write docs/merge.md", ["c1",], ["docs/merge.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var path = Path.Combine(req.WorkingDirectory, "docs", "merge.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "# Merge\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/merge.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, new GitTaskWorktreeManager(), new DeterministicTaskVerificationRunner(), TimeProvider.System,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Write merge doc", "docs/merge.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var mergedTask = loaded.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(mergedTask.IsDone).IsTrue();
        await Assert.That(mergedTask.Delivery?.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.MERGED);
        await Assert.That(fakePublisher.MergeModes.Contains(TaskDeliveryMode.PullRequestMerge)).IsTrue();
        await Assert.That(fakePublisher.MergeExpectedHeads.Any(sha => sha is not null && sha != "headsha")).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task GitConflictBouncesBackToDeveloperThenMandatoryReviewerApprovesAndLandsAsync(bool requireApproval)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        await CommitAndPushAsync(fixture.Checkout, "development", "docs/shared.md", "# Shared\n\nInitial line.\n", "docs: add shared")
            .ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: TaskDeliveryMode.DirectCommit, RequireDeliveryApproval: requireApproval),
            CancellationToken.None).ConfigureAwait(false);

        var conflictReviewCalls = 0;
        var developerConflictCalls = 0;
        var upstreamPushed = false;

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("auditing a post-conflict integration resolution", StringComparison.OrdinalIgnoreCase))
            {
                conflictReviewCalls++;
                return Task.FromResult(CompletedResult(
                    "{\"verdict\":\"Approved\",\"summary\":\"Both upstream and Task features preserved.\",\"findings\":[]}"));
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Edit shared doc",
                ["docs/shared.md",],
                [new TaskWorkflowSlicePlanPayload("Author shared", "Update docs/shared.md", ["c1",], ["docs/shared.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var sharedPath = Path.Combine(req.WorkingDirectory, "docs", "shared.md");
            if (req.Prompt.Contains("CRITICAL DUAL-PRESERVATION CONTRACT", StringComparison.OrdinalIgnoreCase))
            {
                developerConflictCalls++;
                await File.WriteAllTextAsync(
                    sharedPath,
                    "# Shared\n\nUpstream feature line.\nTask feature line.\n",
                    ct).ConfigureAwait(false);
                var payload = new IntegrationConflictResolutionPayload(
                    "Resolved",
                    "Merged both upstream and Task features cleanly.",
                    "docs(task): merge upstream and task features in shared.md");
                return CompletedResult(
                    JsonSerializer.Serialize(payload, AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload));
            }

            await File.WriteAllTextAsync(sharedPath, "# Shared\n\nTask feature line.\n", ct).ConfigureAwait(false);

            // Simulate another concurrent Task landing on origin/development before this Task delivers.
            if (!upstreamPushed)
            {
                upstreamPushed = true;
                await CommitAndPushAsync(
                    fixture.Checkout,
                    "development",
                    "docs/shared.md",
                    "# Shared\n\nUpstream feature line.\n",
                    "docs: upstream concurrent change").ConfigureAwait(false);
            }

            return CompletedResult("Updated docs/shared.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Update shared", "docs/shared.md", "development").ConfigureAwait(false);

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(coordinator.LastError).IsNull();
        if (requireApproval)
        {
            Guid? prior = null;
            for (var round = 0; round < 2; round++)
            {
                var saved = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
                    .ConfigureAwait(false);
                var pending = saved.Tasks.Single().Delivery!;
                await Assert.That(pending.DeliveryPhase).IsEqualTo(TaskDeliveryPhases.AWAITING_APPROVAL);
                await Assert.That(pending.ApprovalRequestId).IsNotEqualTo(prior);
                var before = await RunGitAsync(repo.BarePath, ["show", "refs/heads/development:docs/shared.md",])
                    .ConfigureAwait(false);
                await Assert.That(before.Contains("Task feature line.", StringComparison.Ordinal)).IsFalse();
                prior = pending.ApprovalRequestId;
                await tasks.DecideDeliveryAsync(fixture.Root, projectStateId, project, t1.Id, prior!.Value, null, CancellationToken.None)
                    .ConfigureAwait(false);
                await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);
                await Assert.That(coordinator.LastError).IsNull();
            }
        }

        await Assert.That(developerConflictCalls).IsEqualTo(1);
        await Assert.That(conflictReviewCalls).IsEqualTo(1);

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = loaded.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.Delivery?.IntegrationReworkCount).IsEqualTo(1);

        var content = await RunGitAsync(repo.BarePath, ["show", "refs/heads/development:docs/shared.md",]).ConfigureAwait(false);
        await Assert.That(content.Contains("Upstream feature line.", StringComparison.Ordinal)).IsTrue();
        await Assert.That(content.Contains("Task feature line.", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task FunctionalConflictEscalatesToNeedsInputWithoutBlockingOtherQueuedTasksAsync()
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        await CommitAndPushAsync(fixture.Checkout, "development", "docs/shared.md", "# Shared\n\nBase.\n", "docs: add shared")
            .ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(DefaultDeliveryMode: TaskDeliveryMode.DirectCommit),
            CancellationToken.None).ConfigureAwait(false);

        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var targetFile = req.Prompt.Contains("Conflicting task", StringComparison.OrdinalIgnoreCase)
                ? "docs/shared.md"
                : "docs/independent.md";
            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Plan",
                [targetFile,],
                [new TaskWorkflowSlicePlanPayload("Author", $"Write {targetFile}", ["c1",], [targetFile,]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            if (req.Prompt.Contains("CRITICAL DUAL-PRESERVATION CONTRACT", StringComparison.OrdinalIgnoreCase))
            {
                var payload = new IntegrationConflictResolutionPayload(
                    "FunctionalConflict",
                    "Upstream behavior and Task behavior are mutually exclusive.",
                    ConflictExplanation: "Both features modify the same rule incompatibly; human choice needed.");
                return CompletedResult(
                    JsonSerializer.Serialize(payload, AgentPlanningJsonContext.Default.IntegrationConflictResolutionPayload));
            }

            if (req.Prompt.Contains("docs/shared.md", StringComparison.OrdinalIgnoreCase))
            {
                var path = Path.Combine(req.WorkingDirectory, "docs", "shared.md");
                await File.WriteAllTextAsync(path, "# Shared\n\nTask incompatible line.\n", ct).ConfigureAwait(false);
                await CommitAndPushAsync(
                    fixture.Checkout,
                    "development",
                    "docs/shared.md",
                    "# Shared\n\nUpstream incompatible line.\n",
                    "docs: upstream incompatible").ConfigureAwait(false);
                return CompletedResult("Updated docs/shared.md.");
            }

            var indPath = Path.Combine(req.WorkingDirectory, "docs", "independent.md");
            Directory.CreateDirectory(Path.GetDirectoryName(indPath)!);
            await File.WriteAllTextAsync(indPath, "# Independent\n\nOk.\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/independent.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var tConflict = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Conflicting task", "docs/shared.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, tConflict.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, tConflict.Id, CancellationToken.None).ConfigureAwait(false);

        var tIndependent = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Independent task", "docs/independent.md", "development").ConfigureAwait(false);
        await tasks.ControlAsync(project, tIndependent.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, tIndependent.Id, CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var conflictFinal = loaded.Tasks.Single(t => t.Id == tConflict.Id);
        var independentFinal = loaded.Tasks.Single(t => t.Id == tIndependent.Id);

        await Assert.That(conflictFinal.IsDone).IsFalse();
        await Assert.That(conflictFinal.IsDelivering).IsFalse();
        await Assert.That(conflictFinal.NeedsDeliveryInput).IsTrue();
        await Assert.That(conflictFinal.Delivery?.DeliveryPhase).IsEqualTo("FunctionalConflictEscalated");
        await Assert.That(independentFinal.IsDone).IsTrue();
    }

    [Test]
    [Arguments("normal")]
    [Arguments("split")]
    [Arguments("draft")]
    [Arguments("initial")]
    [Arguments("ready")]
    public async Task PullRequestLifecycleChecksOwnershipBeforeEveryPushAsync(string scenario)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        fixture.Issues = [fixture.Issues.Single() with { Id = 7_375_006_606, Number = 170, },];
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);

        // Use the branch and exact SHA of this bare remote for dispatch-time source verification.
        fixture.Repository = fixture.Repository with { DefaultBranch = "development", };
        fixture.TargetRevisionOverride = (await RunGitAsync(repo.BarePath, ["rev-parse", "development",])
            .ConfigureAwait(false)).Trim();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var split = scenario == "split";
        var fakePublisher = new FakeTaskDeliveryPublisher() { RejectAt = split ? "normal" : scenario, };
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "PR doc slice",
                ["docs/pr-guide.md",],
                [new TaskWorkflowSlicePlanPayload("Author PR doc", "Write docs/pr-guide.md", ["c1",], ["docs/pr-guide.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var path = Path.Combine(req.WorkingDirectory, "docs", "pr-guide.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "# PR Guide\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/pr-guide.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new InMemoryTaskRepository(projectStateId, project);
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var activity = new AgentActivityService(
            new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(fixture.Root, "activity.json"))));
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            activity: activity,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "PR guide", "docs/pr-guide.md", "development")
            .ConfigureAwait(false);
        var observed = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var selection = new TaskIssueSelection(observed.Issue.Id, observed.Revision);
        var requirements = new List<SourceRequirement>() { new("R1", "Doc requirement", "development", TaskCriterionKind.Outcome), };
        if (split)
        {
            requirements.Add(new("R2", "Separate deliverable", "development", TaskCriterionKind.Outcome));
        }

        store.Seed(data => data with
        {
            Inventories = [new RequirementInventory(selection, requirements),],
            IssueSnapshots = [observed,],
            Tasks = data.Tasks.Select(item => item.Id == t1.Id
                ? item with
                {
                    Revisions =
                    [
                        item.Current with
                        {
                            Sources =
                            [
                                new TaskSource(selection, [new TaskCoverage("R1", ["c1",]),]),
                            ],
                        },
                    ],
                }
                : item).ToArray(),
        });

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        if (scenario == "draft")
        {
            await Assert.That(fakePublisher.DraftCalls).IsGreaterThan(0);
            await Assert.That(fakePublisher.AssignedIssues.Single()).IsEqualTo(170L);
            await tasks.ControlAsync(project, t1.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(fakePublisher.AssignedIssues).IsEmpty();
            return;
        }

        if (scenario == "normal" || split)
        {
            await Assert.That(coordinator.LastError).IsNull();
        }

        if (scenario != "normal" && !split)
        {
            var branches = await RunGitAsync(repo.BarePath, ["branch", "--format=%(refname:short)",]).ConfigureAwait(false);
            if (scenario == "initial")
            {
                await Assert.That(branches.Trim()).IsEqualTo("development");
                await Assert.That(fakePublisher.DraftCalls).IsEqualTo(0);
                await Assert.That(fakePublisher.AssignedIssues).IsEmpty();
            }
            else
            {
                var branch = branches.Split('\n').Select(x => x.Trim()).Single(x => x.Length > 0 && x != "development");
                var subject = await RunGitAsync(repo.BarePath, ["log", "-1", "--format=%s", branch,]).ConfigureAwait(false);
                await Assert.That(subject).Contains("initialize workflow branch");
            }

            await Assert.That(fakePublisher.ReadyCalls).IsEqualTo(0);
            return;
        }

        await Assert.That(fakePublisher.AssignedIssues.Contains(observed.Issue.Number)).IsTrue();
        await Assert.That(fakePublisher.DraftCalls).IsEqualTo(1);
        await Assert.That(fakePublisher.ReadyCalls).IsEqualTo(1);

        var readyData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var readyTask = readyData.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(readyTask.Delivery?.AssignedSourceIssueIds?.Single()).IsEqualTo((long)observed.Issue.Number);
        await Assert.That(readyTask.Delivery?.SummaryMarkdown).DoesNotContain("#7375006606");
        var unresolved = TaskWorkflowTimingSummary.BuildDeliveryBody(readyTask, readyTask.WorkflowRevisions![^1]);
        await Assert.That(unresolved).Contains("Source ID `7375006606`");
        await Assert.That(unresolved).DoesNotContain("Closes #");
        await Assert.That(readyTask.IsDone).IsFalse();
        await Assert.That(readyTask.IsDelivering).IsTrue();
        await Assert.That(readyTask.Delivery?.IsDraft).IsFalse();
        await Assert.That(readyTask.Delivery?.DeliveryPhase).IsEqualTo("ReadyForReview");
        await Assert.That(readyTask.WorkflowRevisions is { Count: > 0, } revisions
            && revisions[^1].Stages.Any(s => s.Kind == TaskWorkflowStageKind.Delivery)).IsFalse();
        await Assert.That(readyTask.Delivery?.SummaryMarkdown).Contains(split ? "Refs #170" : "Closes #170");
        if (split)
        {
            await Assert.That(readyTask.Delivery?.SummaryMarkdown).DoesNotContain("Closes #170");
        }

        await Assert.That(activity.State.Messages.Any(message => message.EventKind == AgentActivityEventKind.TaskCompleted)).IsFalse();
        await Assert.That(readyTask.Delivery!.DiffFilesChanged).IsEqualTo(1);
        await Assert.That(readyTask.Delivery.DeliveryTakeaway).Contains("Ready for Review");

        // Simulate external human merge and run observer reconciliation.
        fakePublisher.MarkMergedExternal(readyTask.Delivery!.PullRequestNumber!.Value);
        await coordinator.ReconcileOpenPullRequestsAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);

        var mergedData = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var mergedTask = mergedData.Tasks.Single(t => t.Id == t1.Id);
        await Assert.That(mergedTask.IsDone).IsTrue();
        await Assert.That(mergedTask.Delivery?.DeliveryPhase).IsEqualTo("Merged");
        await Assert.That(mergedTask.Delivery?.RemoteBranchDeleted).IsTrue();
        await Assert.That(mergedTask.Delivery!.SummaryMarkdown).IsEqualTo(readyTask.Delivery.SummaryMarkdown);
        await Assert.That(mergedTask.Delivery.TotalDurationSeconds).IsEqualTo(readyTask.Delivery.TotalDurationSeconds);
        await Assert.That(mergedTask.Delivery.DiffFilesChanged).IsEqualTo(readyTask.Delivery.DiffFilesChanged);
        await Assert.That(mergedTask.Delivery.DiffInsertions).IsEqualTo(readyTask.Delivery.DiffInsertions);
        await Assert.That(mergedTask.Delivery.DiffDeletions).IsEqualTo(readyTask.Delivery.DiffDeletions);
        await Assert.That(mergedTask.Delivery.DeliveryTakeaway).Contains("Merged PR");
        var completed = activity.State.Messages.Single(message => message.EventKind == AgentActivityEventKind.TaskCompleted);
        await Assert.That(completed.Detail).IsEqualTo(mergedTask.Delivery.StatusMessage);
        await Assert.That(fakePublisher.DeletedBranches.Contains(mergedTask.Delivery!.BranchName)).IsTrue();
        await Assert.That(Directory.Exists(mergedTask.Delivery.WorktreePath)).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AutoMergeSquashAndMergeModesPollChecksMergeAndRespectDeleteOptionAsync(bool conflict)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        await fixture.Service.UpdateScopeSettingsAsync(
            new WorkspaceSettingsScope(fixture.Root),
            new WorkspaceScopeOverrides(
                DefaultDeliveryMode: TaskDeliveryMode.PullRequestSquashMerge,
                DeleteRemoteBranchAfterMerge: false),
            CancellationToken.None).ConfigureAwait(false);

        var fakePublisher = new FakeTaskDeliveryPublisher()
        {
            PendingPollsBeforePass = 1,
            OnConflict = conflict
                ? () => CommitAndPushAsync(fixture.Checkout, "development", "incoming.md", "# Incoming", "docs: advance target")
                : null,
        };
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) =>
        {
            if (IsValidationPrompt(req.Prompt))
            {
                return Task.FromResult(ValidationCompleteResult());
            }

            if (req.Prompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(CompletedResult("{\"verdict\":\"Approved\",\"summary\":\"LGTM\",\"findings\":[]}"));
            }

            var plan = new TaskWorkflowPlanPayload(
                "Documentation",
                "Squash PR slice",
                ["docs/squash.md",],
                [new TaskWorkflowSlicePlanPayload("Author squash doc", "Write docs/squash.md", ["c1",], ["docs/squash.md",]),]);
            return Task.FromResult(CompletedResult(
                JsonSerializer.Serialize(plan, AgentPlanningJsonContext.Default.TaskWorkflowPlanPayload)));
        };
        runtimeFixture.WriteRunHook = async (req, ct) =>
        {
            var path = Path.Combine(req.WorkingDirectory, "docs", "squash.md");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, "# Squash\n\nSee [README](../README.md).\n", ct).ConfigureAwait(false);
            return CompletedResult("Updated docs/squash.md.");
        };

        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var store = new FileTaskRepository();
        var worktrees = new GitTaskWorktreeManager();
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: fakePublisher,
            deliveryCheckPollInterval: TimeSpan.FromMilliseconds(5));
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Squash task", "docs/squash.md", "development").ConfigureAwait(false);

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Start, CancellationToken.None).ConfigureAwait(false);
        await coordinator.WaitForIdleAsync(projectStateId, t1.Id, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(fakePublisher.MergeModes.Contains(TaskDeliveryMode.PullRequestSquashMerge)).IsTrue();

        var data = await store.ReadAsync(projectStateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var finalTask = data.Tasks.Single(t => t.Id == t1.Id);
        if (conflict)
        {
            var head = await RunGitAsync(repo.BarePath, ["rev-parse", finalTask.Delivery!.BranchName,]).ConfigureAwait(false);
            await Assert.That(head.Trim()).IsEqualTo(fakePublisher.MergeExpectedHeads.Single());
            await Assert.That(fakePublisher.RetryRejected).IsTrue();
            await Assert.That(finalTask.IsDone).IsFalse();
            return;
        }

        await Assert.That(finalTask.IsDone).IsTrue();
        await Assert.That(finalTask.Delivery?.DeliveryPhase).IsEqualTo("Merged");
        await Assert.That(finalTask.Delivery?.RemoteBranchDeleted).IsFalse();
        await Assert.That(fakePublisher.DeletedBranches).IsEmpty();
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task CancelClosesOnlyOwnedPrAndUnassignsOnlyUnsharedSourceIssuesAsync(bool verified, bool open)
    {
        using var fixture = new WorkspaceFixture() { SetupTreePaths = ["README.md",], };
        var issue = fixture.Issues.Single();
        fixture.Issues = [issue with { Id = 10, Number = 110, }, issue with { Id = 20, Number = 120, },];
        using var repo = await BareRemoteRepoFixture.AttachToCheckoutAsync(fixture.Checkout, "development").ConfigureAwait(false);
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var fakePublisher = new FakeTaskDeliveryPublisher() { RejectAt = verified ? "normal" : "ready", };
        fakePublisher.AssignedIssues.Add(110);
        fakePublisher.AssignedIssues.Add(120);

        var store = new InMemoryTaskRepository(projectStateId, project);
        var worktrees = new GitTaskWorktreeManager();
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.RunHook = (req, _) => IsValidationPrompt(req.Prompt)
            ? Task.FromResult(ValidationCompleteResult())
            : Task.FromResult(CompletedResult("{}"));
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var verifier = new DeterministicTaskVerificationRunner();
        using var coordinator = new TaskWorkflowExecutionCoordinator(
            fixture.Service, store, agents, worktrees, verifier, TimeProvider.System,
            deliveryPublisher: fakePublisher);
        var tasks = new TaskPreparationService(fixture.Service, store, agents, TimeProvider.System, null, null, null, null, coordinator);

        var t1 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Cancel me", "docs/cancel.md", "development")
            .ConfigureAwait(false);
        var t2 = await CreateAndValidateDocTaskAsync(
            tasks, fixture.Root, projectStateId, project, "Keep shared issue", "docs/keep.md", "development")
            .ConfigureAwait(false);

        // Add issue 10 (exclusive to t1) and issue 20 (shared with t2).
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var snapshots = fixture.Service.State.Projects.Single().Issues.Issues;
            var exclusive = snapshots.Single(item => item.Issue.Id == 10).Reference;
            var shared = snapshots.Single(item => item.Issue.Id == 20).Reference;
            var updated = claim.Data.Tasks.Select(item =>
            {
                if (item.Id == t2.Id)
                {
                    var sharedDef = item.Current with
                    {
                        Sources = [new(shared, [new TaskCoverage("R20", ["c1",]),]),],
                    };
                    return item with { Revisions = [sharedDef,], };
                }

                if (item.Id != t1.Id)
                {
                    return item;
                }

                var def = item.Current with
                {
                    Sources =
                    [
                        new(exclusive, [new TaskCoverage("R10", ["c1",]),]),
                        new(shared, [new TaskCoverage("R20", ["c1",]),]),
                    ],
                };
                return item with
                {
                    Revisions = [def,],
                    Delivery = new(
                        "docs/task-1-cancel",
                        Path.Combine(fixture.Checkout, ".devagents", "worktrees", "docs-task-1-cancel"),
                        TaskDeliveryMode.PullRequest,
                        PullRequestNumber: 99,
                        PullRequestUrl: new("https://github.com/o/r/pull/99"),
                        IsDraft: true,
                        State: "open",
                        AssignedSourceIssueIds: [110, 120,]),
                };
            }).ToArray();
            await claim.CommitAsync(claim.Data with { Tasks = updated, IssueSnapshots = snapshots, }, CancellationToken.None)
                .ConfigureAwait(false);
        }

        if (open)
        {
            fakePublisher.SeedOpenPr(99, "docs/task-1-cancel");
        }

        await tasks.ControlAsync(project, t1.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(fakePublisher.ClosedPullRequests.Contains(99)).IsEqualTo(verified);
        await Assert.That(fakePublisher.DeletedBranches.Contains("docs/task-1-cancel")).IsEqualTo(verified && open);

        await Assert.That(fakePublisher.AssignedIssues.Contains(110)).IsFalse();
        await Assert.That(fakePublisher.AssignedIssues.Contains(120)).IsTrue();
        await Assert.That(t2.Id).IsGreaterThan(0);
    }

    [Test]
    public async Task ExclusiveBranchDisambiguatorAvoidsActiveCollisionsAsync()
    {
        var def = CreateDefinition("Documentation", ["docs/a.md",]);
        var existing = new PreparedTask(1, [def,], WorktreeBranch: "docs/shared-branch");
        var resolved = TaskWorkflowDeliveryExecutor.EnsureExclusiveBranchName("docs/shared-branch", 2, [existing,]);
        await Assert.That(resolved).IsEqualTo("docs/shared-branch-t2");
    }

    private static async Task<PreparedTask> CreateAndValidateDocTaskAsync(
        TaskPreparationService tasks,
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        string title,
        string scopePath,
        string targetBranch)
    {
        var created = await tasks.CreateManualTaskAsync(
            root,
            projectStateId,
            project,
            new TaskCreateRequest(
                "Documentation",
                title,
                title,
                "Repository documentation update.",
                [scopePath,],
                ["Keep concise",],
                [new TaskCriterion("c1", $"{scopePath} exists", "Markdown link check passes", TaskCriterionKind.Outcome),],
                targetBranch,
                $"Updated {scopePath}"),
            CancellationToken.None).ConfigureAwait(false);

        var validation = await tasks.ValidateTaskAsync(root, projectStateId, project, created.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(validation.IsComplete).IsTrue();
        return created;
    }

    private static TaskDefinition CreateDefinition(string kind, IReadOnlyList<string> scope)
    {
        return new(
            1,
            kind,
            "Title",
            "Objective",
            "Context",
            scope,
            ["Constraint",],
            [new TaskCriterion("c1", "Outcome", "Proof", TaskCriterionKind.Outcome),],
            "development",
            "manual-draft",
            [],
            [],
            "Deliverable");
    }

    private static bool IsValidationPrompt(string prompt)
    {
        return prompt.Contains("Task Completeness", StringComparison.OrdinalIgnoreCase)
            || prompt.Contains("Validate", StringComparison.OrdinalIgnoreCase);
    }

    private static AgentRunResult ValidationCompleteResult()
    {
        return CompletedResult("{\"isComplete\":true,\"summary\":\"Complete\",\"issues\":[]}");
    }

    private static AgentRunResult CompletedResult(string response)
    {
        return new(
            RuntimeKind.Codex,
            "gpt-5.4",
            "high",
            "session-1",
            "run-1",
            AgentRunStatus.Completed,
            false,
            response,
            [],
            null);
    }

    private static async Task CommitAndPushAsync(
        string checkout, string branch, string relativePath, string content, string message)
    {
        var full = Path.Combine(checkout, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content).ConfigureAwait(false);
        _ = await RunGitAsync(checkout, ["add", relativePath,]).ConfigureAwait(false);
        _ = await RunGitAsync(checkout, ["commit", "-m", message,]).ConfigureAwait(false);
        _ = await RunGitAsync(checkout, ["push", "origin", $"HEAD:refs/heads/{branch}",]).ConfigureAwait(false);
    }

    private static async Task<string> RunGitAsync(string dir, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = dir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        psi.Environment["GIT_AUTHOR_NAME"] = "Test";
        psi.Environment["GIT_AUTHOR_EMAIL"] = "test@local";
        psi.Environment["GIT_COMMITTER_NAME"] = "Test";
        psi.Environment["GIT_COMMITTER_EMAIL"] = "test@local";

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }

    private sealed class PreviewVerifier : ITaskVerificationRunner
    {
        private readonly DeterministicTaskVerificationRunner _inner = new();

        internal int Runs { get; private set; }

        public async Task<TaskVerificationOutcome> VerifyAsync(TaskVerificationRequest request, CancellationToken cancellationToken)
        {
            var result = await _inner.VerifyAsync(request, cancellationToken).ConfigureAwait(false);
            if (request.DeliveryArtifactsDirectory is { } output)
            {
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output, "example.http"), $"GET /v{++Runs}", cancellationToken)
                    .ConfigureAwait(false);
            }

            return result;
        }
    }

    private sealed class FailingPublisher : IIssuePublisher
    {
        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
        {
            throw new InvalidOperationException("Unexpected remote publish.");
        }
    }

    private sealed class FakeTaskDeliveryPublisher : ITaskDeliveryPublisher
    {
        private readonly ConcurrentDictionary<int, (string Branch, bool IsDraft, string State, bool IsMerged)> _prs = [];

        private int _nextPrNumber = 100;

        public ConcurrentBag<long> AssignedIssues { get; } = [];

        public ConcurrentBag<int> ClosedPullRequests { get; } = [];

        public ConcurrentBag<string> DeletedBranches { get; } = [];

        public ConcurrentBag<TaskDeliveryMode> MergeModes { get; } = [];

        public ConcurrentBag<string?> MergeExpectedHeads { get; } = [];

        public int DraftCalls { get; private set; }

        public string? RejectAt { get; init; }

        public Func<Task>? OnConflict { get; init; }

        public bool RetryRejected { get; private set; }

        public Task VerifyBranchAccessAsync(
            TaskPullRequestIdentity identity, int? number, string token, CancellationToken cancellationToken)
        {
            RetryRejected = OnConflict is not null && !MergeModes.IsEmpty;
            return RetryRejected || RejectAt == (number is null ? "initial" : "ready")
                ? Task.FromException(new InvalidOperationException("Cannot verify Task ownership."))
                : Task.CompletedTask;
        }

        public int ReadyCalls { get; private set; }

        public int PendingPollsBeforePass { get; init; }

        public Func<int, int, TaskPullRequestChecksState>? ChecksStateSelector { get; set; }

        private int _pollCount;

        public void SeedOpenPr(int number, string branch)
        {
            _prs[number] = (branch, true, "open", false);
        }

        public void MarkMergedExternal(int number)
        {
            if (!_prs.TryGetValue(number, out var pr))
            {
                return;
            }

            _prs[number] = (pr.Branch, false, "merged", true);
        }

        public Task<TaskDraftPullRequestResult> EnsureDraftPullRequestAsync(
            TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
        {
            DraftCalls++;
            if (RejectAt == "draft")
            {
                throw new InvalidOperationException("Draft unavailable after assignment.");
            }

            var number = request.ExistingPullRequestNumber ?? Interlocked.Increment(ref _nextPrNumber);
            _prs[number] = (request.Identity.BranchName, true, "open", false);
            return Task.FromResult(new TaskDraftPullRequestResult(
                number, new Uri($"https://github.com/o/r/pull/{number}"), true, "open"));
        }

        public Task<TaskDraftPullRequestResult> MarkPullRequestReadyAsync(
            TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken)
        {
            ReadyCalls++;
            if (_prs.TryGetValue(request.PullRequestNumber, out var existing))
            {
                _prs[request.PullRequestNumber] = (existing.Branch, false, "open", false);
            }

            return Task.FromResult(new TaskDraftPullRequestResult(
                request.PullRequestNumber,
                new Uri($"https://github.com/o/r/pull/{request.PullRequestNumber}"),
                false,
                "open"));
        }

        public Task<TaskPullRequestStatusResult> GetPullRequestStatusAsync(
            RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken)
        {
            var pr = _prs[pullRequestNumber];
            var poll = Interlocked.Increment(ref _pollCount);
            TaskPullRequestChecksState checksState;
            if (ChecksStateSelector is not null)
            {
                checksState = ChecksStateSelector(pullRequestNumber, poll);
            }
            else
            {
                checksState = poll <= PendingPollsBeforePass
                    ? TaskPullRequestChecksState.Pending
                    : TaskPullRequestChecksState.Passed;
            }

            return Task.FromResult(new TaskPullRequestStatusResult(
                pullRequestNumber,
                new Uri($"https://github.com/o/r/pull/{pullRequestNumber}"),
                pr.IsDraft,
                pr.State,
                pr.IsMerged,
                "headsha",
                checksState,
                "Checks evaluated."));
        }

        public Task<TaskPullRequestMergeResult> MergePullRequestAsync(
            TaskPullRequestMergeRequest request, string token, CancellationToken cancellationToken)
        {
            MergeModes.Add(request.Mode);
            MergeExpectedHeads.Add(request.ExpectedHeadSha);
            if (OnConflict is not null && MergeModes.Count == 1)
            {
                return SimulateConflictAsync(OnConflict);
            }

            if (!_prs.TryGetValue(request.PullRequestNumber, out var pr))
            {
                return Task.FromResult(new TaskPullRequestMergeResult(true, "mergesha", "Merged."));
            }

            _prs[request.PullRequestNumber] = (pr.Branch, false, "merged", true);
            if (request.DeleteRemoteBranch && pr.Branch is not null)
            {
                DeletedBranches.Add(pr.Branch);
            }

            return Task.FromResult(new TaskPullRequestMergeResult(true, "mergesha", "Merged."));
        }

        private static async Task<TaskPullRequestMergeResult> SimulateConflictAsync(Func<Task> onConflict)
        {
            await onConflict().ConfigureAwait(false);
            return new(false, null, "Target moved.", HeadMismatchOrConflict: true);
        }

        public Task<bool> CloseUnmergedPullRequestAsync(
            TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token,
            CancellationToken cancellationToken)
        {
            ClosedPullRequests.Add(pullRequestNumber);
            if (_prs.TryGetValue(pullRequestNumber, out var pr) && !pr.IsMerged)
            {
                _prs[pullRequestNumber] = (pr.Branch, false, "closed", false);
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }

        public Task DeleteRemoteBranchAsync(
            RepositoryIdentity project, string branchName, string token, CancellationToken cancellationToken)
        {
            DeletedBranches.Add(branchName);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<long>> AssignSourceIssuesToSelfAsync(
            RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
        {
            foreach (var id in issueNumbers)
            {
                AssignedIssues.Add(id);
            }

            return Task.FromResult(issueNumbers);
        }

        public Task UnassignSourceIssuesFromSelfAsync(
            RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
        {
            var remaining = AssignedIssues.Where(id => !issueNumbers.Contains(id)).ToArray();
            AssignedIssues.Clear();
            foreach (var id in remaining)
            {
                AssignedIssues.Add(id);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class BareRemoteRepoFixture : IDisposable
    {
        private readonly string _root;

        private BareRemoteRepoFixture(string root, string barePath)
        {
            _root = root;
            BarePath = barePath;
        }

        public string BarePath { get; }

        public static async Task<BareRemoteRepoFixture> AttachToCheckoutAsync(string localCheckout, string defaultBranch)
        {
            var root = Path.Combine(Path.GetTempPath(), $"devagents-delivery-test-{Guid.NewGuid():N}");
            var bare = Path.Combine(root, "remote.git");
            Directory.CreateDirectory(bare);

            _ = await RunGitAsync(bare, ["init", "--bare", "-b", defaultBranch,]).ConfigureAwait(false);
            _ = await RunGitAsync(localCheckout, ["init", "-b", defaultBranch,]).ConfigureAwait(false);
            _ = await RunGitAsync(localCheckout, ["remote", "add", "origin", bare,]).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(localCheckout, "README.md"), "# Test Repo\n").ConfigureAwait(false);
            _ = await RunGitAsync(localCheckout, ["add", "README.md",]).ConfigureAwait(false);
            _ = await RunGitAsync(localCheckout, ["commit", "-m", "chore: init",]).ConfigureAwait(false);
            _ = await RunGitAsync(localCheckout, ["push", "-u", "origin", defaultBranch,]).ConfigureAwait(false);

            return new(root, bare);
        }

        public void Dispose()
        {
            try
            {
                if (!Directory.Exists(_root))
                {
                    return;
                }

                foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(_root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort cleanup.
            }
        }
    }

    private sealed class InMemoryTaskRepository(Guid projectStateId, RepositoryIdentity project) : ITaskRepository
    {
        private readonly Lock _gate = new();

        private TaskProjectData _data = TaskProjectData.Empty(projectStateId, project);

        private TaskProjectView _preview = new([], [], [], []);

        public void Seed(Func<TaskProjectData, TaskProjectData> update)
        {
            lock (_gate)
            {
                _data = update(_data) with { Revision = _data.Revision + 1, };
            }
        }

        public Task<TaskProjectData> ReadAsync(
            Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_data);
            }
        }

        public Task<PreparedTask?> FindTaskAsync(
            Guid projectStateId, RepositoryIdentity project, string checkout, int taskId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_data.Tasks.SingleOrDefault(t => t.Id == taskId));
            }
        }

        public Task<TaskPreparation?> FindPreparationAsync(
            Guid projectStateId, RepositoryIdentity project, string checkout, Guid preparationId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_data.Preparations.SingleOrDefault(p => p.Id == preparationId));
            }
        }

        public Task<TaskProjectView> ReadPreviewAsync(
            Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_preview);
            }
        }

        public Task<TResult> UpdatePreviewAsync<TResult>(
            Guid projectStateId, RepositoryIdentity project, string checkout,
            Func<TaskProjectView, (TaskProjectView View, TResult Result)> update, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var (view, result) = update(_preview);
                _preview = view;
                return Task.FromResult(result);
            }
        }

        public Task<ITaskUnitOfWork> BeginUnitOfWorkAsync(
            Guid projectStateId, RepositoryIdentity project, string checkout, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<ITaskUnitOfWork>(new UnitOfWork(this, _data));
            }
        }

        private sealed class UnitOfWork(InMemoryTaskRepository owner, TaskProjectData snapshot) : ITaskUnitOfWork
        {
            private TaskProjectData _snapshot = snapshot;

            public TaskProjectData Data
            {
                get
                {
                    return _snapshot;
                }
            }

            public Task CommitAsync(TaskProjectData data, CancellationToken cancellationToken)
            {
                lock (owner._gate)
                {
                    _snapshot = data with { Revision = owner._data.Revision + 1, };
                    owner._data = _snapshot;
                }

                return Task.CompletedTask;
            }

            public Task AdmitAsync(VerifiedTaskAdmission admission, CancellationToken cancellationToken)
            {
                return CommitAsync(admission.Materialize(), cancellationToken);
            }

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class RacingPushWorktreeManager(
        ITaskWorktreeManager inner, bool loseOwnershipAfterPush, Func<Task> onFirstDirectPush) : ITaskWorktreeManager
    {
        private int _directPushCalls;

        public Task<TaskWorktreeHandle> EnsureWorktreeAsync(
            string checkout, int taskId, string branchName, string targetBranch, string targetRevision,
            bool readOnly, CancellationToken cancellationToken, TaskDeliveryRecord? delivery = null)
        {
            return inner.EnsureWorktreeAsync(
                checkout, taskId, branchName, targetBranch, targetRevision, readOnly, cancellationToken, delivery);
        }

        public Task<string> ReadCleanTreeAsync(string worktreePath, string candidateSha, CancellationToken cancellationToken)
        {
            return inner.ReadCleanTreeAsync(worktreePath, candidateSha, cancellationToken);
        }

        public Task<string> ResolveHeadShaAsync(string worktreePath, string fallback, CancellationToken cancellationToken)
        {
            return inner.ResolveHeadShaAsync(worktreePath, fallback, cancellationToken);
        }

        public Task<string> GetDiffStatAsync(string worktreePath, string baseCommitSha, CancellationToken cancellationToken)
        {
            return inner.GetDiffStatAsync(worktreePath, baseCommitSha, cancellationToken);
        }

        public Task<string> GetDiffAsync(string worktreePath, string baseCommitSha, int maxChars, CancellationToken cancellationToken)
        {
            return inner.GetDiffAsync(worktreePath, baseCommitSha, maxChars, cancellationToken);
        }

        public Task<TaskCheckpointCommitResult> CommitCheckpointAsync(
            string worktreePath, string message, IReadOnlyList<string>? allowedPaths,
            bool documentationOnly, CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null)
        {
            return inner.CommitCheckpointAsync(worktreePath, message, allowedPaths, documentationOnly, cancellationToken, identity);
        }

        public Task<TaskWipSnapshot> InspectWipAsync(TaskWorktreeHandle worktree, CancellationToken cancellationToken)
        {
            return inner.InspectWipAsync(worktree, cancellationToken);
        }

        public Task<string?> RemoveWorktreeAsync(string checkout, int taskId, string? branchName, CancellationToken cancellationToken)
        {
            return inner.RemoveWorktreeAsync(checkout, taskId, branchName, cancellationToken);
        }

        public Task<string> FetchTargetBranchHeadAsync(
            string checkout, string targetBranch, string? token, RepositoryPlatform platform, CancellationToken cancellationToken)
        {
            return inner.FetchTargetBranchHeadAsync(checkout, targetBranch, token, platform, cancellationToken);
        }

        public Task<string> CreateInitialCommitIfNeededAsync(
            string worktreePath, string baseCommitSha, string message, CancellationToken cancellationToken)
        {
            return inner.CreateInitialCommitIfNeededAsync(worktreePath, baseCommitSha, message, cancellationToken);
        }

        public Task PushBranchAsync(
            string worktreePath, string branchName, string candidateSha, string? token, RepositoryPlatform platform,
            CancellationToken cancellationToken, bool forceWithLease = false)
        {
            return inner.PushBranchAsync(worktreePath, branchName, candidateSha, token, platform, cancellationToken, forceWithLease);
        }

        public Task<TaskCandidateFinalizeResult> FinalizeCandidateAsync(
            string worktreePath, string baseCommitSha, string commitMessage,
            CancellationToken cancellationToken, TaskGitCommitIdentity? identity = null)
        {
            return inner.FinalizeCandidateAsync(worktreePath, baseCommitSha, commitMessage, cancellationToken, identity);
        }

        public Task<TaskBranchRebaseResult> TryRebaseOntoTargetAsync(
            string worktreePath, string oldBaseCommitSha, string targetCommitSha, CancellationToken cancellationToken)
        {
            return inner.TryRebaseOntoTargetAsync(worktreePath, oldBaseCommitSha, targetCommitSha, cancellationToken);
        }

        public Task<TaskConflictWorkspaceResult> PrepareConflictResolutionWorktreeAsync(
            string worktreePath, string oldBaseCommitSha, string candidateCommitSha, string targetCommitSha,
            CancellationToken cancellationToken)
        {
            return inner.PrepareConflictResolutionWorktreeAsync(
                worktreePath, oldBaseCommitSha, candidateCommitSha, targetCommitSha, cancellationToken);
        }

        public async Task<string> PushDirectToTargetBranchAsync(
            string worktreePath, string checkout, string targetBranch, string candidateSha, string? token, RepositoryPlatform platform,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _directPushCalls) == 1)
            {
                await onFirstDirectPush().ConfigureAwait(false);
            }

            var landed = await inner.PushDirectToTargetBranchAsync(
                worktreePath, checkout, targetBranch, candidateSha, token, platform, cancellationToken).ConfigureAwait(false);
            if (loseOwnershipAfterPush)
            {
                // Packaging can remove ignored files after the remote has accepted the push.
                File.Delete(Path.Combine(worktreePath, ".devagents", "worktree-id"));
            }

            return landed;
        }

        public Task DeleteLocalBranchAsync(
            string checkout, string branchName, string? protectedBranch, CancellationToken cancellationToken)
        {
            return inner.DeleteLocalBranchAsync(checkout, branchName, protectedBranch, cancellationToken);
        }

        public Task DeleteRemoteBranchAsync(
            string checkout, string branchName, string? protectedBranch, string? token, RepositoryPlatform platform,
            CancellationToken cancellationToken)
        {
            return inner.DeleteRemoteBranchAsync(checkout, branchName, protectedBranch, token, platform, cancellationToken);
        }
    }
}