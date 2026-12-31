// -----------------------------------------------------------------------
// <copyright file="SamplePreparationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests.TaskDesktopTests;

internal sealed class SamplePreparationTests
{
    [Test]
    public async Task PrepareShowsSampleTasksWithoutAgentOrBranchVerificationAsync()
    {
        var previews = new TaskPreviewStore(new FileTaskRepository());
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        fixture.Issues = [fixture.Issues.Single() with { Body = "Target branch: preview-missing", },];
        fixture.UnavailableBranch = "preview-missing";
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var store = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var admitted = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var service = new SampleTaskService(fixture.Service, admitted, previews, TimeProvider.System);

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
                var check = issueList.GetVisualDescendants().OfType<CheckBox>().Single();
                check.IsChecked = true;
                check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prepare = browser.FindControl<ChoiceSplitButton>("PrepareMenuButton")!;
                await ((IAsyncRelayCommand)prepare.Command!).ExecuteAsync(null).ConfigureAwait(true);

                await Assert.That(model.ProjectTasks.Count is 2 or 3).IsTrue();
                var first = model.ProjectTasks[0];
                var firstKey = model.SelectionKey(first)!;
                await Assert.That(model.TaskDownstreamCounts[firstKey]).IsEqualTo(1);
                await Assert.That(first.Task.DisplayReference).IsEqualTo("&1");
                var managed = new ManagedIssueService(fixture.Service, new FileManagedIssueRepository(), store,
                    runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
                var resolver = new ProjectObjectResolver(fixture.Service, service, managed);
                var resolved = await resolver.ResolveAsync("&1", project, cancellation.Token).ConfigureAwait(true);
                await Assert.That(resolved.PreviewTaskId).IsEqualTo(first.Task.Id);
                await Assert.That(TaskStatusPresentation.Resolve(first)).IsEqualTo(TaskDisplayStatus.Backlog);
                var definition = first.Task.Current;
                await Assert.That(definition.TargetBranch).IsEqualTo("preview-missing");
                await Assert.That(definition.Title.StartsWith("[Sample]", StringComparison.Ordinal)).IsTrue();
                await Assert.That(definition.AcceptanceCriteria.Count).IsEqualTo(3);
                await Assert.That(definition.Scope.Count).IsGreaterThan(0);
                await Assert.That(definition.Constraints.Count).IsGreaterThan(0);
                await Assert.That(first.Task.WorkflowRevisions!.Single().Slices.Count).IsEqualTo(2);
                await Assert.That(definition.Kind).IsEqualTo("Development");
                await Assert.That(model.ProjectTasks[1].Task.Current.Prerequisites.Single().TaskId).IsEqualTo(first.Task.Id);
                var selected = fixture.Service.State.Projects.Single().Issues.Issues.Single().Reference;
                await Assert.That(definition.Sources.Single().Source).IsEqualTo(selected);

                browser.FindControl<TabControl>("ProjectTabs")!.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var list = browser.FindControl<ItemsControl>("TaskList")!;
                await Assert.That(list.ItemCount).IsEqualTo(model.ProjectTasks.Count);
                await Assert.That(model.TaskSummary.All.Single(item => item.Status == TaskDisplayStatus.Backlog).Count)
                    .IsEqualTo(model.ProjectTasks.Count);
                var rowTitle = list.GetVisualDescendants().OfType<MarkdownTitle>().First(item => item.Name == "TaskListTitle");
                await Assert.That(rowTitle.FontWeight).IsEqualTo(FontWeight.Bold);
                var action = list.GetVisualDescendants().OfType<Border>()
                    .First(item => item.Classes.Contains("taskActionGroup") && item.IsEffectivelyVisible);
                await Assert.That(action.Bounds.Height).IsEqualTo(34d);
                var buttons = action.GetVisualDescendants().OfType<Button>().ToArray();
                await Assert.That(buttons.Length).IsEqualTo(2);
                await Assert.That(buttons.All(button => button.Bounds.Height == 32 && button.FontWeight == FontWeight.Normal)).IsTrue();
                var counts = list.GetVisualDescendants().OfType<TextBlock>().Where(item => item.Name == "TaskDownstreamNumber");
                await Assert.That(counts.Single(item => ReferenceEquals(item.DataContext, first)).Text).IsEqualTo("1");
                await Assert.That(counts.Single(item => ReferenceEquals(item.DataContext, model.ProjectTasks[1])).Text).IsEqualTo("0");
                var rowBranch = list.GetVisualDescendants().OfType<Button>().First(item => item.Name == "TaskRowBranchButton");
                rowBranch.Command!.Execute(rowBranch.CommandParameter);
                await Assert.That(model.TaskBranchFilter).IsEqualTo("preview-missing");
                await Assert.That(model.IsTaskDetailOpen).IsFalse();
                model.ClearTaskSearchCommand.Execute(null);
                var clearSearch = browser.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ClearTaskSearchButton");
                await Assert.That(model.TaskFilter.Archive).IsEqualTo(ArchiveFilter.All);
                await Assert.That(clearSearch.IsVisible).IsFalse();
                model.FilterTaskBranchCommand.Execute("no-match");
                await Assert.That(model.VisibleProjectTasks).IsEmpty();
                await Assert.That(clearSearch.IsVisible).IsTrue();
                model.ClearTaskSearchCommand.Execute(null);
                await Assert.That(clearSearch.IsVisible).IsFalse();
                model.TaskFilter.SelectArchiveCommand.Execute(ArchiveFilter.Active);
                await Assert.That(clearSearch.IsVisible).IsTrue();
                model.ClearTaskSearchCommand.Execute(null);
                await Assert.That(model.TaskFilter.Archive).IsEqualTo(ArchiveFilter.All);
                await Assert.That(clearSearch.IsVisible).IsFalse();
                model.FilterTaskBranchCommand.Execute("preview-missing");
                await Assert.That(model.VisibleProjectTasks.Count).IsEqualTo(model.ProjectTasks.Count);
                browser.FindControl<Button>("TaskCanvasViewButton")!.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(model.DependencyGraph.Nodes.Count).IsEqualTo(model.ProjectTasks.Count);
                await Assert.That(model.DependencyGraph.Edges.Count).IsEqualTo(1);
                await Assert.That(list.IsEffectivelyVisible).IsFalse();
                var node = browser.GetVisualDescendants().OfType<Button>()
                    .First(button => button.DataContext is TaskGraphNode { Open: not null, });
                await Assert.That(node.Bounds.Width).IsGreaterThan(0);
                var canvasTitle = node.GetVisualDescendants().OfType<TextBlock>().Single();
                await Assert.That(canvasTitle.TextTrimming).IsEqualTo(TextTrimming.CharacterEllipsis);
                await Assert.That(canvasTitle.TextWrapping).IsEqualTo(TextWrapping.NoWrap);
                await Assert.That(canvasTitle.MaxLines).IsEqualTo(1);
                node.Command!.Execute(null);
                await Assert.That(model.IsTaskDetailOpen).IsTrue();
                model.CloseTaskDetailCommand.Execute(null);
                browser.FindControl<Button>("TaskListViewButton")!.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var title = list.GetVisualDescendants().OfType<Button>().First(button => button.Name == "TaskTitleButton");
                await Assert.That(TrimmedTextTooltip.GetEnabled(title)).IsTrue();
                title.Command!.Execute(title.CommandParameter);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.IsTaskDetailOpen).IsTrue();
                await Assert.That(model.TaskDetailTab).IsEqualTo(0);
                var detailView = browser.FindControl<TaskDetailView>("TaskDetailPage")!;
                await Assert.That(detailView.FindControl<SettingRow>("TaskTargetBranchRow")).IsNull();
                await Assert.That(detailView.FindControl<Button>("TaskTargetBranchLink")).IsNull();
                await Assert.That(detailView.FindControl<MarkdownTitle>("TaskDetailTitle")!.FontWeight).IsEqualTo(FontWeight.Bold);
                var detailStatusButton = detailView.FindControl<Button>("TaskDetailStatusButton")!;
                await Assert.That(detailStatusButton.Content is Material.Icons.Avalonia.MaterialIcon).IsTrue();
                await Assert.That(ToolTip.GetTip(detailStatusButton)?.ToString())
                    .IsEqualTo(TaskStatusPresentation.Text(TaskStatusPresentation.Resolve(model.SelectedTask!)));
                var tab = browser.GetVisualDescendants().OfType<TabControl>().Single(item => item.Name == "TaskDetailTabs");
                await Assert.That(TabHeaderText((TabItem)tab.Items[0]!)).IsEqualTo(Localization.Tasks.Overview);
                await Assert.That(model.TaskDetailSources.Single().Snapshot!.Issue.Title).IsEqualTo("Work");
                await Assert.That(model.TaskDetailAcceptance.All(item => item.Sources.Count > 0)).IsTrue();
                await Assert.That(model.HasDefinitionHistory).IsFalse();
                await Assert.That(TabHeaderText((TabItem)tab.Items[1]!)).IsEqualTo(Localization.Tasks.Implementation);
                await Assert.That(TabHeaderText((TabItem)tab.Items[2]!)).IsEqualTo(Localization.Tasks.AcceptanceCriteria);
                await Assert.That(TabHeaderText((TabItem)tab.Items[3]!)).IsEqualTo(Localization.Tasks.RelatedWork);
                await Assert.That(TabHeaderText((TabItem)tab.Items[4]!)).IsEqualTo(Localization.Tasks.Workflow);
                await Assert.That(TabHeaderText((TabItem)tab.Items[5]!)).IsEqualTo(Localization.Tasks.Delivery);
                await Assert.That(model.TaskSummary.ActiveTotal).IsEqualTo(model.ProjectTasks.Count);
                await Assert.That(model.SelectedTask?.Blocker).IsNull();
                await Assert.That(model.ProjectTasks.All(item => item.Task.Current.Kind == "Development")).IsTrue();

                tab.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(model.WorkflowGroups.Count).IsGreaterThan(1);
                var group = model.WorkflowGroups[1];
                var groupButton = browser.GetVisualDescendants().OfType<Button>()
                    .Single(button => ReferenceEquals(button.DataContext, group) && button.Classes.Contains("workflowGroupHeader"));
                groupButton.Command!.Execute(groupButton.CommandParameter);
                await Assert.That(model.SelectedWorkflowGroup).IsSameReferenceAs(group);
                await Assert.That(model.SelectedWorkflowStage).IsNull();
                group.IsExpanded = false;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(browser.GetVisualDescendants().OfType<Button>().Any(button =>
                    button.IsEffectivelyVisible && group.Stages.Any(stage => ReferenceEquals(button.DataContext, stage))
                    && button.Classes.Contains("workflowCard"))).IsFalse();
                group.IsExpanded = true;
                Dispatcher.UIThread.RunJobs();
                var stageButton = browser.GetVisualDescendants().OfType<Button>()
                    .First(button => button.DataContext is TaskWorkflowStageItem { IsSelected: false, });
                stageButton.Command!.Execute(stageButton.CommandParameter);
                await Assert.That(model.SelectedWorkflowStage).IsSameReferenceAs((TaskWorkflowStageItem)stageButton.DataContext!);
                tab.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();

                model.OpenTaskDetail(model.ProjectTasks[1]);
                await Assert.That(model.CanEditTaskDefinition).IsTrue();
                model.DefinitionEditor!.Objective = "Owner-edited sample objective.";
                var editedTaskId = model.SelectedTask!.Task.Id;
                model.OpenTaskDetail(model.ProjectTasks[0]);
                model.OpenTaskDetail(model.ProjectTasks.Single(item => item.Task.Id == editedTaskId));
                await Assert.That(model.DefinitionEditor!.Objective).IsEqualTo("Owner-edited sample objective.");
                await model.SaveTaskDefinitionCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.SelectedTask!.Task.Current.Objective).IsEqualTo("Owner-edited sample objective.");
                await Assert.That(model.SelectedTask.Task.Current.Revision).IsEqualTo(2);
                await Assert.That(model.TaskDetailAcceptance.All(item => item.Sources.Count > 0)).IsTrue();
                var dependency = model.TaskDetailDependencies.Single();
                await Assert.That(dependency.CanOpen).IsTrue();
                model.OpenTaskPrerequisiteCommand.Execute(dependency.Prerequisite);
                await Assert.That(model.SelectedTask!.Task.Id).IsEqualTo(first.Task.Id);
                await model.OpenTaskSourceCommand.ExecuteAsync(model.TaskDetailSources.Single()).ConfigureAwait(true);
                await Assert.That(model.IsIssueDetailOpen).IsTrue();
                await Assert.That(model.IssueDetailSource?.Issue.Title).IsEqualTo("Work");

