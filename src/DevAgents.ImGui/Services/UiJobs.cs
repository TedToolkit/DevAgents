// -----------------------------------------------------------------------
// <copyright file="UiJobs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;

namespace DevAgents.ImGui.Services;

/// <summary>Serializes presentation continuations on the SDL thread, including during shutdown.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class UiJobs(RenderScheduler scheduler) : SynchronizationContext, IDisposable
{
    private readonly ConcurrentQueue<Action> _queue = [];

    private readonly CancellationTokenSource _lifetime = new();

    private readonly HashSet<string> _running = [];

    private Action? _confirmation;

    public string? Question { get; private set; }

    public string? Error { get; set; }

    public bool Busy(string key)
    {
        return _running.Contains(key);
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        _queue.Enqueue(() => d(state));
        scheduler.RequestFrame();
    }

    public void Pump()
    {
        for (var i = 0; i < 128 && _queue.TryDequeue(out var callback); i++)
        {
            callback();
        }

        if (_queue.IsEmpty)
        {
            return;
        }

        scheduler.RequestFrame();
    }

    public void Confirm(string question, Action action)
    {
        Question = question;
        _confirmation = action;
    }

    public void Answer(bool accept)
    {
        var action = _confirmation;
        _confirmation = null;
        Question = null;
        if (!accept)
        {
            return;
        }

        action?.Invoke();
    }

    public void Run(string key, Func<CancellationToken, Task> operation)
    {
        if (_lifetime.IsCancellationRequested || !_running.Add(key))
        {
            return;
        }

        _ = ExecuteAsync(key, operation);
    }

    public void Stop()
    {
        _lifetime.Cancel();
        while (_running.Count > 0)
        {
            Pump();
            Thread.Sleep(2);
        }
    }

    public void Dispose()
    {
        _lifetime.Dispose();
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "This is the UI boundary for errors from background operations.")]
    private async Task ExecuteAsync(string key, Func<CancellationToken, Task> operation)
    {
        try
        {
            await operation(_lifetime.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // User cancellation and window shutdown both end the operation.
        }
        catch (Exception ex)
        {
            Error = $"{key}: {ex.Message}";
        }
        finally
        {
            _running.Remove(key);
        }
    }
}