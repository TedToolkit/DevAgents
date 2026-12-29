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
        WorkspaceProjectPreview preview, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(preview);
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
        foreach (var issue in data.Issues)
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
}
#endif