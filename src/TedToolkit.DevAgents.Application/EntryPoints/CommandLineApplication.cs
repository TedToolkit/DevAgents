// -----------------------------------------------------------------------
// <copyright file="CommandLineApplication.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Application.EntryPoints;

[Singleton]
public sealed class CommandLineApplication(IRuntimeService runtime, IAgentService agents, IIssueService issues)
{
    public static bool CanHandle(string[] args)
    {
        return args is ["--check-codex",] or ["--analyze", _, _,] or ["--create-issue", _, _, _, _, _, _,];
    }

    public Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, in CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        return args switch
        {
            ["--check-codex",] => CheckCodexAsync(output, cancellationToken),
            ["--analyze", var directory, var prompt,] => AnalyzeAsync(directory, prompt, output, error, cancellationToken),
            ["--create-issue", var platform, var apiAddress, var project, var credential, var workspace, var objective,]
                => CreateIssueAsync(platform, apiAddress, project, credential, workspace, objective, output, error, cancellationToken),
            _ => throw new ArgumentException("Unknown command.", nameof(args)),
        };
    }

    private async Task<int> CheckCodexAsync(TextWriter output, CancellationToken cancellationToken)
    {
        var state = await runtime.RefreshAsync(cancellationToken).ConfigureAwait(false);
        var snapshot = state.Snapshot;
        await output.WriteLineAsync(($"{snapshot.Runtime}: {snapshot.Connection}; Passenger: {snapshot.PassengerAvailable}; "
            + $"plan: {snapshot.Plan ?? "Unknown"}.").AsMemory(), CancellationToken.None).ConfigureAwait(false);
        await output.WriteLineAsync($"Selectable models: {snapshot.Models.Count}; usage: {snapshot.Usage.State}.".AsMemory(),
            CancellationToken.None).ConfigureAwait(false);
        foreach (var window in snapshot.Usage.Windows)
        {
            var used = window.UsedPercent?.ToString(CultureInfo.InvariantCulture) ?? "Unknown";
            var reset = window.ResetsAt?.ToString("O", CultureInfo.InvariantCulture) ?? "Unknown";
            await output.WriteLineAsync($"{window.Name}: {used}% used; reset: {reset}.".AsMemory(), CancellationToken.None)
                .ConfigureAwait(false);
        }

        if (state.DispatchDiagnostic is { } diagnostic)
        {
            await output.WriteLineAsync(diagnostic.AsMemory(), CancellationToken.None).ConfigureAwait(false);
        }

        return snapshot.Connection == RuntimeConnection.Connected && snapshot.PassengerAvailable ? 0 : 1;
    }

    private async Task<int> AnalyzeAsync(
        string workingDirectory, string prompt, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var result = await agents.AnalyzeAsync(workingDirectory, prompt, null, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync(result.FinalResponse.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            foreach (var call in result.ToolCalls)
            {
                await output.WriteLineAsync($"MCP {call.Server}/{call.Tool}: {call.Status}".AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
            }

            await output.WriteLineAsync(
                $"{result.Runtime} · {result.ModelId ?? "Runtime default"} · Turn {result.RunId} {result.Status}.".AsMemory(),
                CancellationToken.None).ConfigureAwait(false);
            if (result.Diagnostic is { } diagnostic)
            {
                await output.WriteLineAsync(diagnostic.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            }

            return result.Status == AgentRunStatus.Completed && !result.IsPartial ? 0 : 1;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException
            or InvalidOperationException or OperationCanceledException)
        {
            await error.WriteLineAsync(exception.Message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
    }

    private async Task<int> CreateIssueAsync(string platform, string apiAddress, string project, string credential, string workspace,
        string objective, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var repository = new RepositoryReference(Enum.Parse<RepositoryPlatform>(platform, true),
                new Uri(apiAddress, UriKind.Absolute), project, credential);
            var result = await issues.CreateAsync(repository, workspace, objective, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync(
                $"{(result.Created ? "Created" : "Reused")} #{result.Issue.Number}: {result.Issue.Title}".AsMemory(),
                CancellationToken.None).ConfigureAwait(false);
            await output.WriteLineAsync(result.Issue.WebUrl.ToString().AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or JsonException or OperationCanceledException)
        {
            await error.WriteLineAsync(exception.Message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
    }
}