// -----------------------------------------------------------------------
// <copyright file="TaskGitCommitFormatter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static class TaskGitCommitFormatter
{
    private const string COMMIT_PREFIX = "COMMIT_MESSAGE:";

    public static TaskGitCommitIdentity CreateIdentity(AgentRole role, AgentRunResult? result)
    {
        if (result is null)
        {
            return new("DevAgents · Harness", "harness@devagents.local");
        }

        var roleName = role.ToString();
        var runtimeName = result.Runtime.ToString();
        var model = string.IsNullOrWhiteSpace(result.ModelId) ? "default" : result.ModelId.Trim();
        var authorName = $"DevAgents · {roleName} ({runtimeName}/{model})";
        var emailRole = SanitizeEmailSegment(roleName);
        var emailRuntime = SanitizeEmailSegment(runtimeName);
        var authorEmail = $"agent.{emailRole}.{emailRuntime}@devagents.local";
        return new(authorName, authorEmail);
    }

    public static (string CommitMessage, string CleanSummary) FormatCommit(
        string? rawResponse,
        string fallbackSubject,
        string stageLabel,
        int attemptNumber,
        AgentRole role,
        AgentRunResult? result,
        double? durationSeconds)
    {
        var (subject, cleanSummary) = ExtractSubjectAndCleanSummary(rawResponse, fallbackSubject);
        var sb = new StringBuilder();
        sb.AppendLine(subject)
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Stage: {stageLabel} (attempt #{attemptNumber})")
            .AppendLine(CultureInfo.InvariantCulture, $"Agent-Role: {role}");

        if (result is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Agent-Runtime: {result.Runtime}");
            if (!string.IsNullOrWhiteSpace(result.ModelId))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Agent-Model: {result.ModelId.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(result.ReasoningEffort))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Agent-Effort: {result.ReasoningEffort.Trim()}");
            }

            if (FormatTokenTrailer(result.TokenUsage) is { } tokenTrailer)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Agent-Tokens: {tokenTrailer}");
            }

            var sessionRef = !string.IsNullOrWhiteSpace(result.SessionId) ? result.SessionId : result.RunId;
            if (!string.IsNullOrWhiteSpace(sessionRef))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Agent-Session: {sessionRef.Trim()}");
            }
        }

        if (durationSeconds is { } seconds and >= 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Duration-Seconds: {seconds:0.0}");
        }

        return (sb.ToString().TrimEnd(), cleanSummary);
    }

    internal static (string Subject, string CleanSummary) ExtractSubjectAndCleanSummary(
        string? rawResponse, string fallbackSubject)
    {
        if (string.IsNullOrWhiteSpace(rawResponse))
        {
            return (SanitizeSubject(fallbackSubject), "");
        }

        var lines = rawResponse.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? extracted = null;
        var kept = new List<string>(lines.Length);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (extracted is null && trimmed.StartsWith(COMMIT_PREFIX, StringComparison.OrdinalIgnoreCase))
            {
                var candidate = trimmed[COMMIT_PREFIX.Length..].Trim().Trim('`', '"', '\'');
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    extracted = candidate;
                    continue;
                }
            }

            kept.Add(line);
        }

        var subject = SanitizeSubject(extracted ?? fallbackSubject);
        var cleanSummary = string.Join('\n', kept).Trim();
        return (subject, cleanSummary);
    }

    private static string? FormatTokenTrailer(AgentTokenUsage? usage)
    {
        if (usage is null)
        {
            return null;
        }

        var parts = new List<string>(5);
        if (usage.InputTokens is { } input)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"input={input}"));
        }

        if (usage.CachedInputTokens is { } cached)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"cached={cached}"));
        }

        if (usage.OutputTokens is { } output)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"output={output}"));
        }

        if (usage.ThinkingTokens is { } thinking)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"thinking={thinking}"));
        }

        if (usage.EffectiveTotal is { } total)
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"total={total}"));
        }

        return parts.Count > 0 ? string.Join(' ', parts) : null;
    }

    private static string SanitizeSubject(string subject)
    {
        var singleLine = subject.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return singleLine.Length > 120 ? singleLine[..117].TrimEnd() + "..." : singleLine;
    }

    private static string SanitizeEmailSegment(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        var result = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(result) ? "agent" : result;
    }
}