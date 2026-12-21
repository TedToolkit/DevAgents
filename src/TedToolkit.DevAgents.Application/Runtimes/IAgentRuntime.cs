// -----------------------------------------------------------------------
// <copyright file="IAgentRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Runtimes;

public interface IAgentRuntime
{
    event EventHandler? CapabilitiesChanged;

    RuntimeKind Kind { get; }

    Task<RuntimeSnapshot> InspectAsync(string workingDirectory, string? credentialVariable, CancellationToken cancellationToken);

    Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken);

    Task<AgentRunResult> RunReadOnlyAsync(AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken);
}