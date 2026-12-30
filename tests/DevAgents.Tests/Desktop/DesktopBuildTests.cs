// -----------------------------------------------------------------------
// <copyright file="DesktopBuildTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Agents;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
#endif

using DevAgents.Application.Contracts.Services;
#if DEBUG
using DevAgents.Application.Runtimes;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Agents;
using DevAgents.Samples;
#else
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;
#endif

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Tests;

internal sealed class DesktopBuildTests
{
#if !DEBUG
    [Test]
    public async Task ReleaseAssembliesExcludeDebugDesktopAsync()
    {
        const System.Reflection.BindingFlags instance = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        const System.Reflection.BindingFlags shared = System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var executable = typeof(DevAgentsComposition);
        var infrastructure = typeof(GitTaskWorktreeManager);
        var application = typeof(Application.Tasks.TaskPreparationService).Assembly;
        await Assert.That(executable.Assembly.GetTypes().Any(type => type.Namespace == "DevAgents.Samples")).IsFalse();
        await Assert.That(executable.GetMethods(shared).SelectMany(method => method.GetParameters())
            .Any(parameter => parameter.ParameterType == typeof(Action<IServiceCollection>))).IsFalse();
        await Assert.That(application.GetType("DevAgents.Application.Tasks.DebugTaskSeed")).IsNull();
        await Assert.That(infrastructure.Assembly.GetType("DevAgents.Infrastructure.Workspaces.DebugDesktopStorage")).IsNull();
        await Assert.That(infrastructure.GetProperty("LocalOnly", instance)).IsNull();
        await Assert.That(typeof(WorkspaceHistoryStore).GetConstructors(instance).Any(ctor => ctor.GetParameters().Length > 0))
            .IsFalse();
        await Assert.That(typeof(MainWindow).GetMethod("AddDebugBadge", instance)).IsNull();
        await Assert.That(typeof(DevAgentsLogo).GetField("_debugIcon", shared)).IsNull();
    }
#endif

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
        await Assert.That(first.GetService<INotificationService>()).IsNotNull();
        await Assert.That(first.GetService<IDiagnosticsService>()).IsNotNull();
        await Assert.That(first.GetService<IDesktopPreferenceService>()).IsNotNull();
        await Assert.That(first.GetService<IChatModeRegistry>()).IsNotNull();
        await Assert.That(first.GetService<IReviewWorkflowService>()).IsNotNull();
        await Assert.That(first.GetService<IAgentActivityService>()).IsNotNull();
        await Assert.That(first.GetRequiredService<IRuntimeService>()).IsTypeOf<RuntimeService>();
        await Assert.That(first.GetServices<IAgentRuntime>().OfType<CodexAgentRuntime>().Any()).IsTrue();
        var runtimePath = first.GetRequiredService<RuntimePreferenceStoreOptions>().Path;
        await Assert.That(runtimePath).EndsWith(Path.Combine("Debug", "runtime.json"));
        var workspace = first.GetRequiredService<IWorkspaceService>();
        var project = workspace.State.Projects[0].Registration;
        var tasks = first.GetRequiredService<ITaskService>();
        await Assert.That(workspace).IsTypeOf<WorkspaceService>();
        await Assert.That(tasks).IsTypeOf<TaskPreparationService>();
        var sample = await tasks.ReadAsync(project.Identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(sample.Tasks.Count).IsGreaterThan(0);
        await Assert.That(first.GetRequiredService<IAgentExecutionGateway>()).IsTypeOf<AgentWorkflow>();
        await Assert.That(first.GetRequiredService<IChatService>()).IsTypeOf<ChatService>();
        await Assert.That(first.GetRequiredService<RuntimeService>() == first.GetRequiredService<IRuntimeService>()).IsTrue();
        var other = second.GetRequiredService<IWorkspaceService>();
        await Assert.That(workspace.State.Root).IsNotEqualTo(other.State.Root);
        await workspace.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(workspace.State.Root).IsNull();
        await Assert.That(other.State.Projects[0].Registration.Identity).IsEqualTo(project.Identity);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = second.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow() { DataContext = model, };
            using var tray = new DesktopTrayController(null, null, window, model, allowPlatformTray: false);
            await Assert.That(window.Title).IsEqualTo("");
            var badge = (Border)((DockPanel)window.Content!).Children[0];
            var content = (DockPanel)badge.Child!;
            await Assert.That(content.Children.Count).IsEqualTo(2);
            await Assert.That(content.Children[0]).IsTypeOf<Material.Icons.Avalonia.MaterialIcon>();
            var label = (TextBlock)content.Children[1];
            await Assert.That(label.TextAlignment).IsEqualTo(Avalonia.Media.TextAlignment.Left);
            await Assert.That(label.Text).Contains("Debug");
            await Assert.That(MainWindow.DebugLabel("  Issue list  ")).EndsWith("Issue list");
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
    public async Task StandaloneDebugCanOpenAndSaveNotebookFeedbackAsync()
    {
        var fixture = new RuntimeFixture();
        using var runtime = fixture.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(fixture.CreateWorkflow(runtime)));
        await using var lifetime = services.ConfigureAwait(false);
        var target = services.GetRequiredService<AgentActivityTarget>();
        var tasks = services.GetRequiredService<ITaskService>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = services.GetRequiredService<WorkspaceViewModel>();
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                var badge = (Border)((DockPanel)window.Content!).Children[0];
                await Assert.That(((DockPanel)badge.Child!).Children.OfType<Button>().Any()).IsFalse();
                while (model.Browser.IsCatalogLoading || model.Browser.VisibleAggregateTasks.Count == 0)
                {
                    await Task.Delay(20, timeout.Token).ConfigureAwait(true);
                }

                await Assert.That(await model.Browser.NavigateToActivityTargetAsync(target).ConfigureAwait(true)).IsTrue();
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(model.Browser.TaskDetailTab).IsEqualTo(5);
                var panel = window.GetVisualDescendants().OfType<TaskDeliveryView>().Single(item => item.IsEffectivelyVisible);
                var overview = panel.FindControl<Border>("DeliveryOverview")!;
                var guide = panel.FindControl<Button>("TrialGuide")!;
                await Assert.That(guide.GetVisualAncestors().Contains(overview)).IsTrue();
                await Assert.That(ToolTip.GetIsOpen(guide)).IsFalse();
                guide.Focus();
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(ToolTip.GetIsOpen(guide)).IsTrue();
                var tip = (StackPanel)ToolTip.GetTip(guide)!;
                await Assert.That(((TextBlock)tip.Children[1]).Text).IsEqualTo(model.Browser.TrialInstructions);
                var tree = panel.FindControl<TreeView>("AttachmentTree")!;
                var summary = panel.FindControl<ScrollViewer>("SummaryScroll")!;
                await Assert.That(summary.GetVisualDescendants().OfType<TaskDeliveryAttachmentsHeader>().Any()).IsFalse();
                model.Browser.Delivery.SelectDetailsModeCommand.Execute(null);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(tree.IsEffectivelyVisible).IsTrue();
                var header = panel.GetVisualDescendants().OfType<TaskDeliveryAttachmentsHeader>().Single();
                var moreAttachments = header.FindControl<Button>("MoreAttachments")!;
                var management = (MenuFlyout)moreAttachments.Flyout!;
                management.ShowAt(moreAttachments);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(management.Items.OfType<MenuItem>().Count(item => item.Command is not null)).IsEqualTo(3);
                management.Hide();
                var root = model.Browser.Delivery.ArtifactTree.OfType<TaskDeliveryArtifactGroupItem>().Single();
                await Assert.That(root.Title).IsEqualTo("DevAgents-Debug");
                await Assert.That(root.FileCount).IsEqualTo(model.Browser.SelectedTaskDelivery!.Artifacts!.FileCount);
                await Assert.That(root.Children.OfType<TaskDeliveryArtifactItem>().Any(item => item.Name == "DevAgents.exe")).IsTrue();
                var folder = tree.GetVisualDescendants().OfType<TreeViewItem>().First();
                await Assert.That(folder.IsExpanded).IsFalse();
                folder.IsExpanded = true;
                window.UpdateLayout();
                await Assert.That(folder.Items.Count).IsGreaterThan(0);
                var worktree = panel.FindControl<Button>("WorktreeButton")!;
                await Assert.That(worktree.Bounds.Width).IsLessThan(panel.Bounds.Width / 2);
                model.Browser.Delivery.SelectSummaryModeCommand.Execute(null);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                var feedback = panel.FindControl<SplitButton>("DeliveryAction")!;
                await Assert.That(feedback.IsEffectivelyVisible).IsTrue();
                var deliveryBottom = feedback.TranslatePoint(new Point(0, feedback.Bounds.Height), window)!.Value.Y;
                var deliveryHeight = feedback.Bounds.Height;
                feedback.Focus();
                var decisions = (MenuFlyout)feedback.Flyout!;
                decisions.ShowAt(feedback);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                var approval = decisions.Items.OfType<MenuItem>().Single();
                await Assert.That(approval.Header).IsEqualTo(DevAgents.Desktop.Localization.ProjectSettings.ApproveAndDeliver);
                await Assert.That(feedback.GetVisualDescendants().OfType<TextBlock>()
                    .Any(item => item.Text == DevAgents.Desktop.Localization.ProjectSettings.RequestChanges)).IsTrue();
                decisions.Hide();
                await Assert.That(ToolTip.GetIsOpen(guide)).IsFalse();
                feedback.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(SplitButton.ClickEvent));

