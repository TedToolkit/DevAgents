// -----------------------------------------------------------------------
// <copyright file="WorkspaceSelectionTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class WorkspaceSelectionTests
{
    private static readonly string[] _sortOrders = ["created-asc", "updated-desc",];

    [Test]
    public async Task IssueSelectionWaitsForLatestSearchAsync()
    {
        using var fixture = new WorkspaceFixture();
        var seed = fixture.Issues.Single();
        fixture.Issues = Enumerable.Range(1, 128).Select(id => seed with
        {
            Id = id,
            Number = id,
            Title = id <= 12 ? "matching subset" : "matching",
            Url = new($"https://github.com/owner/repo/issues/{id}"),
        }).ToArray();
        await fixture.RegisterAsync().ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var entry = browser.Groups.Single().AllProjects.Single();
                browser.SelectEntryCommand.Execute(entry);
                browser.SelectedProjectTab = ProjectTabIndex.ISSUES;
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                await entry.Content.FilterWork.ConfigureAwait(true);
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (browser.VisibleIssues.Count != 128 && DateTime.UtcNow < deadline)
                {
                    await Task.Delay(20).ConfigureAwait(true);
                }

                await Assert.That(browser.VisibleIssues.Count).IsEqualTo(128);
                var survivor = browser.VisibleIssues.Single(issue => issue.Issue.Id == 1);
                browser.ToggleAllCommand.Execute(null);
                await Assert.That(browser.SelectedCount).IsEqualTo(128);

                // Filter generations await their predecessor before computing results.
                entry.Content.FilterWork = gate.Task;
                browser.Search = "matching";
                browser.Search = "subset";
                await Assert.That(browser.HasMatches).IsFalse();
                browser.ToggleAllCommand.Execute(null);
                await Assert.That(browser.SelectedCount).IsEqualTo(0);
                browser.ToggleRowCommand.Execute(survivor);
                await Assert.That(browser.SelectedCount).IsEqualTo(0);

                gate.SetResult();
                await entry.Content.FilterWork.ConfigureAwait(true);
                await Assert.That(browser.VisibleIssues.Count).IsEqualTo(12);
                await Assert.That(browser.SelectedCount).IsEqualTo(0);
                await Assert.That(browser.AllSelected).IsFalse();
                browser.ToggleAllCommand.Execute(null);
                await Assert.That(browser.SelectedCount).IsEqualTo(12);
                await Assert.That(browser.AllSelected).IsTrue();
                await Assert.That(browser.IsRowSelected(survivor)).IsTrue();
            }
            finally
            {
                gate.TrySetResult();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [Arguments(ProjectTabIndex.ISSUES, false)]
    [Arguments(ProjectTabIndex.ISSUES, true)]
    [Arguments(ProjectTabIndex.TASKS, false)]
    [Arguments(ProjectTabIndex.TASKS, true)]
    [Arguments(ProjectTabIndex.REVIEWS, false)]
    [Arguments(ProjectTabIndex.REVIEWS, true)]
    public Task SelectAllTracksFilteredRowsAsync(int tab, bool aggregate)
    {
        return CheckFilteredRowsAsync(tab, aggregate, false);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public Task PreparingIssueCanBeDeselectedAfterSelectAllAsync(bool aggregate)
    {
        return CheckFilteredRowsAsync(ProjectTabIndex.ISSUES, aggregate, true);
    }

    private static async Task CheckFilteredRowsAsync(int tab, bool aggregate, bool preparingFirst)
    {
        var store = new FileTaskRepository();
        var previews = new TaskPreviewStore(store);
        using var fixture = new WorkspaceFixture(taskPreviews: previews);
        var seed = fixture.Issues.Single();
        var ids = Enumerable.Range(1, 120).ToArray();
        fixture.Issues = ids.Select(id => seed with
        {
            Id = id,
            Number = id,
            Title = Title(id),
            Url = new($"https://github.com/owner/repo/issues/{id}"),
        }).ToArray();
        fixture.PullRequests = ids.Select(id => new NativePullRequest(id, id, Title(id), "Body",
            new($"https://github.com/owner/repo/pull/{id}"), "open", "feature", "development", $"sha{id}",
            false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow)).ToArray();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var state = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var tasks = ids.Select(id => WorkspaceFixture.CreatePreviewTask(id, Title(id))).ToArray();
        await store.UpdatePreviewAsync(state, project, fixture.Checkout, view => (view with { Tasks = tasks, }, true),
            CancellationToken.None).ConfigureAwait(false);
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var admitted = new TaskPreparationService(fixture.Service, store, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);
        var samples = new SampleTaskService(fixture.Service, admitted, previews, TimeProvider.System);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service, tasks: samples);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 1100, Height = 650, };
            window.Show();
            try
            {
                if (aggregate)
                {
                    browser.ShowApplicationHomeCommand.Execute(null);
                }
                else
                {
                    browser.SelectEntryCommand.Execute(browser.Groups.Single().AllProjects.Single());
                }

                browser.SelectedProjectTab = tab;
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                Layout(window);
                var name = tab switch
                {
                    ProjectTabIndex.ISSUES => "IssuesScrollViewer",
                    ProjectTabIndex.REVIEWS => "ReviewsScrollViewer",
                    _ => aggregate ? "AggregateTasksScrollViewer" : "ProjectTasksScrollViewer",
                };
                var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == name);
                var list = (ProjectRowList)scroll.Content!;
                await WaitForRowsAsync(list, 120).ConfigureAwait(true);
                Search(browser, tab, "matching");
                await WaitForRowsAsync(list, 100).ConfigureAwait(true);
                Layout(window);

                // Tune the viewport for each template, including the panel's overscan.
                for (var attempt = 0; attempt < 20; attempt++)
                {
                    var realized = list.GetRealizedContainers().Count();
                    if (realized == 15)
                    {
                        break;
                    }

                    window.Height += (15 - realized) * 24;
                    Layout(window);
                }

                await Assert.That(list.GetRealizedContainers().Count()).IsEqualTo(15);
                var headers = view.GetVisualDescendants().OfType<CheckBox>()
                    .Where(box => box.IsEffectivelyVisible && !list.IsVisualAncestorOf(box) && box.IsThreeState).ToArray();
                await Assert.That(headers.Length).IsEqualTo(1);
                var header = headers.Single();
                await Assert.That(header.IsEffectivelyEnabled).IsTrue();
                await Assert.That(header.IsChecked).IsFalse();

                var rows = list.GetVisualDescendants().OfType<CheckBox>().Where(box => box.IsEffectivelyVisible).ToArray();
                await Assert.That(rows.Length).IsGreaterThan(0);
                await Assert.That(rows.Length).IsLessThan(100);
                var matches = list.Items.Cast<object>().ToArray();
                if (preparingFirst)
                {
                    var issue = (ObservedIssue)matches[0];
                    browser.PreparationQueue = new(1, 0, [new(Guid.NewGuid(), "repo", project, [issue.Reference,], false,
                        TaskPreparationGranularity.Auto, true, DateTimeOffset.UtcNow, Stage: PreparationStage.Generating),]);
                    Layout(window);
                    await Assert.That(browser.PreparationFor(issue).Disabled).IsTrue();
                }

                await CheckAsync(0, false).ConfigureAwait(true);
                var focus = (browser.SelectedIssue, browser.SelectedTask, browser.SelectedObservedReview);
                Click(window, header);
                await CheckAsync(100, true).ConfigureAwait(true);
                var first = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<CheckBox>().Single();
                await Assert.That(first.IsEffectivelyEnabled).IsTrue();
                Click(window, first);
                await CheckAsync(99, null).ConfigureAwait(true);
                if (preparingFirst)
                {
                    var row = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<CheckBox>().Single();
                    Click(window, row);
                    await CheckAsync(100, true).ConfigureAwait(true);
                    return true;
                }

                await Assert.That((browser.SelectedIssue, browser.SelectedTask, browser.SelectedObservedReview)).IsEqualTo(focus);
                if (tab is ProjectTabIndex.ISSUES or ProjectTabIndex.REVIEWS)
                {
                    foreach (var sort in _sortOrders)
                    {
                        Search(browser, tab, $"matching sort:{sort}");
                        await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                        Layout(window);
                        await CheckAsync(99, null).ConfigureAwait(true);
                    }
                }

                PressSpace(window, header);
                await CheckAsync(100, true).ConfigureAwait(true);
                var clear = view.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible
                    && button.Name?.Contains("ClearSelection", StringComparison.Ordinal) == true);
                Click(window, clear);
                await CheckAsync(0, false).ConfigureAwait(true);
                Click(window, header);
                Search(browser, tab, "subset");
                await WaitForRowsAsync(list, 12).ConfigureAwait(true);
                Layout(window);
                await CheckAsync(0, false).ConfigureAwait(true);
                Click(window, header);
                await Assert.That(header.IsChecked).IsTrue();
                browser.SelectedProjectTab = tab == ProjectTabIndex.TASKS ? ProjectTabIndex.ISSUES : ProjectTabIndex.TASKS;
                browser.SelectedProjectTab = tab;
                Layout(window);
                await CheckAsync(0, false).ConfigureAwait(true);
                Click(window, header);
                await Assert.That(header.IsChecked).IsTrue();
                if (aggregate)
                {
                    browser.SelectEntryCommand.Execute(browser.Groups.Single().AllProjects.Single());
                    browser.ShowApplicationHomeCommand.Execute(null);
                }
                else
                {
                    browser.ShowApplicationHomeCommand.Execute(null);
                    browser.SelectEntryCommand.Execute(browser.Groups.Single().AllProjects.Single());
                }

                browser.SelectedProjectTab = tab;
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                Layout(window);
                await Assert.That(header.IsChecked).IsFalse();
                Search(browser, tab, "absent");
                await WaitForRowsAsync(list, 0).ConfigureAwait(true);
                Layout(window);
                await Assert.That(header.IsEffectivelyEnabled).IsFalse();
                await Assert.That(header.IsChecked).IsFalse();

                async Task CheckAsync(int count, bool? expected)
                {
                    await Assert.That(header.IsChecked).IsEqualTo(expected);
                    var label = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.IsEffectivelyVisible
                        && text.Name?.Contains("SelectedCount", StringComparison.Ordinal) == true);
                    await Assert.That(label.Text).IsEqualTo(count.ToString(System.Globalization.CultureInfo.CurrentCulture));
                    var selected = new HashSet<object>();
                    for (var index = 0; index < list.ItemCount; index++)
                    {
                        if (list.ContainerFromIndex(index) is null)
                        {
                            list.ScrollIntoView(index);
                            Layout(window);
                        }

                        var box = list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<CheckBox>().Single();
                        if (box.IsChecked == true)
                        {
                            selected.Add(box.DataContext!);
                        }
                    }

                    await Assert.That(selected.Count).IsEqualTo(count);
                    await Assert.That(selected.SetEquals(matches.Skip(matches.Length - count))).IsTrue();
                    if (preparingFirst)
                    {
                        var eligible = matches.Skip(1).Cast<ObservedIssue>().Where(issue => selected.Contains(issue));
                        await Assert.That(browser.PreparationSelection).IsEquivalentTo(eligible.ToArray());
                    }

                    scroll.ScrollToHome();
                    Layout(window);
                }
            }
            finally
            {
                window.Close();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task AggregateTaskSelectionSurvivesReorderingAndReconcilesByProjectAsync()
    {
        using var fixture = new WorkspaceFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service) { IsOpen = true, };
            browser.SelectedProjectTab = ProjectTabIndex.TASKS;
            var opened = false;
            var command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => opened = true);
            AggregateTaskItem CreateTask(int project)
            {
                return new($"group/project-{project}", $"project-{project}", $"owner/group/project-{project}",
                    new(7, [new(1, "development", "Task", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),],
                        null), new(fixture.Root, Guid.NewGuid(), new(RepositoryPlatform.GitHub, new("https://api.github.com"), project), 7),
                    command);
            }

            var first = CreateTask(1);
            var second = CreateTask(2);
            var arrival = CreateTask(3);
            browser.AggregateTasks = [first, second,];
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 1100, Height = 650, };
            window.Show();
            try
            {
                Layout(window);
                var scroll = view.FindControl<ScrollViewer>("AggregateTasksScrollViewer")!;
                var list = (ProjectRowList)scroll.Content!;
                CheckBox[] Rows()
                {
                    return list.GetVisualDescendants().OfType<CheckBox>().Where(box => box.IsEffectivelyVisible).ToArray();
                }

                await Assert.That(list.ItemCount).IsEqualTo(2);
                await Assert.That(Rows().Length).IsEqualTo(2);
                Click(window, Rows().Single(box => ReferenceEquals(box.DataContext, first)));
                await Assert.That(opened).IsFalse();
                await Assert.That(Rows().Single(box => ReferenceEquals(box.DataContext, second)).IsChecked).IsFalse();
                browser.AggregateTasks = [second, first,];
                Layout(window);
                await Assert.That(Rows().Single(box => ReferenceEquals(box.DataContext, first)).IsChecked).IsTrue();
                Click(window, Rows().Single(box => ReferenceEquals(box.DataContext, second)));
                var header = view.GetVisualDescendants().OfType<CheckBox>().Single(box => box.IsEffectivelyVisible && box.IsThreeState);
                await Assert.That(header.IsChecked).IsTrue();
                var updated = second with { ProjectName = "Renamed", };
                browser.AggregateTasks = [updated, arrival,];
                Layout(window);
                await Assert.That(header.IsChecked).IsNull();
                await Assert.That(Rows().Single(box => ReferenceEquals(box.DataContext, updated)).IsChecked).IsTrue();
                await Assert.That(Rows().Single(box => ReferenceEquals(box.DataContext, arrival)).IsChecked).IsFalse();
                browser.AggregateTasks = [first, updated, updated with { ProjectName = "Alias", },];
                Layout(window);
                await Assert.That(Rows().Single(box => ReferenceEquals(box.DataContext, first)).IsChecked).IsFalse();
                Click(window, header);
                var count = view.GetVisualDescendants().OfType<TextBlock>().Single(text => text.IsEffectivelyVisible
                    && text.Name?.Contains("SelectedCount", StringComparison.Ordinal) == true);
                await Assert.That(count.Text).IsEqualTo("2");
                browser.FilterTaskProjectCommand.Execute(second.ProjectPath);
                Layout(window);
                await Assert.That(header.IsChecked).IsFalse();
                await Assert.That(count.Text).IsEqualTo("0");
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SwitchingProjectsClearsSelectionEvenWhenIssueNumbersMatchAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.PullRequests = Enumerable.Range(1, 64).Select(id => new NativePullRequest(id, id, "Review", "Body",
            new($"https://github.com/owner/repo/pull/{id}"), "open", "feature", "development", $"sha{id}",
            false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow)).ToArray();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var original = fixture.Repository;
        fixture.PullRequests = fixture.PullRequests.Select(pr => pr with
        {
            Id = pr.Id + 64,
            Url = new($"https://github.com/owner/other/pull/{pr.Number}"),
        }).ToArray();
        fixture.RepositoryById = id => id == original.Id ? original : fixture.Repository;
        fixture.RemoteFullName = "owner/other";
        fixture.Repository = original with { Id = 43, FullName = fixture.RemoteFullName, };
        var checkout = Directory.CreateDirectory(Path.Combine(fixture.Root, "other"));
        await fixture.Service.RegisterAsync(checkout.FullName, "origin",
            fixture.Service.State.Connections.Single().Connection.Id, false, CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = browser.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = browser, };
            var window = new Window() { Content = view, Width = 1100, Height = 650, };
            window.Show();
            try
            {
                var projects = browser.Groups.SelectMany(group => group.AllProjects).ToArray();
                await Assert.That(projects.Length).IsEqualTo(2);
                browser.ShowApplicationHomeCommand.Execute(null);
                browser.SelectedProjectTab = ProjectTabIndex.REVIEWS;
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                Layout(window);
                var reviewScroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                    .Single(item => item.Name == "ReviewsScrollViewer");
                await WaitForRowsAsync((ProjectRowList)reviewScroll.Content!, 128).ConfigureAwait(true);
                browser.ReviewSearch = "Review";
                var pending = browser.AggregateReviewFilterWork;
                browser.SelectEntryCommand.Execute(projects[0]);
                browser.SelectedProjectTab = ProjectTabIndex.REVIEWS;
                browser.ReviewSearch = "Review";
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(64);
                await pending.ConfigureAwait(true);
                await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                await Assert.That(browser.VisibleObservedReviews.Count).IsEqualTo(64);
                browser.ToggleAllCommand.Execute(null);
                await Assert.That(browser.SelectedCount).IsEqualTo(64);

                for (var visit = 0; visit < 3; visit++)
                {
                    browser.SelectEntryCommand.Execute(projects[visit % 2]);
                    browser.SelectedProjectTab = ProjectTabIndex.ISSUES;
                    await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
                    Layout(window);
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>().Single(item => item.Name == "IssuesScrollViewer");
                    await WaitForRowsAsync((ProjectRowList)scroll.Content!, 1).ConfigureAwait(true);
                    Layout(window);
                    var headers = view.GetVisualDescendants().OfType<CheckBox>()
                        .Where(box => box.IsEffectivelyVisible && box.IsThreeState).ToArray();
                    await Assert.That(headers.Length).IsEqualTo(1);
                    var header = headers.Single();
                    await Assert.That(header.IsChecked).IsFalse();
                    Click(window, header);
                    await Assert.That(header.IsChecked).IsTrue();
                }
            }
            finally
            {
                window.Close();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static string Title(int id)
    {
        return id switch
        {
            <= 12 => $"matching subset {id}",
            <= 100 => $"matching {id}",
            _ => $"excluded {id}",
        };
    }

    private static void Search(WorkspaceBrowserViewModel browser, int tab, string query)
    {
        switch (tab)
        {
            case ProjectTabIndex.ISSUES:
                browser.Search = query;
                break;

            case ProjectTabIndex.TASKS:
                browser.TaskSearch = query;
                break;

            default:
                browser.ReviewSearch = query;
                break;
        }
    }

    private static async Task WaitForRowsAsync(ProjectRowList list, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (list.ItemCount != count && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20).ConfigureAwait(true);
        }

        await Assert.That(list.ItemCount).IsEqualTo(count);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void PressSpace(Window window, Control control)
    {
        control.Focus();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Layout(window);
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Layout(window);
    }
}