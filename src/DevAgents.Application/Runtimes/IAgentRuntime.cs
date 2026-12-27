// -----------------------------------------------------------------------
// <copyright file="IAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Runtimes;

public interface IAgentRuntime
{
    event EventHandler? CapabilitiesChanged;

    RuntimeKind Kind { get; }

    Task<RuntimeSnapshot> InspectAsync(string workingDirectory, string? credentialVariable, CancellationToken cancellationToken);

#pragma warning disable RCS1231
    Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, string? profileDirectory, CancellationToken cancellationToken)
    {
        return InspectAsync(workingDirectory, credentialVariable, cancellationToken);
    }

    Task<RuntimeSnapshot> InspectAsync(
        RuntimeAccountProfile profile, string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return InspectAsync(workingDirectory, credentialVariable, profile.ProfileDirectory, cancellationToken);
    }

    Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, string? profileDirectory, CancellationToken cancellationToken)
    {
        return SignInAsync(browser, cancellationToken);
    }
#pragma warning restore RCS1231

    Task<AgentRunResult> RunReadOnlyAsync(AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);

#pragma warning disable RCS1231
    Task<AgentRunResult> RunWritableAsync(AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<AgentRunResult>(cancellationToken)
            : Task.FromException<AgentRunResult>(new NotSupportedException($"Runtime {Kind} does not support writable stage execution."));
    }

    Task ArchiveSessionAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    Task<bool> IsSessionArchivedAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }
#pragma warning restore RCS1231
}