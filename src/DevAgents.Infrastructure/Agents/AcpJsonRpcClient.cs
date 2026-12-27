// -----------------------------------------------------------------------
// <copyright file="AcpJsonRpcClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace DevAgents.Infrastructure.Agents;

internal sealed class AcpJsonRpcClient : IAsyncDisposable
{
    private readonly Func<CancellationToken, ValueTask<string?>> _readLineAsync;

    private readonly Func<string, CancellationToken, Task> _writeLineAsync;

    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = [];

    private readonly CancellationTokenSource _readerCts = new();

    private readonly Task _readLoopTask;

    private int _nextId;

    private int _disposed;

    public AcpJsonRpcClient(TextReader reader, TextWriter writer)
    {
        _readLineAsync = reader.ReadLineAsync;
        _writeLineAsync = async (line, token) =>
        {
            await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
            await writer.FlushAsync(token).ConfigureAwait(false);
        };
        _readLoopTask = Task.Run(ReadLoopAsync);
    }

    public Action<JsonElement>? OnNotification { get; set; }

    public Func<JsonElement, Task<AcpProtocolModels.PermissionResponse>>? OnPermissionRequest { get; set; }

    public async Task<JsonElement> SendRequestAsync<TParams>(
        string method,
        TParams parameters,
        JsonTypeInfo<AcpProtocolModels.JsonRpcRequest<TParams>> typeInfo,
        CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        var registration = cancellationToken.Register(static state =>
        {
            var (source, token) = ((TaskCompletionSource<JsonElement>, CancellationToken))state!;
            source.TrySetCanceled(token);
        }, (tcs, cancellationToken));
        await using var registrationScope = registration.ConfigureAwait(false);

        try
        {
            var payload = JsonSerializer.Serialize(
                new AcpProtocolModels.JsonRpcRequest<TParams>("2.0", id, method, parameters),
                typeInfo);
            await WriteLineAsync(payload, cancellationToken).ConfigureAwait(false);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task SendNotificationAsync<TParams>(
        string method,
        TParams parameters,
        JsonTypeInfo<AcpProtocolModels.JsonRpcNotification<TParams>> typeInfo,
        in CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(
            new AcpProtocolModels.JsonRpcNotification<TParams>("2.0", method, parameters),
            typeInfo);
        return WriteLineAsync(payload, cancellationToken);
    }

    private async Task WriteLineAsync(string jsonLine, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _writeLineAsync(jsonLine, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_readerCts.IsCancellationRequested)
            {
                var line = await _readLineAsync(_readerCts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement.Clone();
                    await DispatchIncomingAsync(root).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    // Ignore non-JSON diagnostic lines on stdout if emitted by wrapper scripts.
                }
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or IOException)
        {
            // Normal shutdown or closed stream.
        }
        finally
        {
            foreach (var entry in _pending)
            {
                entry.Value.TrySetException(new IOException("ACP agent closed stdout before replying."));
            }
        }
    }

    private async Task DispatchIncomingAsync(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var hasId = root.TryGetProperty("id", out var idElement);
        var hasMethod = root.TryGetProperty("method", out var methodElement)
            && methodElement.ValueKind == JsonValueKind.String;

        if (hasId && !hasMethod)
        {
            if (idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt32(out var id)
                && _pending.TryRemove(id, out var tcs))
            {
                if (root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind == JsonValueKind.Object)
                {
                    var message = errorElement.TryGetProperty("message", out var msgProp)
                        && msgProp.ValueKind == JsonValueKind.String
                        ? msgProp.GetString()
                        : "ACP JSON-RPC error.";
                    tcs.TrySetException(new InvalidOperationException(message));
                }
                else if (root.TryGetProperty("result", out var resultElement))
                {
                    tcs.TrySetResult(resultElement);
                }
                else
                {
                    tcs.TrySetResult(default);
                }
            }

            return;
        }

        if (hasMethod && !hasId)
        {
            var method = methodElement.GetString();
            if (string.Equals(method, "session/update", StringComparison.Ordinal)
                && root.TryGetProperty("params", out var updateParams))
            {
                OnNotification?.Invoke(updateParams);
            }

            return;
        }

        if (hasMethod && hasId)
        {
            var method = methodElement.GetString();
            var requestParams = root.TryGetProperty("params", out var paramsElement) ? paramsElement : default;
            if (string.Equals(method, "session/request_permission", StringComparison.Ordinal)
                && OnPermissionRequest is { } handler)
            {
                var outcome = await handler(requestParams).ConfigureAwait(false);
                await WriteResponseAsync(idElement, outcome, result: outcome, error: null,
                    AcpJsonContext.Default.JsonRpcResponsePermissionResponse).ConfigureAwait(false);
            }
            else
            {
                await WriteResponseAsync(idElement, default(AcpProtocolModels.EmptyObject), result: null,
                    new AcpProtocolModels.JsonRpcError(-32601, $"Method '{method}' is not enabled in DevAgents client."),
                    AcpJsonContext.Default.JsonRpcResponseEmptyObject).ConfigureAwait(false);
            }
        }
    }

    private Task WriteResponseAsync<TResult>(
        in JsonElement idElement,
        TResult? dummy,
        TResult? result,
        AcpProtocolModels.JsonRpcError? error,
        JsonTypeInfo<AcpProtocolModels.JsonRpcResponse<TResult>> typeInfo)
    {
        _ = dummy;
        var json = JsonSerializer.Serialize(
            new AcpProtocolModels.JsonRpcResponse<TResult>("2.0", idElement, result, error),
            typeInfo);
        return WriteLineAsync(json, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _readerCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await _readLoopTask.WaitAsync(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Process pipe cleanup will unblock the background reader.
        }

        _readerCts.Dispose();
        _writeLock.Dispose();
    }
}