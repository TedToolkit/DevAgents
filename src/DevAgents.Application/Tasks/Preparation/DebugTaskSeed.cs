// -----------------------------------------------------------------------
// <copyright file="DebugTaskSeed.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Tasks;

public static class DebugTaskSeed
{
    public static async Task InitializeAsync(WorkspaceService workspace, ITaskRepository repository, IManagedIssueRepository issues,
        WorkspaceProjectPreview preview, ITaskWorktreeManager worktrees, ITaskDeliveryArtifactStore artifacts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(worktrees);
        ArgumentNullException.ThrowIfNull(artifacts);
        var project = preview.Project.Registration.Identity;
        var examples = preview.Tasks;
        var sources = examples.Select(task => task.Current.Sources.Single().Source).ToArray();
        var context = await workspace.CaptureTaskContextAsync(project, sources, cancellationToken).ConfigureAwait(false);
        var claim = await repository.BeginUnitOfWorkAsync(context.Registration.ProjectStateId, project, context.WorkingDirectory,
            cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        if (claim.Data.Revision != 0 || claim.Data.Tasks.Count != 0)
        {
            throw new InvalidOperationException("Sample Tasks require an empty project.");
        }

        await claim.CommitAsync(claim.Data.WithIssueSnapshots(context.Sources), cancellationToken).ConfigureAwait(false);
        var tasks = examples.Select(task => task with
        {
            Revisions = [task.Current with { PlanningRevision = context.Target.Revision, },],
        }).ToArray();
        for (var i = 0; i < tasks.Length; i++)
        {
            if (tasks[i].DeliveryApprovalRequired == true)
            {
                tasks[i] = await PrepareTrialAsync(tasks[i], context.WorkingDirectory, worktrees, artifacts, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var inventories = tasks.Select(task => new RequirementInventory(task.Current.Sources.Single().Source,
            [new("R-1", task.Current.Objective, task.Current.TargetBranch),])).ToArray();
        var candidate = claim.Data with { Tasks = tasks, TaskHighWater = tasks.Length, Inventories = inventories, };
        var preparation = new TaskPreparation(Guid.NewGuid(), sources, context.Target.Branch, false, PreparationStatus.Prepared,
            [], tasks.Select(task => task.Id).ToArray(), [], null, null, context.Target.Revision, context.Registration.ConnectionId);
        var targets = new Dictionary<string, string>() { [context.Target.Branch] = context.Target.Revision, };
        var admission = VerifiedTaskAdmission.Create(claim.Data, candidate, preparation, context, targets, false, DateTimeOffset.UtcNow);
        await claim.AdmitAsync(admission, cancellationToken).ConfigureAwait(false);

        var issueClaim = await issues.BeginUnitOfWorkAsync(context.Registration.ProjectStateId, project, context.WorkingDirectory,
            cancellationToken).ConfigureAwait(false);
        await using var issueLifetime = issueClaim.ConfigureAwait(false);
        var data = issueClaim.Data.ObserveIssues(context.Sources);
        foreach (var issue in data.Issues.Where(item => sources.Contains(item.Source.Reference)))
        {
            var source = issue.Source;
            var comments = preview.ManagedIssues.Single(item => item.Source.Reference == source.Reference).Discussion!.Comments;
            var discussion = IssueDiscussionEvidence.Create(source.Reference, source.Issue.Author, comments);
            var inventory = inventories.Single(item => item.Source == source.Reference);
            var definition = IssueDefinitionAnalysis.Import(issue, source, inventory, DateTimeOffset.UtcNow, discussion);
            data = data.WithIssue(issue with
            {
                Discussion = discussion,
                Definitions = [definition,],
                CurrentDefinitionVersion = definition.Version,
            });
        }

        await issueClaim.CommitAsync(data, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<PreparedTask> PrepareTrialAsync(PreparedTask task, string checkout, ITaskWorktreeManager worktrees,
        ITaskDeliveryArtifactStore artifacts, CancellationToken token)
    {
        var definition = task.Current with { RequireDeliveryApproval = true, DeliveryMode = TaskDeliveryMode.DirectCommit, };
        var branch = TaskWorkflowDeliveryExecutor.ResolveTaskBranchName(task, TaskWorkflowProfile.CodeTdd);
        var worktree = await worktrees.EnsureWorktreeAsync(checkout, task.Id, branch, definition.TargetBranch,
            definition.PlanningRevision, false, token).ConfigureAwait(false);
        await File.AppendAllTextAsync(Path.Combine(worktree.WorktreePath, "src", "Items.ps1"),
            "\nfunction Format-NoteTitle { param([string]$Title) \"Notebook - $Title\" }\n", token).ConfigureAwait(false);
        await File.AppendAllTextAsync(Path.Combine(worktree.WorktreePath, "tests", "Items.Tests.ps1"),
            "\nif ((Format-NoteTitle 'First note') -cne 'Notebook - First note') { throw 'Note title' }\n", token).ConfigureAwait(false);
        var commit = await worktrees.CommitCheckpointAsync(worktree.WorktreePath, "feat: preview note titles",
            definition.Scope, false, token).ConfigureAwait(false);
        if (!commit.HasChanges || commit.FrameViolation is not null || string.IsNullOrWhiteSpace(commit.CommitSha))
        {
            throw new InvalidOperationException(commit.FrameViolation ?? "The local Notebook trial could not be created.");
        }

        var head = commit.CommitSha;
        var bundle = await artifacts.StageAsync(checkout, task.Id, null, worktree.WorktreePath, null,
            worktree.BaseCommitSha, head, 0, token).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        var delivery = new TaskDeliveryRecord(branch, worktree.WorktreePath, TaskDeliveryMode.DirectCommit,
            State: "Awaiting your approval", LastCommitSha: head, UpdatedAt: now, BaseCommitSha: worktree.BaseCommitSha,
            DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, StatusMessage: "Awaiting your approval", Artifacts: bundle,
            DeliveryTakeaway: definition.Objective, ApprovalRequestId: Guid.NewGuid(), ApprovalDefinitionRevision: definition.Revision);
        var workflow = new TaskWorkflowRevision(1, definition.Revision,
            [Passed(1, TaskWorkflowStageKind.Validation), Passed(2, TaskWorkflowStageKind.Planning),
             Passed(5, TaskWorkflowStageKind.Verification), Passed(6, TaskWorkflowStageKind.Review),],
            [new(1, definition.Title, definition.Objective, ["AC-1",],
                [Passed(3, TaskWorkflowStageKind.Test), Passed(4, TaskWorkflowStageKind.Implementation),]),],
            TaskWorkflowProfile.CodeTdd);
        return task with
        {
            Revisions = [definition,],
            ControlHistory = [new(TaskControlAction.Start, now, definition.Revision),],
            WorktreeBranch = branch,
            WorkflowRevisions = [workflow,],
            Delivery = delivery,
        };

        TaskWorkflowStage Passed(int id, TaskWorkflowStageKind kind)
        {
            return new(id, kind.ToString(), kind,
                [new(1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Harness, now, now, head, "Sample workflow", []),]);
        }
    }
}
#endif