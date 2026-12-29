// -----------------------------------------------------------------------
// <copyright file="DesktopBuildTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
#endif

using DevAgents.Application.Contracts.Services;
#if DEBUG
using DevAgents.Application.Runtimes;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Agents;
#endif

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Tests;

internal sealed class DesktopBuildTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task DesktopConfigurationSelectsInstanceAndDataPolicyAsync()
    {
        var first = DevAgentsComposition.CreateDesktop();
        await using var lifetime = first.ConfigureAwait(false);
#if DEBUG
        var second = DevAgentsComposition.CreateDesktop();
        await using var otherLifetime = second.ConfigureAwait(false);
        await Assert.That(first.GetService<ISingleInstanceCoordinator>()).IsNull();
        await Assert.That(first.GetService<IApplicationUpdateService>()).IsNull();
        await Assert.That(first.GetService<INotificationService>()).IsNull();
        await Assert.That(first.GetRequiredService<IRuntimeService>()).IsTypeOf<RuntimeService>();
        await Assert.That(first.GetServices<IAgentRuntime>().OfType<CodexAgentRuntime>().Any()).IsTrue();
        var runtimePath = first.GetRequiredService<RuntimePreferenceStoreOptions>().Path;
        await Assert.That(runtimePath).EndsWith(Path.Combine("Debug", "runtime.json"));
        var workspace = first.GetRequiredService<IWorkspaceService>();
        var project = workspace.State.Projects[0].Registration;
        var tasks = first.GetRequiredService<ITaskService>();
        await Assert.That(tasks.IsPreview).IsTrue();
        var sample = await tasks.ReadAsync(project.Identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(sample.Tasks.Count).IsGreaterThan(0);
        var chat = first.GetRequiredService<IChatService>();
        var initial = await chat.ReadAggregateAsync(new(), CancellationToken.None).ConfigureAwait(false);
        var changed = await chat.SendAggregateAsync(new(), "First window only", CancellationToken.None).ConfigureAwait(false);
        var isolated = await second.GetRequiredService<IChatService>()
            .ReadAggregateAsync(new(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(changed.Messages.Count).IsEqualTo(initial.Messages.Count + 1);
        await Assert.That(isolated.Messages.Count).IsEqualTo(initial.Messages.Count);
        var other = second.GetRequiredService<IWorkspaceService>();
        await workspace.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.State.Root).IsNull();
        await Assert.That(other.State.Projects[0].Registration.Identity).IsEqualTo(project.Identity);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = second.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow() { DataContext = model, };
            using var tray = new DesktopTrayController(null, null, window, model, allowPlatformTray: false);
            await Assert.That(window.Title).Contains("Debug");
            await Assert.That(MainWindow.DebugWindowTitle("  Issue list  ")).EndsWith(" — Issue list");
            await Assert.That(MainWindow.DebugWindowTitle(" ")).IsEqualTo(MainWindow.DebugWindowTitle(null));
            await Assert.That(window.Icon).IsNotNull();
            var logo = window.FindControl<DevAgentsLogo>("TitleBarLogo");
            await Assert.That(logo?.Content).IsTypeOf<Image>();
            await Assert.That(((Image)logo!.Content!).Source).IsNotNull();
            await Assert.That(tray.TooltipText).Contains("Debug");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
#else
        await Assert.That(first.GetRequiredService<ISingleInstanceCoordinator>()).IsNotNull();
        await Assert.That(first.GetRequiredService<ITaskService>().IsPreview).IsFalse();
        await Assert.That(first.GetRequiredService<IApplicationUpdateService>()).IsNotNull();
#endif
    }

#if DEBUG
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task SampleCatalogPopulatesDefaultFiltersAndLinkedTaskDetailsAsync()
    {
        var services = DevAgentsComposition.CreateDesktop();
        await using var lifetime = services.ConfigureAwait(false);
        var workspace = services.GetRequiredService<IWorkspaceService>();
        var tasks = services.GetRequiredService<ITaskService>();
        var statuses = new HashSet<TaskDisplayStatus>();
        await Assert.That(workspace.State.Projects.Count).IsGreaterThanOrEqualTo(3);
        foreach (var project in workspace.State.Projects)
        {
            var view = await tasks.ReadAsync(project.Registration.Identity, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(view.Tasks.Count).IsGreaterThanOrEqualTo(4);
            foreach (var row in view.Tasks)
            {
                statuses.Add(TaskStatusPresentation.Resolve(row));
                var source = row.Task.Current.Sources.Single().Source;
                await Assert.That(project.Issues.Issues.Any(issue => issue.Reference == source)).IsTrue();
                await Assert.That(tasks.IsTaskRunning(project.Registration.ProjectStateId, row.Task.Id)).IsEqualTo(row.IsRunning);
            }
        }

        await Assert.That(statuses.Count).IsGreaterThanOrEqualTo(8);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var model = new WorkspaceViewModel(services.GetRequiredService<IChatService>(), runtime, workspace,
                services.GetRequiredService<IAppearanceService>(), tasks, services.GetRequiredService<IManagedIssueService>());
            var browser = model.Browser;
            var window = new MainWindow()
            {
                DataContext = model,
                Width = 1060,
                Title = MainWindow.DebugWindowTitle("#161 · Projects & Tasks"),
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            window.Show();
            try
            {
                while (browser.IsCatalogLoading || browser.VisibleIssues.Count < 6 || browser.VisibleObservedReviews.Count < 3
                    || browser.VisibleAggregateTasks.Count < 8)
                {
                    await Task.Delay(20, timeout.Token).ConfigureAwait(true);
                }

                await Assert.That(browser.VisibleAggregateTasks.Any(item => item.IsRunning)).IsTrue();
                var issue = browser.VisibleIssues[0];
                await browser.OpenScopeIssueAsync(issue).ConfigureAwait(true);
                await Assert.That(browser.IsIssueDetailOpen).IsTrue();
                await Assert.That(browser.SelectedIssue?.Issue.Id).IsEqualTo(issue.Issue.Id);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var crumbs = window.FindControl<ItemsControl>("HeaderBreadcrumbs")!;
                var actions = window.FindControl<StackPanel>("TitleBarActions")!;
                await Assert.That(crumbs.IsEffectivelyVisible).IsTrue();
                await Assert.That(crumbs.ItemCount).IsGreaterThanOrEqualTo(3);
                await Assert.That(crumbs.Bounds.Width).IsGreaterThan(0);
                var end = crumbs.TranslatePoint(new Point(crumbs.Bounds.Width, 0), window)!.Value;
                await Assert.That(end.X).IsLessThan(actions.TranslatePoint(default, window)!.Value.X);
                model.HeaderBreadcrumbs[^2].Navigate!.Execute(null);
                await Assert.That(browser.IsIssueDetailOpen).IsFalse();
                await Assert.That(browser.IsViewingWorkspace).IsTrue();
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
#endif
}