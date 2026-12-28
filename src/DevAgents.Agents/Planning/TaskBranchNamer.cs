// -----------------------------------------------------------------------
// <copyright file="TaskBranchNamer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Planning;

public static class TaskBranchNamer
{
    public static string Generate(int taskId, TaskWorkflowProfile profile, string title)
    {
        var prefix = profile switch
        {
            TaskWorkflowProfile.Documentation => "docs",
            TaskWorkflowProfile.Investigation => "research",
            _ => "feat",
        };
        var slug = BuildSlug(title);
        var candidate = string.IsNullOrEmpty(slug)
            ? string.Create(CultureInfo.InvariantCulture, $"{prefix}/task-{taskId}")
            : string.Create(CultureInfo.InvariantCulture, $"{prefix}/task-{taskId}-{slug}");
        return candidate.Length > 60 ? candidate[..60].TrimEnd('-') : candidate;
    }

    public static string? SanitizeBranchName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim().Replace('\\', '/');
        if (trimmed.Contains("..", StringComparison.Ordinal)
            || trimmed.StartsWith('/', StringComparison.Ordinal)
            || trimmed.EndsWith('/', StringComparison.Ordinal)
            || trimmed.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var sb = new StringBuilder(trimmed.Length);
        foreach (var ch in trimmed)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '/' or '-' or '_' or '.')
            {
                sb.Append(ch);
            }
            else if (char.IsWhiteSpace(ch))
            {
                sb.Append('-');
            }
        }

        var result = sb.ToString().Trim('-', '/', '.');
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    public static string ToWorktreeFolderName(int taskId, string branchName)
    {
        var slug = ToWorktreeFolderName(branchName);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(branchName));
        var key = Convert.ToHexStringLower(digest.AsSpan(0, 8));
        return FormattableString.Invariant($"task-{taskId}-{key}-{slug[..Math.Min(40, slug.Length)]}");
    }

    public static string ToWorktreeFolderName(string branchName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        var sanitized = SanitizeBranchName(branchName) ?? branchName.Trim();
        var sb = new StringBuilder(sanitized.Length);
        foreach (var ch in sanitized)
        {
            sb.Append(ch is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : ch);
        }

        var folder = sb.ToString().Trim('-', '.');
        return string.IsNullOrWhiteSpace(folder) ? "task-worktree" : folder;
    }

    private static string BuildSlug(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "";
        }

        var sb = new StringBuilder();
        var prevDash = false;
        foreach (var rawChar in title.Trim())
        {
            var ch = char.ToLowerInvariant(rawChar);
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevDash = false;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }

            if (sb.Length >= 36)
            {
                break;
            }
        }

        return sb.ToString().Trim('-');
    }
}