// -----------------------------------------------------------------------
// <copyright file="PrepareLiveEvalTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Prepare;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Evals;

internal sealed class PrepareLiveEvalTests
{
    [Test]
    public async Task LivePreparePromptAndEvaluatorSmokeAsync()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("DEVAGENTS_RUN_LIVE_EVALS"), "1", StringComparison.Ordinal))
        {
            return;
        }

        var outputLanguage = OutputLanguageResolver.Resolve(AppearanceLanguage.SimplifiedChinese, "zh-CN");
        var prompt = PreparePromptBuilder.BuildBatchPrompt(
            "development",
            outputLanguage,
            TaskPreparationGranularity.Auto,
            """{"planningSources":[{"issueId":1,"revision":"r1"}]}""");
        var check = string.IsNullOrWhiteSpace(prompt)
            ? new AgentEvalCheck("PromptBuild", false, 0.0, "Prompt was empty.")
            : new AgentEvalCheck("PromptBuild", true, 1.0, "Live eval prompt constructed.");
        await Assert.That(check.Passed).IsTrue();
    }
}