// -----------------------------------------------------------------------
// <copyright file="LocalSingleInstanceCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Desktop;

[Singleton<ISingleInstanceCoordinator>]
public sealed partial class LocalSingleInstanceCoordinator(
    SingleInstanceOptions options,
    ILogger<LocalSingleInstanceCoordinator> logger) : ISingleInstanceCoordinator
{
    private const byte ACTIVATE_SIGNAL = 0x01;

    private const byte ACK_SIGNAL = 0x02;

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of lockStream transfers to PrimaryLease, which disposes it.")]
    public ISingleInstanceLease TryAcquireOrActivate()
    {
        var stateDirectory = Path.GetFullPath(options.StateDirectory);
        Directory.CreateDirectory(stateDirectory);
        var lockPath = Path.Combine(stateDirectory, "desktop-instance.lock");
        var pipeName = ComputePipeName(lockPath, options.InstanceKey);
        var retryWindow = options.EffectiveAcquireRetryWindow;
        var activationTimeout = options.EffectiveActivationTimeout;
        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            try
            {
                var lockStream = new FileStream(
                    lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
                CleanupStaleUnixSocket(pipeName);
                var lease = new PrimaryLease(lockStream, pipeName, logger);
                lease.Start();
                return lease;
            }
            catch (IOException)
            {
                var remaining = retryWindow - stopwatch.Elapsed;
                var timeoutMs = (int)Math.Clamp(
                    Math.Min(400, Math.Min(activationTimeout.TotalMilliseconds, Math.Max(50, remaining.TotalMilliseconds))),
                    50,
                    400);
                if (TryActivatePrimary(pipeName, timeoutMs, logger))
                {
                    return new SecondaryLease();
                }

                if (stopwatch.Elapsed >= retryWindow)
                {
                    LogSingleInstanceTimeout(logger);
                    return new SecondaryLease();
                }

                Thread.Sleep(50);
            }
        }
    }

    private static string ComputePipeName(string lockPath, string instanceKey)
    {
        var payload = $"{lockPath}\n{instanceKey}\n{Environment.UserName}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return $"devagents-ipc-{Convert.ToHexStringLower(hash.AsSpan(0, 8))}";
    }

    private static void CleanupStaleUnixSocket(string pipeName)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var socketPath = Path.Combine(Path.GetTempPath(), $"CoreFxPipe_{pipeName}");
        try
        {
            if (File.Exists(socketPath))
            {
                File.Delete(socketPath);
            }
        }
        catch (IOException)
        {
            // Ignore cleanup race.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore inaccessible stale file.
        }
    }

    private static bool TryActivatePrimary(string pipeName, int timeoutMs, ILogger logger)
    {
        try
        {
            using var cancellation = new CancellationTokenSource(timeoutMs);
            return ActivateAsync(pipeName, cancellation.Token).GetAwaiter().GetResult();
        }
        catch (Exception exception) when (exception is TimeoutException
            or IOException
            or UnauthorizedAccessException
            or OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                var exceptionType = exception.GetType().Name;
                LogActivationAttemptFailed(logger, exceptionType);
            }

            return false;
        }
    }

    private static async Task<bool> ActivateAsync(string pipeName, CancellationToken cancellationToken)
    {
        var client = new NamedPipeClientStream(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using (client.ConfigureAwait(false))
        {
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            byte[] request = [ACTIVATE_SIGNAL,];
            await client.WriteAsync(request, cancellationToken).ConfigureAwait(false);
            await client.FlushAsync(cancellationToken).ConfigureAwait(false);

            var response = new byte[1];
            var bytesRead = await client.ReadAsync(response, cancellationToken).ConfigureAwait(false);
            return bytesRead == 1 && response[0] == ACK_SIGNAL;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Timed out waiting to acquire or activate DevAgents Desktop single-instance lock.")]
    private static partial void LogSingleInstanceTimeout(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Activation attempt to existing instance did not complete ({ExceptionType}).")]
    private static partial void LogActivationAttemptFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Single-instance IPC listener stopped unexpectedly ({ExceptionType}).")]
    private static partial void LogServerError(ILogger logger, string exceptionType);

    private sealed class SecondaryLease : ISingleInstanceLease
    {
        public bool IsPrimary
        {
            get
            {
                return false;
            }
        }

        public event EventHandler? ActivationRequested
        {
            add
            {
            }

            remove
            {
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class PrimaryLease(FileStream lockStream, string pipeName, ILogger logger) : ISingleInstanceLease
    {
        private readonly CancellationTokenSource _cancellation = new();

        private Task? _listenTask;

        private int _disposed;

        public bool IsPrimary
        {
            get
            {
                return true;
            }
        }

        public event EventHandler? ActivationRequested;

        public void Start()
        {
            _listenTask = Task.Run(() => ListenAsync(_cancellation.Token));
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _cancellation.Cancel();
            if (_listenTask is { } listenTask)
            {
                try
                {
                    listenTask.Wait(TimeSpan.FromSeconds(1));
                }
                catch (AggregateException)
                {
                    // Listener cancellation or shutdown.
                }
            }

            _cancellation.Dispose();
            lockStream.Dispose();
            CleanupStaleUnixSocket(pipeName);
        }

        private async Task ListenAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var server = new NamedPipeServerStream(
                        pipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await using (server.ConfigureAwait(false))
                    {
                        await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                        using var clientTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                        clientTimeout.CancelAfter(TimeSpan.FromSeconds(1));

                        var buffer = new byte[1];
                        var bytesRead = await server.ReadAsync(buffer, clientTimeout.Token).ConfigureAwait(false);
                        if (bytesRead == 1 && buffer[0] == ACTIVATE_SIGNAL)
                        {
                            byte[] ack = [ACK_SIGNAL,];
                            await server.WriteAsync(ack, clientTimeout.Token).ConfigureAwait(false);
                            await server.FlushAsync(clientTimeout.Token).ConfigureAwait(false);
                            ActivationRequested?.Invoke(this, EventArgs.Empty);
                        }
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception) when (exception is IOException
                    or UnauthorizedAccessException
                    or ObjectDisposedException
                    or OperationCanceledException)
                {
                    if (logger.IsEnabled(LogLevel.Debug))
                    {
                        var exceptionType = exception.GetType().Name;
                        LogServerError(logger, exceptionType);
                    }
                }
            }
        }
    }
}