                var workflow = first.Task.WorkflowRevisions!.Single();
                var now = TimeProvider.System.GetUtcNow();
                var needsInput = new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.NeedsInput, TaskWorkflowActor.Human,
                    now, now.AddSeconds(5), null, "Sample owner decision", []);
                var staged = workflow with
                {
                    Stages = [workflow.Stages[0] with { Attempts = [needsInput,], }, .. workflow.Stages.Skip(1),],
                };
                await Assert.That(new TaskWorkflowStageItem(staged.Stages[0]).DurationText).IsEqualTo("00:00:05");
                var waiting = first.Task with { QueueOrder = 1, WorkflowRevisions = [staged,], };
                await Assert.That(TaskStatusPresentation.Resolve(waiting)).IsEqualTo(TaskDisplayStatus.NeedsInput);
                await Assert.That(TaskStatusPresentation.Resolve(first with { Task = waiting, Status = PreparedTaskStatus.Ready, }))
                    .IsEqualTo(TaskDisplayStatus.NeedsInput);
                var queued = first.Task with { QueueOrder = 1, };
                var blockedAuthority = first with
                {
                    Task = queued,
                    Status = PreparedTaskStatus.Blocked,
                    Blocker = "Target revision changed.",
                    IsSample = false,
                };
                await Assert.That(TaskStatusPresentation.Resolve(blockedAuthority)).IsEqualTo(TaskStatusPresentation.Resolve(queued));
                var blockedTooltip = new TaskDisplayStatusConverter().Convert(
                    blockedAuthority, typeof(string), "Tooltip", System.Globalization.CultureInfo.InvariantCulture) as string;
                await Assert.That(blockedTooltip?.Contains("Target revision changed.", StringComparison.Ordinal) == true).IsTrue();
                var historicalRunning = staged with
                {
                    Stages = [staged.Stages[0] with
                    {
                        Attempts = [needsInput with { State = TaskWorkflowAttemptState.Running, FinishedAt = null, },],
                    }, .. staged.Stages.Skip(1),],
                };
                var unconfirmedExecution = queued with { WorkflowRevisions = [historicalRunning,], };
                await Assert.That(TaskStatusPresentation.Resolve(unconfirmedExecution)).IsEqualTo(TaskDisplayStatus.Queued);
                var failedAttempt = needsInput with { State = TaskWorkflowAttemptState.Failed, };
                var failedWorkflow = workflow with
                {
                    Stages = [workflow.Stages[0] with { Attempts = [failedAttempt,], }, .. workflow.Stages.Skip(1),],
                };
                var failedTask = queued with { WorkflowRevisions = [failedWorkflow,], };
                await Assert.That(TaskStatusPresentation.Resolve(failedTask)).IsEqualTo(TaskDisplayStatus.Failed);
                await Assert.That(TaskStatusPresentation.PrimaryAction(failedTask)).IsEqualTo(TaskControlAction.Start);

                var statusFlowButton = browser.FindControl<Button>("TaskStatusFlowButton")!;
                await Assert.That(statusFlowButton.Flyout is WorkspaceFlyout { Content: TaskStatusDiagramView, }).IsTrue();
                await Assert.That(statusFlowButton.Content is Material.Icons.Avalonia.MaterialIcon
                {
                    Kind: Material.Icons.MaterialIconKind.StateMachine,
                }).IsTrue();
                await Assert.That(detailStatusButton.Flyout is WorkspaceFlyout { Content: TaskStatusDiagramView, }).IsTrue();
                var mainWindow = new MainWindow();
                var summaryButton = mainWindow.StatusBar.FindControl<Button>("TaskStatusSummaryButton")!;
                var summaryFlyout = (WorkspaceFlyout)summaryButton.Flyout!;
                await Assert.That(summaryFlyout.EnsureContent(summaryButton) is Control summaryContent
                    && summaryContent.GetVisualDescendants().OfType<TaskStatusDiagramView>().Any()).IsFalse();
                var diagram = (TaskStatusDiagramView)((WorkspaceFlyout)detailStatusButton.Flyout!).Content!;
                diagram.InspectStatus(TaskDisplayStatus.Failed);
                await Assert.That(diagram.InspectedStatus).IsEqualTo(TaskDisplayStatus.Failed);

                await service.QueueAsync(project, first.Task.Id, cancellation.Token).ConfigureAwait(true);
                await service.ControlAsync(project, first.Task.Id, TaskControlAction.Pause, cancellation.Token).ConfigureAwait(true);
                var paused = await service.ReadAsync(project, cancellation.Token).ConfigureAwait(true);
                await Assert.That(paused.Tasks.Single(item => item.Task.Id == first.Task.Id).Status).IsEqualTo(PreparedTaskStatus.Paused);
                await service.ControlAsync(project, first.Task.Id, TaskControlAction.Cancel, cancellation.Token).ConfigureAwait(true);
                var reopened = new SampleTaskService(fixture.Service, admitted,
                    new TaskPreviewStore(new FileTaskRepository()), TimeProvider.System);
                var restored = await reopened.ReadAsync(project, cancellation.Token).ConfigureAwait(true);
                var restoredEdit = restored.Tasks.Single(item => item.Task.Id == editedTaskId);
                await Assert.That(restoredEdit.Task.Current.Revision).IsEqualTo(2);
                await Assert.That(restoredEdit.Task.Current.Objective).IsEqualTo("Owner-edited sample objective.");
                await Assert.That(restored.Tasks.Single(item => item.Task.Id == first.Task.Id).Status)
                    .IsEqualTo(PreparedTaskStatus.Cancelled);
                await Assert.That(File.Exists(Path.Combine(fixture.Checkout, ".devagents", "tasks", "preview.json"))).IsTrue();
                var catalog = await fixture.Service.ReadCatalogPreviewAsync(fixture.Root, cancellation.Token).ConfigureAwait(true);
                await Assert.That(catalog.Projects.Single().Tasks.Count).IsEqualTo(model.ProjectTasks.Count);
                await Assert.That(catalog.Projects.Single().Tasks.Single(item => item.Id == first.Task.Id).LastControlAction)
                    .IsEqualTo(TaskControlAction.Cancel);
                await Assert.That((await admitted.ReadAsync(project, cancellation.Token).ConfigureAwait(true)).Tasks).IsEmpty();
                var again = await service.PrepareGroupedInWorkspaceAsync(fixture.Root,
                    fixture.Service.State.Projects.Single().Registration.ProjectStateId, project, [selected,], true, cancellation.Token)
                    .ConfigureAwait(true);
                var after = await service.ReadAsync(project, cancellation.Token).ConfigureAwait(true);
                await Assert.That(after.Tasks.Count).IsEqualTo(catalog.Projects.Single().Tasks.Count + again.Single().TaskIds.Count);
                await Assert.That(after.Tasks.Where(item => again.Single().TaskIds.Contains(item.Task.Id))
                    .All(item => item.Status is PreparedTaskStatus.Ready or PreparedTaskStatus.Blocked)).IsTrue();
                var blockedSample = after.Tasks.FirstOrDefault(item => again.Single().TaskIds.Contains(item.Task.Id)
                    && item.Status == PreparedTaskStatus.Blocked);
                if (blockedSample is not null)
                {
                    await Assert.That(blockedSample.CanPause).IsFalse();
                    await Assert.That(blockedSample.CanQueue).IsFalse();
                    await Assert.That(blockedSample.CanCancel).IsTrue();
                    await Assert.That(() => service.ControlAsync(project, blockedSample.Task.Id,
                        TaskControlAction.Pause, cancellation.Token)).Throws<InvalidOperationException>();
                }

                await Assert.That(after.Tasks.Any(item => again.Single().TaskIds.Contains(item.Task.Id)
                    && TaskStatusPresentation.Resolve(item) == TaskDisplayStatus.NeedsInput)).IsTrue();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                model.SelectGroupCommand.Execute(model.Groups.Single());
                Dispatcher.UIThread.RunJobs();
                model.SelectedProjectTab = 1;
                model.AggregateTasks = [new("repo", "repo", "owner/repo", first.Task, firstKey, title.Command!),];
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var projectLabel = browser.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Name == "TaskProjectLabel"
                    && item.IsEffectivelyVisible);
                await Assert.That(projectLabel.FontWeight).IsEqualTo(FontWeight.Normal);
                await Assert.That(projectLabel.Text).IsEqualTo("repo");
                var projectButton = projectLabel.GetVisualAncestors().OfType<Button>().First();
                await Assert.That(ToolTip.GetTip(projectButton)).IsEqualTo("owner/repo");
                projectButton.Command!.Execute(projectButton.CommandParameter);
                await Assert.That(model.TaskProjectFilter).IsEqualTo("repo");
                await Assert.That(runtimeFixture.RunCalls).IsEqualTo(0);
                return true;
            }
            finally
            {
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static string? TabHeaderText(TabItem item)
    {
        return item.Header switch
        {
            string text => text,
            Panel panel => panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text,
            _ => null,
        };
    }
}