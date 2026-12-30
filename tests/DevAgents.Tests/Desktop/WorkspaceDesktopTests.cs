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
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Agents;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons.Avalonia;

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
    public async Task ProjectOwnerSelectionRespectsTheCurrentAccountAndGroupAsync()
    {
        var account = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitLab, new("https://gitlab.com/api/v4/"), 1, "alice");
        var other = account with { Id = Guid.NewGuid(), AccountId = 2, LastKnownLogin = "bob", };
        var choices = new ProjectLocations(["root",], [account, other,]);
        var planner = new ProjectPlannerViewModel(new(), choices) { RepositoryName = "example", };
        planner.SetNamespaces(["group/subgroup",], "group/subgroup");
        await Assert.That(planner.Destination?.NamespacePath).IsEqualTo("group/subgroup");
        planner.Account = other;
        await Assert.That(planner.Namespaces.Single()).IsEqualTo("bob");
        await Assert.That(planner.Destination?.NamespacePath).IsEqualTo("bob");

        var approved = new ProjectLaunchPlan(account, "root", "team/cli", "example", true, "Brief",
            new Dictionary<string, string>(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        var resumed = new ProjectPlannerViewModel(new(), choices, approved.Destination);
        resumed.SetNamespaces([], resumed.NamespacePath);
        await Assert.That(resumed.Namespaces).Contains("team/cli");
        await Assert.That(resumed.Destination).IsEqualTo(approved.Destination);

        var group = new AggregateChatScope("root", account.Provider, "gitlab.com", "team/cli");
        var fixedForm = new ProjectPlannerViewModel(group, choices);
        await Assert.That(fixedForm.CanChooseNamespace).IsFalse();
        await Assert.That(fixedForm.Namespaces.Single()).IsEqualTo("team/cli");
        await Assert.That(fixedForm.NamespacePath).IsEqualTo("team/cli");
    }

    [Test]
    public async Task ProjectComposerIconsAlignWithTextAndFollowThemeCategoriesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var chat = new DesktopChatFixture() { Locations = new([fixture.Root,], []), };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance,
                chatModes: new ChatModeRegistry());
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.PlanProject).ConfigureAwait(true);
            var bar = new ProjectDestinationBar() { DataContext = model.ProjectPlanner, };
            var window = new Window() { Content = bar, Width = 340, Height = 320, };
            try
            {
                window.Show();
                string[] categories = ["IconCategoryCodeBrush", "IconCategoryGitBrush", "IconCategoryWorkspaceBrush",];
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
                {
                    window.RequestedThemeVariant = theme;
                    Dispatcher.UIThread.RunJobs();
                    var fields = bar.GetVisualDescendants().OfType<TextBox>().ToArray();
                    await Assert.That(fields.Length).IsEqualTo(categories.Length);
                    for (var index = 0; index < fields.Length; index++)
                    {
                        var field = fields[index];
                        var icon = (MaterialIcon)field.InnerLeftContent!;
                        var center = icon.TranslatePoint(new Point(0, icon.Bounds.Height / 2), field)!.Value;
                        var text = field.GetVisualDescendants().OfType<Control>().Single(item => item.Name == "PART_TextPresenter");
                        var start = text.TranslatePoint(new Point(0, 0), field)!.Value;
                        await Assert.That(center.X).IsGreaterThanOrEqualTo(8);
                        await Assert.That(Math.Abs(center.Y - (field.Bounds.Height / 2))).IsLessThanOrEqualTo(1);
                        await Assert.That(start.X - (center.X + icon.Bounds.Width)).IsGreaterThanOrEqualTo(6);
                        var found = Avalonia.Application.Current!.TryGetResource(categories[index], theme, out var resource);
                        await Assert.That(found).IsTrue();
                        await Assert.That(((ISolidColorBrush)icon.Foreground!).Color).IsEqualTo(((ISolidColorBrush)resource!).Color);
                    }
                }
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ProjectPlanningLauncherAcceptsABriefBeforeOpeningAWorkspaceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var account = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 1, "owner");
        var chat = new DesktopChatFixture()
        {
            Locations = new([fixture.Root,], [account,]),
            ProjectGroups = ["tools", "docs", "Tools",],
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance,
                chatModes: new ChatModeRegistry());
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.PlanProject).ConfigureAwait(true);
            await Assert.That(model.SelectedChatMode?.Id).IsEqualTo(ChatModeId.PlanProject);
            await Assert.That(model.ActiveChatPromptPlaceholder).IsEqualTo(Localization.Chat.ModePlanProjectPlaceholder);
            await Assert.That(model.CanSendChat).IsFalse();
            model.Prompt = "A Markdown link checker";
            await Assert.That(model.CanSendChat).IsFalse();
            var form = model.ProjectPlanner!;
            await Assert.That(form.IsPrivate).IsTrue();
            await Assert.That(form.Branch).IsEqualTo("main");
            form.RepositoryName = "linkcheck";
            await Assert.That(form.Destination?.RelativePath).IsEqualTo("linkcheck");
            form.UpdateAccounts([]);
            await Assert.That(model.CanSendChat).IsFalse();
            form.UpdateAccounts([new(account, true, false),]);
            await Assert.That(form.RepositoryName).IsEqualTo("linkcheck");
            await Assert.That(form.Namespaces).IsEquivalentTo(["owner", "docs", "tools",]);
            var bar = new ProjectDestinationBar() { DataContext = form, };
            var settings = bar.FindControl<Button>("ProjectGitSettings")!;
            var flyout = (Flyout)settings.Flyout!;
            var window = new Window() { DataContext = form, Content = flyout.Content, Width = 320, Height = 300, };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var selectors = window.GetVisualDescendants().OfType<ComboBox>().ToArray();
                await Assert.That(selectors.Length).IsEqualTo(2);
                await Assert.That(selectors[0].Bounds.Height).IsEqualTo(32);
                await Assert.That(selectors[0].Bounds.Height).IsEqualTo(selectors[1].Bounds.Height);
                await Assert.That(selectors[1].ItemCount).IsEqualTo(3);
                await Assert.That(selectors[1].SelectedItem).IsEqualTo("owner");
                selectors[1].SelectedItem = "tools";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(form.NamespacePath).IsEqualTo("tools");
            }
            finally
            {
                window.Close();
            }

            form.Branch = "development";
            form.Folder = "tools/linkcheck";
            await Assert.That(model.CanSendChat).IsTrue();
            await Assert.That(form.CheckoutPreview).Contains("linkcheck");
            await Assert.That(form.RemotePreview).Contains("tools/linkcheck");
            await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.SentDiscussionScope).IsEqualTo(new AggregateChatScope());
            await Assert.That(chat.SentAggregateMode).IsEqualTo(ChatModeId.PlanProject);
            await Assert.That(chat.SentDestination?.NamespacePath).IsEqualTo("tools");
            await Assert.That(chat.SentDestination?.DefaultBranch).IsEqualTo("development");
            await Assert.That(chat.SentDestination?.RelativePath).IsEqualTo("tools/linkcheck");
            await Assert.That(chat.SentText).IsEqualTo("A Markdown link checker");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ConfirmingAProjectOpensItsProjectChatAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var account = fixture.Service.State.Connections.Single().Connection;
        var chat = new DesktopChatFixture()
        {
            Locations = new([fixture.Root,], [account,]),
            ProposedProject = new(account, fixture.Root, "owner", "repo", true, "CLI", new Dictionary<string, string>()),
            ProjectResult = new(fixture.Service.State.Root!, identity),
        };
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, chatModes: new ChatModeRegistry());
            await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.PlanProject).ConfigureAwait(true);
            model.ProjectPlanner!.RepositoryName = "repo";
            model.Prompt = "Create a CLI";
            await model.SendChatCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(model.HasProjectPlan).IsTrue();
            model.ProjectPlanner!.Branch = "development";
            await Assert.That(model.HasProjectPlan).IsFalse();
            await Assert.That(model.ProjectApprovalLabel).IsEqualTo(Localization.Chat.ReviewDestination);
            model.Prompt = "I also need a config file";
            await Assert.That(model.CanConfirmProject).IsFalse();
            await model.ConfirmProjectCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.ReviewedDestination).IsNull();
            model.Prompt = "";
            await Assert.That(model.CanConfirmProject).IsTrue();
            await model.ConfirmProjectCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(chat.ReviewedDestination?.DefaultBranch).IsEqualTo("development");
            await Assert.That(model.ChatScope).IsNull();
            await Assert.That(model.HasProjectPlan).IsTrue();
            await model.ConfirmProjectCommand.ExecuteAsync(null).ConfigureAwait(true);
            Dispatcher.UIThread.RunJobs();
            await Assert.That(model.ChatScope?.Project).IsEqualTo(identity);
            await Assert.That(model.HasProjectPlan).IsFalse();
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
                var issueCount = browser.FindControl<TextBlock>("IssueTabCount")!;
                await Assert.That(issueCount.Text).IsEqualTo("1");
                var font = new Typeface(issueCount.FontFamily, FontStyle.Normal, issueCount.FontWeight);
                await Assert.That(font.GlyphTypeface.FamilyName).IsEqualTo("IBM Plex Sans SC");
                await Assert.That(browser.FindControl<TextBlock>("TaskTabCount")!.Text).IsEqualTo("0");
                await Assert.That(browser.FindControl<TextBlock>("ReviewTabCount")!.Text).IsEqualTo("0");
                await Assert.That(browser.FindControl<ItemsControl>("IssueList")!.ItemCount).IsEqualTo(1);
                model.Search = "missing";
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(0);
                await Assert.That(issueCount.Text).IsEqualTo("1");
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
    public async Task OverviewAnswersAllConfirmationQuestionsThenValidatesTheSameTaskAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var task = new PreparedTask(1,
            [new(1, "Development", "Draft Task", "Choose behavior", "Context", ["src/A.cs",], [],
                [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery",
                ConfirmationItems: [new("Which label?", "Feedback", "Objective", Alternative: "Send"),
                    new("Which audience?", "Everyone", "Scope"),], IsManual: true),]);
        var tasks = new DesktopTasks(new([new(task, PreparedTaskStatus.NeedsConfirmation, null),], [], [], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance, tasks);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            browser.OpenTaskDetail(browser.ProjectTasks.Single());
            var detail = new TaskDetailView() { DataContext = browser, };
            var control = detail.FindControl<ChatQuestionCard>("TaskConfirmationQuestions")!;
            var card = (ChatQuestionCardViewModel)control.DataContext!;
            await Assert.That(control.SubmitCommand).IsSameReferenceAs(browser.SubmitTaskAnswersCommand);
            var alert = detail.FindControl<Expander>("TaskAttention")!;
            await Assert.That(alert.IsVisible && alert.IsExpanded).IsTrue();
            browser.TaskDetailTab = TaskDetailTabIndex.WORKFLOW;
            await Assert.That(alert.IsVisible && alert.IsExpanded).IsTrue();
            var first = card.Questions[0];
            first.ToggleChoiceCommand.Execute(first.Choices[1]);
            await browser.SubmitTaskAnswersCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(tasks.LastEdit).IsNull();
            card.Questions[1].CustomAnswer = "Maintainers";
            await browser.SubmitTaskAnswersCommand.ExecuteAsync(null).ConfigureAwait(true);
            await Assert.That(tasks.LastEdit!.ConfirmationAnswers).IsEquivalentTo(["Send", "Maintainers",]);
            await Assert.That(tasks.LastEdit.ClearConfirmationItems).IsFalse();
            await Assert.That(tasks.ValidatedTaskId).IsEqualTo(task.Id);
            await Assert.That(browser.DefinitionEditor).IsNotNull();
            await Assert.That(browser.DefinitionEditor!.ConfirmationCard).IsNull();
            await Assert.That(alert.IsVisible).IsFalse();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StartCommandFailureDoesNotWriteToTheDefinitionEditorAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var definition = new TaskDefinition(1, "Development", "Draft", "Choose behavior", "Context", ["src/A.cs",], [],
            [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery", IsManual: true);
        var tasks = new DesktopTasks(new([
            new(new(20, [definition,]), PreparedTaskStatus.Backlog, null, CanQueue: true),
        ], [], [], []));
        const string reason = "Cannot save the queue entry.";
        tasks.StartHook = (_, _) => throw new IOException(reason);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance, tasks);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            var row = browser.ProjectTasks.Single();
            browser.OpenTaskDetail(row);
            await browser.ApplyPrimaryTaskActionCommand.ExecuteAsync(row).ConfigureAwait(true);
            await Assert.That(browser.DefinitionEditMessage).IsEmpty();
            await Assert.That(browser.TaskActionError).IsEqualTo(reason);
            await Assert.That(TaskStatusPresentation.Resolve(browser.SelectedTask!)).IsEqualTo(TaskDisplayStatus.Backlog);

            await browser.ValidateTaskRowCommand.ExecuteAsync(browser.SelectedTask).ConfigureAwait(true);
            await Assert.That(tasks.ValidatedTaskId).IsEqualTo(row.Task.Id);
            await Assert.That(browser.TaskActionError).IsEmpty();
            await Assert.That(browser.DefinitionEditMessage).IsEmpty();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task QueuedTaskCanBeCancelledWhileStartIsStillPendingAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var definition = new TaskDefinition(1, "Development", "Draft", "Choose behavior", "Context", ["src/A.cs",], [],
            [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery", IsManual: true);
        var tasks = new DesktopTasks(new([
            new(new(20, [definition,]), PreparedTaskStatus.Backlog, null, CanQueue: true),
        ], [], [], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance, tasks);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks.StartHook = async (_, token) =>
            {
                entered.TrySetResult(token);
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            };

            var row = browser.ProjectTasks.Single();
            browser.OpenTaskDetail(row);
            var start = browser.ApplyPrimaryTaskActionCommand.ExecuteAsync(row);
            try
            {
                var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                var queued = browser.SelectedTask!;
                await Assert.That(TaskStatusPresentation.Resolve(queued)).IsEqualTo(TaskDisplayStatus.Queued);
                await Assert.That(browser.CanOpenTaskActionsMenu(queued)).IsTrue();
                await Assert.That(browser.CanValidateRow(queued)).IsFalse();
                await Assert.That(browser.CancelTaskCommand.CanExecute(queued)).IsTrue();
                await browser.CancelTaskCommand.ExecuteAsync(queued).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(token.IsCancellationRequested).IsTrue();
            }
            finally
            {
                release.TrySetResult();
                await start.ConfigureAwait(true);
            }

            var cancelled = browser.ProjectTasks.Single();
            await Assert.That(TaskStatusPresentation.Resolve(cancelled)).IsEqualTo(TaskDisplayStatus.Cancelled);
            await Assert.That(browser.CancelTaskCommand.CanExecute(cancelled)).IsFalse();
            await Assert.That(browser.ApplyPrimaryTaskActionCommand.CanExecute(cancelled)).IsFalse();
            await Assert.That(browser.TaskActionError).IsEmpty();
            await Assert.That(browser.DefinitionEditMessage).IsEmpty();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task StartingAnotherTaskDoesNotCancelAnEarlierPendingStartAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var definition = new TaskDefinition(1, "Development", "Draft", "Choose behavior", "Context", ["src/A.cs",], [],
            [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery", IsManual: true);
        var tasks = new DesktopTasks(new([
            new(new(20, [definition,]), PreparedTaskStatus.Backlog, null, CanQueue: true),
            new(new(21, [definition with { Title = "Second", },]), PreparedTaskStatus.Backlog, null, CanQueue: true),
        ], [], [], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance, tasks);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var starts = new System.Collections.Concurrent.ConcurrentQueue<int>();
            tasks.StartHook = async (id, token) =>
            {
                starts.Enqueue(id);
                if (id != 20)
                {
                    return;
                }

                entered.TrySetResult(token);
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            };

            var command = browser.ApplyPrimaryTaskActionCommand;
            var row = browser.ProjectTasks.Single(item => item.Task.Id == 20);
            var first = command.ExecuteAsync(row);
            try
            {
                var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                await Assert.That(command.CanExecute(row)).IsFalse();
                var second = browser.ProjectTasks.Single(item => item.Task.Id == 21);
                await Assert.That(command.CanExecute(second)).IsTrue();
                await command.ExecuteAsync(second).ConfigureAwait(true);
                await Assert.That(token.IsCancellationRequested).IsFalse();
                await Assert.That(starts.ToArray()).IsEquivalentTo([20, 21,]);
                await Assert.That(browser.ProjectTasks.All(item => TaskStatusPresentation.Resolve(item) == TaskDisplayStatus.Queued))
                    .IsTrue();
            }
            finally
            {
                release.TrySetResult();
                await first.ConfigureAwait(true);
            }

            await Assert.That(browser.TaskActionError).IsEmpty();
            await Assert.That(browser.ProjectTasks.All(item => TaskStatusPresentation.Resolve(item) == TaskDisplayStatus.Queued))
                .IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task OverviewCanSubmitAnotherTaskWhileValidationUsesTheOnlyAgentSlotAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var definition = new TaskDefinition(1, "Development", "Draft", "Choose behavior", "Context", ["src/A.cs",], [],
            [new("AC-1", "Outcome", "Proof", TaskCriterionKind.Outcome),], "main", "commit", [], [], "Delivery",
            ConfirmationItems: [new("Which label?", "Feedback"), new("Which audience?", "Everyone"),], IsManual: true);
        var tasks = new DesktopTasks(new([
            new(new(20, [definition,]), PreparedTaskStatus.NeedsConfirmation, null),
            new(new(21, [definition with { Title = "Second", },]), PreparedTaskStatus.NeedsConfirmation, null),
        ], [], [], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var agent = new RuntimeFixture() { Preference = new(MaxConcurrentAgents: 1), };
            using var runtime = agent.CreateService();
            await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            var workflow = agent.CreateWorkflow(runtime);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            agent.RunHook = async (request, token) =>
            {
                if (request.Prompt == "first")
                {
                    entered.TrySetResult();
                    await release.Task.WaitAsync(TimeSpan.FromSeconds(15), token).ConfigureAwait(false);
                }

                return agent.Result;
            };
            tasks.ValidationHook = (id, token) => workflow.AnalyzeAsync(Environment.CurrentDirectory, id == 20 ? "first" : "second",
                null, null, null, token, usesInteractiveSlot: false, priority: AgentExecutionPriority.UserAction);
            using var appearance = new AppearanceFixture().CreateService();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, fixture.Service, appearance, tasks);
            var browser = model.Browser;
            await browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
            browser.SelectProjectCommand.Execute(fixture.Service.State.Projects[0]);
            await browser.RefreshTaskDataAsync().ConfigureAwait(true);
            var detail = new TaskDetailView() { DataContext = browser, };
            var control = detail.FindControl<ChatQuestionCard>("TaskConfirmationQuestions")!;
            var submit = control.FindControl<Button>("SubmitChatQuestionsButton")!;
            void Answer(int id)
            {
                browser.OpenTaskDetail(browser.ProjectTasks.Single(row => row.Task.Id == id));
                var card = (ChatQuestionCardViewModel)control.DataContext!;
                foreach (var question in card.Questions)
                {
                    question.ToggleChoiceCommand.Execute(question.Choices[0]);
                }

                Dispatcher.UIThread.RunJobs();
            }

            var window = new Window() { Content = detail, };
            window.Show();
            Answer(20);
            var first = browser.SubmitTaskAnswersCommand.ExecuteAsync(null);
            Task second;
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
                await Assert.That(submit.IsEffectivelyEnabled).IsFalse();
                Answer(21);
                await Assert.That(submit.IsEffectivelyEnabled).IsTrue();
                await Assert.That(submit.Command!.CanExecute(null)).IsTrue();
                second = browser.SubmitTaskAnswersCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tasks.ValidatedTaskId).IsEqualTo(21);
                await Assert.That(tasks.LastEdit!.ConfirmationAnswers).IsEquivalentTo(["Feedback", "Everyone",]);
                await Assert.That(submit.IsEffectivelyEnabled).IsFalse();
                await Assert.That(browser.TaskConfirmationLabel).IsEqualTo(Localization.StatusBar.WorkQueued);
                await browser.SubmitTaskAnswersCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(browser.ValidationWork.Count).IsEqualTo(2);
                await Assert.That(browser.ValidationWork.Count(item => !item.IsRunning)).IsEqualTo(1);
                await Assert.That(agent.RunCalls).IsEqualTo(1);
                await Assert.That(first.IsCompleted).IsFalse();
                await Assert.That(second.IsCompleted).IsFalse();
            }
            finally
            {
                release.TrySetResult();
                window.Close();
            }

            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            await Assert.That(agent.RunCalls).IsEqualTo(2);
            await Assert.That(browser.ValidationWork).IsEmpty();
            await Assert.That(browser.SelectedTask!.Task.Id).IsEqualTo(21);
            await Assert.That(browser.DefinitionEditor!.ConfirmationCard).IsNull();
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

                await Assert.That(model.Browser.ProjectTasks.Count).IsEqualTo(1);
                var baselineReads = tasks.ReadCalls;
                var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                tasks.NextRead = reloaded;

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
                await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

                // Allow another debounce interval to expose a duplicate reload.
                await Task.Delay(200).ConfigureAwait(true);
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

        private int _readCalls;

        public int ReadCalls
        {
            get
            {
                return Volatile.Read(ref _readCalls);
            }
        }

        public TaskCompletionSource? NextRead { get; set; }

        public void RaiseWorkflowChanged(TaskWorkflowChangedEventArgs args)
        {
            WorkflowChanged?.Invoke(this, args);
        }

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCalls);
            NextRead?.TrySetResult();
            return Task.FromResult(view);
        }

        public TaskDefinitionEdit? LastEdit { get; private set; }

        public int? ValidatedTaskId { get; private set; }

        public Func<int, CancellationToken, Task>? ValidationHook { get; set; }

        public async Task<TaskValidationResult> ValidateTaskAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            CancellationToken cancellationToken)
        {
            ValidatedTaskId = id;
            if (ValidationHook is not null)
            {
                await ValidationHook(id, cancellationToken).ConfigureAwait(true);
            }

            if (LastEdit?.ConfirmationAnswers is not null)
            {
                var task = view.Tasks.Single(item => item.Task.Id == id).Task;
                var cleaned = task.Current with { Revision = task.Current.Revision + 1, ConfirmationItems = null, };
                task = task with { Revisions = [.. task.Revisions, cleaned,], };
                view = view with
                {
                    Tasks = view.Tasks.Select(row => row.Task.Id == id ? new(task, PreparedTaskStatus.Ready, null) : row).ToArray(),
                };
            }

            return new(true, "Validated", [], true);
        }

        public Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
            TaskDefinitionEdit edit, CancellationToken cancellationToken)
        {
            LastEdit = edit;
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

        public Func<int, CancellationToken, Task>? StartHook { get; set; }

        public async Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            TaskControlAction action, CancellationToken cancellationToken)
        {
            if (action == TaskControlAction.Cancel)
            {
                view = view with
                {
                    Tasks = view.Tasks.Select(row => row.Task.Id != id ? row : row with
                    {
                        Task = row.Task with { ControlHistory = [new(action, DateTimeOffset.UtcNow, row.Task.Current.Revision),], },
                        Status = PreparedTaskStatus.Cancelled,
                        CanQueue = false,
                        CanPause = false,
                        CanCancel = false,
                    }).ToArray(),
                };
                return;
            }

            if (action != TaskControlAction.Start || StartHook is null)
            {
                throw new NotSupportedException();
            }

            await StartHook(id, cancellationToken).ConfigureAwait(false);
            view = view with
            {
                Tasks = view.Tasks.Select(row => row.Task.Id != id ? row : row with
                {
                    Task = row.Task with
                    {
                        QueueOrder = id,
                        ControlHistory = [new(action, DateTimeOffset.UtcNow, row.Task.Current.Revision),],
                    },
                    Status = PreparedTaskStatus.Ready,
                    CanQueue = false,
                    CanPause = true,
                }).ToArray(),
            };
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}