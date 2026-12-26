// -----------------------------------------------------------------------
// <copyright file="InvestigationPromptBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class InvestigationPromptBuilder
{
    public static string Build(
        TaskDefinition definition,
        string contextMap,
        ResolvedOutputLanguage outputLanguage,
        string? failureDigest = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Objective);
        ArgumentException.ThrowIfNullOrWhiteSpace(contextMap);
        ArgumentNullException.ThrowIfNull(outputLanguage);

        var sb = new StringBuilder();
        sb.AppendLine("You are the Developer agent performing a READ-ONLY Investigation.")
            .AppendLine("Frame rule: Do NOT create, edit, or delete any files in the worktree.")
            .AppendLine("Cite exact local file paths and symbol names observed in the repository.")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture,
                $"Write your structured findings report in {outputLanguage.InstructionName} (`{outputLanguage.CultureTag}`).")
            .AppendLine()
            .AppendLine(contextMap.Trim())
            .AppendLine()
            .AppendLine("## Investigation Scope")
            .AppendLine(CultureInfo.InvariantCulture, $"- Title: {definition.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- Objective: {definition.Objective}");

        if (!string.IsNullOrWhiteSpace(definition.Context))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Context: {definition.Context}");
        }

        if (definition.Scope.Count > 0)
        {
            sb.AppendLine("- Target Paths:");
            foreach (var item in definition.Scope)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - `{item}`");
            }
        }

        if (!string.IsNullOrWhiteSpace(failureDigest))
        {
            sb.AppendLine()
                .AppendLine("## Verification Feedback")
                .AppendLine(failureDigest.Trim());
        }

        return sb.ToString().TrimEnd();
    }
}