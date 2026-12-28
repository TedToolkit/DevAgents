// -----------------------------------------------------------------------
// <copyright file="IssuePublication.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Application.Chat;

public static class IssuePublication
{
    public static string PayloadDigest(string title, string body, IReadOnlyList<string>? labels = null,
        string? milestone = null)
    {
        var normalized = labels is { Count: > 0, }
            ? labels
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];
        var normalizedMilestone = string.IsNullOrWhiteSpace(milestone) ? null : milestone.Trim();
        if (normalized.Length == 0 && normalizedMilestone is null)
        {
            return ChatProjectData.Digest(JsonSerializer.Serialize(new[] { title, body, }, ChatJsonContext.Default.StringArray));
        }

        var entries = new List<string>(2 + normalized.Length + 1) { title, body, };
        entries.AddRange(normalized);
        if (normalizedMilestone is not null)
        {
            entries.Add($"milestone:{normalizedMilestone}");
        }

        return ChatProjectData.Digest(JsonSerializer.Serialize(entries.ToArray(), ChatJsonContext.Default.StringArray));
    }

    public static string GoalMarker(string objective)
    {
        ArgumentNullException.ThrowIfNull(objective);
        return $"<!-- devagents:goal:{ChatProjectData.Digest(objective.Trim())} -->";
    }

    internal static string OperationMarker(in Guid id, int revision)
    {
        return FormattableString.Invariant($"<!-- devagents:operation:{id:N}:{revision} -->");
    }
}