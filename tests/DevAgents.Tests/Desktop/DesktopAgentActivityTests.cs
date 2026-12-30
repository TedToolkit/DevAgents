// -----------------------------------------------------------------------
// <copyright file="DesktopAgentActivityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Activity;
using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Appearance;

namespace DevAgents.Tests;

internal sealed class DesktopAgentActivityTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task ActivityPopupStartsAtTheNewestPageAndPreservesTheReadingPositionAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var workspace = new WorkspaceFixture();
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
            var store = new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(workspace.Root, "activity.json")));
            using var activity = new AgentActivityService(store, clock);
            using var appearance = new AppearanceService(
                new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(Path.Combine(workspace.Root, "appearance.json"))),
                new AppearanceFixture());
            using var runtime = new RuntimeFixture().CreateService();
            var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 99);
            var target = new AgentActivityTarget(workspace.Root, Guid.NewGuid(), project, "owner/repo");

            async Task PublishAsync(int index)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await activity.PublishAsync(new AgentActivityMessage(Guid.NewGuid(), default, AgentActivityRole.Planner,
                    AgentActivityEventKind.TasksPrepared, AgentActivityAttention.Informational, target,
                    SubjectTitle: $"Update {index}", Detail: index % 3 == 0 ? "More detail\non a second line" : null),
                    CancellationToken.None).ConfigureAwait(true);
            }

            for (var index = 1; index <= 30; index++)
            {
                await PublishAsync(index).ConfigureAwait(true);
            }

            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, workspace.Service, appearance, activity: activity);
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var button = window.StatusBar.FindControl<Button>("AgentActivityButton")!;
                var popup = (Flyout)button.Flyout!;
                popup.ShowAt(button);
                var rows = model.VisibleActivityMessages;
                await Assert.That(rows.Count).IsEqualTo(12);
                await Assert.That(rows[^1].Message.SubjectTitle).IsEqualTo("Update 30");
                var scroll = ((Control)popup.Content!).GetLogicalDescendants().OfType<ScrollViewer>()
                    .Single(viewer => viewer.Name == "AgentActivityScrollViewer");
                Dispatcher.UIThread.RunJobs();
                await Assert.That(scroll.ScrollBarMaximum.Y).IsGreaterThan(0);
                await Assert.That(scroll.Offset.Y).IsEqualTo(scroll.ScrollBarMaximum.Y);
                await Assert.That(rows.Count).IsEqualTo(12);

                await PublishAsync(31).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(rows[^1].Message.SubjectTitle).IsEqualTo("Update 31");
                await Assert.That(scroll.Offset.Y).IsEqualTo(scroll.ScrollBarMaximum.Y);
                var previousHeight = scroll.Extent.Height;
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(rows.Count).IsEqualTo(25);
                await Assert.That(scroll.Offset.Y).IsEqualTo(scroll.Extent.Height - previousHeight);
                var reading = scroll.Offset.Y;
                await PublishAsync(32).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(scroll.Offset.Y).IsEqualTo(reading);
                model.ActivitySearchQuery = "Update 1";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(rows.Count).IsEqualTo(11);
                await Assert.That(scroll.Offset.Y).IsEqualTo(scroll.ScrollBarMaximum.Y);
                model.ClearActivitySearchCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(rows.Count).IsEqualTo(12);
                scroll.ScrollToHome();
                Dispatcher.UIThread.RunJobs();
                popup.Hide();
                popup.ShowAt(button);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(rows.Count).IsEqualTo(12);
                await Assert.That(rows[^1].Message.SubjectTitle).IsEqualTo("Update 32");
                await Assert.That(scroll.Offset.Y).IsEqualTo(scroll.ScrollBarMaximum.Y);
                popup.Hide();
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task StatusBarDisplaysTickerPersistentBadgeFiltersNavigationAndLocalizationAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-desktop-activity-{Guid.NewGuid():N}");
        var activityPath = Path.Combine(root, "activity.json");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero));
                using var activity = new AgentActivityService(
                    new AgentActivityStore(new AgentActivityStoreOptions(activityPath)),
                    clock);
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();

                var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 99);
                var target = new AgentActivityTarget(
                    "C:/missing-workspace",
                    Guid.NewGuid(),
                    project,
                    "TedToolkit/Geometry",
                    ProjectObjectKind.Task,
                    5,
                    ProposalId: Guid.NewGuid(),
                    ProposalRevision: 1,
                    OpenChat: true);

                await activity.PublishAsync(
                    new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Planner,
                        AgentActivityEventKind.ProposalPendingApproval,
                        AgentActivityAttention.ActionRequired,
                        target,
                        ReplacementKey: "proposal:99",
                        SubjectTitle: "Approve task split"),
                    CancellationToken.None).ConfigureAwait(true);

                clock.Advance(TimeSpan.FromSeconds(1));
                await activity.PublishAsync(
                    new AgentActivityMessage(
                        Guid.NewGuid(),
                        default,
                        AgentActivityRole.Implementer,
                        AgentActivityEventKind.TaskStarted,
                        AgentActivityAttention.Informational,
                        target with { ProposalId = null, OpenChat = false, },
                        SubjectTitle: "Implement slice 1"),
                    CancellationToken.None).ConfigureAwait(true);

                var chatFixture = new DesktopChatFixture()
                {
                    ActiveSessions =
                    [
                        new ActiveChatSessionSummary(
                            new ChatContext(target.ProjectStateId, project, TaskId: 5),
                            "TedToolkit/Geometry",
                            clock.GetUtcNow(),
                            "Owner",
                            "Reviewing task scope",
                            2,
                            1),
                    ],
                };
                var model = new WorkspaceViewModel(
                    chatFixture,
                    runtime,
                    workspace.Service,
                    appearance,
                    activity: activity);

                var window = new MainWindow() { DataContext = model, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    var activityButton = window.StatusBar.FindControl<Button>("AgentActivityButton")!;
                    var sessionsButton = window.StatusBar.FindControl<Button>("StatusBarAgentSessionsButton")!;
                    var tickerText = window.StatusBar.FindControl<TextBlock>("AgentActivityTickerText")!;
                    var tickerTime = window.StatusBar.FindControl<TextBlock>("AgentActivityTickerTime")!;

                    await Assert.That(activityButton.IsVisible).IsTrue();
                    await Assert.That(activityButton.HorizontalAlignment).IsEqualTo(Avalonia.Layout.HorizontalAlignment.Center);
                    await Assert.That(sessionsButton.IsVisible).IsTrue();
                    await Assert.That(tickerTime.IsVisible).IsTrue();
                    await Assert.That(window.StatusBar.FindControl<Border>("AgentActivityActionBadge")).IsNull();
                    await Assert.That(tickerText.Text).IsEqualTo("Implement slice 1");
                    await Assert.That(model.ActivityStatusTooltip).Contains("Geometry");
                    await Assert.That(model.ActivityStatusTooltip).Contains("Implementer");
                    await Assert.That(model.ActivityStatusTooltip).Contains("Implement slice 1");
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(2);
                    await Assert.That(model.FilteredActivityMessages[0].TooltipText).Contains("Geometry");

                    var selected = Enumerable.Range(1, 7).Select(number => new TaskIssueSelection(number, "r1")).ToArray();
                    model.Browser.PreparationQueue = new(1, 0, [new(Guid.NewGuid(), "Notebook", project, selected,
                        false, TaskPreparationGranularity.Auto, true, clock.GetUtcNow()),]);
                    var sessions = (Flyout)sessionsButton.Flyout!;
                    sessions.ShowAt(sessionsButton);
                    Dispatcher.UIThread.RunJobs();
                    var content = (Control)sessions.Content!;
                    content.UpdateLayout();
                    var work = model.ActiveAgentWorkItems.Single();
                    await Assert.That(model.ActiveWorkCount).IsEqualTo(1);
                    await Assert.That(work.Subtitle).IsEqualTo($"7 {DevAgents.Desktop.Localization.Issues.Tab}");
                    var labels = content.GetVisualDescendants().OfType<TextBlock>()
                        .Where(text => ReferenceEquals(text.DataContext, work)).ToArray();
                    var title = labels.Single(text => text.Text == work.Title);
                    var count = labels.Single(text => text.Text == work.Subtitle);
                    await Assert.That(count.Bounds.X >= title.Bounds.Right && title.Bounds.Width > 0).IsTrue();
                    await Assert.That(Math.Abs(title.Bounds.Center.Y - count.Bounds.Center.Y) <= 1).IsTrue();
                    sessions.Hide();
                    model.Browser.PreparationQueue = PreparationQueueSnapshot.Empty;

                    model.OpenAgentSessionsPopup();
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.ActiveChatSessions.Count).IsEqualTo(1);
                    await Assert.That(model.ActiveChatSessions[0].ScopeTitle).IsEqualTo("&5");
                    await Assert.That(model.HasPendingChatAttention).IsTrue();

                    model.ShowChat = false;
                    clock.Advance(TimeSpan.FromSeconds(1));
                    await activity.PublishAsync(
                        new AgentActivityMessage(
                            Guid.NewGuid(),
                            default,
                            AgentActivityRole.Architect,
                            AgentActivityEventKind.ChatReplyReceived,
                            AgentActivityAttention.Informational,
                            target with { ProposalId = null, OpenChat = true, }),
                        CancellationToken.None).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.HasUnreadChatReplies).IsTrue();
                    await Assert.That(model.UnreadChatReplyCount).IsEqualTo(1);
                    await Assert.That(model.HasAgentSessionHighlights).IsTrue();
                    await Assert.That(model.ActiveChatSessions[0].HasUnreadReply).IsTrue();

                    await model.OpenActiveChatSessionCommand.ExecuteAsync(model.ActiveChatSessions[0]).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.HasUnreadChatReplies).IsFalse();
                    await Assert.That(model.UnreadChatReplyCount).IsEqualTo(0);

                    var taskStatusButton = window.StatusBar.FindControl<Button>("TaskStatusSummaryButton")!;
                    await Assert.That(taskStatusButton.IsVisible).IsTrue();
                    try
                    {
                        ToolTip.SetIsOpen(taskStatusButton, true);
                        await Assert.That(ToolTip.GetIsOpen(taskStatusButton)).IsTrue();
                    }
                    finally
                    {
                        ToolTip.SetIsOpen(taskStatusButton, false);
                    }

                    var taskStatusFlyout = (DevAgents.Desktop.Controls.WorkspaceFlyout)taskStatusButton.Flyout!;
                    taskStatusFlyout.ShowAt(taskStatusButton);
                    var taskStatusContent = (Control)taskStatusFlyout.Content!;
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(taskStatusContent.GetVisualDescendants().OfType<Button>()
                        .Any(button => button.Classes.Contains("breadcrumb"))).IsFalse();
                    await Assert.That(model.Browser.TaskSummary.HasActive).IsFalse();
                    await Assert.That(model.Browser.TaskSummary.HasArchived).IsFalse();
                    await Assert.That(model.Browser.TaskSummary.Active.All(item => !item.HasCount)).IsTrue();
                    await Assert.That(model.Browser.TaskSummary.Archived.All(item => !item.HasCount)).IsTrue();
                    var cards = taskStatusContent.GetVisualDescendants().OfType<DevAgents.Desktop.Controls.StatusPopupCard>()
                        .ToArray();
                    await Assert.That(cards.Length).IsEqualTo(2);
                    await Assert.That(cards.All(card => !card.IsHeaderEnabled)).IsTrue();
                    taskStatusFlyout.Hide();

                    var settingsView = new RuntimeSettingsView() { DataContext = model, };
                    await Assert.That(settingsView.FindControl<SettingRow>("ChatAgentAssignmentRow")).IsNotNull();
                    await Assert.That(model.ApplicationChatAgentRole.Role).IsEqualTo(AgentRole.Chat);

                    model.IsChatBusy = true;
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(window.FindControl<TextBox>("ChatPromptBox")!.IsEnabled).IsTrue();
                    model.IsChatBusy = false;

                    model.ActivitySearchQuery = "Approve";
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(1);

                    model.ClearActivitySearchCommand.Execute(null);
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(3);
                    await Assert.That(model.FilteredActivityMessages[0].IsWarningAccent).IsTrue();
                    await Assert.That(model.FilteredActivityMessages[1].IsInfoAccent).IsTrue();
                    await Assert.That(model.FilteredActivityMessages[2].IsInfoAccent).IsTrue();
                    await Assert.That(model.VisibleActivityMessages.Count).IsEqualTo(0);

                    var activityPopup = (Flyout)activityButton.Flyout!;
                    activityPopup.ShowAt(activityButton);
                    Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Background);
                    var popupFields = ((Control)activityPopup.Content!).GetLogicalDescendants().OfType<TextBox>();
                    await Assert.That(popupFields.Any(field => field.Name == "ActivitySearchBox")).IsTrue();
                    await Assert.That(model.VisibleActivityMessages.Count).IsEqualTo(3);

                    var existingItem = model.VisibleActivityMessages[0];
                    var sawReset = false;
                    model.VisibleActivityMessages.CollectionChanged += (_, args) =>
                        sawReset |= args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset;
                    clock.Advance(TimeSpan.FromSeconds(1));
                    await activity.PublishAsync(
                        new AgentActivityMessage(
                            Guid.NewGuid(),
                            default,
                            AgentActivityRole.Reviewer,
                            AgentActivityEventKind.TaskCompleted,
                            AgentActivityAttention.Informational,
                            target with { ProposalId = null, OpenChat = false, },
                            SubjectTitle: "Verify in-place insert"),
                        CancellationToken.None).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs(Avalonia.Threading.DispatcherPriority.Background);
                    await Assert.That(sawReset).IsFalse();
                    await Assert.That(model.VisibleActivityMessages.Count).IsEqualTo(4);
                    await Assert.That(model.VisibleActivityMessages[0]).IsSameReferenceAs(existingItem);

                    activityPopup.Hide();
                    await Assert.That(model.VisibleActivityMessages.Count).IsEqualTo(0);

                    // Unavailable target degrades gracefully without throwing.
                    await model.ActivateActivityMessageCommand.ExecuteAsync(model.FilteredActivityMessages[0]).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.FilteredActivityMessages[0].Message.IsRead).IsTrue();

                    // Language switch re-localizes full-sentence tooltips.
                    await appearance.SetPreferenceAsync(
                        new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.System),
                        CancellationToken.None).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.FilteredActivityMessages[1].TooltipText).Contains("实现者在 Geometry");

                    await model.ClearCompletedActivityCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(0);
                    await Assert.That(model.CurrentActivityTicker).IsNull();
                }
                finally
                {
                    await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
                }

                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task FormatTimestampUsesTieredRelativeAndAbsoluteLabelsAsync()
    {
        var now = new DateTimeOffset(2026, 12, 25, 14, 30, 0, TimeSpan.Zero);
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(now.AddSeconds(-2), now))
            .IsEqualTo("just now");
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(now.AddSeconds(-18), now))
            .IsEqualTo("18s ago");
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(now.AddMinutes(-14), now))
            .IsEqualTo("14m ago");

        var sameDay = now.AddHours(-3);
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(sameDay, now))
            .IsEqualTo(sameDay.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.CurrentCulture));

        var previousDay = now.AddDays(-1);
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(previousDay, now))
            .IsEqualTo(previousDay.ToLocalTime().ToString("MM/dd", System.Globalization.CultureInfo.CurrentCulture));

        var previousYear = now.AddYears(-1);
        await Assert.That(DevAgents.Desktop.Services.AgentActivityPresentation.FormatTimestamp(previousYear, now))
            .IsEqualTo(previousYear.ToLocalTime().ToString("yyyy/MM/dd", System.Globalization.CultureInfo.CurrentCulture));
    }
}