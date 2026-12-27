// -----------------------------------------------------------------------
// <copyright file="TaskProjectReadSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Tasks;

internal sealed class TaskProjectReadSnapshot(
    Guid workspaceId,
    Guid projectStateId,
    string workingDirectory,
    Func<IReadOnlyList<TaskIssueSelection>, string, (TaskWorkspaceContext Context, TaskBranchContext Branch,
        IReadOnlyDictionary<long, NativeIssueDiscussion> Discussions)> resolver)
{
    public Guid WorkspaceId { get; } = workspaceId;

    public Guid ProjectStateId { get; } = projectStateId;

    public string WorkingDirectory { get; } = workingDirectory;

    public (TaskWorkspaceContext Context, TaskBranchContext Branch,
        IReadOnlyDictionary<long, NativeIssueDiscussion> Discussions) ResolveTask(
        IReadOnlyList<TaskIssueSelection> selection,
        string targetBranch)
    {
        return resolver(selection, targetBranch);
    }
}