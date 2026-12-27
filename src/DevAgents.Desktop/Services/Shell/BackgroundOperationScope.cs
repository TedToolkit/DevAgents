// -----------------------------------------------------------------------
// <copyright file="BackgroundOperationScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed class BackgroundOperationScope : IDisposable
{
    private readonly Lock _gate = new();

    private CancellationTokenSource _lifetime = new();

    private bool _disposed;

    public CancellationToken Token
    {
        get
        {
            lock (_gate)
            {
                return _lifetime.Token;
            }
        }
    }

    public void Attach(in CancellationToken parentToken)
    {
        if (!parentToken.CanBeCanceled)
        {
            return;
        }

        CancellationTokenSource? previous = null;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            previous = _lifetime;
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        }

        previous.Dispose();
    }

    public void Run(Func<CancellationToken, Task> operation, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(operation);
        CancellationToken token;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            token = _lifetime.Token;
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        _ = ExecuteAsync(operation, onError, token);
    }

    private static async Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        Action<Exception>? onError,
        CancellationToken token)
    {
        try
        {
            await operation(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancellation is expected when the owning scope or window closes.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            onError?.Invoke(exception);
        }
    }

    public void Dispose()
    {
        CancellationTokenSource source;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            source = _lifetime;
        }

        try
        {
            source.Cancel();
        }
        finally
        {
            source.Dispose();
        }
    }
}