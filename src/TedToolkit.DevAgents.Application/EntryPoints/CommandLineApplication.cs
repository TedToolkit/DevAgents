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
public sealed class CommandLineApplication(IRuntimeService runtime, IAgentService agents, IWorkspaceService workspaces, IChatService chat,
    IProjectObjectResolver? references = null)
{
    public static bool CanHandle(string[] args)
    {
        return args is ["--check-codex",] or ["--analyze", _, _,] or ["--create-issue", _, _, _, _, _, _,]
            or ["--resolve-reference", _, _,] or ["--resolve-reference", _, _, _,];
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
            ["--create-issue", var platform, var apiAddress, var project, _, var workspace, var objective,]
                => RequestIssueAsync(platform, apiAddress, project, workspace, objective, output, error, cancellationToken),
            ["--resolve-reference", var workspace, var reference,]
                => ResolveReferenceAsync(workspace, null, reference, output, error, cancellationToken),
            ["--resolve-reference", var workspace, var project, var reference,]
                => ResolveReferenceAsync(workspace, project, reference, output, error, cancellationToken),
            _ => throw new ArgumentException("Unknown command.", nameof(args)),
        };
    }

    private async Task<int> ResolveReferenceAsync(string workspace, string? project, string reference, TextWriter output,
        TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var resolver = references ?? throw new InvalidOperationException("Project reference resolution is unavailable.");
            if (!string.Equals(workspaces.State.Root, Path.GetFullPath(workspace), StringComparison.Ordinal))
            {
                await workspaces.OpenAsync(workspace, cancellationToken).ConfigureAwait(false);
            }

            var context = project is null ? null : resolver.ResolveProject(project);
            var resolved = await resolver.ResolveAsync(reference, context, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"{resolved.ProjectName}/{resolved.Reference}: {resolved.Title}".AsMemory(), CancellationToken.None)
                .ConfigureAwait(false);
            await output.WriteLineAsync(($"{resolved.Project.Provider} · {resolved.Project.ApiBaseUri} · "
                + resolved.Project.RepositoryId.ToString(CultureInfo.InvariantCulture)).AsMemory(), CancellationToken.None)
                .ConfigureAwait(false);
            if (resolved.NativeUrl is { } url)
            {
                await output.WriteLineAsync(url.ToString().AsMemory(), CancellationToken.None).ConfigureAwait(false);
            }

            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or JsonException or OperationCanceledException or UnauthorizedAccessException)
        {
            await error.WriteLineAsync(exception.Message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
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

    private async Task<int> RequestIssueAsync(string platform, string apiAddress, string project, string workspace,
        string objective, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var provider = Enum.Parse<RepositoryPlatform>(platform, true);
            var endpoint = new Uri(apiAddress.TrimEnd('/') + "/", UriKind.Absolute);
            if (!string.Equals(workspaces.State.Root, Path.GetFullPath(workspace), StringComparison.Ordinal))
            {
                await workspaces.OpenAsync(workspace, cancellationToken).ConfigureAwait(false);
            }

            var manifest = workspaces.State.Manifest ?? throw new InvalidOperationException("Open a registered Workspace in DevAgents.");
            var destination = manifest.Projects.SingleOrDefault(item => item.Identity.Provider == provider
                && item.Identity.ApiBaseUri == endpoint
                && string.Equals(item.LastKnownFullName, project, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Select a registered destination Project and its host Connection in DevAgents.");
            var context = new ChatContext(destination.ProjectStateId, destination.Identity);
            var before = await chat.ReadAsync(context, cancellationToken).ConfigureAwait(false);
            var result = await chat.SendAsync(context, objective, ChatIntent.PrepareIssue, null, null, cancellationToken)
                .ConfigureAwait(false);
            var decision = result.Decisions.LastOrDefault(item => !before.Decisions.Any(prior => prior == item));
            if (decision?.Issue is { } issue)
            {
                await output.WriteLineAsync($"Reused #{issue.Number}: {issue.Title}".AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
                await output.WriteLineAsync(issue.Url.ToString().AsMemory(), CancellationToken.None).ConfigureAwait(false);
                return 0;
            }

            if (decision is { State: ChatDecisionState.Pending, })
            {
                await output.WriteLineAsync($"Pending decision {decision.Id} (revision {decision.Revision}): {decision.Title}".AsMemory(),
                    CancellationToken.None).ConfigureAwait(false);
                await output.WriteLineAsync("Review and approve publication in Desktop Chat.".AsMemory(), CancellationToken.None)
                    .ConfigureAwait(false);
                return 0;
            }

            var diagnostic = result.Messages.Count > 0 ? result.Messages[^1].Text : null;
            await error.WriteLineAsync((decision?.Diagnostic ?? diagnostic
                ?? "No Issue proposal was prepared. Review the request in Desktop Chat.").AsMemory(), CancellationToken.None)
                .ConfigureAwait(false);
            return 1;
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or JsonException or OperationCanceledException)
        {
            await error.WriteLineAsync(exception.Message.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            return 1;
        }
    }
}