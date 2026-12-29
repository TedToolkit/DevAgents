// -----------------------------------------------------------------------
// <copyright file="DeliveryTrial.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.IO.Pipes;
using System.Runtime.InteropServices;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Tasks;

internal static class DeliveryTrial
{
    internal const string PREFIX = "DevAgents-Debug/";

    internal const string INVENTORY = PREFIX + "preview.txt";

    internal static string Executable
    {
        get
        {
            return PREFIX + (OperatingSystem.IsWindows() ? "DevAgents.exe" : "DevAgents");
        }
    }

    internal static string Validate(TaskDeliveryArtifactSummary summary, string[] lines)
    {
        if (lines.Length < 3 || string.IsNullOrWhiteSpace(lines[0]) || lines[0] != (summary.StagedCommitSha ?? summary.CandidateSha))
        {
            throw new InvalidOperationException("This Debug build is for another revision. Rebuild this Task.");
        }

        if (lines[1] != RuntimeInformation.RuntimeIdentifier)
        {
            throw new InvalidOperationException("This Debug build is for another platform.");
        }

        var files = summary.Entries!.Where(e => e.RelativePath.StartsWith(PREFIX, StringComparison.Ordinal)
            && e.RelativePath != INVENTORY).ToDictionary(e => e.RelativePath[PREFIX.Length..], StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(summary.StagingWarning)
            || !files.ContainsKey(Path.GetFileName(Executable))
            || !files.ContainsKey("DevAgents.dll") || !files.ContainsKey("DevAgents.deps.json")
            || !files.ContainsKey("DevAgents.runtimeconfig.json")
            || !files.Keys.Any(key => key.StartsWith("samples/desktop/", StringComparison.Ordinal))
            || !files.Keys.Any(key => key.StartsWith("samples/workspace/", StringComparison.Ordinal))
            || !files.Select(pair => $"{pair.Value.Sha256} {pair.Key}").ToHashSet(StringComparer.Ordinal).SetEquals(lines.Skip(2)))
        {
            throw new InvalidOperationException("This Debug build is incomplete. Rebuild this Task.");
        }

        return $"{lines[1]} · {lines[0][..Math.Min(10, lines[0].Length)]}";
    }

    internal static async Task ListenAsync(Guid handle, Func<Task<bool>> open, CancellationToken cancellationToken)
    {
        try
        {
            // Only the owner holds the callback. The client cannot select a target or send a command.
            while (!cancellationToken.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream("DevAgents-" + handle.ToString("N")[..12], PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await using var lifetime = pipe.ConfigureAwait(false);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    var proof = new byte[16];
                    await pipe.ReadExactlyAsync(proof, timeout.Token).ConfigureAwait(false);
                    if (new Guid(proof) != handle)
                    {
                        continue;
                    }

                    var reply = new byte[1];
                    if (await open().ConfigureAwait(false))
                    {
                        reply[0] = 1;
                    }

                    await pipe.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
                {
                    // The caller disconnected or the originating Task disappeared. Close without acknowledgement.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            // Preview exited or its private channel is no longer available.
        }
    }
}