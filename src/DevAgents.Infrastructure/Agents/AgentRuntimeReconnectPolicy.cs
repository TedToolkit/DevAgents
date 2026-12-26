// -----------------------------------------------------------------------
// <copyright file="AgentRuntimeReconnectPolicy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Http;
using System.Net.Sockets;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Agents;

internal static class AgentRuntimeReconnectPolicy
{
    private static readonly TimeSpan[] _backoff =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
    ];

    public static TimeSpan GetDelay(int attempt)
    {
        return _backoff[Math.Min(Math.Max(0, attempt), _backoff.Length - 1)];
    }

    public static async Task WaitBeforeReconnectAsync(
        int attempt, TimeProvider time, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        progress?.Report(new AgentRunEvent("Connection lost. Reconnecting..."));
        await Task.Delay(GetDelay(attempt), time, cancellationToken).ConfigureAwait(false);
    }

    public static bool IsTransientDisconnect(
        Exception exception, Func<Exception, bool> isMissingExecutable, Func<Exception, bool>? extraMatch = null)
    {
        if (isMissingExecutable(exception))
        {
            return false;
        }

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is IOException or TimeoutException or HttpRequestException or SocketException
                || extraMatch?.Invoke(current) == true)
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsTransientDisconnectDiagnostic(string? diagnostic, string? stderr = null)
    {
        var combined = string.IsNullOrEmpty(stderr) ? diagnostic : $"{diagnostic}\n{stderr}";
        if (string.IsNullOrWhiteSpace(combined)
            || combined.Contains("usage limit", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("usagelimit", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("schema", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("sign in", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("authentication", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("quota", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return combined.Contains("disconnect", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("network", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("econnreset", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("etimedout", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("fetch failed", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("socket hang up", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("broken pipe", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("stream closed", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("unexpected eof", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("temporarily unavailable", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("502", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("503", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("504", StringComparison.OrdinalIgnoreCase);
    }
}