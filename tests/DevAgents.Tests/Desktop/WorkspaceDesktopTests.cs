// -----------------------------------------------------------------------
// <copyright file="WorkspaceDesktopTests.cs" company="TedToolkit">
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

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class WorkspaceDesktopTests
{
    [Test]
    public async Task ApplicationRootChatCanSendWithoutAnOpenWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var chat = new DesktopChatFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance,
                chatModes: new ChatModeRegistry());
            await Assert.That(model.ShowWorkspaceChat).IsTrue();
            await Assert.That(model.CanUseChat).IsTrue();
            await Assert.That(model.ChatScope).IsNull();
            model.Prompt = "Discuss the entire workspace catalogue";
            await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.SentDiscussionScope).IsEqualTo(new AggregateChatScope());
            await Assert.That(model.ChatMessages.Single().Text).IsEqualTo("Discuss the entire workspace catalogue");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task DisposingBrowserCancelsPendingCatalogReadsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var browser = new WorkspaceBrowserViewModel(fixture.Service);
            await browser.OpenFolderAsync(fixture.Root, selectSingleProject: false).ConfigureAwait(true);
            await browser.WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
            await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(true);
            fixture.CredentialReadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                browser.ManageWorkspaceCommand.Execute(null);
                await fixture.CredentialReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(browser.IsCatalogLoading).IsTrue();
                var status = browser.Status;
                browser.Dispose();
                await browser.WaitForPendingRefreshWorkAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(browser.IsCatalogLoading).IsFalse();
                await Assert.That(browser.Status).IsEqualTo(status);
                await Assert.That(fixture.CredentialReadGate.Task.IsCompleted).IsFalse();
            }
            finally
            {
                fixture.CredentialReadGate.TrySetResult();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RegisteredProjectExposesRealIssueAndSetupTabsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            var browser = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = browser, };
            window.Show();
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            try
            {
                model.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Title).IsEqualTo(Path.GetFileName(fixture.Root));
                await Assert.That(model.Groups.Count).IsEqualTo(1);
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(1);
                await Assert.That(model.VisibleIssues[0].Issue.Title).IsEqualTo("Work");
                await Assert.That(browser.FindControl<TabControl>("ProjectTabs")!.Items.Count).IsEqualTo(5);
                await Assert.That(browser.FindControl<ItemsControl>("IssueList")!.ItemCount).IsEqualTo(1);
                model.Search = "missing";
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(0);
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

    [Test]
    public async Task WelcomeHidesProjectOperationsUntilFolderOpensAsync()
    {
        using var fixture = new WorkspaceFixture() { DiscoverCheckout = true, };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, fixture.Service, appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var welcome = window.FindControl<ContentControl>("WelcomeSurface")!;
            var work = window.FindControl<Grid>("OpenWorkspaceSurface")!;
            await Assert.That(welcome.IsVisible).IsTrue();
            await Assert.That(work.IsVisible).IsTrue();
            await Assert.That(window.FindControl<Border>("ChatPanel")!.IsEffectivelyVisible).IsTrue();
            var recentPanel = window.GetVisualDescendants().OfType<WorkspaceWelcomeView>().Single()
                .FindControl<Border>("RecentPanel")!;
            await Assert.That(recentPanel.IsVisible).IsFalse();

            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(welcome.IsVisible).IsFalse();
            await Assert.That(work.IsVisible).IsTrue();
            await Assert.That(model.Browser.HasSelection).IsTrue();
            await Assert.That(model.Browser.HasProject).IsFalse();
            var browser = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
            await Assert.That(browser.FindControl<Border>("ProjectLinkPanel")!.IsVisible).IsTrue();
            await Assert.That(browser.FindControl<TabControl>("ProjectTabs")!.IsVisible).IsFalse();
            await Assert.That(model.Browser.CanUseActiveContext).IsFalse();
            await Assert.That(window.FindControl<Border>("ChatPanel")!.IsEffectivelyVisible).IsTrue();
            model.ToggleChatCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ShowWorkspaceChat).IsFalse();
            model.ToggleChatCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ShowWorkspaceChat).IsTrue();
            await Assert.That(window.Title).IsEqualTo("");

            model.OpenReviewsCommand.Execute(null);
            await Assert.That(model.ShowReviews).IsTrue();
            await model.Browser.CloseWorkspaceAsync(CancellationToken.None).ConfigureAwait(true);
            await Assert.That(model.ShowReviews).IsFalse();
            Dispatcher.UIThread.RunJobs();
            await Assert.That(welcome.IsVisible).IsFalse();
            await Assert.That(work.IsVisible).IsTrue();
            await Assert.That(recentPanel.IsVisible).IsTrue();
            model.Browser.RecentSearch = "no matching workspace";
            await Assert.That(recentPanel.IsVisible).IsTrue();
            await Assert.That(model.Browser.VisibleRecentWorkspaces.Count).IsEqualTo(0);
            await model.Browser.ForgetRecentCommand.ExecuteAsync(model.Browser.RecentWorkspaces.Single()).ConfigureAwait(true);
            await Assert.That(recentPanel.IsVisible).IsFalse();
            await Assert.That(welcome.IsVisible).IsTrue();
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task LateChatResponseDoesNotPopulateAnotherWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var next = Path.Combine(fixture.Root, "next");
        Directory.CreateDirectory(next);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var delayed = new DesktopChatFixture() { DelayedResult = new(), };
            var model = new WorkspaceViewModel(delayed,
                runtime, fixture.Service, appearance);
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            model.Prompt = "Original workspace analysis";
            var run = model.SendChatCommand.ExecuteAsync(null);
            await delayed.Started.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            await model.Browser.OpenFolderAsync(next).ConfigureAwait(true);
            delayed.DelayedResult.SetResult(new(delayed.SentContext!,
                [new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "Old workspace result"),], [], [], false));
            await run.ConfigureAwait(true);
            await Assert.That(model.ChatMessages.Count).IsEqualTo(0);
            await Assert.That(model.Prompt).IsEqualTo("");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Shows durable Chat read corruption as an actionable diagnostic without faulting the Desktop command.</summary>
    [Test]
    public async Task CorruptChatStateShowsDiagnosticAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance,
                chatModes: new ChatModeRegistry());
            await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            chat.ReadFailure = new("Chat state is invalid. The existing file has been preserved.");
            await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.ChatDiagnostic).IsEqualTo(chat.ReadFailure.Message);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Requests a revision in the production Chat and explicitly approves the exact displayed version through its card.</summary>
    [Test]
    public async Task ActualChatDecisionCardUsesDisplayedRevisionAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var context = new ChatContext(fixture.Service.State.Projects.Single().Registration.ProjectStateId, project);
        var decision = new ChatDecision(Guid.NewGuid(), 2, context, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
            "Issue for review", "Exact preview\n\n- Acceptance criterion", Destination: "https://github.com/owner/repo");
        var chat = new DesktopChatFixture()
        {
            Messages = [new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", "Prepare a proposal."),
                new(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", "The proposal is ready for review.", "run-1"),],
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance,
                chatModes: new ChatModeRegistry());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.Browser.RefreshTaskDataAsync().ConfigureAwait(true);
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                model.Prompt = "Create an Issue from this discussion";
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.DraftIssue).ConfigureAwait(true);
                var send = window.FindControl<Button>("SendChatButton")!;
                await Assert.That(send.IsEnabled).IsTrue();
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)send.Command!).ExecuteAsync(send.CommandParameter)
                    .ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.PrepareIssue);
                await Assert.That(chat.Approved).IsNull();
                chat.Decision = decision;
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var expand = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ExpandChatDecisionButton");
                await Assert.That(expand.IsVisible && expand.IsEnabled).IsTrue();
                await Assert.That(expand.Classes.Contains("pending")).IsTrue();
                await Assert.That(model.CanTypeChatInput).IsFalse();
                await Assert.That(window.GetVisualDescendants().OfType<MarkdownDocumentView>()
                    .Any(preview => preview.Name == "DecisionMarkdownPreview" && preview.Markdown == decision.Markdown)).IsTrue();
                expand.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                var dialog = (ChatMessageReaderDialog)window.ActiveOverlay!;
                var revise = dialog.FindControl<Button>("ReviseButton")!;
                revise.Command!.Execute(null);
                await Assert.That(model.CanTypeChatInput).IsTrue();
                model.Prompt = "Add a test.";
                await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.ReviseProposal);
                await Assert.That(chat.SentRevision).IsEqualTo(decision.Revision);
                Dispatcher.UIThread.RunJobs();
                expand = window.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ExpandChatDecisionButton");
                expand.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                dialog = (ChatMessageReaderDialog)window.ActiveOverlay!;
                var approve = dialog.FindControl<Button>("ApproveButton")!;
                var command = (CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)approve.Command!;
                await command.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.Approved).IsTrue();
                await Assert.That(chat.SentContext).IsEqualTo(context);
                await Assert.That(chat.SentProposal).IsEqualTo(decision.Id);
                await Assert.That(chat.SentRevision).IsEqualTo(decision.Revision);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Routes pending work to its Task and clarifies the selected preparation through production controls.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ChatRoutesTaskAndPreparationScopeAsync(bool reviseProposal)
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var source = new TaskIssueSelection(issue.Issue.Id, issue.Revision);
        var task = new PreparedTask(1,
            [new(1, "development", "Implement result", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),], null);
        var preparation = new TaskPreparation(Guid.NewGuid(), [source,], "main", false, PreparationStatus.NeedsInput, [], [],
            [new(source.IssueId, "requirement", "Which outcome should be used?"),], null, null);
        var taskContext = new ChatContext(fixture.Service.State.Projects.Single().Registration.ProjectStateId, project, TaskId: task.Id);
        var decision = new ChatDecision(Guid.NewGuid(), 1, taskContext, ChatDecisionKind.ReviseTask, ChatDecisionState.Pending,
            "Revise Task", "New scope");
        var chat = new DesktopChatFixture() { Decision = decision, };
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.Backlog, null),], [preparation,], [issue,], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance, tasks,
                chatModes: new ChatModeRegistry());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                model.ShowPendingDecisions = true;
                Dispatcher.UIThread.RunJobs();
                var pending = window.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "OpenPendingDecisionButton");
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)pending.Command!).ExecuteAsync(pending.CommandParameter)
                    .ConfigureAwait(true);
                await Assert.That(model.ChatScope).IsEqualTo(taskContext);
                await Assert.That(model.Browser.SelectedTask?.Task.Id).IsEqualTo(task.Id);
                await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(1);

                // Navigation queues a background read. Exercise the loaded decision before sending.
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.HasPendingChatDecisions).IsTrue();
                var send = window.FindControl<Button>("SendChatButton")!;
                model.Prompt = "Refine the Task's acceptance criteria.";
                await Assert.That(send.IsEnabled).IsFalse();
                if (reviseProposal)
                {
                    model.ReviseDecisionCommand.Execute(decision);
                }
                else
                {
                    await model.RejectDecisionCommand.ExecuteAsync(decision).ConfigureAwait(true);
                    await Assert.That(model.HasPendingChatDecisions).IsFalse();
                    await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.ReviseTask).ConfigureAwait(true);
                }

                await Assert.That(send.IsEnabled).IsTrue();
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)send.Command!).ExecuteAsync(send.CommandParameter)
                    .ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(reviseProposal ? ChatIntent.ReviseProposal : ChatIntent.ReviseTask);
                await Assert.That(chat.SentProposal).IsEqualTo(reviseProposal ? decision.Id : (Guid?)null);
                await Assert.That(chat.SentRevision).IsEqualTo(reviseProposal ? decision.Revision : (int?)null);
                await Assert.That(chat.SentContext).IsEqualTo(taskContext);

                model.Browser.SelectedPreparation = model.Browser.PreparationRequests.Single();
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Name == "PreparationQuestionText"
                    && text.IsEffectivelyVisible && text.Text == "Which outcome should be used?")).IsTrue();
                model.Prompt = "Use the first outcome.";
                await Assert.That(model.SelectedChatMode?.Id).IsEqualTo(ChatModeId.ClarifyPreparation);
                await Assert.That(send.IsEnabled).IsTrue();
                await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)send.Command!).ExecuteAsync(send.CommandParameter)
                    .ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.ClarifyPreparation);
                await Assert.That(chat.SentContext?.PreparationId).IsEqualTo(preparation.Id);
                await Assert.That(chat.SentContext?.TaskId).IsNull();
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TaskDictationEditsOnlyTheActiveFieldAndLeavesWorkflowRepliesUnsentAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var task = new PreparedTask(1,
            [new(1, "Development", "Draft", "Objective", "Context", ["Scope",], ["Constraint",],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery", IsManual: true),],
            Delivery: new("branch", "", default, DeliveryPhase: TaskDeliveryPhases.MERGE_BLOCKED));
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.Backlog, null),], [], [], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance,
                tasks, dictation: new ChatImageAnnotationTests.NoteSpeech());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                var browser = model.Browser;
                await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await browser.RefreshTaskDataAsync().ConfigureAwait(true);
                browser.OpenTaskDetail(browser.ProjectTasks.Single());
                Dispatcher.UIThread.RunJobs();
                var detail = window.GetVisualDescendants().OfType<TaskDetailView>().Single(view => view.IsEffectivelyVisible);
                var tabs = detail.FindControl<TabControl>("TaskDetailTabs")!;
                var prompt = model.Prompt;

                void Speak(int tab, string value)
                {
                    tabs.SelectedIndex = tab;
                    Dispatcher.UIThread.RunJobs();
                    var field = detail.GetVisualDescendants().OfType<MarkdownEditableField>()
                        .Single(control => control.IsEffectivelyVisible && control.Text == value);
                    var mic = field.FindControl<Button>("DictateNoteButton")!;
                    mic.BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    var center = mic.TranslatePoint(new Rect(mic.Bounds.Size).Center, window)!.Value;
                    window.MouseDown(center, MouseButton.Left);
                    window.MouseUp(center, MouseButton.Left);
                    window.MouseMove(new Point(1, 1));
                    Dispatcher.UIThread.RunJobs();
                }

                browser.WorkflowNeedsInputText = "Please";
                Speak(4, "Please");
                await Assert.That(browser.WorkflowNeedsInputText).IsEqualTo("Please this button");
                await Assert.That(browser.CanSubmitWorkflowNeedsInput).IsTrue();
                Speak(0, "Draft");
                await Assert.That(browser.DefinitionEditor!.Title).IsEqualTo("Draft this button");
                Speak(0, "Objective");
                await Assert.That(browser.DefinitionEditor.Objective).IsEqualTo("Objective this button");
                Speak(1, "Scope");
                await Assert.That(browser.DefinitionEditor.Scope.Single().Text).IsEqualTo("Scope this button");
                await Assert.That(browser.DefinitionEditor.Constraints.Single().Text).IsEqualTo("Constraint");
                Speak(2, "Proof");
                await Assert.That(browser.DefinitionEditor.Criteria.Single().Proof).IsEqualTo("Proof this button");
                await Assert.That(browser.DefinitionEditor.Criteria.Single().Outcome).IsEqualTo("Outcome");
                await Assert.That(model.Prompt).IsEqualTo(prompt);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ChatRoutesActionsByScopeAndHandlesTaskFieldSuggestionCardsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var source = new TaskIssueSelection(issue.Issue.Id, issue.Revision);
        var task = new PreparedTask(1,
            [new(1, "Development", "Draft Task", "", "Context", ["src/A.cs",], [],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery",
                ConfirmationItems: [new("Objective is empty", "Describe objective", "Objective"),], IsManual: true),], null);
        var preparation = new TaskPreparation(Guid.NewGuid(), [source,], "main", false, PreparationStatus.NeedsInput, [], [],
            [new(source.IssueId, "requirement", "Which outcome?"),], null, null);
        var chat = new DesktopChatFixture();
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.NeedsConfirmation, null),], [preparation,], [issue,], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance, tasks,
                chatModes: new ChatModeRegistry());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
                await model.Browser.RefreshTaskDataAsync().ConfigureAwait(true);
                await model.RefreshChatCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var launcher = window.FindControl<StackPanel>("ChatSessionLauncher")!;
                await Assert.That(launcher.IsVisible).IsTrue();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.DraftIssue)).IsTrue();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ReviseTask)).IsFalse();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ClarifyPreparation)).IsFalse();

                model.Browser.OpenTaskDetail(model.Browser.ProjectTasks.Single());
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.DraftIssue)).IsFalse();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ReviseTask)).IsTrue();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ClarifyPreparation)).IsFalse();

                model.ShowChat = false;
                await model.Browser.SuggestTaskFieldFixCommand.ExecuteAsync("Objective").ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ShowChat).IsTrue();
                await Assert.That(model.ActiveChatFieldSuggestions.Count).IsEqualTo(1);
                var card = model.ActiveChatFieldSuggestions.Single();
                await Assert.That(card.IsLoading).IsFalse();
                await Assert.That(card.Options.Count).IsEqualTo(2);

                model.ApplyChatFieldSuggestionOptionCommand.Execute(card.Options[0]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.DefinitionEditor!.Objective).IsEqualTo("Concise objective option 1");
                await Assert.That(card.AppliedOptionLabel).IsEqualTo("Option 1");

                model.Browser.SelectedPreparation = model.Browser.PreparationRequests.Single();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.DraftIssue)).IsFalse();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ReviseTask)).IsFalse();
                await Assert.That(model.AvailableChatModes.Any(item => item.Id == ChatModeId.ClarifyPreparation)).IsTrue();
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task OpenFolderEagerlyPreloadsProjectTasksWithoutSelectingProjectAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var issue = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var task = new PreparedTask(42,
            [new(1, "development", "Implement result", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),], null);
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.Backlog, null),], [], [issue,], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, tasks);
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root, selectSingleProject: false).ConfigureAwait(true);
                await Assert.That(model.Browser.SelectedEntry).IsNull();

                var entry = model.Browser.Groups.SelectMany(group => group.AllProjects).Single();
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (entry.Content.Tasks.Value is null && DateTimeOffset.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20).ConfigureAwait(true);
                }

                await Assert.That(entry.Content.Tasks.Value).IsNotNull();
                await Assert.That(entry.Content.Tasks.Value!.Tasks.Single().Task.Id).IsEqualTo(task.Id);
            }
            finally
            {
                await model.StopAsync().ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task LiveProgressEventUpdatesProgressTextWithoutReloadingTasksFromDiskAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var projectEntry = fixture.Service.State.Projects.Single();
        var task = new PreparedTask(7,
            [new(1, "development", "Stream progress", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),], null);
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.Backlog, null),], [], [projectEntry.Issues.Issues.Single(),], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, tasks);
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(projectEntry);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Browser.ProjectTasks.Count == 0 && DateTimeOffset.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20).ConfigureAwait(true);
                }

                model.Browser.SelectedTask = model.Browser.ProjectTasks.Single();
                var baselineReads = tasks.ReadCalls;

                tasks.RaiseWorkflowChanged(new TaskWorkflowChangedEventArgs(
                    projectEntry.Registration.ProjectStateId, projectEntry.Registration.Identity, task.Id, "Planning",
                    "Streaming planner delta...", TaskWorkflowChangeKind.LiveProgress));
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(220).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.Browser.LiveWorkflowProgressText).IsEqualTo("Streaming planner delta...");
                await Assert.That(tasks.ReadCalls).IsEqualTo(baselineReads);
            }
            finally
            {
                await model.StopAsync().ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RapidStateChangedEventsCoalesceIntoSingleReloadAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var projectEntry = fixture.Service.State.Projects.Single();
        var task = new PreparedTask(8,
            [new(1, "development", "Coalesce reloads", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),], null);
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.Backlog, null),], [], [projectEntry.Issues.Issues.Single(),], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var runtimeFixture = new RuntimeFixture();
            using var runtime = runtimeFixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, tasks);
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(projectEntry);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Browser.ProjectTasks.Count == 0 && DateTimeOffset.UtcNow < deadline)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20).ConfigureAwait(true);
                }

                var baselineReads = tasks.ReadCalls;

                for (var i = 0; i < 5; i++)
                {
                    tasks.RaiseWorkflowChanged(new TaskWorkflowChangedEventArgs(
                        projectEntry.Registration.ProjectStateId,
                        projectEntry.Registration.Identity,
                        task.Id,
                        "Planning",
                        $"Step {i}",
                        TaskWorkflowChangeKind.StateChanged));
                }

                Dispatcher.UIThread.RunJobs();
                await Task.Delay(250).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(tasks.ReadCalls).IsEqualTo(baselineReads + 1);
            }
            finally
            {
                await model.StopAsync().ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class DesktopTasks(TaskProjectView view) : ITaskService
    {
        public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged;

        public int ReadCalls { get; private set; }

        public void RaiseWorkflowChanged(TaskWorkflowChangedEventArgs args)
        {
            WorkflowChanged?.Invoke(this, args);
        }

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            ReadCalls++;
            return Task.FromResult(view);
        }

        public Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
            TaskDefinitionEdit edit, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<TaskFieldSuggestion> SuggestTaskFieldFixAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            string affectedArea, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskFieldSuggestion(
                affectedArea,
                "Choose a clearer objective.",
                [
                    new("Option 1", "Focused scope", SuggestedText: "Concise objective option 1"),
                    new("Option 2", "Broader scope", SuggestedText: "Detailed objective option 2"),
                ]));
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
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

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}