// -----------------------------------------------------------------------
// <copyright file="ShardedRepositoryTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests.TaskProjectStoreTests;

internal sealed class ShardedRepositoryTests
{
    [Test]
    public async Task IssuesPersistPerEntityFilesWriteDirtyOnlyAndSupportFindAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var repository = new FileManagedIssueRepository();

        var firstIssue = Source(project, 101, 1, "First issue");
        var secondIssue = Source(project, 102, 2, "Second issue");
        var unitOfWork = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (unitOfWork.ConfigureAwait(false))
        {
            var populated = unitOfWork.Data.ObserveIssues([firstIssue, secondIssue,])
                .ObserveReview(501, 10, new("https://github.com/owner/repo/pull/10"), "cand-1");
            await unitOfWork.CommitAsync(populated, CancellationToken.None).ConfigureAwait(false);
        }

        var issuesDir = Path.Combine(fixture.Checkout, ".devagents", "issues");
        var issue1Path = Path.Combine(issuesDir, "items", "issue-1.json");
        var issue2Path = Path.Combine(issuesDir, "items", "issue-2.json");
        var review1Path = Path.Combine(issuesDir, "reviews", "review-1.json");
        var indexPath = Path.Combine(issuesDir, "index.json");

        await Assert.That(File.Exists(indexPath)).IsTrue();
        await Assert.That(File.Exists(issue1Path)).IsTrue();
        await Assert.That(File.Exists(issue2Path)).IsTrue();
        await Assert.That(File.Exists(review1Path)).IsTrue();

        var untouchedTimestamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(issue1Path, untouchedTimestamp);
        File.SetLastWriteTimeUtc(review1Path, untouchedTimestamp);

        var editWork = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (editWork.ConfigureAwait(false))
        {
            var issue2 = editWork.Data.Issues.Single(item => item.Id == 2);
            var annotated = issue2 with
            {
                AnnotationHistory = [new IssueAnnotation(1, "Updated note", DateTimeOffset.UnixEpoch),],
            };
            await editWork.CommitAsync(editWork.Data.WithIssue(annotated), CancellationToken.None).ConfigureAwait(false);
        }

        await Assert.That(File.GetLastWriteTimeUtc(issue1Path)).IsEqualTo(untouchedTimestamp);
        await Assert.That(File.GetLastWriteTimeUtc(review1Path)).IsEqualTo(untouchedTimestamp);
        await Assert.That(File.GetLastWriteTimeUtc(issue2Path)).IsNotEqualTo(untouchedTimestamp);

        var found = await repository.FindIssueAsync(stateId, project, fixture.Checkout, 2, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(found).IsNotNull();
        await Assert.That(found!.CurrentAnnotation!.Markdown).IsEqualTo("Updated note");
        await Assert.That(await repository.FindIssueAsync(stateId, project, fixture.Checkout, 999, CancellationToken.None)
            .ConfigureAwait(false)).IsNull();
    }

    [Test]
    public async Task LegacyV1IssuesMigrateToShardedFilesWithBackupAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var issuesDir = Path.Combine(fixture.Checkout, ".devagents", "issues");
        Directory.CreateDirectory(issuesDir);
        var legacyPath = Path.Combine(issuesDir, "state.json");
        var legacyData = ManagedProjectData.Empty(stateId, project)
            .ObserveIssues([Source(project, 201, 5, "Migrated issue"),]) with
        {
            Revision = 3,
        };
        var legacyJson = JsonSerializer.Serialize(legacyData, ManagedProjectJsonContext.Default.ManagedProjectData);
        await File.WriteAllTextAsync(legacyPath, legacyJson, CancellationToken.None).ConfigureAwait(false);

