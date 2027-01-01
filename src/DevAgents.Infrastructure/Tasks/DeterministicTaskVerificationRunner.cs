// -----------------------------------------------------------------------
// <copyright file="DeterministicTaskVerificationRunner.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using DevAgents.Agents.Evaluators;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskVerificationRunner>]
public sealed partial class DeterministicTaskVerificationRunner : ITaskVerificationRunner
{
    private static readonly string[] _clearedEnvironmentVariables =
    [
        "GITHUB_TOKEN",
        "GH_TOKEN",
        "GITLAB_TOKEN",
        "DEVAGENTS_GITHUB_TOKEN",
        "DEVAGENTS_GITLAB_TOKEN",
        "OPENAI_API_KEY",
        "CODEX_API_KEY",
        "GEMINI_API_KEY",
        "GOOGLE_API_KEY",
    ];

    private readonly ConcurrentDictionary<(Guid ProjectStateId, string CommitSha, string ScriptDigest), TaskVerificationOutcome>
        _baselineCache = [];

    public TaskVerificationOutcome? CheckRedSetup(TaskVerificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.RunScript || string.IsNullOrWhiteSpace(request.VerificationScriptPath))
        {
            return new(false, "Set the verification script in Project Setup, then retry. Red needs a behavioral test failure.",
                "red-no-script");
        }

