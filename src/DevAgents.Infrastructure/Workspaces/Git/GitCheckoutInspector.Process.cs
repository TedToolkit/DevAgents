// -----------------------------------------------------------------------
// <copyright file="GitCheckoutInspector.Process.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

public sealed partial class GitCheckoutInspector
{
    public async Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        if (!ShaPattern().IsMatch(revision)
            || await RunAsync(checkout, ["cat-file", "-t", revision,], cancellationToken).ConfigureAwait(false) is not "commit\n")
        {
            return new(branch, revision, false, []);
        }

        var treeOutput = await RunAsync(checkout, ["ls-tree", "--full-tree", revision, "--", .. _requiredPaths,],
            cancellationToken).ConfigureAwait(false);
        if (treeOutput is null)
        {
            return new(branch, revision, false, []);
        }

        var entries = new Dictionary<string, (string Mode, string Type, string Sha)>(StringComparer.Ordinal);
        foreach (var line in treeOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0)
            {
                return new(branch, revision, false, []);
            }

            var header = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (header.Length != 3)
            {
                return new(branch, revision, false, []);
            }

            entries[line[(tab + 1)..]] = (header[0], header[1], header[2]);
        }

        var files = new List<GuidanceFile>(_requiredPaths.Length);
        var objectIds = new List<string>(_requiredPaths.Length);
        foreach (var path in _requiredPaths)
        {
            if (entries.TryGetValue(path, out var item)
                && item.Type == "blob"
                && item.Mode is "100644" or "100755")
            {
                if (!ShaPattern().IsMatch(item.Sha))
                {
                    return new(branch, revision, false, []);
                }

                objectIds.Add(item.Sha);
                files.Add(new(path, true));
            }
            else
            {
                files.Add(new(path, false));
            }
        }

        if (objectIds.Count > 0)
        {
            var batchInput = string.Join('\n', objectIds) + "\n";
            var typesOutput = await RunWithInputAsync(checkout, ["cat-file", "--batch-check=%(objecttype)",],
                batchInput, cancellationToken).ConfigureAwait(false);
            var typeLines = typesOutput?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (typeLines is null || typeLines.Length != objectIds.Count || typeLines.Any(type => type != "blob"))
            {
                return new(branch, revision, false, []);
            }
        }

        return new(branch, revision, true, files);
    }

    private static Task<string?> RunAsync(string checkout, IReadOnlyList<string> arguments, in CancellationToken cancellationToken)
    {
        return RunWithInputAsync(checkout, arguments, null, cancellationToken);
    }

    private static async Task<byte[]?> RunRawBytesWithInputAsync(string checkout, IReadOnlyList<string> arguments, string stdin,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(checkout))
        {
            return null;
        }

        var utf8NoBom = new System.Text.UTF8Encoding(false);
        var start = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8NoBom,
            StandardErrorEncoding = utf8NoBom,
        };

        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(key);
        }

        if (arguments[0] is "cat-file" or "ls-tree")
        {
            start.ArgumentList.Add("--no-replace-objects");
            start.ArgumentList.Add("--no-lazy-fetch");
        }

        foreach (var argument in new[] { "--literal-pathspecs", "-C", checkout, })
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        await _processConcurrency.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not be started.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_defaultGitTimeout);
            try
            {
                await process.StandardInput.WriteAsync(stdin.AsMemory(), deadline.Token).ConfigureAwait(false);
                process.StandardInput.Close();

                var output = new MemoryStream();
                await using (output.ConfigureAwait(false))
                {
                    var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
                    await process.StandardOutput.BaseStream.CopyToAsync(output, deadline.Token).ConfigureAwait(false);
                    await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                    await stderr.ConfigureAwait(false);
                    return process.ExitCode == 0 ? output.ToArray() : null;
                }
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException("Git is unavailable. Install a Git version that supports local-only object inspection.");
        }
        finally
        {
            _processConcurrency.Release();
        }
    }
}