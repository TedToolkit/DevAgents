// -----------------------------------------------------------------------
// <copyright file="TaskProjectReadSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal sealed class TaskProjectReadSnapshot(
    IReadOnlyDictionary<long, NativeIssueDiscussion> discussions,
    Func<PreparedTask, TaskProjectData?, TaskWorkspaceContext> resolve)
{
    public (TaskWorkspaceContext Context, IReadOnlyDictionary<long, NativeIssueDiscussion> Discussions) ResolveTask(
        PreparedTask task, TaskProjectData? data)
    {
        var context = resolve(task, data);

        // Only after matching the live Issue, bind its live comments to the same frozen source used at dispatch.
        var verified = new Dictionary<long, NativeIssueDiscussion>();
        foreach (var source in context.Sources)
        {
            var discussion = discussions[source.Issue.Id];
            verified.Add(source.Issue.Id, discussion.IsAvailable && discussion.Source != source.Reference
                ? IssueDiscussionEvidence.Create(source.Reference, discussion.Author, discussion.Comments)
                : discussion);
        }

        return (context, verified);
    }
}