        return File.Exists(Path.Combine(request.WorktreePath, request.VerificationScriptPath)) ? null
            : new(false, $"Verification script `{request.VerificationScriptPath}` was not found in the Task worktree.",
                "red-script-missing");
    }

    public async Task<TaskVerificationOutcome> VerifyAsync(
        TaskVerificationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IsSliceCheck && (!request.RunScript || string.IsNullOrWhiteSpace(request.VerificationScriptPath)))
        {
            return new(false, "Configure a verification script before retrying this slice.", "slice-no-script");
        }

        if (request.ExpectBehavioralFailure)
        {
            if (CheckRedSetup(request) is { } problem)
            {
                return problem;
            }

            var changes = await GitTaskWorktreeManager.ListWorkingTreeChangesAsync(request.WorktreePath, cancellationToken)
                .ConfigureAwait(false);
            if (changes.Count == 0 || changes.Any(path => !IsTestPath(path) || !File.Exists(Path.Combine(request.WorktreePath, path))
                || string.Equals(path, request.VerificationScriptPath, StringComparison.OrdinalIgnoreCase)))
            {
                return new(false, "Red requires test source changes only. Green has not started.", "red-no-tests");
            }

            if (request.RedRepairPaths is { } original && !original.ToHashSet(StringComparer.Ordinal).SetEquals(changes))
            {
                return new(false, "Red repair changed the test file set. Review the worktree before retrying.", "red-repair-scope");
            }

            var result = await RunScriptAsync(request, cancellationToken, changes).ConfigureAwait(false);
            return result with { VerifiedTestPaths = changes, };
        }

        var scriptDigest = $"{request.VerificationScriptPath ?? ""}:{request.VerificationScriptBlobSha ?? ""}";
        var cacheKey = (request.ProjectStateId, request.CandidateCommitSha, scriptDigest);
        if (request.IsBaselineCheck && _baselineCache.TryGetValue(cacheKey, out var cached))
        {
            return cached with { FromBaselineCache = true, };
        }

        TaskVerificationOutcome outcome;
        if (request.Profile == TaskWorkflowProfile.Documentation)
        {
            outcome = await VerifyDocumentationAsync(request, cancellationToken).ConfigureAwait(false);
        }
        else if (request.Profile == TaskWorkflowProfile.Investigation)
        {
            outcome = await VerifyInvestigationAsync(request, cancellationToken).ConfigureAwait(false);
        }
        else if (request.RunScript && !string.IsNullOrWhiteSpace(request.VerificationScriptPath))
        {
            outcome = await RunScriptAsync(request, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            outcome = new(true, "Deterministic verification passed.", $"verify-{ShortSha(request.CandidateCommitSha)}");
        }

        if (request.IsBaselineCheck)
        {
            _baselineCache[cacheKey] = outcome;
        }

        return outcome;
    }

    private static async Task<TaskVerificationOutcome> VerifyDocumentationAsync(
        TaskVerificationRequest request, CancellationToken cancellationToken)
    {
        var changedFiles = await GetChangedFilesAsync(
            request.WorktreePath, request.BaseCommitSha, request.CandidateCommitSha, cancellationToken).ConfigureAwait(false);
        var errors = new List<string>();

        var allowed = request.AllowedPaths
            ?.Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Replace('\\', '/').Trim().TrimStart('.', '/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in changedFiles)
        {
            if (allowed is { Count: > 0, } && !allowed.Contains(file))
            {
                errors.Add($"frame violation: `{file}` is outside authorized target files.");
                continue;
            }

            if (!file.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fullPath = Path.GetFullPath(Path.Combine(request.WorktreePath, file));
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var content = await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);
            ValidateMarkdownFile(request.WorktreePath, fullPath, file, content, errors);
        }

        if (errors.Count > 0)
        {
            var raw = string.Join('\n', errors);
            var digest = FailureDigestExtractor.Extract(raw, null);
            return new(false, $"Documentation verification failed with {errors.Count} issue(s).",
                $"doc-verify-{ShortSha(request.CandidateCommitSha)}", digest);
        }

        if (request.RunScript && !string.IsNullOrWhiteSpace(request.VerificationScriptPath))
        {
            var scriptOutcome = await RunScriptAsync(request, cancellationToken).ConfigureAwait(false);
            if (!scriptOutcome.Passed)
            {
                return scriptOutcome;
            }
        }

        return new(true,
            $"Deterministic documentation verification passed ({changedFiles.Count} file(s) checked).",
            $"doc-verify-{ShortSha(request.CandidateCommitSha)}");
    }

    private static void ValidateMarkdownFile(
        string worktreeRoot, string fullFilePath, string relativeFile, string content, List<string> errors)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        var inFence = false;
        var fileDir = Path.GetDirectoryName(fullFilePath) ?? worktreeRoot;
        var fullRoot = Path.GetFullPath(worktreeRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            if (SecretPattern().IsMatch(line))
            {
                errors.Add(string.Create(CultureInfo.InvariantCulture,
                    $"secret pattern detected in `{relativeFile}` line {i + 1}."));
            }

            if (inFence)
            {
                continue;
            }

            foreach (Match match in MarkdownLinkPattern().Matches(line))
            {
                var rawTarget = match.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(rawTarget)
                    || rawTarget.StartsWith('#', StringComparison.Ordinal)
                    || rawTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || rawTarget.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    || rawTarget.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var pathPart = rawTarget.Split('#', 2)[0].Split('?', 2)[0].Trim();
                if (string.IsNullOrEmpty(pathPart))
                {
                    continue;
                }

                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var resolved = Path.GetFullPath(Path.Combine(fileDir, pathPart));
                if (!resolved.StartsWith(fullRoot, comparison)
                    || (!File.Exists(resolved) && !Directory.Exists(resolved)))
                {
                    errors.Add(string.Create(CultureInfo.InvariantCulture,
                        $"broken link in `{relativeFile}` line {i + 1}: `{rawTarget}` not found."));
                }
            }
        }

        if (!inFence)
        {
            return;
        }

        errors.Add($"unclosed fenced code block in `{relativeFile}`.");
    }

    private static async Task<TaskVerificationOutcome> RunScriptAsync(
        TaskVerificationRequest request, CancellationToken cancellationToken, IReadOnlyList<string>? testPaths = null)
    {
        var scriptRelative = request.VerificationScriptPath!.Replace('\\', '/').TrimStart('/');
        var scriptFull = Path.GetFullPath(Path.Combine(request.WorktreePath, scriptRelative));
        var rootFull = Path.GetFullPath(request.WorktreePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var rootComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!scriptFull.StartsWith(rootFull, rootComparison)
            || !File.Exists(scriptFull))
        {
            return new(false, $"Configured verification script `{scriptRelative}` was not found.",
                $"script-missing-{ShortSha(request.CandidateCommitSha)}",
                $"Verification script not found: {scriptRelative}");
        }

        if ((testPaths is not null || request.IsSliceCheck) && !string.IsNullOrWhiteSpace(request.VerificationScriptBlobSha))
        {
            var hash = await GitWorktreeUtilities.RunGitAsync(request.WorktreePath,
                ["hash-object", "--", scriptRelative,], cancellationToken).ConfigureAwait(false);
            if (hash.ExitCode != 0 || !string.Equals(hash.Stdout.Trim(), request.VerificationScriptBlobSha, StringComparison.Ordinal))
            {
                return new(false, "The verification script no longer matches the configured revision.", "red-script-changed");
            }
        }

        var isPowerShell = scriptFull.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);
        var fileName = isPowerShell ? "pwsh" : "sh";
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = request.WorktreePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (isPowerShell)
        {
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-NonInteractive");
            startInfo.ArgumentList.Add("-File");
        }

        startInfo.ArgumentList.Add(scriptFull);
        foreach (var variable in _clearedEnvironmentVariables)
        {
            startInfo.Environment[variable] = "";
        }

        if (!string.IsNullOrWhiteSpace(request.DeliveryArtifactsDirectory))
        {
            Directory.CreateDirectory(request.DeliveryArtifactsDirectory);
            startInfo.Environment["DEVAGENTS_DELIVERY_ARTIFACTS_DIR"] = request.DeliveryArtifactsDirectory;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start `{fileName}` for verification.");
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

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        var artifactRef = $"script-verify-{ShortSha(request.CandidateCommitSha)}";
        if (request.ExpectBehavioralFailure)
        {
            if (ConfirmsBehavioralFailure(process.ExitCode, stdout, stderr, testPaths ?? []))
            {
                return new(true, $"Behavioral Red failure confirmed (exit code {process.ExitCode}).", artifactRef);
            }

            var redReason = process.ExitCode == 0
                ? "Red tests passed unexpectedly. They must fail on a behavioral assertion before Green."
                : $"Verification exited with code {process.ExitCode} without reliable evidence of a failed assertion.";
            var testErrors = ChangedFileBuildErrors(request.WorktreePath, stdout, stderr, testPaths ?? []);
            return new(false, redReason, artifactRef, testErrors ?? FailureDigestExtractor.Extract(stdout, stderr),
                CanRepairTestBuild: process.ExitCode != 0 && testErrors is not null);
        }

        if (process.ExitCode == 0)
        {
            return new(true, $"Verification script `{scriptRelative}` passed.", artifactRef);
        }

        if (request.IsSliceCheck && request.Profile == TaskWorkflowProfile.CodeTdd
            && request.CodeRepairPaths is { Count: > 0, } changed
            && ChangedFileBuildErrors(request.WorktreePath, stdout, stderr, changed) is { } errors)
        {
            return new(false, "The implementation did not compile.", artifactRef, errors, CanRepairCodeBuild: true);
        }

        var digest = BuildDiagnostics(stdout, stderr) ?? FailureDigestExtractor.Extract(stdout, stderr);
        return new(false, $"Verification script `{scriptRelative}` failed (exit code {process.ExitCode}).",
            artifactRef, digest);
    }

    private static async Task<TaskVerificationOutcome> VerifyInvestigationAsync(
        TaskVerificationRequest request, CancellationToken cancellationToken)
    {
        var changed = await GetChangedFilesAsync(
            request.WorktreePath, request.BaseCommitSha, request.CandidateCommitSha, cancellationToken).ConfigureAwait(false);
        if (changed.Count > 0)
        {
            return new(false, $"Frame violation: investigation modified {changed.Count} file(s).",
                $"inv-verify-{ShortSha(request.CandidateCommitSha)}");
        }

        var missing = new List<string>();
        var rootFull = Path.GetFullPath(request.WorktreePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var path in request.AllowedPaths ?? [])
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var normalized = path.Replace('\\', '/').Trim().TrimStart('.', '/');
            var resolved = Path.GetFullPath(Path.Combine(request.WorktreePath, normalized));
            if (!resolved.StartsWith(rootFull, comparison) || (!File.Exists(resolved) && !Directory.Exists(resolved)))
            {
                missing.Add(normalized);
            }
        }

        if (missing.Count > 0)
        {
            return new(false, $"Anti-hallucination check failed: missing cited path(s) `{string.Join(", ", missing)}`.",
                $"inv-verify-{ShortSha(request.CandidateCommitSha)}");
        }

        return new(true, "Read-only investigation frame and cited paths verified.",
            $"inv-verify-{ShortSha(request.CandidateCommitSha)}");
    }

    private static async Task<IReadOnlyList<string>> GetChangedFilesAsync(
        string worktreePath, string baseCommitSha, string candidateCommitSha, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = worktreePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "diff", "--name-only", $"{baseCommitSha}..{candidateCommitSha}", })
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start git diff.");
        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            return [];
        }

        return stdout.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.Replace('\\', '/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsTestPath(string path)
    {
        if (Path.GetExtension(path).ToUpperInvariant() is not (".CS" or ".FS" or ".VB" or ".TS" or ".JS" or ".TSX" or ".JSX"
            or ".PY" or ".ps1" or ".SH" or ".KT" or ".JAVA" or ".CPP" or ".CC" or ".C" or ".RS" or ".GO" or ".RB" or ".SWIFT"))
        {
            return false;
        }

        var name = Path.GetFileNameWithoutExtension(path);
        return path.Split('/').Any(segment => segment.Equals("tests", StringComparison.OrdinalIgnoreCase)
                || segment.Equals("test", StringComparison.OrdinalIgnoreCase)
                || segment.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
            || name.EndsWith("Test", StringComparison.Ordinal) || name.EndsWith("Tests", StringComparison.Ordinal)
            || name.StartsWith("test_", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("_test", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".test", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".spec", StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ChangedFileBuildErrors(string worktree, string stdout, string stderr, IReadOnlyList<string> changed)
    {
        var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var paths = changed.Select(path => Path.GetFullPath(path, worktree)).ToHashSet(comparer);
        return BuildDiagnostics(stdout, stderr, IsChangedFile);

        bool IsChangedFile(string path)
        {
            try
            {
                return paths.Contains(Path.GetFullPath(path, worktree));
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }
    }

    internal static string? BuildDiagnostics(string stdout, string stderr, Func<string, bool>? include = null)
    {
        var errors = (stderr + "\n" + stdout).Split('\n')
            .Where(line => BuildError().IsMatch(line) && DiagnosticLocation().Match(line) is { Success: true, } location
                && (include is null || include(location.Groups[1].Value)))
            .Distinct(StringComparer.Ordinal).Take(200).ToArray();
        if (errors.Length == 0)
        {
            return null;
        }

        var digest = string.Join('\n', errors);
        if (digest.Length > 4000)
        {
            // Keep distinct diagnostics visible even with long worktree paths and repeated analyzer links.
            var compact = errors.Select(line =>
            {
                var path = DiagnosticLocation().Match(line).Groups[1].Value;
                var message = line[(line.IndexOf(path, StringComparison.Ordinal) + path.Length)..];
                var suffix = message.IndexOf(" [", StringComparison.Ordinal);
                var link = message.IndexOf(" (https://", StringComparison.Ordinal);
                var end = Math.Min(suffix < 0 ? message.Length : suffix, link < 0 ? message.Length : link);
                return Path.GetFileName(path) + message[..end];
            }).ToArray();
            digest = string.Join('\n', compact.DistinctBy(line => BuildError().Match(line).Value)
                .Concat(compact).Distinct(StringComparer.Ordinal));
        }

        return digest[..Math.Min(digest.Length, 4000)];
    }

    [GeneratedRegex(@"\berror [a-z]+\d+:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildError();

    [GeneratedRegex(@"^\s*(.+)\(\d+,\d+\):\s+error ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiagnosticLocation();

    internal static bool ConfirmsBehavioralFailure(int exitCode, string stdout, string stderr, IReadOnlyList<string> testPaths)
    {
        if (exitCode == 0)
        {
            return false;
        }

        var output = $"{stderr}\n{stdout}";
        return !BuildError().IsMatch(output) && !InfrastructureFailure().IsMatch(output)
            && AssertionFailure().IsMatch(output)
            && testPaths.Any(path => output.Contains(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"error (CS|MSB|NU)\d+|build failed|sandbox initialization|access (is )?denied|testhost.*crash|no tests found",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InfrastructureFailure();

    [GeneratedRegex(@"\b(Assertion(Error|Exception|FailedError)|AssertFailedException|assertion failed|Assert\.[A-Za-z]+\(\) Failure)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AssertionFailure();

    private static string ShortSha(string sha)
    {
        return sha.Length > 10 ? sha[..10] : sha;
    }

    [GeneratedRegex(@"\[[^\]]*\]\(([^)\s]+)(?:\s+""[^""]*"")?\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLinkPattern();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9_-])(?:ghp_[A-Za-z0-9]{20,}|gho_[A-Za-z0-9]{20,}|glpat-[A-Za-z0-9_-]{20,}|sk-(?:proj-|live-|test-)?[A-Za-z0-9_-]{20,}|AKIA[0-9A-Z]{16})(?![A-Za-z0-9_-])",
        RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();
}