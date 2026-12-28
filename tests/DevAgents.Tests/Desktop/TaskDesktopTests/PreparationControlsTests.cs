// -----------------------------------------------------------------------
// <copyright file="PreparationControlsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Tests.TaskDesktopTests;

internal sealed class PreparationControlsTests
{
    /// <summary>
    /// Production controls select multiple native Issues, prepare their shared Task, and explicitly queue it.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task SharedTaskCanBePreparedAndQueuedAsync()
    {
        using var fixture = new WorkspaceFixture();
        var original = fixture.Issues.Single();
        fixture.Issues = [original, original with { Id = 92, Number = 2, Title = "Related work", },];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var sources = fixture.Service.State.Projects.Single().Issues.Issues;
        var proposal = new PlannerProposal(sources.Select(source => new PlannerProposal.Inventory(source.Issue.Id, source.Revision,
                [new("requirement", "Shared outcome"),
                    new("frame", "Existing behavior stays intact", Kind: TaskCriterionKind.Frame),])).ToArray(),
            [new("delivery", "development", "Shared delivery", "Shared outcome", "Project", ["Scope",], ["TDD",],
                [new("criterion", "Observable result", "Run verification"),
                    new("frame", "Existing behavior stays intact", "Run regressions", TaskCriterionKind.Frame),], "main",
                sources.SelectMany(source => new PlannerProposal.Allocation[]
                {
                    new(source.Issue.Id, source.Revision, "requirement", ["criterion",]),
                    new(source.Issue.Id, source.Revision, "frame", ["frame",]),
                }).ToArray(), [], "Verified delivery"),], [], [], "Related Issues share one Task.");
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(proposal, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(Path.Combine(fixture.Root, "task-state")),
            runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: service);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                Dispatcher.UIThread.RunJobs();
                var issueList = browser.FindControl<ItemsControl>("IssueList")!;
                var checks = issueList.GetVisualDescendants().OfType<CheckBox>().ToArray();
                await Assert.That(checks.Length).IsEqualTo(2);
                var rows = issueList.GetVisualDescendants().OfType<Border>().Where(border => border.Name == "IssueRowBorder").ToArray();
                await Assert.That(rows.Length).IsEqualTo(2);
                await Assert.That(rows[0].BorderThickness.Bottom).IsEqualTo(1);
                await Assert.That(rows[1].BorderThickness.Bottom).IsEqualTo(0);
                foreach (var check in checks)
                {
                    check.IsChecked = true;
                    check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.PreparationSelection.Count).IsEqualTo(2);
                var prepareButton = browser.FindControl<ChoiceSplitButton>("PrepareMenuButton")!;
                await Assert.That(prepareButton.IsEnabled).IsTrue();
                await Assert.That(prepareButton.Background is ISolidColorBrush brush && brush.Color.B > brush.Color.G
                    && brush.Color.B > brush.Color.R).IsTrue();
                window.UpdateLayout();
                var halves = prepareButton.GetVisualDescendants().OfType<Button>().ToArray();
                await Assert.That(halves.Length).IsEqualTo(2);
                await Assert.That(halves.All(part => Equals(part.Background, prepareButton.Background))).IsTrue();

                var hoverPoint = prepareButton.TranslatePoint(new Point(12, prepareButton.Bounds.Height / 2), window)!.Value;
                window.MouseMove(hoverPoint);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(prepareButton.IsPointerOver).IsTrue();
                await Assert.That(prepareButton.Opacity).IsEqualTo(1d);
                await Assert.That(prepareButton.Effect).IsNotNull();
                await Assert.That(halves.All(part => Equals(part.Background, prepareButton.Background))).IsTrue();

                var prepareLabel = prepareButton.GetVisualDescendants().OfType<TextBlock>()
                    .First(item => item.Text == Localization.Tasks.PrepareOnly);
                await Assert.That(prepareLabel.Foreground is ISolidColorBrush { Color: var color, } && color.R > 230
                    && color.G > 230 && color.B > 230).IsTrue();
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                var prepareMenu = (MenuFlyout)prepareButton.Flyout!;
                prepareMenu.ShowAt(prepareButton);
                Dispatcher.UIThread.RunJobs();
                var prepare = prepareMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, Localization.Tasks.PrepareOnly));
                await Assert.That(prepare.IsEnabled).IsTrue();
                await Assert.That(prepare.Icon is MaterialIcon { Kind: MaterialIconKind.Check, Opacity: 1, }).IsTrue();
                prepare.Command!.Execute(null);
                prepareMenu.Hide();
                await Assert.That(model.ProjectTasks).IsEmpty();
                var prepareCommand = (IAsyncRelayCommand)prepareButton.Command!;
                await prepareCommand.ExecuteAsync(null).ConfigureAwait(true);
                for (var attempt = 0;
                    attempt < 200
                    && (model.ProjectTasks.Count == 0 || string.IsNullOrEmpty(model.PreparationDetail));
                    attempt++)
                {
                    await Task.Delay(25).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                }

                await Assert.That(model.ProjectTasks.Count).IsEqualTo(1);
                await Assert.That(model.PreparationDetail.Contains(Localization.Tasks.VerifiedByHarness, StringComparison.Ordinal))
                    .IsTrue();
                await Assert.That(model.PreparationDetail.Contains(Localization.Tasks.AssessedByPlanner, StringComparison.Ordinal))
                    .IsTrue();
                var task = model.ProjectTasks.Single().Task;
                await Assert.That(task.Current.Sources.Count).IsEqualTo(2);
                await Assert.That(task.QueueOrder).IsNull();

                checks[1].IsChecked = false;
                checks[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                prepareMenu.ShowAt(prepareButton);
                Dispatcher.UIThread.RunJobs();
                var prepareAndQueue = prepareMenu.Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, Localization.Tasks.PrepareAndQueue));
                prepareAndQueue.Command!.Execute(null);
                prepareMenu.Hide();
                await Assert.That(model.QueuePreparedTasks).IsTrue();
                await Assert.That(prepareButton.Content).IsEqualTo(Localization.Tasks.PrepareAndQueue);
                await Assert.That(prepareAndQueue.Icon is MaterialIcon { Kind: MaterialIconKind.Check, Opacity: 1, }).IsTrue();
                await Assert.That(prepare.Icon is MaterialIcon { Opacity: 0, }).IsTrue();
                await Assert.That(model.ProjectTasks.Single().Task.QueueOrder).IsNull();

                browser.FindControl<TabControl>("ProjectTabs")!.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var archiveChip = browser.FindControl<Button>("ArchiveFilterChip")!;
                await Assert.That(archiveChip.IsEffectivelyVisible).IsTrue();
                model.ClearArchiveFilterCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var searchBox = browser.FindControl<TextBox>("TaskSearchBox")!;
                var statusFilter = browser.FindControl<Button>("TaskStatusFilterButton")!;
                var inputLeft = searchBox.TranslatePoint(new Avalonia.Point(searchBox.Padding.Left, 0), browser);
                var filterLeft = statusFilter.TranslatePoint(new Avalonia.Point(statusFilter.Padding.Left, 0), browser);
                await Assert.That(inputLeft?.X).IsEqualTo(filterLeft?.X);
                model.ShowActiveTaskStatusesCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                var taskList = browser.FindControl<ItemsControl>("TaskList")!;
                model.TaskSearch = "not-a-matching-task";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(taskList.ItemCount).IsEqualTo(0);
                model.TaskSearch = task.Reference;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(taskList.ItemCount).IsEqualTo(1);
                window.UpdateLayout();
                await Assert.That(taskList.GetVisualDescendants().OfType<CheckBox>().Any()).IsFalse();
                var rowAction = taskList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PrimaryTaskActionButton");
                await Assert.That(rowAction.IsEnabled).IsTrue();
                await Assert.That(model.IsTaskDetailOpen).IsFalse();
                var taskTitle = taskList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "TaskTitleButton");
                taskTitle.Command!.Execute(taskTitle.CommandParameter);
                Dispatcher.UIThread.RunJobs();
                var detailPage = browser.FindControl<TaskDetailView>("TaskDetailPage")!;
                await Assert.That(detailPage.IsEffectivelyVisible).IsTrue();
                await Assert.That(model.IsTaskDetailOpen).IsTrue();
                await Assert.That(model.IsEditingTaskDefinition).IsFalse();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(model.CanEditTaskDefinition).IsTrue();
                detailPage.GetVisualDescendants().OfType<TextBox>().First(box => box.IsEffectivelyVisible)
                    .Text = "Owner-confirmed task title";
                await Assert.That(model.IsEditingTaskDefinition).IsTrue();
                model.DefinitionEditor!.AddScopeCommand.Execute(null);
                model.DefinitionEditor.Scope[^1].Text = "Cover the explicit owner requirement.";
                await Assert.That(detailPage.FindControl<Button>("SaveTaskDefinitionButton")).IsNull();
                await model.SaveTaskDefinitionCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.IsEditingTaskDefinition).IsFalse();
                await Assert.That(model.SelectedTask!.Task.Current.Title).IsEqualTo("Owner-confirmed task title");
                await Assert.That(model.SelectedTask.Task.Current.Revision).IsEqualTo(2);
                await Assert.That(model.SelectedTask.Task.Current.Scope.Contains("Cover the explicit owner requirement.")).IsTrue();
                await Assert.That(model.SelectedTask.Task.Current.Sources.Count).IsEqualTo(2);
                await Assert.That(model.ViewedTaskDefinition?.Revision).IsEqualTo(2);
                await Assert.That(model.TaskDetailAcceptance.Select(item => item.Criterion.Outcome)).Contains("Observable result");
                model.ViewTaskDefinitionCommand.Execute(model.SelectedTask.Task.Revisions[0]);
                await Assert.That(model.IsViewingHistoricalDefinition).IsTrue();
                Dispatcher.UIThread.RunJobs();
                var inputs = detailPage.GetVisualDescendants().OfType<TextBox>().Where(box => box.IsEffectivelyVisible);
                await Assert.That(inputs.All(box => box.IsReadOnly)).IsTrue();
                model.ViewTaskDefinitionCommand.Execute(model.SelectedTask.Task.Current);
                await Assert.That(model.IsViewingHistoricalDefinition).IsFalse();
                var detailTabs = detailPage.FindControl<TabControl>("TaskDetailTabs")!;
                detailTabs.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.TaskDetailTab).IsEqualTo(0);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                detailTabs.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var points = detailPage.GetVisualDescendants().OfType<MarkdownEditableField>()
                    .Where(field => field.IsEffectivelyVisible && field.DataContext is TaskBulletEditor).ToArray();
                await Assert.That(points.Length).IsEqualTo(model.DefinitionEditor!.Scope.Count + model.DefinitionEditor.Constraints.Count);
                await Assert.That(points.All(point => !point.IsReadOnly)).IsTrue();
                detailTabs.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var criterionText = detailPage.GetVisualDescendants().OfType<MarkdownEditableField>()
                    .Where(item => item.IsEffectivelyVisible)
                    .Select(item => item.Text).ToArray();
                await Assert.That(string.Join(" | ", criterionText)).Contains("Observable result");
                await Assert.That(criterionText.Contains("Existing behavior stays intact")).IsTrue();
                var queue = detailPage.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PrimaryTaskActionButton");
                await Assert.That(queue.IsEnabled).IsTrue();
                await ((IAsyncRelayCommand)queue.Command!).ExecuteAsync(queue.CommandParameter).ConfigureAwait(true);
                var view = await service.ReadAsync(project, CancellationToken.None).ConfigureAwait(true);
                await Assert.That(view.Tasks.Single().Task.Id).IsEqualTo(task.Id);
                await Assert.That(view.Tasks.Single().Task.QueueOrder).IsNotNull();
                await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);

                model.CloseTaskDetailCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.IsTaskDetailOpen).IsFalse();
                await Assert.That(model.TaskSearch).IsEqualTo(task.Reference);
                await Assert.That(taskList.ItemCount).IsEqualTo(1);
                window.UpdateLayout();
                var pause = taskList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PrimaryTaskActionButton");
                await Assert.That(pause.IsEnabled).IsTrue();
                await ((IAsyncRelayCommand)pause.Command!).ExecuteAsync(pause.CommandParameter).ConfigureAwait(true);
                await Assert.That(model.ProjectTasks.Single().Status).IsEqualTo(PreparedTaskStatus.Paused);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var start = taskList.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PrimaryTaskActionButton");
                await Assert.That(start.IsEnabled).IsTrue();
                await ((IAsyncRelayCommand)start.Command!).ExecuteAsync(start.CommandParameter).ConfigureAwait(true);
                await Assert.That(model.ProjectTasks.Single().Status).IsEqualTo(PreparedTaskStatus.Ready);

                model.SelectedProjectTab = 0;
                fixture.Issues = [original with { State = "closed", },];
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.IssueGate = gate;
                fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
                var refresh = model.RefreshCommand.ExecuteAsync(null);
                try
                {
                    await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(browser.FindControl<Button>("ProjectRefreshButton")!.IsEffectivelyVisible).IsFalse();
                    await Assert.That(browser.FindControl<Control>("ProjectLoadingIndicator")!.IsEffectivelyVisible).IsTrue();
                }
                finally
                {
                    gate.TrySetResult();
                    await refresh.ConfigureAwait(true);
                }

                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.FindControl<Button>("ProjectRefreshButton")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(browser.FindControl<Control>("ProjectLoadingIndicator")!.IsEffectivelyVisible).IsFalse();
                await Assert.That(model.PreparationSelection).IsEmpty();
                await Assert.That(prepareButton.IsEnabled).IsFalse();
                await model.PrepareOnlyCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(runtimeFixture.RunCalls).IsEqualTo(1);
                model.Search = "is:open";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(issueList.ItemCount).IsEqualTo(0);
                model.Search = "is:closed";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(issueList.ItemCount).IsEqualTo(0);
                await Assert.That(prepareButton.IsEnabled).IsFalse();
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Reopened production controls retain clarification and retry against the current selected Issue revision.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ReopensAndRetriesClarificationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var plan = new PlannerProposal([new(source.Issue.Id, source.Revision, [new("requirement", "Missing outcome"),]),], [], [],
            [new(source.Issue.Id, source.Revision, "requirement", "What outcome is required?"),], "Clarify");
        var runtimeFixture = new RuntimeFixture();
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(plan, PlannerJsonContext.Default.PlannerProposal),
        };
        using var runtime = runtimeFixture.CreateService();
        var path = Path.Combine(fixture.Root, "task-state");
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var service = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        var initial = await service.PrepareAsync(project, [new(source.Issue.Id, source.Revision),], false, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(initial.Status).IsEqualTo(PreparationStatus.NeedsInput);

        fixture.Issues = [source.Issue with { Body = "Clarified requirements", },];
        await fixture.Service.RefreshAsync(project, CancellationToken.None).ConfigureAwait(false);
        var current = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var completed = new PlannerProposal([new(current.Issue.Id, current.Revision, [new("requirement", "Clarified outcome"),]),],
            [new("delivery", "development", "Clarified delivery", "Clarified outcome", "Context", ["Scope",], ["TDD",],
                [new("criterion", "Result verified", "Verification"),], "main",
                [new(current.Issue.Id, current.Revision, "requirement", ["criterion",]),], [], "Delivery"),], [], [], "Resolved");
        runtimeFixture.Result = runtimeFixture.Result with
        {
            FinalResponse = JsonSerializer.Serialize(completed, PlannerJsonContext.Default.PlannerProposal),
        };
        var reopened = new TaskPreparationService(fixture.Service, new FileTaskRepository(path), agents, TimeProvider.System);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service, tasks: reopened);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                for (var attempt = 0; attempt < 100 && model.PreparationRequests.Count == 0; attempt++)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                }

                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var badge = browser.FindControl<ItemsControl>("IssueList")!.GetVisualDescendants().OfType<Button>()
                    .SingleOrDefault(button => button.Name == "IssuePreparationBadge");
                await Assert.That(badge).IsNull();
                model.SelectedPreparation = model.PreparationRequests.Single();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.PreparationDetail.Contains("What outcome is required?", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.CanRetryPreparation).IsTrue();
                await model.RetryPreparationCommand.ExecuteAsync(null).ConfigureAwait(true);
                for (var attempt = 0;
                    attempt < 200
                    && (model.ProjectTasks.Count == 0 || string.IsNullOrEmpty(model.PreparationDetail));
                    attempt++)
                {
                    await Task.Delay(25).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                }

                var task = model.ProjectTasks.Single().Task;
                await Assert.That(task.Current.Sources.Single().Source.Revision).IsEqualTo(current.Revision);
                await Assert.That(task.QueueOrder).IsNull();
                await Assert.That(model.PreparationRequests.Count).IsEqualTo(2);
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}