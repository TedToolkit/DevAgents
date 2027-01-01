// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowTimingSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class TaskWorkflowTimingSummary
{
    public static double CalculateTotalSeconds(PreparedTask task, int? definitionRevision = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        var rev = definitionRevision ?? task.Current.Revision;
        var revisions = task.WorkflowRevisions?.Where(item => item.DefinitionRevision == rev) ?? [];
        var total = TimeSpan.Zero;
        foreach (var workflow in revisions)
        {
            foreach (var stage in workflow.Stages.Concat(workflow.Slices.SelectMany(slice => slice.Stages)))
            {
                foreach (var attempt in stage.Attempts)
                {
                    if (attempt.FinishedAt is { } finished && finished >= attempt.StartedAt)
                    {
                        total += finished - attempt.StartedAt;
                    }
                }
            }
        }

        return Math.Round(total.TotalSeconds, 2);
    }

    public static string BuildDeliveryBody(PreparedTask task, TaskWorkflowRevision revision, string? diffStat = null,
        IReadOnlyDictionary<long, int>? issueNumbers = null, IReadOnlySet<long>? closingIssues = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(revision);

        var sb = new StringBuilder();
        sb.AppendLine("## Summary")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Task `&{task.Id}`")
            .AppendLine()
            .AppendLine(task.Current.Objective);

        if (task.Current.Sources.Count > 0)
        {
            sb.AppendLine()
                .AppendLine("### Source Issues");
            foreach (var source in task.Current.Sources)
            {
                var keyword = closingIssues?.Contains(source.Source.IssueId) == true ? "Closes" : "Refs";
                var id = source.Source.IssueId;
                var reference = issueNumbers is not null && issueNumbers.TryGetValue(id, out var number) && number > 0
                    ? FormattableString.Invariant($"{keyword} #{number}")
                    : FormattableString.Invariant($"Source ID `{id}`");
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {reference} (`{source.Source.Revision}`)");
            }
        }

        var stages = revision.Stages.Concat(revision.Slices.SelectMany(slice => slice.Stages)).ToArray();
        var totalSeconds = CalculateTotalSeconds(task, revision.DefinitionRevision);

        sb.AppendLine()
            .AppendLine("### Workflow Timing & Stage Summary")
            .AppendLine()
            .AppendLine("| Stage | Actor | State | Duration | Candidate |")
            .AppendLine("| --- | --- | --- | --- | --- |");

        foreach (var stage in stages)
        {
            var latest = stage.Attempts.Count > 0 ? stage.Attempts[^1] : null;
            var actor = latest?.Actor.ToString() ?? "Harness";
            var state = latest?.State.ToString() ?? "NotStarted";
            var duration = TimeSpan.Zero;
            foreach (var attempt in stage.Attempts)
            {
                if (attempt.FinishedAt is { } finished && finished >= attempt.StartedAt)
                {
                    duration += finished - attempt.StartedAt;
                }
            }

            var durationText = TimeSpan.FromSeconds(Math.Floor(duration.TotalSeconds))
                .ToString("c", CultureInfo.InvariantCulture);
            var candidate = FormatCandidateRevision(latest?.CandidateRevision);
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {stage.Title} | {actor} | {state} | `{durationText}` | `{candidate}` |");
        }

        var totalFormatted = TimeSpan.FromSeconds(Math.Floor(totalSeconds))
            .ToString("c", CultureInfo.InvariantCulture);
        sb.AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"**Total Recorded Execution Time**: `{totalFormatted}` ({totalSeconds:0.##}s)");

        if (!string.IsNullOrWhiteSpace(diffStat))
        {
            sb.AppendLine()
                .AppendLine("### Diff Stat")
                .AppendLine()
                .AppendLine("```text")
                .AppendLine(diffStat.Trim())
                .AppendLine("```");
        }

        return sb.ToString().TrimEnd();
    }

    private static string FormatCandidateRevision(string? sha)
    {
        if (string.IsNullOrEmpty(sha))
        {
            return "-";
        }

        return sha.Length > 8 ? sha[..8] : sha;
    }
}