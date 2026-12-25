// -----------------------------------------------------------------------
// <copyright file="PrepareEvalCases.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Evals;

internal static class PrepareEvalCases
{
    public static readonly RepositoryIdentity SampleProject = new(
        RepositoryPlatform.GitHub,
        new("https://api.github.com/"),
        42);

    public static PreparedTask MakeTask(
        int id,
        string title,
        string objective,
        string context,
        IReadOnlyList<string> scope,
        IReadOnlyList<string> constraints,
        IReadOnlyList<TaskCriterion> criteria,
        string deliverable,
        IReadOnlyList<long> sourceIssueIds,
        IReadOnlyList<TaskConfirmationItem>? confirmationItems = null)
    {
        var sources = sourceIssueIds.Select(issueId => new TaskSource(
            new(issueId, $"rev-{issueId}"),
            [new($"req-{issueId}", criteria.Select(c => c.Id).ToArray()),])).ToArray();
        var definition = new TaskDefinition(
            1,
            "Feature",
            title,
            objective,
            context,
            scope,
            constraints,
            criteria,
            "development",
            "0123456789abcdef0123456789abcdef01234567",
            sources,
            [],
            deliverable,
            ConfirmationItems: confirmationItems);
        return new(id, [definition,], null);
    }

    public static ResolvedOutputLanguage Chinese()
    {
        return OutputLanguageResolver.Resolve(AppearanceLanguage.SimplifiedChinese, "en-US");
    }

    public static ResolvedOutputLanguage English()
    {
        return OutputLanguageResolver.Resolve(AppearanceLanguage.English, "zh-CN");
    }

    public static ResolvedOutputLanguage Japanese()
    {
        return OutputLanguageResolver.Resolve(AppearanceLanguage.Japanese, "en-US");
    }
}