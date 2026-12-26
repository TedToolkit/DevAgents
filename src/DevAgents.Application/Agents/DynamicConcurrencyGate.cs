// -----------------------------------------------------------------------
// <copyright file="DynamicConcurrencyGate.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Agents;

/// <summary>Asynchronous concurrency gate whose capacity can change dynamically at runtime.</summary>
internal sealed class DynamicConcurrencyGate(Func<int> getLimit)
{
    private readonly Lock _lock = new();

    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _activeCount;

    private bool _closed;

    public async Task<bool> AcquireAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task waitTask;
            lock (_lock)
            {
                if (_closed)
                {
                    return false;
                }

                if (_activeCount < Math.Max(1, getLimit()))
                {
                    _activeCount++;
                    return true;
                }

                waitTask = _signal.Task;
            }

            if (cancellationToken.CanBeCanceled)
            {
                await waitTask.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await waitTask.ConfigureAwait(false);
            }
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            if (_activeCount > 0)
            {
                _activeCount--;
            }

            PulseLocked();
        }
    }

    public void NotifyLimitChanged()
    {
        lock (_lock)
        {
            PulseLocked();
        }
    }

    public void Close()
    {
        lock (_lock)
        {
            _closed = true;
            PulseLocked();
        }
    }

    private void PulseLocked()
    {
        var previous = _signal;
        _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}