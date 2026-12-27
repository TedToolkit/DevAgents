// -----------------------------------------------------------------------
// <copyright file="LocalFirstArchitectureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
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
}