// -----------------------------------------------------------------------
// <copyright file="GranularityComplianceEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Evaluators;

public static class GranularityComplianceEvaluator
{
    public static AgentEvalCheck Evaluate(
        IReadOnlyList<PreparedTask> tasks,
        IReadOnlyList<long> eligibleIssueIds,
        TaskPreparationGranularity granularity,
        int? expectedTaskCount = null)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(eligibleIssueIds);

        var coveredIssues = tasks.SelectMany(t => t.Current.Sources)
            .Select(s => s.Source.IssueId)
            .ToHashSet();
        var missingIssues = eligibleIssueIds.Where(id => !coveredIssues.Contains(id)).ToArray();
        if (missingIssues.Length > 0)
        {
            return new("GranularityCompliance", false, 0.0,
                $"Missing coverage for eligible Issue(s): {string.Join(", ", missingIssues)}.");
        }

        if (expectedTaskCount is { } expected && tasks.Count != expected)
        {
            return new("GranularityCompliance", false, 0.0,
                $"Expected {expected} Task(s) for {granularity}, but produced {tasks.Count}.");
        }

        switch (granularity)
        {
            case TaskPreparationGranularity.OnePerIssue:
                var exact = tasks.Count == eligibleIssueIds.Count
                    && tasks.All(t => t.Current.Sources.Select(s => s.Source.IssueId).Distinct().Count() == 1);
                return new("GranularityCompliance", exact, exact ? 1.0 : 0.0,
                    exact
                        ? $"OnePerIssue satisfied: {tasks.Count} Tasks for {eligibleIssueIds.Count} Issues."
                        : $"OnePerIssue violated: {tasks.Count} Tasks for {eligibleIssueIds.Count} Issues.");

            case TaskPreparationGranularity.MergeIntoOne:
                var merged = tasks.Count == 1 && eligibleIssueIds.All(id => coveredIssues.Contains(id));
                return new("GranularityCompliance", merged, merged ? 1.0 : 0.0,
                    merged
                        ? $"MergeIntoOne satisfied: 1 Task covers {eligibleIssueIds.Count} Issues."
                        : $"MergeIntoOne violated: produced {tasks.Count} Tasks.");

            default:
                var valid = tasks.Count >= 1;
                return new("GranularityCompliance", valid, valid ? 1.0 : 0.0,
                    $"Auto granularity produced {tasks.Count} Task(s) covering {coveredIssues.Count} Issue(s).");
        }
    }
}