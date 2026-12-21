// -----------------------------------------------------------------------
// <copyright file="AgentWorkflowTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class AgentWorkflowTests
{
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
            await Assert.That(runtime.LastRequest?.IsInteractive).IsTrue();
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
    }
}