                await Assert.That(model.Browser.SelectedProject?.Registration.LastKnownFullName).IsEqualTo("Sample/Notebook");
                await Assert.That(model.ChatScope?.TaskId).IsEqualTo(target.ObjectId);
                await Assert.That(model.CanAddDeliveryFeedback).IsTrue();
                await Assert.That(window.FindControl<Border>("FullChatEditor")!.IsVisible).IsFalse();
                await Assert.That(panel.FindControl<Border>("FeedbackHost")!.Child == window.FindControl<Border>("ChatComposer")).IsTrue();
                var prompt = window.FindControl<TextBox>("ChatPromptBox")!;
                await Assert.That(prompt.PlaceholderText).IsEqualTo(DevAgents.Desktop.Localization.ProjectSettings.DeliveryFeedback);
                await Assert.That(window.FindControl<Border>("ChatComposer")!.GetVisualDescendants().OfType<TextBlock>()
                    .Any(item => item.Text == prompt.PlaceholderText && item.TemplatedParent is null)).IsFalse();
                var delivery = model.Browser.SelectedTaskDelivery!;
                var previews = await tasks.ReadDeliveryPreviewsAsync(target.WorkspaceRoot, target.ProjectStateId,
                    target.Project, target.ObjectId!.Value, delivery.Artifacts!.BundleId!.Value, timeout.Token).ConfigureAwait(true);
                await Assert.That(previews.Single().CanRun).IsTrue();
                model.Prompt = "Change the Notebook prefix to Notes.";
                approval.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                await Assert.That(model.Browser.DecisionError).IsNotEmpty();
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Browser.FeedbackEditors.Single().DisplayText).Contains("Notes");
                await Assert.That(model.Browser.DecisionError).IsEmpty();
                var exit = window.FindControl<Button>("ExitFeedbackButton")!;
                await Assert.That(exit.IsEffectivelyVisible).IsTrue();
                exit.Command!.Execute(exit.CommandParameter);
                await Assert.That(model.IsComposingFeedback).IsFalse();
                await Assert.That(feedback.IsVisible).IsTrue();
                var view = await tasks.ReadAsync(target.Project, timeout.Token).ConfigureAwait(true);
                var current = view.Tasks.Single(row => row.Task.Id == target.ObjectId).Task.Delivery!;
                await Assert.That(current.PendingFeedback).Contains("Notes");
                await Assert.That(current.ApprovalRequestId).IsEqualTo(delivery.ApprovalRequestId);
                var calendar = services.GetRequiredService<IWorkspaceService>().State.Projects
                    .Single(item => item.Registration.LastKnownFullName == "Sample/Calendar").Registration;
                var waiting = new AgentActivityTarget(target.WorkspaceRoot, calendar.ProjectStateId, calendar.Identity,
                    calendar.LastKnownFullName, ProjectObjectKind.Task, 4);
                await Assert.That(await model.Browser.NavigateToActivityTargetAsync(waiting).ConfigureAwait(true)).IsTrue();
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(model.Browser.TaskDetailTab).IsEqualTo(TaskDetailTabIndex.WORKFLOW);
                model.Browser.TaskDetailTab = TaskDetailTabIndex.OVERVIEW;
                model.Browser.OpenTaskDetailCommand.Execute(model.Browser.SelectedTask);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(model.Browser.TaskDetailTab).IsEqualTo(TaskDetailTabIndex.WORKFLOW);
                await Assert.That(model.Browser.SelectedWorkflowStage?.Latest?.State).IsEqualTo(TaskWorkflowAttemptState.NeedsInput);
                var workflow = window.GetVisualDescendants().OfType<TaskWorkflowView>().Single(item => item.IsEffectivelyVisible);
                var taskDetail = workflow.FindAncestorOfType<TaskDetailView>()!;
                var composer = taskDetail.FindControl<Border>("WorkflowNeedsInputComposer")!;
                await Assert.That(composer.IsEffectivelyVisible).IsTrue();
                await Assert.That(model.Browser.WorkflowNeedsInputReason)
                    .IsEqualTo(model.Browser.SelectedWorkflowStage!.Latest!.Summary!.Trim());
                await Assert.That(taskDetail.FindControl<Expander>("TaskAttention")!.IsExpanded).IsTrue();
                await Assert.That(taskDetail.FindControl<Button>("WorkflowNeedsInputSendButton")!.IsEffectivelyVisible).IsTrue();
                var conversation = workflow.FindControl<Border>("WorkflowConversation")!;
                await Assert.That(conversation.IsEffectivelyVisible).IsTrue();
                model.Browser.OpenTaskDetailCommand.Execute(model.Browser.ProjectTasks.Single(row => row.Task.Id == 2));
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(workflow.IsEffectivelyVisible).IsTrue();
                await Assert.That(conversation.IsVisible).IsFalse();
                await Assert.That(workflow.GetVisualDescendants().OfType<TextBlock>()
                    .Any(item => item.Text == DevAgents.Desktop.Localization.Tasks.NoExecutionEvidence && item.IsEffectivelyVisible))
                    .IsTrue();

                var navigation = window.FindControl<TreeView>("NavigationTree")!;
                var project = navigation.GetVisualDescendants().OfType<TreeViewItem>().Single(item => item.IsSelected);
                var point = project.TranslatePoint(new Point(project.Bounds.Width / 2, project.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                await Dispatcher.UIThread.InvokeAsync(window.UpdateLayout, DispatcherPriority.Loaded);
                await Assert.That(model.Browser.IsTaskDetailOpen).IsFalse();
                await Assert.That(model.Browser.SelectedProject?.Registration.Identity).IsEqualTo(calendar.Identity);
                await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(ProjectTabIndex.ISSUES);
                var prepare = window.GetVisualDescendants().OfType<ChoiceSplitButton>().Single(item => item.Name == "PrepareMenuButton");
                var prepareBottom = prepare.TranslatePoint(new Point(0, prepare.Bounds.Height), window)!.Value.Y;
                await Assert.That(prepare.Bounds.Height).IsEqualTo(deliveryHeight);
                await Assert.That(prepareBottom).IsEqualTo(deliveryBottom);
                await model.Browser.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Browser.SelectedTask?.Task.Id).IsEqualTo(2);
                await Assert.That(fixture.WriteRunCalls).IsEqualTo(0);
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, timeout.Token).ConfigureAwait(false);
    }

    [Test]
    public async Task SampleNotebookSupportsPreparationWithoutPlaceholderTasksAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.Result = fixture.Result with { FinalResponse = "malformed", };
        using var runtime = fixture.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(fixture.CreateWorkflow(runtime)));
        await using var lifetime = services.ConfigureAwait(false);
        var workspace = services.GetRequiredService<IWorkspaceService>();
        var tasks = services.GetRequiredService<ITaskService>();
        var project = workspace.State.Projects.Single(item => item.Registration.LastKnownFullName == "Sample/Notebook");
        var identity = project.Registration.Identity;
        var before = await tasks.ReadAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var available = project.Issues.Issues.Where(issue => !before.Tasks.Any(task =>
            task.Task.Current.Sources.Any(item => item.Source == issue.Reference))).ToArray();
        await Assert.That(available.Length).IsEqualTo(2);
        var result = await tasks.PrepareAsync(identity, [available[0].Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(PreparationStatus.Failed);
        await Assert.That(result.Diagnostic).Contains("JSON");
        var after = await tasks.ReadAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(after.Tasks.Count).IsEqualTo(before.Tasks.Count);
    }

    [Test]
    public async Task SampleChatUsesInteractiveRuntimeAndScopesHistoryAsync()
    {
        var runtime = new RuntimeFixture();
        runtime.Result = runtime.Result with { FinalResponse = """{"reply":"From the selected runtime"}""", };
        using var settings = runtime.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(runtime.CreateWorkflow(settings)));
        await using var lifetime = services.ConfigureAwait(false);
        var workspace = services.GetRequiredService<IWorkspaceService>();
        var chat = services.GetRequiredService<IChatService>();
        var token = CancellationToken.None;
        var root = await chat.SendAggregateAsync(new(), "Compare projects", token).ConfigureAwait(false);
        await Assert.That(root.Messages.Count).IsEqualTo(2);
        await Assert.That(root.Messages[0].Author).IsEqualTo("Owner");
        await Assert.That(root.Messages[1].Author).IsEqualTo("Agent");
        await Assert.That(root.Messages[1].Text).IsEqualTo("From the selected runtime");
        await Assert.That(root.Messages[1].ModelId).IsEqualTo(runtime.Result.ModelId);
        var request = runtime.LastRequest!;
        await Assert.That(request.IsInteractive).IsTrue();
        await Assert.That(request.OutputSchema.HasValue).IsTrue();
        await Assert.That(request.Prompt).Contains("Compare projects");
        await Assert.That(request.Prompt).Contains("Studio/Photos");
        await Assert.That(Directory.Exists(request.WorkingDirectory)).IsTrue();
        await Assert.That(request.WorkingDirectory).StartsWith(Path.GetTempPath());
        var other = DevAgentsComposition.CreateDesktop();
        await using var otherLifetime = other.ConfigureAwait(false);
        var isolated = await other.GetRequiredService<IChatService>().ReadAggregateAsync(new(), token).ConfigureAwait(false);
        await Assert.That(isolated.Messages.Count).IsEqualTo(0);

        var project = workspace.State.Projects.Single(item => item.Registration.LastKnownFullName == "Sample/Notebook").Registration;
        var context = new ChatContext(project.ProjectStateId, project.Identity, IssueId: 1);
        var image = new ChatImage("image/png", new byte[] { 1, });
        await chat.SendModeAsync(context, ChatModeId.Ask, "Explain this", null, null, token, images: [image,]).ConfigureAwait(false);
        await Assert.That(runtime.LastRequest!.Prompt).Contains("Keep the selected note visible");
        await Assert.That(runtime.LastRequest.Prompt).DoesNotContain("Studio/Photos");
        await Assert.That(runtime.LastRequest.Prompt).DoesNotContain("Compare projects");
        await Assert.That(runtime.LastRequest.Images!.Single()).IsEqualTo(image);
        await Assert.That(runtime.LastRequest.ResumeSessionId).IsNull();
        await chat.SendAsync(context, "What next?", ChatIntent.Discuss, null, null, token).ConfigureAwait(false);
        await Assert.That(runtime.LastRequest.Prompt).Contains("Explain this");
        await Assert.That(runtime.LastRequest.ResumeSessionId).IsEqualTo(runtime.Result.SessionId);
        await Assert.That(runtime.RunCalls).IsEqualTo(3);
        await Assert.That(runtime.WriteRunCalls).IsEqualTo(0);
        var sessions = await chat.ListActiveSessionsAsync(token).ConfigureAwait(false);
        await Assert.That(sessions.Single().Context).IsEqualTo(context);
        var cleared = await chat.ClearAsync(context, token).ConfigureAwait(false);
        await Assert.That(cleared.Messages.Count).IsEqualTo(0);
        await Assert.That(runtime.ArchivedSessions.Count).IsEqualTo(1);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task SampleCatalogPopulatesDefaultFiltersAndLinkedTaskDetailsAsync()
    {
        var fixture = new RuntimeFixture();
        using var runtime = fixture.CreateService();
        var services = SampleDesktop.Create(items => items.AddSingleton<IAgentExecutionGateway>(fixture.CreateWorkflow(runtime)));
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
            using var model = new WorkspaceViewModel(services.GetRequiredService<IChatService>(), runtime, workspace,
                services.GetRequiredService<IAppearanceService>(), tasks, services.GetRequiredService<IManagedIssueService>());
            var browser = model.Browser;
            var window = new MainWindow()
            {
                DataContext = model,
                Width = 1060,
            };
            var actions = window.FindControl<StackPanel>("TitleBarActions")!;
            var badge = (Border)((DockPanel)window.Content!).Children[0];
            var description = (TextBlock)((DockPanel)badge.Child!).Children[1];
            description.Text = MainWindow.DebugLabel("#161 · Projects & Tasks with a long description");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            window.Show();
            try
            {
                while (browser.IsCatalogLoading || browser.VisibleIssues.Count < 6 || browser.VisibleObservedReviews.Count < 3
                    || browser.VisibleAggregateTasks.Count < 8)
                {
                    await Task.Delay(20, timeout.Token).ConfigureAwait(true);
                }

                await Assert.That(browser.VisibleAggregateTasks.Any(item => item.IsRunning)).IsFalse();
                var target = browser.VisibleAggregateTasks[0];
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)target.Open).ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.ChatScope?.TaskId).IsEqualTo(target.Task.Id);
                await browser.NavigateBackCommand.ExecuteAsync(null).ConfigureAwait(true);
                var issue = browser.VisibleIssues[0];
                await browser.OpenScopeIssueAsync(issue).ConfigureAwait(true);
                while (model.ChatScope?.IssueId is null)
                {
                    await Task.Delay(20, timeout.Token).ConfigureAwait(true);
                }

                await Assert.That(browser.IsIssueDetailOpen).IsTrue();
                await Assert.That(browser.SelectedIssue?.Issue.Id).IsEqualTo(issue.Issue.Id);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var crumbs = window.FindControl<ItemsControl>("HeaderBreadcrumbs")!;
                await Assert.That(badge.IsEffectivelyVisible).IsTrue();
                await Assert.That(badge.Bounds.Width).IsGreaterThan(0);
                var top = badge.TranslatePoint(default, window)!.Value.Y;
                await Assert.That(top).IsGreaterThanOrEqualTo(crumbs.TranslatePoint(new(0, crumbs.Bounds.Height), window)!.Value.Y);
                await Assert.That(crumbs.IsEffectivelyVisible).IsTrue();
                await Assert.That(crumbs.ItemCount).IsGreaterThanOrEqualTo(3);
                await Assert.That(crumbs.Bounds.Width).IsGreaterThan(0);
                var end = crumbs.TranslatePoint(new Point(crumbs.Bounds.Width, 0), window)!.Value;
                await Assert.That(end.X).IsLessThan(actions.TranslatePoint(default, window)!.Value.X);
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
                model.Prompt = "Explain the current issue";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.ChatScope?.IssueId).IsNotNull();
                await Assert.That(fixture.LastRequest?.Prompt).Contains($"Issue #{model.ChatScope!.IssueId} detail");
                await Assert.That(fixture.LastRequest?.Prompt).Contains(issue.Issue.Title);
                await Assert.That(model.ChatMessages[^1].Author).IsEqualTo("Agent");
                window.Width = 1460;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(description.Text).Contains("Debug");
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