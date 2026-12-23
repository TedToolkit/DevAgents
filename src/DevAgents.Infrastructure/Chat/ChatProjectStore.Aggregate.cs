// -----------------------------------------------------------------------
// <copyright file="ChatProjectStore.Aggregate.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Chat;

public sealed partial class ChatProjectStore
{
    public Task<AggregateChatHistory> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return ReadAggregateDocumentAsync(AggregatePath(scope), scope, cancellationToken);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned claim owns the stream; the failure path disposes it.")]
    public async Task<IAggregateChatClaim> ClaimAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var path = AggregatePath(scope);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        CheckFile(path);
        CheckFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        try
        {
            var data = await ReadAggregateDocumentAsync(path, scope, cancellationToken).ConfigureAwait(false);
            return new AggregateClaim(path, claim, data);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public string GetAggregateWorkingDirectory()
    {
        var path = Path.Combine(_root, "aggregate-runtime");
        Directory.CreateDirectory(path);
        return path;
    }

    private string AggregatePath(AggregateChatScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var key = JsonSerializer.SerializeToUtf8Bytes(scope, ChatProjectJsonContext.Default.AggregateChatScope);
        return Path.Combine(_root, "aggregate", Convert.ToHexString(SHA256.HashData(key)) + ".json");
    }

    private static async Task<AggregateChatHistory> ReadAggregateDocumentAsync(string path, AggregateChatScope scope,
        CancellationToken cancellationToken)
    {
        CheckFile(path);
        if (!File.Exists(path))
        {
            return new(scope, []);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        var data = await JsonSerializer.DeserializeAsync(stream, ChatProjectJsonContext.Default.AggregateChatHistory, cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("Aggregate Chat history is empty.");
        data.Validate(scope);
        return data;
    }

    private sealed class AggregateClaim(string path, FileStream claim, AggregateChatHistory data) : IAggregateChatClaim
    {
        public AggregateChatHistory Data { get; private set; } = data;

        public async Task WriteAsync(AggregateChatHistory history, CancellationToken cancellationToken)
        {
            history.Validate(Data.Scope);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(history, ChatProjectJsonContext.Default.AggregateChatHistory);
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporary, path, true);
                Data = history;
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }
}