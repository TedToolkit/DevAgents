// -----------------------------------------------------------------------
// <copyright file="ChatReplyPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Chat;

/// <summary>Coalesces model deltas and exposes only the validated top-level reply, never raw tool output.</summary>
internal sealed class ChatReplyPreview(IProgress<string>? sink, Func<string, Task<string>> validate)
    : IProgress<AgentRunEvent>, IAsyncDisposable
{
    private readonly StringBuilder _buffer = new();

    private Task _pending = Task.CompletedTask;

    private bool _stopped;

    public void Report(AgentRunEvent value)
    {
        if (value.Text is not { Length: > 0, } delta)
        {
            return;
        }

        lock (_buffer)
        {
            if (_stopped || _buffer.Length + delta.Length > 262144)
            {
                _stopped = true;
                return;
            }

            _buffer.Append(delta);
            if (_pending.IsCompleted)
            {
                _pending = PublishAsync();
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_buffer)
        {
            _stopped = true;
            return new(_pending);
        }
    }

    internal static string? ReadReply(string fragment)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(fragment);
            var reader = new Utf8JsonReader(bytes, false, default);
            while (reader.Read())
            {
                if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("reply"))
                {
                    continue;
                }

                var offset = (int)reader.BytesConsumed;
                if (reader.Read())
                {
                    return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }

                var tail = Encoding.UTF8.GetString(bytes.AsSpan(offset)).TrimStart();
                if (tail is ['"', ..])
                {
                    var partial = new Utf8JsonReader(Encoding.UTF8.GetBytes(tail + "\""));
                    return partial.Read() ? partial.GetString() : null;
                }

                break;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // An incomplete escape or surrogate pair is retried with the next delta.
        }

        return null;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "The preview must fail closed without aborting validation of the authoritative reply.")]
    private async Task PublishAsync()
    {
        try
        {
            int length;
            while (true)
            {
                await Task.Delay(125).ConfigureAwait(false);
                string fragment;
                lock (_buffer)
                {
                    if (_stopped)
                    {
                        return;
                    }

                    fragment = _buffer.ToString();
                    length = fragment.Length;
                }

                if (ReadReply(fragment) is { Length: > 0, } reply)
                {
                    var safe = await validate(reply).ConfigureAwait(false);
                    sink?.Report(safe);
                }

                lock (_buffer)
                {
                    if (length == _buffer.Length)
                    {
                        return;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Fail closed. The final response still passes through the full parsing and validation path.
            lock (_buffer)
            {
                _stopped = true;
            }
        }
    }
}