// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowProfileClassifier.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class TaskWorkflowProfileClassifier
{
    private static readonly string[] _documentationKinds =
    [
        "documentation",
        "docs",
        "doc",
        "specification",
        "spec",
    ];

    private static readonly string[] _investigationKinds =
    [
        "investigation",
        "research",
        "audit",
        "analysis",
        "triage",
    ];

    /// <summary>Deterministically infers the default workflow profile from task kind and scope at zero AI token cost.</summary>
    /// <param name="definition">The task definition.</param>
    /// <returns>The inferred default workflow profile.</returns>
    public static TaskWorkflowProfile InferDefault(TaskDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var kind = definition.Kind.Trim();
        if (_documentationKinds.Any(item => string.Equals(kind, item, StringComparison.OrdinalIgnoreCase)))
        {
            return TaskWorkflowProfile.Documentation;
        }

        if (_investigationKinds.Any(item => string.Equals(kind, item, StringComparison.OrdinalIgnoreCase)))
        {
            return TaskWorkflowProfile.Investigation;
        }

        if (definition.Scope.Count > 0 && definition.Scope.All(LooksLikeDocumentationScopeEntry))
        {
            return TaskWorkflowProfile.Documentation;
        }

        return TaskWorkflowProfile.CodeTdd;
    }

    public static bool TryParseProfile(string? value, out TaskWorkflowProfile profile)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            profile = TaskWorkflowProfile.CodeTdd;
            return false;
        }

        var normalized = value.Trim();
        if (Enum.TryParse(normalized, ignoreCase: true, out profile))
        {
            return true;
        }

        if (_documentationKinds.Any(item => string.Equals(normalized, item, StringComparison.OrdinalIgnoreCase)))
        {
            profile = TaskWorkflowProfile.Documentation;
            return true;
        }

        if (_investigationKinds.Any(item => string.Equals(normalized, item, StringComparison.OrdinalIgnoreCase)))
        {
            profile = TaskWorkflowProfile.Investigation;
            return true;
        }

        profile = TaskWorkflowProfile.CodeTdd;
        return false;
    }

    private static bool LooksLikeDocumentationScopeEntry(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return false;
        }

        var trimmed = entry.Trim();
        return trimmed.Contains(".md", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains(".markdown", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("docs/", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("docs\\", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("README", StringComparison.OrdinalIgnoreCase);
    }
}