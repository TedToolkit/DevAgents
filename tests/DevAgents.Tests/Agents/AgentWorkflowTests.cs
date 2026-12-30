// -----------------------------------------------------------------------
// <copyright file="AgentWorkflowTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Runtimes;

namespace DevAgents.Tests;

internal sealed class AgentWorkflowTests
{
    /// <summary>Rejects incomplete or blank responses and keeps successful text verbatim.</summary>
    [Test]
    [Arguments(AgentRunStatus.Failed, false, "payload", null)]
    [Arguments(AgentRunStatus.Completed, true, "payload", null)]
    [Arguments(AgentRunStatus.Completed, false, null, null)]
    [Arguments(AgentRunStatus.Completed, false, "", null)]
    [Arguments(AgentRunStatus.Completed, false, " \t ", null)]
    [Arguments(AgentRunStatus.Completed, false, "  payload\n", "  payload\n")]
    public async Task CompleteResponsePreservesOnlyUsableTextAsync(
        AgentRunStatus status, bool partial, string? text, string? expected)
    {
        var result = new RuntimeFixture().Result with { Status = status, IsPartial = partial, FinalResponse = text, };
        await Assert.That(result.GetCompleteResponse()).IsEqualTo(expected);
    }

    /// <summary>Allows only one interactive turn while a second waits or cancels.</summary>
    [Test]
    public async Task InteractiveTurnsDoNotOverlapAsync()
    {
        var runtime = new RuntimeFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.RunHook = async (_, cancellationToken) =>
        {
            if (runtime.RunCalls == 1)
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return runtime.Result;
        };
        using var settings = runtime.CreateService();
        var workflow = runtime.CreateWorkflow(settings);
        var first = workflow.AnalyzeAsync(Environment.CurrentDirectory, "First turn", null, CancellationToken.None);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        using var waiting = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        try
        {
            await Assert.That(() => workflow.AnalyzeAsync(Environment.CurrentDirectory, "Second turn", null, waiting.Token))
                .Throws<OperationCanceledException>();
            await Assert.That(runtime.RunCalls).IsEqualTo(1);
        }
        finally
        {
            release.TrySetResult();
            await first.ConfigureAwait(false);
        }
    }

    [Test]
    public async Task InvalidWorkspaceDoesNotDispatchCodexAsync()
    {
        var runtime = new RuntimeFixture();
        using var settings = runtime.CreateService();
        var workflow = runtime.CreateWorkflow(settings);
        var missingWorkspace = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

        await Assert.That(() => workflow.AnalyzeAsync(missingWorkspace, "Review the repository.", null, CancellationToken.None))
            .Throws<DirectoryNotFoundException>();
        await Assert.That(runtime.InspectCalls).IsEqualTo(0);
        await Assert.That(runtime.RunCalls).IsEqualTo(0);
    }

