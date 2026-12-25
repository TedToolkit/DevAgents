// -----------------------------------------------------------------------
// <copyright file="PrepareEvaluationRunner.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Evaluators;

public static class PrepareEvaluationRunner
{
    public static AgentEvalReport Evaluate(
        string caseId,
        IReadOnlyList<PreparedTask> tasks,
        IReadOnlyList<long> eligibleIssueIds,
        ResolvedOutputLanguage expectedLanguage,
        TaskPreparationGranularity granularity,
        bool expectConfirmationItems = false,
        int? expectedTaskCount = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(caseId);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(eligibleIssueIds);
        ArgumentNullException.ThrowIfNull(expectedLanguage);

        var granularityCheck = GranularityComplianceEvaluator.Evaluate(tasks, eligibleIssueIds, granularity, expectedTaskCount);
        var checks = new List<AgentEvalCheck>() { granularityCheck, };

        foreach (var task in tasks)
        {
            checks.Add(LanguageComplianceEvaluator.Evaluate(task.Current, expectedLanguage));
            checks.Add(TaskCompletenessEvaluator.EvaluateForEval(task.Current, expectConfirmationItems));
        }

        var passed = checks.All(c => c.Passed);
        var score = checks.Count == 0 ? 0.0 : checks.Average(c => c.Score);
        return new(caseId, passed, score, checks);
    }
}