// -----------------------------------------------------------------------
// <copyright file="IssueDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Application.EngineeringTools;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Desktop.ViewModels;
using TedToolkit.DevAgents.Desktop.Views;

namespace TedToolkit.DevAgents.Tests;

internal sealed class IssueDesktopTests
{
    [Test]
    public async Task IssueDetailUsesLocalIdentityAndRoutesGuidanceThroughScopedChatAsync()
    {
        using var fixture = new WorkspaceFixture();
        var native = fixture.Issues.Single() with { Number = 83, };
        fixture.Issues = [native,];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var earlier = observation with { Revision = "earlier-native-revision", };
        var prior = CreateDefinition(earlier.Reference, 1, "Earlier definition", null);
        var managed = new ManagedIssue(1, [earlier, observation,], [prior,]);
        var issues = new ManagedIssues(managed);
        var chat = new DesktopChatFixture();
        var task = new PreparedTask(1,
            [new(1, "development", "Implement requirement", "Deliver", "Context", [], [],
                [new("criterion", "Verify linked outcome", "Run test"),], "main", "commit",
                [new(observation.Reference, [new("r1", ["criterion",]),]),], [], "Delivery"),], null);
        var tasks = new LinkedTaskFixture(new([new(task, PreparedTaskStatus.Backlog, null),], [], [observation,], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new RepositoryCatalog([]), chat, runtime,
                new EngineeringToolsService(new StubPassenger()), fixture.Service, appearance, tasks, managedIssues: issues);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                await model.Browser.RefreshManagedIssueDataAsync().ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                var view = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
                var list = view.FindControl<ListBox>("IssueList")!;
                list.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();

                await Assert.That(list.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "#1")).IsTrue();
                await Assert.That(list.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "#83")).IsTrue();
                var open = view.FindControl<Button>("OpenIssueDetailButton")!;
                await Assert.That(open.IsEnabled).IsTrue();
                open.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(view.FindControl<Grid>("IssueDetailPage")!.IsVisible).IsTrue();
                await Assert.That(model.Browser.IssueDetailReference).IsEqualTo("#1");
                await Assert.That(model.Browser.IssueDetailNativeReference).IsEqualTo("#83");
                await Assert.That(model.Browser.IssueDetailSource!.Issue.Body).IsEqualTo("Description");
                await Assert.That(model.Browser.IssueLinkedTasks.Single().Task.Reference).IsEqualTo("&1");
                await Assert.That(model.Browser.IssueLinkedTaskText.Contains("r1 → criterion", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.IssueLinkedTaskText.Contains("Verify linked outcome", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.DetailIssue?.IsStale).IsTrue();

                var registration = fixture.Service.State.Projects.Single().Registration;
                var expected = new ChatContext(registration.ProjectStateId, project, IssueId: 1);
                await Assert.That(model.ChatScope).IsEqualTo(expected);
                var analyze = view.FindControl<Button>("AnalyzeIssueDefinitionButton")!;
                await Assert.That(analyze.IsEnabled).IsTrue();
                model.Browser.IssueAnalysisGuidance = "Keep the original behavior.";
                await ((IAsyncRelayCommand)analyze.Command!).ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(issues.Guidance).IsEqualTo("Keep the original behavior.");
                await Assert.That(issues.SelectedId).IsEqualTo(1);
                await Assert.That(model.Browser.DetailIssue?.IsStale).IsFalse();
                await Assert.That(model.Browser.ViewedIssueDefinition?.Version).IsEqualTo(2);
                await Assert.That(model.Browser.IssueDefinitionText.Contains("Outcome proof", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.IssueDefinitionText.Contains("Frame proof", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.IssueDefinitionText.Contains("Unresolved question", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.IssueHistoryText.Contains("earlier-native-revision", StringComparison.Ordinal)).IsTrue();

                var picker = view.FindControl<ComboBox>("IssueDefinitionHistoryPicker")!;
                picker.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.ViewedIssueDefinition?.Version).IsEqualTo(1);
                await Assert.That(model.Browser.IssueDefinitionText.Contains("Earlier definition", StringComparison.Ordinal)).IsTrue();

                model.Prompt = "Clarify acceptance coverage.";
                var chatButton = window.FindControl<Button>("AnalyzeIssueFromChatButton")!;
                await Assert.That(chatButton.IsEnabled).IsTrue();
                await ((IAsyncRelayCommand)chatButton.Command!).ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.AnalyzeIssueDefinition);
                await Assert.That(chat.SentContext).IsEqualTo(expected);

                var back = view.FindControl<Button>("BackToIssuesButton")!;
                back.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(view.FindControl<Grid>("IssueDetailPage")!.IsVisible).IsFalse();
                list.SelectAll();
                await Assert.That(model.Browser.PreparationSelection.Count).IsEqualTo(1);
                await Assert.That(await model.Browser.NavigateToChatContextAsync(expected).ConfigureAwait(true)).IsTrue();
                await Assert.That(model.Browser.IsIssueDetailOpen).IsTrue();
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static IssueDefinition CreateDefinition(TaskIssueSelection source, int version, string title, string? guidance)
    {
        return new(1, version, source, title, "Objective", "Background", ["Scope",], ["Constraints",],
            [new("r1", "Outcome requirement"), new("r2", "Frame requirement", Kind: TaskCriterionKind.Frame),],
            [
                new("c1", "r1", "Outcome", "Outcome proof", TaskCriterionKind.Outcome),
                new("c2", "r2", "Preserve existing behavior", "Frame proof", TaskCriterionKind.Frame),
            ], ["Unresolved question",], new(DateTimeOffset.UnixEpoch.AddMinutes(version), "main", "target-commit",
                RuntimeKind.Codex, "model", "session", "run", guidance, [], false));
    }

    private sealed class ManagedIssues(ManagedIssue issue) : IManagedIssueService
    {
        public string? Guidance { get; private set; }

        public int? SelectedId { get; private set; }

        public Task<IReadOnlyList<ManagedIssue>> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ManagedIssue>>([issue,]);
        }

        public Task<ManagedIssue> AnalyzeAsync(RepositoryIdentity project, int issueId, string? guidance,
            CancellationToken cancellationToken)
        {
            Guidance = guidance;
            SelectedId = issueId;
            issue = issue with
            {
                Definitions = [.. issue.Definitions, CreateDefinition(issue.Source.Reference, 2, "Current definition", guidance),],
            };
            return Task.FromResult(issue);
        }

        public Task<IReadOnlyList<ManagedReview>> ReadReviewsAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ManagedReview>>([]);
        }

        public Task<ManagedReview> ObserveReviewAsync(RepositoryIdentity project, long nativeId, int nativeNumber, Uri nativeUrl,
            string candidateRevision, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class LinkedTaskFixture(TaskProjectView view) : ITaskService
    {
        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(view);
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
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