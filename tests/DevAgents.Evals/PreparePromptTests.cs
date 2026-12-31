// -----------------------------------------------------------------------
// <copyright file="PreparePromptTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Prepare;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Evals;

internal sealed class PreparePromptTests
{
    [Test]
    public async Task BatchPromptIncludesTheSelectedBranchAsync()
    {
        var outputLanguage = OutputLanguageResolver.Resolve(AppearanceLanguage.SimplifiedChinese, "zh-CN");
        var prompt = PreparePromptBuilder.BuildBatchPrompt(
            "development",
            outputLanguage,
            TaskPreparationGranularity.Auto,
            """{"planningSources":[{"issueId":1,"revision":"r1"}]}""");
        await Assert.That(prompt).Contains("development");
    }
}