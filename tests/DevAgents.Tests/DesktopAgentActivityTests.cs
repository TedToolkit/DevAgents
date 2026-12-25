// -----------------------------------------------------------------------
// <copyright file="DesktopAgentActivityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Activity;
using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Appearance;

namespace DevAgents.Tests;

internal sealed class DesktopAgentActivityTests
{
    [Test]
    [NotInParallel]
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

                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    new EngineeringToolsService(new StubPassenger()),
                    workspace.Service,
                    appearance,
                    activity: activity);

                var window = new MainWindow() { DataContext = model, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    var activityButton = window.FindControl<Button>("AgentActivityButton")!;
                    var tickerText = window.FindControl<TextBlock>("AgentActivityTickerText")!;
                    var actionBadge = window.FindControl<Border>("AgentActivityActionBadge")!;

                    await Assert.That(activityButton.IsVisible).IsTrue();
                    await Assert.That(tickerText.Text).Contains("Geometry");
                    await Assert.That(actionBadge.IsVisible).IsTrue();
                    await Assert.That(model.ActionRequiredActivityCount).IsEqualTo(1);
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(2);

                    model.SetActivityAttentionFilterCommand.Execute(AgentActivityAttentionFilter.ActionRequired);
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(1);
                    await Assert.That(model.FilteredActivityMessages[0].IsActionRequired).IsTrue();

                    model.SetActivityAttentionFilterCommand.Execute(AgentActivityAttentionFilter.Informational);
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(1);
                    await Assert.That(model.FilteredActivityMessages[0].IsInformational).IsTrue();

                    model.SetActivityAttentionFilterCommand.Execute(AgentActivityAttentionFilter.All);
                    model.ActivitySearchQuery = "Approve";
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(1);

                    model.ClearActivitySearchCommand.Execute(null);
                    await Assert.That(model.FilteredActivityMessages.Count).IsEqualTo(2);

                    await Assert.That(model.ShowActivityFilters).IsFalse();
                    model.ToggleActivityFiltersCommand.Execute(null);
                    await Assert.That(model.ShowActivityFilters).IsTrue();

                    await Assert.That(model.IsCurrentScopeActivityScope).IsFalse();
                    model.ToggleActivityScopeFilterCommand.Execute(null);
                    await Assert.That(model.IsCurrentScopeActivityScope).IsTrue();
                    model.ToggleActivityScopeFilterCommand.Execute(null);
                    await Assert.That(model.IsCurrentScopeActivityScope).IsFalse();

                    // Unavailable target degrades gracefully with diagnostic instead of throwing.
                    await model.ActivateActivityMessageCommand.ExecuteAsync(model.FilteredActivityMessages[0]).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.HasActivityNavigationDiagnostic).IsTrue();
                    await Assert.That(model.FilteredActivityMessages[0].IsUnread).IsFalse();

                    // Language switch re-localizes activity summaries.
                    await appearance.SetPreferenceAsync(
                        new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.System),
                        CancellationToken.None).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.FilteredActivityMessages[1].AttentionBadgeLabel).IsEqualTo("需操作");

                    await model.StopAsync().ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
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

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}