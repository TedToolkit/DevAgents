// -----------------------------------------------------------------------
// <copyright file="ReadOnlyAgentReply.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Agents;

/// <summary>Bounded response correction for read-only requests. Never replay a writable turn.</summary>
internal static class ReadOnlyAgentReply
{
    internal static async Task<(AgentRunResult Run, T? Payload)> RequestAsync<T>(
        string prompt,
        JsonElement schema,
        JsonTypeInfo<T> type,
        Func<string, Task<AgentRunResult>> send,
        Func<T, string?> validate,
        CancellationToken cancellationToken)
        where T : class
    {
        var next = prompt;
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var run = await send(next).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (run.IsPartial || (run.Status != AgentRunStatus.Completed
                && !(run.Status == AgentRunStatus.Failed && run.InvalidStructuredOutput)))
            {
                return (run, null);
            }

            string? problem;
            try
            {
                var response = run.InvalidStructuredOutput ? "" : Unwrap(run.FinalResponse);
                var value = response.Length == 0 ? null : JsonSerializer.Deserialize(response, type);
                problem = value is null ? run.Diagnostic ?? "The response was empty. A JSON object is required." : validate(value);
                if (problem is null)
                {
                    return (run with { FinalResponse = response, }, value);
                }
            }
            catch (JsonException error)
            {
                problem = FormattableString.Invariant(
                    $"Cannot parse JSON at {error.Path ?? "$"}, line {error.LineNumber}, byte {error.BytePositionInLine}.")
                    + " Check syntax and the expected type at this location.";
            }

            if (attempt > 0)
            {
                return (run with
                {
                    Status = AgentRunStatus.Failed,
                    Diagnostic = $"Invalid structured response after correction. {problem} Retry or change the assigned model.",
                }, null);
            }

            // Preserve the complete original request even for runtimes that archive the previous session.
            next = $"""
                Your previous answer could not be parsed. {problem}
                Correct it now. Return one complete JSON object only, without narration or markdown.
                Use this exact JSON schema and preserve the original requirements and authority.
                {schema.GetRawText()}

                {prompt}
                """;
        }
    }

    private static string Unwrap(string? response)
    {
        var text = response?.Trim() ?? "";
        var fence = text.IndexOf("```", StringComparison.Ordinal);
        if (fence < 0 || !text.EndsWith("```", StringComparison.Ordinal) || text.AsSpan(0, fence).Contains('{'))
        {
            return text;
        }

        var start = text.IndexOf('\n', fence, StringComparison.Ordinal);
        return start >= 0 && start < text.Length - 3 ? text[(start + 1)..^3].Trim() : text;
    }
}