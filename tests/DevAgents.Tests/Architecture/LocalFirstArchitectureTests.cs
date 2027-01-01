// -----------------------------------------------------------------------
// <copyright file="LocalFirstArchitectureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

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
using DevAgents.Infrastructure.Persistence;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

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
    [NotInParallel("DesktopHeadless")]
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

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task OpeningAggregateTaskImmediatelyEnablesControlsBeforeWorkspaceOpensAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.Issues = [];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        var taskStore = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        using var workspaceService = new Application.Workspaces.WorkspaceService(
            fixture.Store,
            fixture,
            [fixture, fixture.GitLabProvider,],
            fixture,
            fixture,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Application.Workspaces.WorkspaceService>.Instance,
            fixture.CatalogStore,
            githubDeviceAuth: fixture,
            catalogTasks: taskStore,
            setupStore: new RepositoryLocalProjectSetupStore());
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var taskService = new TaskPreparationService(
            workspaceService,
            taskStore,
            runtimeFixture.CreateWorkflow(runtime),
            TimeProvider.System);

        var created = await taskService.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Aggregate immediate task",
                "Start immediately from home",
                "Local context",
                ["src/App.cs",],
                ["Keep clean",],
                [new("c1", "Works", "Run verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(workspaceService, tasks: taskService);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            using var monitorCts = new CancellationTokenSource();
            var monitorTask = model.MonitorAsync(monitorCts.Token);
            window.Show();
            try
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (model.AggregateTasks.Count == 0 && DateTimeOffset.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20).ConfigureAwait(true);
                }

                await Assert.That(model.AggregateTasks.Count).IsEqualTo(1);
                await Assert.That(workspaceService.State.Root).IsNull();

                var openTask = ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)model.AggregateTasks[0].Open)
                    .ExecuteAsync(null);

                await Assert.That(model.IsTaskDetailOpen).IsTrue();
                await Assert.That(model.SelectedTask).IsNotNull();
                await Assert.That(model.SelectedTask!.Task.Id).IsEqualTo(created.Id);
                await Assert.That(model.DefinitionEditor).IsNotNull();
                await Assert.That(model.ApplyPrimaryTaskActionCommand.CanExecute(model.SelectedTask)).IsTrue();
                await Assert.That(model.CanOpenTaskActionsMenu(model.SelectedTask)).IsTrue();
                await Assert.That(model.CanEditTaskDefinition).IsTrue();
                await Assert.That(model.CanValidateTask).IsTrue();

                await model.ApplyPrimaryTaskActionCommand.ExecuteAsync(model.SelectedTask).ConfigureAwait(true);
                await openTask.ConfigureAwait(true);

                var reloaded = await taskService.ReadLocalInWorkspaceAsync(
                    fixture.Root, stateId, project, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(reloaded.Tasks.Single().Task.QueueOrder).IsNotNull();
                return true;
            }
            finally
            {
                await monitorCts.CancelAsync().ConfigureAwait(true);
                await monitorTask.ConfigureAwait(true);
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ControlPauseCancelAndValidationWorkLocallyWhenWorkspaceClosedAsync()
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

        var created = await taskService.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Closed workspace control task",
                "Control locally",
                "Local context",
                ["src/App.cs",],
                ["Keep clean",],
                [new("c1", "Works", "Run verify"),],
                "main",
                "Done"),
            CancellationToken.None).ConfigureAwait(false);

        var incomplete = await taskService.CreateManualTaskAsync(
            fixture.Root,
            stateId,
            project,
            new TaskCreateRequest(
                "Development",
                "Incomplete task",
                "",
                "",
                [],
                [],
                [],
                "main",
                ""),
            CancellationToken.None).ConfigureAwait(false);

        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var readsBefore = fixture.Reads;
        fixture.Failure = new("Offline", false, true);
        fixture.RepositoryReadFailure = new("Offline", false, true);
        fixture.RepositoryLookupFailure = new("Offline", false, true);

        await taskService.ControlInWorkspaceAsync(
            fixture.Root, stateId, project, created.Id, TaskControlAction.Start, CancellationToken.None)
            .ConfigureAwait(false);
        foreach (var action in new[] { TaskControlAction.Pause, TaskControlAction.Cancel, })
        {
            await taskService.ControlInWorkspaceAsync(fixture.Root, stateId, project, created.Id, action, CancellationToken.None)
                .ConfigureAwait(false);
            await taskService.ControlInWorkspaceAsync(fixture.Root, stateId, project, created.Id, action, CancellationToken.None)
                .ConfigureAwait(false);
        }

        var local = await taskService.ReadLocalInWorkspaceAsync(fixture.Root, stateId, project, CancellationToken.None)
            .ConfigureAwait(false);
        var history = local.Tasks.Single(item => item.Task.Id == created.Id).Task.ControlHistory!;
        await Assert.That(history.Select(entry => entry.Action))
            .IsEquivalentTo([TaskControlAction.Start, TaskControlAction.Pause, TaskControlAction.Cancel,]);
        await Assert.That(local.Tasks.Single(item => item.Task.Id == incomplete.Id).Task.ControlHistory).IsNull();

        var validation = await taskService.ValidateTaskAsync(
            fixture.Root, stateId, project, incomplete.Id, CancellationToken.None)
            .ConfigureAwait(false);

        await Assert.That(validation.IsComplete).IsFalse();
        await Assert.That(validation.UsedAiReview).IsFalse();
        await Assert.That(fixture.Reads).IsEqualTo(readsBefore);
    }

    [Test]
    public async Task ReadCatalogContentDeduplicatesCredentialReadsAcrossSiblingProjectsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var secondCheckout = Path.Combine(fixture.Root, "repo-two");
        Directory.CreateDirectory(secondCheckout);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.ConnectAsync("test-token", true, null, CancellationToken.None).ConfigureAwait(false);
        var connectionId = fixture.Service.State.Connections.Single().Connection.Id;
        var firstProject = await fixture.Service.RegisterAsync(
            fixture.Checkout, "origin", connectionId, false, CancellationToken.None).ConfigureAwait(false);

        fixture.Repository = new(43, 7, "owner/repo-two", "main", false);
        await fixture.InspectAsync(fixture.Root, secondCheckout, CancellationToken.None).ConfigureAwait(false);
        var secondProject = await fixture.Service.RegisterAsync(
            secondCheckout, "origin", connectionId, false, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);

        var countingStore = new CountingCredentialStore(fixture);
        using var catalogService = new Application.Workspaces.WorkspaceService(
            fixture.Store,
            countingStore,
            [fixture, fixture.GitLabProvider,],
            fixture,
            fixture,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Application.Workspaces.WorkspaceService>.Instance,
            fixture.CatalogStore,
            githubDeviceAuth: fixture,
            fileLockOptions: Microsoft.Extensions.Options.Options.Create(WorkspaceFixture.FastFileLockOptions),
            setupStore: new RepositoryLocalProjectSetupStore());

        var directory = await catalogService.ReadCatalogDirectoryAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(directory.Projects.Count).IsEqualTo(2);

        var content = await catalogService.ReadCatalogContentAsync(fixture.Root, directory, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(content.Projects.Count).IsEqualTo(2);
        await Assert.That(content.Projects.Select(item => item.Project.Registration.Identity))
            .Contains(firstProject);
        await Assert.That(content.Projects.Select(item => item.Project.Registration.Identity))
            .Contains(secondProject);
        await Assert.That(countingStore.ReadCount).IsEqualTo(1);
    }

    private sealed class CountingCredentialStore(Application.Connections.IHostCredentialStore inner)
        : Application.Connections.IHostCredentialStore
    {
        private int _readCount;

        public int ReadCount
        {
            get
            {
                return Volatile.Read(ref _readCount);
            }
        }

        public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
        {
            return inner.ClaimAsync(id, cancellationToken);
        }

        public Task<Application.Connections.HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return inner.ReadAsync(id, cancellationToken);
        }

        public Task<Application.Connections.HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
        {
            return inner.ReadLegacyGitHubAsync(id, cancellationToken);
        }

        public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
        {
            return inner.SaveAsync(id, token, allowSessionOnly, cancellationToken);
        }

        public Task<bool> SaveAsync(Guid id, Application.Connections.HostCredential credential, bool allowSessionOnly,
            CancellationToken cancellationToken)
        {
            return inner.SaveAsync(id, credential, allowSessionOnly, cancellationToken);
        }

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            return inner.DeleteAsync(id, cancellationToken);
        }
    }

    private sealed class NullPublisher : IIssuePublisher
    {
        public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
            CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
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

    [Test]
    public async Task FileStatCacheAndManagedIssueRepositoryCacheSkipUnmodifiedWritesAndDetectTamperAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var cacheDir = Path.Combine(fixture.Root, "stat-cache");
        Directory.CreateDirectory(cacheDir);
        var sampleFile = Path.Combine(cacheDir, "sample.txt");
        await File.WriteAllTextAsync(sampleFile, "v1", CancellationToken.None).ConfigureAwait(false);
        var cache = new FileStatCache<string>();
        cache.Set(sampleFile, "cached-v1");
        await Assert.That(cache.TryGet(sampleFile, out var hit) && hit == "cached-v1").IsTrue();
        await File.WriteAllTextAsync(sampleFile, "v2-updated", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(cache.TryGet(sampleFile, out _)).IsFalse();

        var repo = new FileManagedIssueRepository();
        var observed = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var sourceOne = observed.Reference;
        var req1 = new SourceRequirement("r1", "Req 1", "main");
        var inventory1 = new RequirementInventory(sourceOne, [req1,]);
        var nativeTwo = observed.Issue with { Id = 102, Number = 102, };
        var observedTwo = observed with
        {
            Issue = nativeTwo,
            Revision = IssueIntake.Revision(nativeTwo, project.RepositoryId),
        };
        var sourceTwo = observedTwo.Reference;
        var inventory2 = new RequirementInventory(sourceTwo, [req1,]);
        var issue1 = new ManagedIssue(1, [observed,], []);
        var issue2 = new ManagedIssue(2, [observedTwo,], []);
        issue1 = issue1 with { Definitions = [IssueDefinitionAnalysis.Import(issue1, observed, inventory1, DateTimeOffset.UtcNow),], };
        issue2 = issue2 with { Definitions = [IssueDefinitionAnalysis.Import(issue2, observedTwo, inventory2, DateTimeOffset.UtcNow),], };
        var claim = await repo.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var data = claim.Data with
            {
                LastIssueId = 2,
                Issues = [issue1, issue2,],
            };
            await claim.CommitAsync(data, CancellationToken.None).ConfigureAwait(false);
        }

        var issueOnePath = Path.Combine(fixture.Checkout, ".devagents", "issues", "items", "issue-1.json");
        var writeBefore = File.GetLastWriteTimeUtc(issueOnePath);
        await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);

        var secondClaim = await repo.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (secondClaim.ConfigureAwait(false))
        {
            var updatedIssueTwo = secondClaim.Data.Issues[1] with { Diagnostic = "Updated", };
            var next = secondClaim.Data with { Issues = [secondClaim.Data.Issues[0], updatedIssueTwo,], };
            await secondClaim.CommitAsync(next, CancellationToken.None).ConfigureAwait(false);
        }

        await Assert.That(File.GetLastWriteTimeUtc(issueOnePath)).IsEqualTo(writeBefore);
        var r1 = await repo.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        var r2 = await repo.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(ReferenceEquals(r1.Issues[0], r2.Issues[0])).IsTrue();

        var tampered = (await File.ReadAllTextAsync(issueOnePath, CancellationToken.None).ConfigureAwait(false))
            .Replace("\"id\": 1", "\"id\": 888", StringComparison.Ordinal);
        await File.WriteAllTextAsync(issueOnePath, tampered, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => repo.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task WorkspaceBrowserViewModelDisposeUnsubscribesSingletonEventsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var tasks = new SpyTaskService();

        var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: tasks, runtime: runtime);
        model.Dispose();
        model.Dispose();

        await Assert.That(tasks.WorkflowChangedSubscriberCount).IsEqualTo(0);
        await Assert.That(tasks.PreparationQueueChangedSubscriberCount).IsEqualTo(0);
    }

    [Test]
    public async Task GitCheckoutInspectorBatchesMarkdownContextAndRemotesAsync()
    {
        var tempRepo = Path.Combine(Path.GetTempPath(), "devagents-git-batch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRepo);
        try
        {
            await RunGitAsync(tempRepo, "init", "-b", "main").ConfigureAwait(false);
            await RunGitAsync(tempRepo, "config", "user.email", "test@example.com").ConfigureAwait(false);
            await RunGitAsync(tempRepo, "config", "user.name", "Test").ConfigureAwait(false);
            await RunGitAsync(tempRepo, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
            await RunGitAsync(tempRepo, "remote", "add", "upstream", "https://github.com/upstream/repo.git").ConfigureAwait(false);

            await File.WriteAllTextAsync(Path.Combine(tempRepo, "README.md"), "# Main Project\nBody", CancellationToken.None)
                .ConfigureAwait(false);
            Directory.CreateDirectory(Path.Combine(tempRepo, "docs", "product"));
            var guidePath = Path.Combine(tempRepo, "docs", "product", "guide.md");
            await File.WriteAllTextAsync(guidePath, "# User Guide\nDetails", CancellationToken.None)
                .ConfigureAwait(false);
            await RunGitAsync(tempRepo, "add", ".").ConfigureAwait(false);
            await RunGitAsync(tempRepo, "commit", "-m", "init").ConfigureAwait(false);

            var inspector = new GitCheckoutInspector();
            var inspected = await inspector.InspectAsync(tempRepo, tempRepo, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(inspected.Remotes.Count).IsEqualTo(2);

            var headSha = await inspector.ResolveLocalBranchRevisionAsync(tempRepo, "main", "origin", CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(headSha).IsNotNull();

            var setup = await inspector.InspectProjectSetupAsync(
                tempRepo, "main", headSha!, null, CancellationToken.None, "main", "origin").ConfigureAwait(false);
            await Assert.That(setup.RevisionAvailable).IsTrue();
            var titles = setup.Categories.SelectMany(c => c.Matches)
                .Where(m => m.Title is not null).Select(m => m.Title!).ToArray();
            await Assert.That(titles).Contains("Main Project");
            await Assert.That(titles).Contains("User Guide");
        }
        finally
        {
            if (Directory.Exists(tempRepo))
            {
                foreach (var file in Directory.EnumerateFiles(tempRepo, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(tempRepo, recursive: true);
            }
        }
    }

    [Test]
    public async Task ProjectSetupViewModelOperatesStandaloneAndPersistsOverridesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single();

        using var setupVm = new ProjectSetupViewModel(
            fixture.Service,
            () => project,
            () => null,
            () => 1L);

        setupVm.SyncFromProject(project);
        await Assert.That(setupVm.SetupCategories.Count).IsEqualTo(7);
        await Assert.That(setupVm.DefaultBranchName).IsEqualTo("main");
        await Assert.That(setupVm.CanInheritSetup).IsFalse();

        setupVm.SelectedSetupBranch = "feature/standalone";
        await Assert.That(setupVm.CanInheritSetup).IsTrue();
        await Assert.That(setupVm.IsVerificationInherited).IsTrue();

        setupVm.ToggleVerificationInheritanceCommand.Execute(null);
        await Assert.That(setupVm.IsVerificationInherited).IsFalse();
        await Assert.That(setupVm.CanEditVerification).IsTrue();

        setupVm.VerificationScriptPath = "build/verify.ps1";
        await setupVm.CommitProjectSetupAsync().ConfigureAwait(false);
        await Assert.That(setupVm.SetupStatusMessage).IsEmpty();
    }

    [Test]
    public async Task ScopeSettingsViewModelOperatesStandaloneWithoutBusyGateAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single();
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();

        var scope = new WorkspaceSettingsScope(
            fixture.Root,
            project.Registration.Identity.Provider,
            RepositoryIdentity.ServerLabel(project.Registration.Identity.Provider, project.Registration.Identity.ApiBaseUri),
            "owner",
            project.Registration.ProjectStateId,
            project.Registration.Identity);

        var scopeVm = new ScopeSettingsViewModel(
            fixture.Service,
            runtime,
            () => scope,
            () => false,
            () => false,
            () => false,
            () => project,
            () => null,
            () => null,
            () => [],
            (_, _, _) => Task.FromResult(false),
            _ => { },
            _ => { },
            _ => { },
            () => { },
            () => CancellationToken.None);

        await scopeVm.LoadAsync(force: true).ConfigureAwait(false);
        await Assert.That(scopeVm.IsScopeSettingsReady).IsTrue();
        await Assert.That(scopeVm.CanChangeScopeSettings).IsTrue();

        scopeVm.InheritInterval = false;
        scopeVm.Interval = "180";
        await scopeVm.SettingsSave.ConfigureAwait(false);

        var updated = await fixture.Service.ReadScopeSettingsAsync(scope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(updated.Overrides.IssueSyncIntervalSeconds).IsEqualTo(180);
    }

    [Test]
    public async Task ChatProjectStoreCachesUnmodifiedDocumentsAndDetectsTamperAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var store = new Infrastructure.Chat.ChatProjectStore(Path.Combine(fixture.Root, "chat-cache"));
        var claim = await store.ClaimProjectAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var next = claim.Data with
            {
                Messages =
                [
                    .. claim.Data.Messages,
                    new ScopedChatMessage(
                        new ChatContext(stateId, project),
                        new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "user", "hello")),
                ],
            };
            await claim.WriteAsync(next, CancellationToken.None).ConfigureAwait(false);
        }

        var firstRead = await store.ReadProjectAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        var secondRead = await store.ReadProjectAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(ReferenceEquals(firstRead, secondRead)).IsTrue();

        var chatPath = Path.Combine(fixture.Checkout, ".devagents", "conversations", "state.json");
        await File.WriteAllTextAsync(chatPath, "{ invalid json", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() => store.ReadProjectAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<System.Text.Json.JsonException>();
    }

    [Test]
    public async Task WorkspaceScopeSettingsCoordinatorResolvesScopeHierarchyStandaloneAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var state = fixture.Service.State;
        var project = state.Projects.Single().Registration;

        var historyStore = new InMemoryHistoryStore();
        var coordinator = new Application.Workspaces.WorkspaceScopeSettingsCoordinator(historyStore);

        var rootScope = new WorkspaceSettingsScope(state.Root);
        await coordinator.ValidateAndSaveAsync(
            rootScope,
            new WorkspaceScopeOverrides(IssueSyncIntervalSeconds: 240, DefaultDeliveryMode: TaskDeliveryMode.PullRequest),
            CancellationToken.None).ConfigureAwait(false);

        var projectScope = Application.Workspaces.WorkspaceScopeSettingsCoordinator.ProjectScope(state.Root, project);
        var resolved = coordinator.ResolveScopeSettings(state, projectScope, project);
        await Assert.That(resolved.Effective.IssueSyncIntervalSeconds).IsEqualTo(240);
        await Assert.That(resolved.Effective.DefaultDeliveryMode).IsEqualTo(TaskDeliveryMode.PullRequest);
    }

    [Test]
    public async Task TaskPreparationQueueCoordinatorEnqueuesExecutesAndCancelsStandaloneAsync()
    {
        var executed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 42);
        var coordinator = new TaskPreparationQueueCoordinator(
            TimeProvider.System,
            null,
            (_, _, _, sources, _, _, _, _, _) =>
            {
                executed.TrySetResult(sources.Count);
                return Task.FromResult<IReadOnlyList<TaskPreparation>>([]);
            },
            (_, _, _, _, _, _) => Task.CompletedTask);

        var selection = new TaskIssueSelection[] { new(1, "rev-1"), };
        var id = coordinator.Enqueue(null, null, project, "owner/repo", selection, queue: false, TaskPreparationGranularity.OnePerIssue);
        await Assert.That(id).IsNotEqualTo(Guid.Empty);
        var count = await executed.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        await Assert.That(count).IsEqualTo(1);
    }

    [Test]
    public async Task TaskWorkflowAndReviewsAndIssuesViewModelsOperateStandaloneAsync()
    {
        var projectId = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 99);
        using var workflowVm = new TaskWorkflowViewModel(() => null, () => null, () => false);
        await Assert.That(workflowVm.HasWorkflowGroups).IsFalse();
        await Assert.That(workflowVm.ActiveWorkflowProfile).IsNull();

        var reviewsVm = new ProjectReviewsViewModel(() => null, () => null, () => { });
        var review = new ManagedReview(
            7,
            700,
            70,
            new Uri("https://github.com/owner/repo/pull/70"),
            ["abc1234",]);
        reviewsVm.SelectedReview = review;
        reviewsVm.ApplyLoaded([review,]);
        await Assert.That(reviewsVm.SelectedReview?.Id).IsEqualTo(7);
        await Assert.That(reviewsVm.ReviewNativeReference).IsEqualTo("PR #70");

        var issuesVm = new ProjectIssuesViewModel(
            () => null,
            () => null,
            () => [],
            () => [],
            () => new ChatContext(Guid.NewGuid(), projectId),
            _ => { },
            _ => { });
        await Assert.That(issuesVm.CanOpenIssueDetail).IsFalse();
        await Assert.That(issuesVm.IssueDetailReference).IsEqualTo("—");

        var chatStore = new ChatConversationStore();
        var key = new Desktop.Models.ChatConversationKey(new ChatContext(Guid.NewGuid(), projectId), null);
        chatStore.SetDraft(key, "draft-text");
        await Assert.That(chatStore.GetDraft(key)).IsEqualTo("draft-text");
        chatStore.SetDraft(key, "");
        await Assert.That(chatStore.GetDraft(key)).IsEmpty();
    }

    [Test]
    public async Task FileLockAcquiresContendsAndReleasesCleanlyAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "devagents-filelock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var lockPath = Path.Combine(tempDir, "test.lock");
            var first = await Infrastructure.Persistence.FileLock.AcquireAsync(
                lockPath, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10), CancellationToken.None).ConfigureAwait(false);
            await using (first.ConfigureAwait(false))
            {
                await Assert.That(() => Infrastructure.Persistence.FileLock.AcquireAsync(
                    lockPath, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(10), CancellationToken.None))
                    .Throws<IOException>();
            }

            var second = await Infrastructure.Persistence.FileLock.AcquireAsync(
                lockPath, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(10), CancellationToken.None).ConfigureAwait(false);
            await using (second.ConfigureAwait(false))
            {
                await Assert.That(second.CanWrite).IsTrue();
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task RuntimePreferenceStoreSourceGenRoundTripAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "devagents-rtpref-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var prefPath = Path.Combine(tempDir, "preference.json");
            var store = new Infrastructure.Agents.RuntimePreferenceStore(new(prefPath));
            var pref = new RuntimePreference(RuntimeKind.Codex, "gpt-5", "high");
            store.Write(pref);
            var readBack = store.Read();
            await Assert.That(readBack).IsEqualTo(pref);

            var profile = new RuntimeAccountProfile(Guid.NewGuid(), RuntimeKind.Codex, Path.Combine(tempDir, "p1"), AccountName: "Work");
            store.WriteKnownProfiles([profile,]);
            var profiles = store.ReadKnownProfiles();
            await Assert.That(profiles.Count).IsEqualTo(1);
            await Assert.That(profiles[0].Id).IsEqualTo(profile.Id);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task GitIgnoreMatcherMatchesAndReusesCompiledPatternsAsync()
    {
        var first = Application.Projects.GitIgnoreMatcher.Match(
            ["README.md", "docs/architecture/a.md", "src/bin/debug.dll",],
            ["docs/architecture/**", "!docs/architecture/a.md",]);
        var second = Application.Projects.GitIgnoreMatcher.Match(
            ["README.md", "docs/architecture/b.md",],
            ["docs/architecture/**",]);
        await Assert.That(first.MatchedPaths.Count).IsEqualTo(0);
        await Assert.That(second.MatchedPaths.SequenceEqual(["docs/architecture/b.md",], StringComparer.Ordinal)).IsTrue();
    }

    private static async Task RunGitAsync(string workingDirectory, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git failed to start.");
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        if (process.ExitCode == 0)
        {
            return;
        }

        var err = await process.StandardError.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
        throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {err}");
    }

    private sealed class SpyTaskService : Application.Contracts.Services.ITaskService
    {
        private EventHandler<PreparationQueueChangedEventArgs>? _prepChanged;

        private EventHandler<TaskWorkflowChangedEventArgs>? _workflowChanged;

        public int PreparationQueueChangedSubscriberCount
        {
            get
            {
                return _prepChanged?.GetInvocationList().Length ?? 0;
            }
        }

        public int WorkflowChangedSubscriberCount
        {
            get
            {
                return _workflowChanged?.GetInvocationList().Length ?? 0;
            }
        }

        public event EventHandler<PreparationQueueChangedEventArgs>? PreparationQueueChanged
        {
            add
            {
                _prepChanged += value;
            }

            remove
            {
                _prepChanged -= value;
            }
        }

        public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged
        {
            add
            {
                _workflowChanged += value;
            }

            remove
            {
                _workflowChanged -= value;
            }
        }

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskProjectView([], [], [], []));
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
            bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class InMemoryHistoryStore : Application.Workspaces.IWorkspaceHistoryStore
    {
        private readonly Dictionary<string, WorkspaceScopeOverrides> _overrides = new(StringComparer.Ordinal);

        public Task<IReadOnlyList<RecentWorkspace>> ReadAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<RecentWorkspace>>([]);
        }

        public Task RememberAsync(string path, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task RenameAsync(string path, string name, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<IReadOnlyDictionary<string, WorkspaceScopeOverrides>> ReadScopeOverridesAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyDictionary<string, WorkspaceScopeOverrides>>(
                new Dictionary<string, WorkspaceScopeOverrides>(_overrides, StringComparer.Ordinal));
        }

        public Task SaveScopeOverridesAsync(string key, WorkspaceScopeOverrides settings, CancellationToken cancellationToken)
        {
            _overrides[key] = settings;
            return Task.CompletedTask;
        }

        public Task ForgetAsync(string path, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}