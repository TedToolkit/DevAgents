// -----------------------------------------------------------------------
// <copyright file="IssuePublication.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace TedToolkit.DevAgents.Application.Chat;

public static class IssuePublication
{
    public static string PayloadDigest(string title, string body)
    {
        return ChatProjectData.Digest(JsonSerializer.Serialize(new[] { title, body, }, ChatJsonContext.Default.StringArray));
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