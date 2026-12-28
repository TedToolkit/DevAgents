// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Tests;

internal sealed class TaskDeliveryDesktopTests
{
    [Test]
    public async Task DeliveryViewModelSwitchesSummaryDetailsAndTriggersLazyDiffAndActionsAsync()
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
            Artifacts: artifact,
            DiffFilesChanged: 1,
            DiffInsertions: 10,
            DiffDeletions: 2,
            DeliveryTakeaway: "Delivered cleanly.");
        var task = new PreparedTask(
            1,
            [new(1, "Test Task", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], ""),],
            Delivery: delivery);
        var overview = new TaskOverview(task, PreparedTaskStatus.Done, null);

        var stubService = new StubDeliveryTaskService();
        var vm = new TaskDeliveryViewModel(
            stubService,
            TimeProvider.System,
            () => "C:/ws",
            () => project,
            () => overview,
            () => Task.CompletedTask);

        vm.Bind(overview, DeliveryDetailLevel.Summary, resetDetailMode: true);
        await Assert.That(vm.IsSummaryMode).IsTrue();
        await Assert.That(vm.HasArtifacts).IsTrue();
        await Assert.That(vm.DiffFiles.Count).IsEqualTo(0);
        await Assert.That(stubService.SummaryCalls).IsEqualTo(0);

        vm.SelectDetailsModeCommand.Execute(null);
        await Task.Delay(50).ConfigureAwait(false);
        await Assert.That(vm.IsDetailsMode).IsTrue();
        await Assert.That(stubService.SummaryCalls).IsEqualTo(1);
        await Assert.That(vm.DiffFiles.Count).IsEqualTo(1);
        await Assert.That(vm.DiffLines.Count).IsGreaterThan(0);

        await vm.MarkReviewedCommand.ExecuteAsync(null).ConfigureAwait(false);
        await Assert.That(stubService.MarkReviewedCalls).IsEqualTo(1);
        await Assert.That(vm.IsReviewed).IsTrue();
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

    private sealed class StubDeliveryTaskService : ITaskService
    {
        public int SummaryCalls { get; private set; }

        public int MarkReviewedCalls { get; private set; }

        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(new TaskProjectView([], [], [], []));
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
                [new("src/Program.cs", TaskDeliveryDiffFileStatus.Modified, 10, 2),],
                10,
                2,
                "Git"));
        }

        public Task<TaskDeliveryFileDiff> ReadDeliveryFileDiffAsync(
            string root, Guid projectStateId, RepositoryIdentity project, int taskId, string filePath,
            bool loadFull, CancellationToken cancellationToken)
        {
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