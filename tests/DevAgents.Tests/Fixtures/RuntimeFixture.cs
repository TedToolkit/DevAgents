// -----------------------------------------------------------------------
// <copyright file="RuntimeFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class RuntimeFixture : IAgentRuntime, IRuntimePreferenceStore
{
    public static readonly DateTimeOffset ObservedAt = new(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

    public RuntimeService CreateService(
        TimeProvider? time = null, ILogger<RuntimeService>? logger = null, params IAgentRuntime[] extraRuntimes)
    {
        return new([this, .. extraRuntimes,], this, time ?? new RuntimeTestClock(ObservedAt),
            logger ?? NullLogger<RuntimeService>.Instance);
    }

    public AgentWorkflow CreateWorkflow(
        RuntimeService service, ILogger<AgentWorkflow>? logger = null, params IAgentRuntime[] extraRuntimes)
    {
        return new([this, .. extraRuntimes,], service, logger ?? NullLogger<AgentWorkflow>.Instance);
    }

    public event EventHandler? CapabilitiesChanged;

    public void NotifyCapabilitiesChanged()
    {
        CapabilitiesChanged?.Invoke(this, EventArgs.Empty);
    }

    public RuntimeKind Kind { get; init; } = RuntimeKind.Codex;

    public RuntimeSnapshot Snapshot { get; set; } = Available();

    public RuntimePreference Preference { get; set; } = new();

    public IReadOnlyList<RuntimeAccountProfile> KnownProfiles { get; set; } = [];

    public bool FailRead { get; set; }

    public bool FailWrite { get; set; }

    public TaskCompletionSource? InspectionGate { get; set; }

    public int InspectCalls { get; private set; }

    public int RunCalls { get; private set; }

    public string? LastInspectionCredential { get; private set; }

    public AgentRunRequest? LastRequest { get; private set; }

    public Func<AgentRunRequest, CancellationToken, Task<AgentRunResult>>? RunHook { get; set; }

    public Func<AgentRunRequest, CancellationToken, Task<AgentRunResult>>? WriteRunHook { get; set; }

    public int WriteRunCalls { get; private set; }

    public Func<string, Task>? ArchiveHook { get; set; }

    public List<string> ArchivedSessions { get; } = [];

    public List<(string SessionId, string? ProfileDirectory)> ArchivedSessionDetails { get; } = [];

    public HashSet<string> ExternallyArchivedSessions { get; } = [];

    public AgentRunResult Result { get; set; } = new(RuntimeKind.Codex, "model-a", "high", "session", "turn",
        AgentRunStatus.Completed, false, "response", [new AgentToolCall("fixture", "workspace", AgentRunStatus.Completed),], null);

    public static RuntimeSnapshot Available()
    {
        return new(RuntimeKind.Codex, RuntimeConnection.Connected, "account-a", "test", ObservationState.Current, ObservedAt,
            [new RuntimeModel("model-a", "Model A", ["low", "high",], "low", true),],
            new RuntimeUsage(ObservationState.Current, ObservedAt,
                [new UsageWindow("codex", "Five hours", 25, 300, ObservedAt.AddHours(5)),],
                true, true, ObservedAt), null);
    }

    public async Task<RuntimeSnapshot> InspectAsync(
        string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
    {
        InspectCalls++;
        LastInspectionCredential = credentialVariable;
        if (InspectionGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Snapshot;
    }

    public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        browser.Report(new Uri("https://auth.openai.com/devagents-test"));
        Snapshot = Available();
        return Task.FromResult(Snapshot);
    }

    public Task<AgentRunResult> RunReadOnlyAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        RunCalls++;
        LastRequest = request;
        progress?.Report(new AgentRunEvent("response"));
        return RunHook?.Invoke(request, cancellationToken) ?? Task.FromResult(Result);
    }

    public Task<AgentRunResult> RunWritableAsync(
        AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
    {
        WriteRunCalls++;
        LastRequest = request;
        progress?.Report(new AgentRunEvent("writable-response"));
        return (WriteRunHook ?? RunHook)?.Invoke(request, cancellationToken) ?? Task.FromResult(Result);
    }

    public RuntimePreference Read()
    {
        return FailRead ? throw new IOException("Controlled preference read failure.") : Preference;
    }

    public void Write(RuntimePreference preference)
    {
        if (FailWrite)
        {
            throw new IOException("Controlled preference write failure.");
        }

        Preference = preference;
    }

    public IReadOnlyList<RuntimeAccountProfile> ReadKnownProfiles()
    {
        return KnownProfiles;
    }

    public void WriteKnownProfiles(IReadOnlyList<RuntimeAccountProfile> profiles)
    {
        KnownProfiles = profiles;
    }

    public Task ArchiveSessionAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        ArchivedSessions.Add(sessionId);
        ArchivedSessionDetails.Add((sessionId, profileDirectory));
        return ArchiveHook?.Invoke(sessionId) ?? Task.CompletedTask;
    }

    public Task<bool> IsSessionArchivedAsync(
        string sessionId, string workingDirectory, string? profileDirectory, CancellationToken cancellationToken)
    {
        return Task.FromResult(ExternallyArchivedSessions.Contains(sessionId));
    }
}