    /// <summary>Allows manually requested preparation independently of the Chat slot, retaining its established usage policy.</summary>
    [Test]
    public async Task BackgroundPreparationIsIndependentAsync()
    {
        var runtime = new RuntimeFixture();
        runtime.Snapshot = runtime.Snapshot with
        {
            Usage = runtime.Snapshot.Usage with { State = ObservationState.Unknown, OrdinaryUsageAllowed = null, },
        };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runtime.RunHook = async (request, cancellationToken) =>
        {
            if (request.Prompt == "First interactive turn")
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            return runtime.Result;
        };
        using var settings = runtime.CreateService();
        var workflow = runtime.CreateWorkflow(settings);
        using var cancellation = new CancellationTokenSource();
        var first = workflow.AnalyzeAsync(Environment.CurrentDirectory, "First interactive turn", null, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        try
        {
            await Assert.That(workflow.InteractiveBusy).IsTrue();
            var background = await workflow.AnalyzeAsync(Environment.CurrentDirectory, "Prepare", null, null, null,
                CancellationToken.None, false).ConfigureAwait(false);
            await Assert.That(background.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(runtime.LastRequest?.IsInteractive).IsFalse();
        }
        finally
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
            await Assert.That(() => first).Throws<OperationCanceledException>();
        }

        await Assert.That(workflow.InteractiveBusy).IsFalse();
        await workflow.AnalyzeAsync(Environment.CurrentDirectory, "Next interactive turn", null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(runtime.LastRequest?.IsInteractive).IsTrue();
        await Assert.That(runtime.LastRequest?.ArchiveSessionAfterCompletion).IsTrue();
    }

    [Test]
    public async Task GlobalLimitQueuesAcrossLanesAndAppliesChangesWithoutInterruptingActiveRunsAsync()
    {
        var runtime = new RuntimeFixture() { Preference = new(MaxConcurrentAgents: 1), };
        using var settings = runtime.CreateService();
        await settings.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var workflow = runtime.CreateWorkflow(settings);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        runtime.RunHook = async (request, token) =>
        {
            if (request.Prompt == "background")
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token).ConfigureAwait(false);
            }

            return runtime.Result;
        };

        var background = workflow.AnalyzeAsync(Environment.CurrentDirectory, "background", null, null, null,
            timeout.Token, usesInteractiveSlot: false);
        await entered.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        var updates = new List<bool>();
        using var observer = new AgentQueueObservation(updates.Add);
        var chat = workflow.AnalyzeAsync(Environment.CurrentDirectory, "chat", null, timeout.Token);
        await Assert.That(chat.IsCompleted).IsFalse();
        await Assert.That(runtime.RunCalls).IsEqualTo(1);
        await Assert.That(updates.Single()).IsTrue();
        await settings.SetPreferenceAsync(settings.State.Preference with { MaxConcurrentAgents = 2, }, timeout.Token)
            .ConfigureAwait(false);
        await chat.ConfigureAwait(false);
        await Assert.That(updates[^1]).IsFalse();
        await Assert.That(background.IsCompleted).IsFalse();

        await settings.SetPreferenceAsync(settings.State.Preference with { MaxConcurrentAgents = 1, }, timeout.Token)
            .ConfigureAwait(false);
        using var cancel = new CancellationTokenSource();
        var cancelled = workflow.AnalyzeAsync(Environment.CurrentDirectory, "cancel", null, cancel.Token);
        await cancel.CancelAsync().ConfigureAwait(false);
        await Assert.That(() => cancelled).Throws<OperationCanceledException>();
        await Assert.That(workflow.InteractiveBusy).IsFalse();
        var prepare = workflow.AnalyzeAsync(Environment.CurrentDirectory, "prepare", null, null, null, timeout.Token,
            usesInteractiveSlot: false, priority: AgentExecutionPriority.UserAction);
        await Assert.That(prepare.IsCompleted).IsFalse();
        release.TrySetResult();
        await Task.WhenAll(prepare, background).ConfigureAwait(false);
        await Assert.That(runtime.RunCalls).IsEqualTo(3);
        await Assert.That(updates[^1]).IsFalse();
    }

