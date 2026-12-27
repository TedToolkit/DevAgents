// -----------------------------------------------------------------------
// <copyright file="LocalFirstArchitectureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class LocalFirstArchitectureTests
{
    [Test]
    public async Task ReadLocalInWorkspaceAndManualReadSkipRemoteProviderCallsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(
            fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);

        var created = await service.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Local manual task",
                "Execute locally",
                "Local context",
                ["src/App.cs",],
                ["Keep clean",],
                [new("c1", "Works", "Run verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);

        var readsBefore = fixture.Reads;
        fixture.Failure = new("Offline", false, true);
        fixture.RepositoryReadFailure = new("Offline", false, true);
        fixture.RepositoryLookupFailure = new("Offline", false, true);

        var localView = await service.ReadLocalInWorkspaceAsync(fixture.Root, stateId, project, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(localView.Tasks.Count).IsEqualTo(1);
        await Assert.That(localView.Tasks[0].Task.Id).IsEqualTo(created.Id);
        await Assert.That(localView.Tasks[0].Status).IsEqualTo(PreparedTaskStatus.Backlog);
        await Assert.That(localView.Tasks[0].CanQueue).IsTrue();

        var manualReadView = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(manualReadView.Tasks.Count).IsEqualTo(1);
        await Assert.That(fixture.Reads).IsEqualTo(readsBefore);

        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var closedLocalView = await service.ReadLocalInWorkspaceAsync(fixture.Root, stateId, project, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(closedLocalView.Tasks.Count).IsEqualTo(1);

        await service.ControlInWorkspaceAsync(
            fixture.Root, stateId, project, created.Id, TaskControlAction.Start, CancellationToken.None)
            .ConfigureAwait(false);

        var afterStart = await service.ReadLocalInWorkspaceAsync(fixture.Root, stateId, project, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(afterStart.Tasks.Single().Status).IsEqualTo(PreparedTaskStatus.Ready);
        await Assert.That(afterStart.Tasks.Single().Task.QueueOrder).IsNotNull();
        await Assert.That(fixture.Reads).IsEqualTo(readsBefore);
    }

    [Test]
    [NotInParallel]
    public async Task DesktopLocalActionsStayEnabledDuringPendingIssuesStartupPreviewAndUnrelatedBusyAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var registered = fixture.Service.State.Projects.Single();
        var stateId = registered.Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);

        await taskService.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Local UI task",
                "Verify non-blocking UI",
                "Local context",
                ["src/App.cs",],
                ["Keep clean",],
                [new("c1", "Works", "Run verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: taskService);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            try
            {
                await model.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                model.SelectedProject = registered with
                {
                    IsStartupPreview = true,
                    Issues = new(IssueSyncState.Pending, [], new([], [], []), null, null, null, null),
                };
                model.IsScopeSettingsReady = true;
                model.IsBusy = true;
                Dispatcher.UIThread.RunJobs();

                await model.LoadTaskDataForTestsAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.ProjectTasks.Count).IsEqualTo(1);
                await Assert.That(model.CanCreateManualTask).IsTrue();
                await Assert.That(model.ApplyPrimaryTaskActionCommand.CanExecute(model.ProjectTasks[0])).IsTrue();
                return true;
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SlowRemoteOperationDoesNotBlockConcurrentWorkspaceReadsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            fixture.Service,
            new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = gate;

        var remoteRead = fixture.Service.CaptureTaskReadSnapshotAsync(project, ["main",], [], CancellationToken.None);
        await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        try
        {
            var branches = await fixture.Service.ListBranchesAsync(project, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            await Assert.That(branches).Contains("main");

            var localView = await taskService.ReadLocalInWorkspaceAsync(fixture.Root, stateId, project, CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            await Assert.That(localView.Tasks).IsEmpty();
        }
        finally
        {
            gate.TrySetResult();
            await remoteRead.ConfigureAwait(false);
        }
    }

    [Test]
    public async Task ChatDiscussWorksOfflineWithoutRemoteProviderCallsAndRejectsCredentialsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        runtimeFixture.Result = runtimeFixture.Result with { FinalResponse = "Local discussion reply.", };
        var workflow = runtimeFixture.CreateWorkflow(runtime);
        var taskStore = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var tasks = new TaskPreparationService(fixture.Service, taskStore, workflow, TimeProvider.System);
        var managedIssues = new ManagedIssueService(
            fixture.Service,
            new FileManagedIssueRepository(),
            taskStore,
            workflow,
            TimeProvider.System);
        var chat = new ChatService(
            fixture.Service,
            new ChatProjectStore(Path.Combine(fixture.Root, "chat-state")),
            taskStore,
            tasks,
            workflow,
            new IssueWorkflow(workflow),
            new NullPublisher(),
            TimeProvider.System,
            managedIssues,
            new ProjectObjectResolver(fixture.Service, tasks, managedIssues));

        var readsBefore = fixture.Reads;
        fixture.Failure = new("Offline", false, true);
        fixture.RepositoryReadFailure = new("Offline", false, true);
        fixture.RepositoryLookupFailure = new("Offline", false, true);

        var context = new ChatContext(stateId, project);
        var snapshot = await chat.SendAsync(
            context, "Explain the local architecture", ChatIntent.Discuss, null, null, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(snapshot.Messages.Count).IsEqualTo(2);
        await Assert.That(snapshot.Messages[^1].Text).IsEqualTo("Local discussion reply.");
        await Assert.That(fixture.Reads).IsEqualTo(readsBefore);

        await Assert.That(() => chat.SendAsync(
                context, "Leak test-token here", ChatIntent.Discuss, null, null, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    private sealed class NullPublisher : IGitHubIssuePublisher
    {
        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    [Test]
    public async Task FileTaskRepositoryCachesUnchangedFilesDetectsTamperingAndSkipsUnmodifiedWritesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var first = await service.CreateManualTaskAsync(
            fixture.Root, stateId, project,
            new TaskCreateRequest("Development", "Task One", "Obj 1", "Ctx 1", ["a.cs",], ["c",],
                [new("c1", "o1", "v1"),], "main", "d1"),
            CancellationToken.None).ConfigureAwait(false);
        var second = await service.CreateManualTaskAsync(
            fixture.Root, stateId, project,
            new TaskCreateRequest("Development", "Task Two", "Obj 2", "Ctx 2", ["b.cs",], ["c",],
                [new("c2", "o2", "v2"),], "main", "d2"),
            CancellationToken.None).ConfigureAwait(false);

        var firstPath = Path.Combine(fixture.Checkout, ".devagents", "tasks", "items", $"task-{first.Id}.json");
        var firstWriteBefore = File.GetLastWriteTimeUtc(firstPath);

        await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
        await service.EditDefinitionAsync(
            fixture.Root, stateId, project, second.Id, second.Current.Revision,
            new TaskDefinitionEdit(
                "Task Two Updated",
                second.Current.Objective,
                second.Current.Context,
                second.Current.Scope,
                second.Current.Constraints,
                second.Current.AcceptanceCriteria,
                second.Current.Deliverable),
            CancellationToken.None).ConfigureAwait(false);

        var firstWriteAfter = File.GetLastWriteTimeUtc(firstPath);
        await Assert.That(firstWriteAfter).IsEqualTo(firstWriteBefore);

        var readOne = await store.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var readTwo = await store.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(ReferenceEquals(readOne.Tasks[0], readTwo.Tasks[0])).IsTrue();

        var tampered = (await File.ReadAllTextAsync(firstPath, CancellationToken.None).ConfigureAwait(false))
            .Replace("\"id\": 1", "\"id\": 999", StringComparison.Ordinal);
        await File.WriteAllTextAsync(firstPath, tampered, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task BackgroundOperationScopeCancelsOnDisposeAndForwardsFaultsAsync()
    {
        var faulted = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var scope = new BackgroundOperationScope();
        scope.Run(_ => Task.FromException(new InvalidOperationException("boom")), ex => faulted.TrySetResult(ex));
        var captured = await faulted.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        await Assert.That(captured).IsTypeOf<InvalidOperationException>();

        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scope.Run(async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                canceled.TrySetResult();
                throw;
            }
        });
        scope.Dispose();
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
    }
}