        var repository = new FileManagedIssueRepository();
        var restored = await repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restored.Revision).IsEqualTo(3);
        await Assert.That(restored.Issues.Single().Source.Issue.Title).IsEqualTo("Migrated issue");
        await Assert.That(File.Exists(legacyPath)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(legacyPath + ".v1", CancellationToken.None).ConfigureAwait(false))
            .IsEqualTo(legacyJson);
        await Assert.That(File.Exists(Path.Combine(issuesDir, "index.json"))).IsTrue();
        await Assert.That(File.Exists(Path.Combine(issuesDir, "items", "issue-1.json"))).IsTrue();
    }

    [Test]
    public async Task TasksPersistPerEntityFilesWriteDirtyOnlyAndSupportFindAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var repository = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));

        var source1 = Source(project, 301, 1, "Issue one");
        var source2 = Source(project, 302, 2, "Issue two");
        var prep1 = new TaskPreparation(Guid.NewGuid(), [source1.Reference,], "development", false, PreparationStatus.NeedsInput,
            [], [], [], null, "Clarify one");
        var prep2 = new TaskPreparation(Guid.NewGuid(), [source2.Reference,], "development", false, PreparationStatus.NeedsInput,
            [], [], [], null, "Clarify two");

        var unitOfWork = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (unitOfWork.ConfigureAwait(false))
        {
            var data = unitOfWork.Data with
            {
                IssueSnapshots = [source1, source2,],
                Preparations = [prep1, prep2,],
            };
            await unitOfWork.CommitAsync(data, CancellationToken.None).ConfigureAwait(false);
        }

        var tasksDir = Path.Combine(fixture.Checkout, ".devagents", "tasks");
        var prep1Path = Path.Combine(tasksDir, "preparations", $"prep-{prep1.Id:N}.json");
        var prep2Path = Path.Combine(tasksDir, "preparations", $"prep-{prep2.Id:N}.json");
        await Assert.That(File.Exists(Path.Combine(tasksDir, "index.json"))).IsTrue();
        await Assert.That(File.Exists(prep1Path)).IsTrue();
        await Assert.That(File.Exists(prep2Path)).IsTrue();

        var untouchedTimestamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(prep1Path, untouchedTimestamp);

        var editWork = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (editWork.ConfigureAwait(false))
        {
            await editWork.CommitAsync(editWork.Data.WithPreparation(prep2 with { Diagnostic = "Updated two", }), CancellationToken.None)
                .ConfigureAwait(false);
        }

        await Assert.That(File.GetLastWriteTimeUtc(prep1Path)).IsEqualTo(untouchedTimestamp);
        await Assert.That(File.GetLastWriteTimeUtc(prep2Path)).IsNotEqualTo(untouchedTimestamp);

        var foundPrep = await repository.FindPreparationAsync(stateId, project, fixture.Checkout, prep2.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(foundPrep).IsNotNull();
        await Assert.That(foundPrep!.Diagnostic).IsEqualTo("Updated two");
        await Assert.That(await repository.FindPreparationAsync(stateId, project, fixture.Checkout, Guid.NewGuid(),
            CancellationToken.None).ConfigureAwait(false)).IsNull();
        await Assert.That(await repository.FindTaskAsync(stateId, project, fixture.Checkout, 1, CancellationToken.None)
            .ConfigureAwait(false)).IsNull();
    }

    [Test]
    public async Task UnsupportedV1TaskStateIsPreservedUntouchedAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var tasksDir = Path.Combine(fixture.Checkout, ".devagents", "tasks");
        Directory.CreateDirectory(tasksDir);
        var legacyPath = Path.Combine(tasksDir, "state.json");
        const string unsupported = "{ \"schemaVersion\": 1, \"tasks\": [] }";
        await File.WriteAllTextAsync(legacyPath, unsupported, CancellationToken.None).ConfigureAwait(false);

        var repository = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        await Assert.That(() => repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(await File.ReadAllTextAsync(legacyPath, CancellationToken.None).ConfigureAwait(false)).IsEqualTo(unsupported);
        await Assert.That(File.Exists(Path.Combine(tasksDir, "index.json"))).IsFalse();
    }

    [Test]
    public async Task ArchivedTasksMoveBetweenItemsAndArchiveDirectoriesAndRemainReadableAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var repository = new FileTaskRepository(Path.Combine(fixture.Root, "task-state"));
        var runtimeFixture = new RuntimeFixture();
        using var runtime = runtimeFixture.CreateService();
        var service = new TaskPreparationService(fixture.Service, repository, runtimeFixture.CreateWorkflow(runtime), TimeProvider.System);

        var task1 = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Active task", "Development", "Obj", "Ctx", ["src/A.cs",], [],
                [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "Deliv"),
            CancellationToken.None).ConfigureAwait(false);
        var task2 = await service.CreateManualTaskAsync(fixture.Root, stateId, project,
            new TaskCreateRequest("Done task", "Development", "Obj", "Ctx", ["src/B.cs",], [],
                [new("AC-1", "Out", "Proof", TaskCriterionKind.Outcome),], "main", "Deliv"),
            CancellationToken.None).ConfigureAwait(false);

        var uow = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (uow.ConfigureAwait(false))
        {
            var markedDone = uow.Data.Tasks.Single(item => item.Id == task2.Id) with
            {
                QueueOrder = 1,
                WorkflowRevisions =
                [
                    new TaskWorkflowRevision(1, task2.Current.Revision,
                    [
                        new TaskWorkflowStage(1, "Delivery", TaskWorkflowStageKind.Delivery,
                        [
                            new TaskWorkflowAttempt(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent,
                                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, task2.Current.PlanningRevision, "Delivered", []),
                        ]),
                    ],
                    []),
                ],
            };
            await uow.CommitAsync(uow.Data with
            {
                Tasks = uow.Data.Tasks.Select(item => item.Id == task2.Id ? markedDone : item).ToArray(),
            }, CancellationToken.None).ConfigureAwait(false);
        }

        var tasksDir = Path.Combine(fixture.Checkout, ".devagents", "tasks");
        var activePath = Path.Combine(tasksDir, "items", $"task-{task1.Id}.json");
        var archivePath2 = Path.Combine(tasksDir, "archive", $"task-{task2.Id}.json");
        await Assert.That(File.Exists(activePath)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(tasksDir, "archive", $"task-{task1.Id}.json"))).IsFalse();
        await Assert.That(File.Exists(archivePath2)).IsTrue();
        await Assert.That(File.Exists(Path.Combine(tasksDir, "items", $"task-{task2.Id}.json"))).IsFalse();

        // Cancel task 1 -> moves from items/ to archive/.
        await service.ControlAsync(project, task1.Id, TaskControlAction.Cancel, CancellationToken.None).ConfigureAwait(false);

        var archivePath1 = Path.Combine(tasksDir, "archive", $"task-{task1.Id}.json");
        await Assert.That(File.Exists(activePath)).IsFalse();
        await Assert.That(File.Exists(archivePath1)).IsTrue();

        var found1 = await repository.FindTaskAsync(stateId, project, fixture.Checkout, task1.Id, CancellationToken.None)
            .ConfigureAwait(false);
        var found2 = await repository.FindTaskAsync(stateId, project, fixture.Checkout, task2.Id, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(found1).IsNotNull();
        await Assert.That(found1!.IsArchived).IsTrue();
        await Assert.That(found2).IsNotNull();
        await Assert.That(found2!.IsDone).IsTrue();

        // Backward compatibility: an archived task still sitting in items/ remains readable.
        File.Move(archivePath2, Path.Combine(tasksDir, "items", $"task-{task2.Id}.json"));
        var restored = await repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restored.Tasks.Count).IsEqualTo(2);
    }

    [Test]
    public async Task MissingAndMismatchedShardsFailWithoutPoisoningSubsequentReadsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var stateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        var repository = new FileManagedIssueRepository();
        var work = await repository.BeginUnitOfWorkAsync(stateId, project, fixture.Checkout, CancellationToken.None)
            .ConfigureAwait(false);
        await using (work.ConfigureAwait(false))
        {
            var data = work.Data.ObserveIssues([Source(project, 501, 1, "First"), Source(project, 502, 2, "Second"),]);
            await work.CommitAsync(data, CancellationToken.None).ConfigureAwait(false);
        }

        var first = ProjectStoragePaths.IssueItemFile(fixture.Checkout, 1);
        var second = ProjectStoragePaths.IssueItemFile(fixture.Checkout, 2);
        var original = await File.ReadAllBytesAsync(first, CancellationToken.None).ConfigureAwait(false);
        File.Delete(first);
        await Assert.That(() => repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        File.Copy(second, first);
        await Assert.That(() => repository.FindIssueAsync(stateId, project, fixture.Checkout, 1, CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(() => repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
        await File.WriteAllBytesAsync(first, original, CancellationToken.None).ConfigureAwait(false);
        var restored = await repository.ReadAsync(stateId, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restored.Issues.Select(issue => issue.Id).SequenceEqual([1, 2,])).IsTrue();
    }

    [Test]
    public async Task SharedCommitReadersDoNotCreateLocksAndCanCancelBehindAWriterAsync()
    {
        using var fixture = new WorkspaceFixture();
        var path = ProjectStoragePaths.CommitLockFile(fixture.Checkout);
        var retry = TimeSpan.FromMilliseconds(10);
        var missing = await ProjectStoreFiles.AcquireSharedCommitAsync(fixture.Checkout, retry, CancellationToken.None)
            .ConfigureAwait(false);
        await using (missing.ConfigureAwait(false))
        {
            await Assert.That(File.Exists(path)).IsFalse();
        }

        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var writer = await ProjectStoreFiles.AcquireExclusiveAsync(path, retry, cancellation.Token).ConfigureAwait(false);
        await using (writer.ConfigureAwait(false))
        {
            var pending = ProjectStoreFiles.AcquireSharedCommitAsync(fixture.Checkout, retry, cancellation.Token);
            await Assert.That(pending.IsCompleted).IsFalse();
            await cancellation.CancelAsync().ConfigureAwait(false);
            await Assert.That(() => pending).Throws<OperationCanceledException>();
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = await ProjectStoreFiles.AcquireSharedCommitAsync(fixture.Checkout, retry, timeout.Token).ConfigureAwait(false);
        await using var firstLifetime = first.ConfigureAwait(false);
        var second = await ProjectStoreFiles.AcquireSharedCommitAsync(fixture.Checkout, retry, timeout.Token).ConfigureAwait(false);
        await using var secondLifetime = second.ConfigureAwait(false);
        await Assert.That(first).IsTypeOf<FileStream>();
        await Assert.That(second).IsTypeOf<FileStream>();
    }

    private static ObservedIssue Source(RepositoryIdentity project, long id, int number, string title)
    {
        var issue = new NativeIssue(id, number, title, "Body",
            new(FormattableString.Invariant($"https://github.com/owner/repo/issues/{number}")),
            "open", null, [], [], null, DateTimeOffset.UnixEpoch);
        return new(issue, IssueIntake.Revision(issue, project.RepositoryId), true);
    }
}