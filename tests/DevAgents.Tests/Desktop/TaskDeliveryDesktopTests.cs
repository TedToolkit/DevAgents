// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Material.Icons;

namespace DevAgents.Tests;

internal sealed class TaskDeliveryDesktopTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task TrialReturnsToTheOriginalProjectAndApprovalWithoutSendingAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = await fixture.RegisterAsync().ConfigureAwait(false);
        var repository = fixture.Repository;
        fixture.RepositoryById = id => id == repository.Id ? repository : fixture.Repository;
        fixture.RemoteFullName = "owner/other";
        fixture.Repository = repository with { Id = 43, FullName = fixture.RemoteFullName, };
        var checkout = Directory.CreateDirectory(Path.Combine(fixture.Root, "other"));
        var second = await fixture.Service.RegisterAsync(checkout.FullName, "origin",
            fixture.Service.State.Connections[0].Connection.Id, false, CancellationToken.None).ConfigureAwait(false);

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var chat = new DesktopChatFixture();
            var tasks = new StubDeliveryTaskService();
            foreach (var identity in new[] { first, second, })
            {
                var bundle = new TaskDeliveryArtifactSummary("files", 1, 100, DateTimeOffset.UtcNow,
                    BundleId: Guid.NewGuid(), CandidateSha: "abc");
                var delivery = new TaskDeliveryRecord("feature", fixture.Checkout, TaskDeliveryMode.DirectCommit,
                    LastCommitSha: "abc", DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, Artifacts: bundle,
                    ApprovalRequestId: Guid.NewGuid());
                var task = new PreparedTask(7,
                    [new(1, "development", "Test", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),],
                    Delivery: delivery);
                tasks.Projects[identity] = new([new(task, PreparedTaskStatus.Delivering, null),], [], [], []);
            }

            var model = new WorkspaceViewModel(chat, runtime, fixture.Service, appearance, tasks);
            var window = new MainWindow() { DataContext = model, };
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                foreach (var identity in new[] { second, first, })
                {
                    var registration = fixture.Service.State.Projects.Single(p => p.Registration.Identity == identity).Registration;
                    var target = new AgentActivityTarget(fixture.Root, registration.ProjectStateId, identity, "",
                        ProjectObjectKind.Task, 7);
                    var delivery = tasks.Projects[identity].Tasks.Single().Task.Delivery!;
                    var request = delivery.ApprovalRequestId!.Value;
                    var bundle = delivery.Artifacts!.BundleId!.Value;
                    var navigate = model.Browser.Delivery.OpenPreviewFeedback!;
#if DEBUG
                    await ClickTrialFeedbackAsync(() => navigate(target, bundle, request)).ConfigureAwait(true);
#else
                    await Assert.That(await navigate(target, bundle, request).ConfigureAwait(true)).IsTrue();
#endif
                    await Assert.That(model.Browser.TaskDetailTab).IsEqualTo(5);
                    var panel = window.GetVisualDescendants().OfType<TaskDeliveryView>().Single(item => item.IsEffectivelyVisible);
                    var composer = window.FindControl<Border>("ChatComposer");
                    await Assert.That(panel.FindControl<Border>("FeedbackHost")!.Child == composer).IsTrue();
                    await Assert.That(model.Browser.SelectedProject!.Registration.Identity).IsEqualTo(identity);
                    await Assert.That(model.Browser.SelectedTask!.Task.Id).IsEqualTo(7);
                    await Assert.That(model.ShowChat).IsTrue();
                    await Assert.That(model.CanAddDeliveryFeedback).IsTrue();
                    model.ExitFeedbackCommand.Execute(null);
                    await Assert.That(window.FindControl<Border>("InlineChatHost")!.Child == composer).IsTrue();
                    await Assert.That(await navigate(target, Guid.NewGuid(), request).ConfigureAwait(true)).IsFalse();
                    await Assert.That(await navigate(target, bundle, Guid.NewGuid()).ConfigureAwait(true)).IsFalse();
                    await Assert.That(chat.Started.Task.IsCompleted).IsFalse();
                }
            }
            finally
            {
                await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

#if DEBUG
    private static async Task ClickTrialFeedbackAsync(Func<Task<bool>> navigate)
    {
        using var lifetime = new CancellationTokenSource();
        var handle = Guid.NewGuid();
        var listener = Infrastructure.Tasks.DeliveryTrial.ListenAsync(handle, navigate, lifetime.Token);
        try
        {
            Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL", handle.ToString("N"));
            Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL_LABEL", "abc · Notebook");
            using var trial = new MainWindow();
            var badge = (Border)((DockPanel)trial.Content!).Children[0];
            var controls = ((DockPanel)badge.Child!).Children;
            await Assert.That(controls.OfType<TextBlock>().Single().Text!).Contains("abc · Notebook");
            await Assert.That(Environment.GetEnvironmentVariable("DEVAGENTS_TRIAL")).IsNull();
            var button = controls.OfType<Button>().Single();
            var action = button.Content;
            await Assert.That(action?.ToString()).StartsWith("← ");
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            while (!button.IsEnabled)
            {
                await Task.Delay(20, timeout.Token).ConfigureAwait(true);
            }

            await Assert.That(button.Content).IsEqualTo(action);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL", null);
            Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL_LABEL", null);
            await lifetime.CancelAsync().ConfigureAwait(true);
            await listener.ConfigureAwait(true);
        }
    }
#endif

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task DeliveryViewModelSwitchesSummaryDetailsAndTriggersLazyDiffAndActionsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var fixture = new WorkspaceFixture();
            var repo = await fixture.RegisterAsync().ConfigureAwait(false);
            var reg = fixture.Service.State.Projects.Single().Registration;
            var project = new ProjectObservation(reg, null, new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null), null);
            var artifact = new TaskDeliveryArtifactSummary(
                "C:/deliveries/task-1/files",
                1,
                2048,
                DateTimeOffset.UtcNow,
                ExpiresAt: DateTimeOffset.UtcNow.AddHours(24),
                Entries: [new("app.zip", TaskDeliveryArtifactCategory.CompiledOutput, 2048),]);
            var delivery = new TaskDeliveryRecord(
                "feat/test",
                "C:/wt",
                TaskDeliveryMode.DirectCommit,
                LastCommitSha: "abc1234",
                BaseCommitSha: "def5678",
                DeliveryPhase: TaskDeliveryPhases.MERGED,
                StatusMessage: "Delivered cleanly.",
                Artifacts: artifact,
                DiffFilesChanged: 1,
                DiffInsertions: 10,
                DiffDeletions: 2,
                DeliveryTakeaway: "Delivered cleanly.");
            var workflowRevision = new TaskWorkflowRevision(
                1,
                1,
                [
                    new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning,
                [
                    new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent,
                        DateTimeOffset.UtcNow.AddMinutes(-3), DateTimeOffset.UtcNow.AddMinutes(-2),
                        "abc1234", "Planned", []),
                ]),
                new TaskWorkflowStage(2, "Verification", TaskWorkflowStageKind.Verification,
                [
                    new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness,
                        DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddMinutes(-1),
                        "abc1234", "Verified", []),
                ]),
                ],
                [],
                TaskWorkflowProfile.CodeTdd);
            var task = new PreparedTask(
                1,
                [new(1, "Test Task", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], ""),],
                WorkflowRevisions: [workflowRevision,],
                Delivery: delivery);
            var overview = new TaskOverview(task, PreparedTaskStatus.Done, null);

            var stubService = new StubDeliveryTaskService();
            var entry = WorkspaceNavigationBuilder.CreateEntry(null, project);
            var vm = new TaskDeliveryViewModel(
                stubService,
                TimeProvider.System,
                () => "C:/ws",
                () => project,
                () => entry,
                () => overview,
                () => Task.CompletedTask);

            vm.Bind(overview, DeliveryDetailLevel.Summary, resetDetailMode: true);
            await Assert.That(vm.IsSummaryMode).IsTrue();
            await Assert.That(((ISolidColorBrush)vm.DeliveryPhaseBadgeBrush).Color).IsEqualTo(Color.Parse("#8250DF"));
            await Assert.That(vm.DeliveryPhaseIcon).IsEqualTo(MaterialIconKind.SourceMerge);
            await Assert.That(vm.HasStatusMessage).IsTrue();
            await Assert.That(vm.HasTakeaway).IsFalse();
            await Assert.That(vm.HasSummaryDiffStat).IsTrue();
            await Assert.That(vm.SummaryDiffFilesText).IsEqualTo("1 file(s)");
            await Assert.That(vm.SummaryDiffInsertionsText).IsEqualTo("+10");
            await Assert.That(vm.SummaryDiffDeletionsText).IsEqualTo("-2");
            await Assert.That(vm.HasArtifacts).IsTrue();
            await Assert.That(vm.HasWorkflowStages).IsTrue();
            await Assert.That(vm.WorkflowStages.Count).IsEqualTo(2);
            await Assert.That(vm.DiffFiles.Count).IsEqualTo(0);
            await Assert.That(stubService.SummaryCalls).IsEqualTo(0);
            await Assert.That(stubService.FileDiffCalls).IsEqualTo(0);
            await Assert.That(vm.CommitUrl).IsNotNull();
            await Assert.That(vm.CompareUrl).IsNotNull();

            vm.SelectDetailsModeCommand.Execute(null);
            await Assert.That(vm.IsDetailsMode).IsTrue();
            await Assert.That(stubService.SummaryCalls).IsEqualTo(0);

            vm.SelectCodeDiffModeCommand.Execute(null);
            for (var i = 0; i < 40 && (vm.IsLoadingDiff || vm.DiffFiles.Count == 0); i++)
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            await Assert.That(vm.IsCodeDiffMode).IsTrue();
            await Assert.That(stubService.SummaryCalls).IsEqualTo(1);
            await Assert.That(vm.DiffFiles.Count).IsEqualTo(1);
            await Assert.That(vm.FilteredDiffFiles.Count).IsEqualTo(1);
            await Assert.That(vm.HasMultipleDiffFiles).IsFalse();
            var file = vm.DiffFiles[0];
            await Assert.That(vm.SelectedDiffFile).IsEqualTo(file);
            await Assert.That(file.DiffStatBlock0).IsNotNull();

            for (var i = 0; i < 40 && (file.IsLoading || !file.IsLoaded); i++)
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            await Assert.That(stubService.FileDiffCalls).IsEqualTo(1);
            await Assert.That(file.IsLoaded).IsTrue();
            await Assert.That(file.Lines.Count).IsEqualTo(3);
            await Assert.That(file.Lines[0].Prefix).IsEqualTo("");
            await Assert.That(file.Lines[1].ForegroundBrush).IsEqualTo(ThemeBrushes.TextPrimary);
            await Assert.That(file.Lines[2].ForegroundBrush).IsEqualTo(ThemeBrushes.DiffAddedText);
            await Assert.That(file.DiffStatBlocks.Count).IsEqualTo(5);
            await Assert.That(file.RemoteFileUrl).IsNotNull();

            file.IsViewed = true;
            await Assert.That(vm.ViewedProgressText).Contains("1 / 1");
            var treeLeaf = DevAgents.Desktop.Services.CodeDiffFileTreeBuilder.FindFileNode(vm.FileTreeItems, file.Path);
            await Assert.That(treeLeaf).IsNotNull();
            await Assert.That(treeLeaf!.IsViewed).IsTrue();

            await vm.MarkReviewedCommand.ExecuteAsync(null).ConfigureAwait(false);
            await Assert.That(stubService.MarkReviewedCalls).IsEqualTo(1);
            await Assert.That(vm.IsReviewed).IsTrue();

            var stateOnlyDelivery = new TaskDeliveryRecord("feat/state", "C:/wt", TaskDeliveryMode.PullRequest, State: "Merged");
            var stateOnlyOverview = new TaskOverview(
                new PreparedTask(2, [new(1, "State Fallback", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], ""),],
                    Delivery: stateOnlyDelivery),
                PreparedTaskStatus.Done,
                null);
            vm.Bind(stateOnlyOverview, DeliveryDetailLevel.Summary, resetDetailMode: true);
            await Assert.That(((ISolidColorBrush)vm.DeliveryPhaseBadgeBrush).Color).IsEqualTo(Color.Parse("#8250DF"));
            await Assert.That(vm.DeliveryPhaseIcon).IsEqualTo(MaterialIconKind.SourceMerge);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task DeliveryViewModelStreamsManyDiffFilesProgressivelyAllCollapsedAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var files = Enumerable.Range(1, 50)
            .Select(i => new TaskDeliveryDiffFileEntry($"src/File{i}.cs", TaskDeliveryDiffFileStatus.Modified, i, 1))
            .ToArray();
            var stubService = new StubDeliveryTaskService(files);
            var ghRepo = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://github.com/"), 1);
            var ghReg = new ProjectRegistration(ghRepo, Guid.NewGuid(), 1, "TedToolkit/DevAgents", "development", "C:/gh",
                "https://github.com/TedToolkit/DevAgents.git", null, new IssueIntakeRule(AssigneeMode.Any, null, [], null), 120);
            var project = new ProjectObservation(ghReg, null, new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null), null);
            var delivery = new TaskDeliveryRecord("feat/many", "C:/wt", TaskDeliveryMode.DirectCommit, LastCommitSha: "abc1234");
            var task = new PreparedTask(1, [new(1, "Many Files", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], ""),],
                Delivery: delivery);
            var overview = new TaskOverview(task, PreparedTaskStatus.Done, null);
            var vm = new TaskDeliveryViewModel(
                stubService,
                TimeProvider.System,
                () => "C:/ws",
                () => project,
                () => WorkspaceNavigationBuilder.CreateEntry(null, project),
                () => overview,
                () => Task.CompletedTask);

            vm.Bind(overview, DeliveryDetailLevel.Summary, resetDetailMode: true);
            vm.SelectCodeDiffModeCommand.Execute(null);
            for (var i = 0; i < 60 && (vm.IsLoadingDiff || vm.FilteredDiffFiles.Count < 50); i++)
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            await Assert.That(vm.DiffFiles.Count).IsEqualTo(50);
            await Assert.That(vm.FilteredDiffFiles.Count).IsEqualTo(50);
            await Assert.That(vm.SelectedDiffFile).IsEqualTo(vm.DiffFiles[0]);
            for (var i = 0; i < 40 && (vm.DiffFiles[0].IsLoading || !vm.DiffFiles[0].IsLoaded); i++)
            {
                await Task.Delay(25).ConfigureAwait(false);
            }

            await Assert.That(stubService.FileDiffCalls).IsEqualTo(1);
            await Assert.That(vm.DiffFiles.Skip(1).All(f => !f.IsExpanded && !f.IsLoaded)).IsTrue();
            var leaf5 = DevAgents.Desktop.Services.CodeDiffFileTreeBuilder.FindFileNode(vm.FileTreeItems, "src/File5.cs");
            await Assert.That(leaf5).IsNotNull();
            await Assert.That(leaf5!.InsertionsText).IsEqualTo("+5");
            await Assert.That(leaf5.DeletionsText).IsEqualTo("-1");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task NavigationBuilderBuildsCommitCompareAndBlobUrlsForGitHubAndGitLabAsync()
    {
        var ghRepo = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://github.com/"), 1);
        var ghReg = new ProjectRegistration(ghRepo, Guid.NewGuid(), 1, "TedToolkit/DevAgents", "development", "C:/gh",
            "https://github.com/TedToolkit/DevAgents.git", null, new IssueIntakeRule(AssigneeMode.Any, null, [], null), 120);
        var ghEntry = WorkspaceNavigationBuilder.CreateEntry(null, new(ghReg, null,
            new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null), null));

        await Assert.That(WorkspaceNavigationBuilder.GetCommitUrl(ghEntry, "abc123")?.AbsoluteUri)
            .IsEqualTo("https://github.com/TedToolkit/DevAgents/commit/abc123");
        await Assert.That(WorkspaceNavigationBuilder.GetCompareUrl(ghEntry, "base1", "head2")?.AbsoluteUri)
            .IsEqualTo("https://github.com/TedToolkit/DevAgents/compare/base1...head2");
        await Assert.That(WorkspaceNavigationBuilder.GetBlobUrl(ghEntry, "main", "src/App.cs")?.AbsoluteUri)
            .IsEqualTo("https://github.com/TedToolkit/DevAgents/blob/main/src/App.cs");

        var glRepo = new RepositoryIdentity(RepositoryPlatform.GitLab, new("https://gitlab.example.com/api/v4/"), 2);
        var glReg = new ProjectRegistration(glRepo, Guid.NewGuid(), 2, "group/sub/repo", "main", "C:/gl",
            "https://gitlab.example.com/group/sub/repo.git", null, new IssueIntakeRule(AssigneeMode.Any, null, [], null), 120);
        var glEntry = WorkspaceNavigationBuilder.CreateEntry(null, new(glReg, null,
            new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null), null));

        await Assert.That(WorkspaceNavigationBuilder.GetCommitUrl(glEntry, "abc123")?.AbsoluteUri)
            .IsEqualTo("https://gitlab.example.com/group/sub/repo/-/commit/abc123");
        await Assert.That(WorkspaceNavigationBuilder.GetCompareUrl(glEntry, "base1", "head2")?.AbsoluteUri)
            .IsEqualTo("https://gitlab.example.com/group/sub/repo/-/compare/base1...head2");
        await Assert.That(WorkspaceNavigationBuilder.GetBlobUrl(glEntry, "main", "src/App.cs")?.AbsoluteUri)
            .IsEqualTo("https://gitlab.example.com/group/sub/repo/-/blob/main/src/App.cs");
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task ThemeBrushesSynchronizeDiffBrushesAcrossLightAndDarkAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            var app = Avalonia.Application.Current!;
            app.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            ThemeBrushes.Sync(app);
            var lightAdded = ThemeBrushes.DiffAddedText.Color;

            app.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            ThemeBrushes.Sync(app);
            var darkAdded = ThemeBrushes.DiffAddedText.Color;

            return Task.FromResult(lightAdded != darkAdded);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class StubDeliveryTaskService(IReadOnlyList<TaskDeliveryDiffFileEntry>? diffFiles = null) : ITaskService
    {
        private readonly IReadOnlyList<TaskDeliveryDiffFileEntry> _diffFiles = diffFiles
            ?? [new("src/Program.cs", TaskDeliveryDiffFileStatus.Modified, 10, 2),];

        public int SummaryCalls { get; private set; }

        public int FileDiffCalls { get; private set; }

        public int MarkReviewedCalls { get; private set; }

        public Dictionary<RepositoryIdentity, TaskProjectView> Projects { get; } = [];

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(Projects.GetValueOrDefault(project) ?? new([], [], [], []));
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
            bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            TaskControlAction action, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<TaskDeliveryDiffSummary> ReadDeliveryDiffSummaryAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int taskId, CancellationToken cancellationToken)
        {
            SummaryCalls++;
            return Task.FromResult(new TaskDeliveryDiffSummary(
                true,
                _diffFiles,
                _diffFiles.Sum(f => f.Insertions),
                _diffFiles.Sum(f => f.Deletions),
                "Git"));
        }

        public Task<TaskDeliveryFileDiff> ReadDeliveryFileDiffAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int taskId, string filePath,
            bool loadFull, CancellationToken cancellationToken)
        {
            FileDiffCalls++;
            return Task.FromResult(new TaskDeliveryFileDiff(
                filePath,
                false,
                false,
                3,
                "@@ -1,1 +1,2 @@\n context\n+added"));
        }

        public Task<PreparedTask?> MarkDeliveryReviewedAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int taskId, CancellationToken cancellationToken)
        {
            MarkReviewedCalls++;
            var summary = new TaskDeliveryArtifactSummary(
                "C:/deliveries/task-1/files", 0, 0, DateTimeOffset.UtcNow, IsCleaned: true,
                ReviewedAt: DateTimeOffset.UtcNow, CleanedAt: DateTimeOffset.UtcNow,
                CleanupReason: TaskDeliveryArtifactCleanupReason.Reviewed);
            var del = new TaskDeliveryRecord("feat/test", "C:/wt", TaskDeliveryMode.DirectCommit, Artifacts: summary);
            return Task.FromResult<PreparedTask?>(new PreparedTask(
                taskId,
                [new(1, "Test", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], ""),],
                Delivery: del));
        }
    }
}