    [Test]
    public async Task BackgroundAnalyzeRespectsConcurrencyCapAndDoesNotBlockInteractiveAsync()
    {
        var runtime = new RuntimeFixture();
        var twoEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBackground = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activeBackground = 0;
        runtime.RunHook = async (request, cancellationToken) =>
        {
            if (request.Prompt.StartsWith("bg-", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref activeBackground) == 2)
                {
                    twoEntered.TrySetResult();
                }

                await releaseBackground.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return runtime.Result;
        };

        using var settings = runtime.CreateService();
        await settings.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var workflow = runtime.CreateWorkflow(settings);

        var bg1 = workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "bg-1", null, null, null, CancellationToken.None, usesInteractiveSlot: false);
        var bg2 = workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "bg-2", null, null, null, CancellationToken.None, usesInteractiveSlot: false);
        await twoEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        using var thirdTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
        var bg3 = workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "bg-3", null, null, null, thirdTimeout.Token, usesInteractiveSlot: false);
        await Assert.That(() => bg3).Throws<OperationCanceledException>();

        var interactive = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "interactive-1", null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(interactive.Status).IsEqualTo(AgentRunStatus.Completed);

        releaseBackground.TrySetResult();
        await Task.WhenAll(bg1, bg2).ConfigureAwait(false);
    }

    [Test]
    public async Task UserActionPriorityDoesNotBlockInteractiveOrWaitBehindBackgroundAsync()
    {
        var runtime = new RuntimeFixture();
        var twoBackgroundEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseBackground = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bgCount = 0;
        runtime.RunHook = async (request, cancellationToken) =>
        {
            if (request.Prompt.StartsWith("bg-", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref bgCount) == 2)
                {
                    twoBackgroundEntered.TrySetResult();
                }

                await releaseBackground.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return runtime.Result;
        };

        using var settings = runtime.CreateService();
        await settings.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var workflow = runtime.CreateWorkflow(settings);

        var bg1 = workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "bg-1", null, null, null, CancellationToken.None, usesInteractiveSlot: false);
        var bg2 = workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "bg-2", null, null, null, CancellationToken.None, usesInteractiveSlot: false);
        await twoBackgroundEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var userAction = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "validate-1", null, null, null, CancellationToken.None,
            usesInteractiveSlot: false, priority: AgentExecutionPriority.UserAction).ConfigureAwait(false);
        await Assert.That(userAction.Status).IsEqualTo(AgentRunStatus.Completed);

        releaseBackground.TrySetResult();
        await Task.WhenAll(bg1, bg2).ConfigureAwait(false);
    }

    [Test]
    public async Task UsageLimitedRunAutomaticallyFallsBackToHealthySecondaryRuntimeAsync()
    {
        var primary = new RuntimeFixture();
        var secondary = new HealthySecondaryRuntime();
        primary.RunHook = (_, _) => Task.FromResult(primary.Result with
        {
            Status = AgentRunStatus.UsageLimited,
            IsPartial = true,
        });

        using var settings = primary.CreateService(extraRuntimes: [secondary,]);
        await settings.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var workflow = primary.CreateWorkflow(settings, extraRuntimes: [secondary,]);

        var result = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "Need fallback", null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(result.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(secondary.RunCalls).IsEqualTo(1);
    }

    private sealed class HealthySecondaryRuntime : IAgentRuntime
    {
        public event EventHandler? CapabilitiesChanged
        {
            add
            {
            }

            remove
            {
            }
        }

        public RuntimeKind Kind
        {
            get
            {
                return RuntimeKind.Gemini;
            }
        }

        public int RunCalls { get; private set; }

        public Task<RuntimeSnapshot> InspectAsync(
            string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
        {
            return Task.FromResult(new RuntimeSnapshot(
                RuntimeKind.Gemini,
                RuntimeConnection.Connected,
                "gemini-account",
                "gemini-user",
                ObservationState.Current,
                RuntimeFixture.ObservedAt,
                [new RuntimeModel("gemini-2.5-pro", "Gemini 2.5 Pro", [], null, true),],
                new RuntimeUsage(ObservationState.Current, RuntimeFixture.ObservedAt,
                    [new UsageWindow("gemini", "Daily Quota", 20, 1440, RuntimeFixture.ObservedAt.AddHours(12)),],
                    true, true, RuntimeFixture.ObservedAt),
                null));
        }

        public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
        {
            return InspectAsync(Environment.CurrentDirectory, null, cancellationToken);
        }

        public Task<AgentRunResult> RunReadOnlyAsync(
            AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
        {
            RunCalls++;
            return Task.FromResult(new AgentRunResult(
                RuntimeKind.Gemini, request.Preference.ModelId, null, "gem-session", "gem-turn",
                AgentRunStatus.Completed, false, "fallback-ok", [], null));
        }
    }
}