// -----------------------------------------------------------------------
// <copyright file="GitWorktreeUtilities.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Infrastructure.Workspaces;

internal static class GitWorktreeUtilities
{
    public static string GetNullHooksPath()
    {
        return OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
    }

    public static void AddAuthExtraHeader(List<string> args, string? token, RepositoryPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        var user = platform == RepositoryPlatform.GitLab ? "oauth2" : "x-access-token";
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{token}"));
        args.Add("-c");
        args.Add($"http.extraheader=AUTHORIZATION: basic {encoded}");
    }

    public static async Task<bool> HasOriginRemoteAsync(string checkout, CancellationToken cancellationToken)
    {
        var remote = await RunGitAsync(checkout, ["remote", "get-url", "origin",], cancellationToken)
            .ConfigureAwait(false);
        return remote.ExitCode == 0 && !string.IsNullOrWhiteSpace(remote.Stdout);
    }

    public static async Task<string?> TryVerifyCommitAsync(
        string checkout,
        string revision,
        CancellationToken cancellationToken)
    {
        var result = await RunGitAsync(checkout, ["rev-parse", "--verify", $"{revision}^{{commit}}",], cancellationToken)
            .ConfigureAwait(false);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.Stdout)
            ? result.Stdout.Trim()
            : null;
    }

    public static async Task<bool> IsInsideWorkTreeAsync(string directory, CancellationToken cancellationToken)
    {
        var probe = await RunGitAsync(directory, ["rev-parse", "--is-inside-work-tree",], cancellationToken)
            .ConfigureAwait(false);
        return probe.ExitCode == 0 && probe.Stdout.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task CleanupWorktreeDirectoryAsync(
        string fullCheckout,
        string worktreePath,
        CancellationToken cancellationToken)
    {
        if (Directory.Exists(worktreePath))
        {
            _ = await RunGitAsync(fullCheckout, ["worktree", "remove", "--force", "--", worktreePath,], cancellationToken)
                .ConfigureAwait(false);
            if (Directory.Exists(worktreePath))
            {
                try
                {
                    Directory.Delete(worktreePath, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best-effort cleanup if OS holds a transient directory handle.
                }
            }
        }

        _ = await RunGitAsync(fullCheckout, ["worktree", "prune",], cancellationToken).ConfigureAwait(false);
    }

    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunGitAsync(
        string workingDirectory,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken,
        TaskGitCommitIdentity? identity = null)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_AUTHOR_NAME"] = identity?.AuthorName ?? "DevAgents";
        startInfo.Environment["GIT_AUTHOR_EMAIL"] = identity?.AuthorEmail ?? "devagents@local";
        startInfo.Environment["GIT_COMMITTER_NAME"] = identity?.CommitterName ?? "DevAgents";
        startInfo.Environment["GIT_COMMITTER_EMAIL"] = identity?.CommitterEmail ?? "devagents@local";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git process.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }
}