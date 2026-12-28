// -----------------------------------------------------------------------
// <copyright file="GitCheckoutInspector.Setup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Infrastructure.Workspaces;

public sealed partial class GitCheckoutInspector
{
    public Task<string?> ResolveLocalBranchRevisionAsync(string checkout, string branch, string? remoteName,
        in CancellationToken cancellationToken)
    {
        return ResolveLocalBranchRevisionCoreAsync(checkout, branch, remoteName, cancellationToken);
    }

    public async Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
        ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
        string? defaultBranch = null, string? remoteName = null, RepositoryPlatform? platform = null)
    {
        var effectiveDefaultBranch = string.IsNullOrWhiteSpace(defaultBranch) ? branch : defaultBranch;
        var availableBranches = await ListAvailableBranchesAsync(
            checkout, effectiveDefaultBranch, remoteName, savedConfiguration, cancellationToken).ConfigureAwait(false);
        var hasSaved = savedConfiguration is not null;
        var baseConfig = savedConfiguration ?? ProjectSetupConfiguration.Empty;
        var resolvedBase = baseConfig.ResolveForBranch(branch, effectiveDefaultBranch);
        if (!ShaPattern().IsMatch(revision)
            || await RunAsync(checkout, ["cat-file", "-t", revision,], cancellationToken).ConfigureAwait(false) is not "commit\n")
        {
            return BuildUnavailableSetupObservation(branch, revision, hasSaved, baseConfig, resolvedBase,
                effectiveDefaultBranch, availableBranches);
        }

        var blobs = await ReadTreeBlobsAsync(checkout, revision, cancellationToken).ConfigureAwait(false);
        if (blobs is null)
        {
            return BuildUnavailableSetupObservation(branch, revision, hasSaved, baseConfig, resolvedBase,
                effectiveDefaultBranch, availableBranches);
        }

        var allPaths = blobs.Keys.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var fullConfig = savedConfiguration ?? ProjectContextMapBuilder.DetectDefaults(allPaths, platform);
        var effectiveConfig = fullConfig.ResolveForBranch(branch, effectiveDefaultBranch);

        var scriptPath = string.IsNullOrWhiteSpace(effectiveConfig.VerificationScript)
            ? null : effectiveConfig.VerificationScript.Trim().Replace('\\', '/');
        string? scriptBlobSha = null;
        var scriptPresent = scriptPath is not null
            && GitIgnoreMatcher.IsSafeRelativePath(scriptPath)
            && blobs.TryGetValue(scriptPath, out scriptBlobSha);

        var categoryMatches = new Dictionary<ProjectContextCategory, GitIgnoreMatchResult>();
        var previewPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            var result = GitIgnoreMatcher.Match(allPaths, effectiveConfig.PatternsFor(category));
            categoryMatches[category] = result;
            foreach (var path in result.MatchedPaths.Take(GitIgnoreMatcher.LAYER0_ENTRY_CAP))
            {
                previewPaths.Add(path);
            }
        }

        var metadata = await ReadBlobMetadataAsync(checkout, previewPaths, blobs, cancellationToken)
            .ConfigureAwait(false);

        var categoryObservations = new List<ProjectContextCategoryObservation>();
        foreach (var category in Enum.GetValues<ProjectContextCategory>())
        {
            var result = categoryMatches[category];
            var matches = new List<ProjectContextMatch>(result.MatchedPaths.Count);
            foreach (var path in result.MatchedPaths)
            {
                var sha = blobs[path];
                if (metadata.TryGetValue(path, out var info))
                {
                    matches.Add(new(path, sha, info.Title, info.IsBinary, info.IsOversized));
                }
                else
                {
                    matches.Add(new(path, sha));
                }
            }

            categoryObservations.Add(new(category, matches, result.Warnings,
                ProjectContextMapBuilder.NormalizePrompt(effectiveConfig.PromptFor(category))));
        }

        var contextMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, true,
            scriptPath, scriptPresent, categoryObservations, effectiveConfig.VerificationPrompt);
        var digest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, effectiveConfig,
            scriptPath, scriptBlobSha, categoryObservations);
        return new(branch, revision, true, hasSaved, fullConfig, scriptPath, scriptPresent, scriptBlobSha,
            categoryObservations, contextMap, digest, effectiveDefaultBranch, availableBranches);
    }

    public async Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision,
        CancellationToken cancellationToken, RepositoryPlatform? platform = null)
    {
        var target = string.IsNullOrWhiteSpace(revision) ? "HEAD" : revision;
        if (target != "HEAD" && !ShaPattern().IsMatch(target))
        {
            target = "HEAD";
        }

        var resolved = await RunAsync(checkout, ["rev-parse", "--verify", target + "^{commit}",], cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return ProjectSetupConfiguration.Empty;
        }

        var blobs = await ReadTreeBlobsAsync(checkout, resolved.Trim(), cancellationToken).ConfigureAwait(false);
        if (blobs is null)
        {
            return ProjectSetupConfiguration.Empty;
        }

        var allPaths = blobs.Keys.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        return ProjectContextMapBuilder.DetectDefaults(allPaths, platform);
    }

    public async Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
        IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!ShaPattern().IsMatch(revision) || maxTotalBytes <= 0)
        {
            return result;
        }

        var remaining = maxTotalBytes;
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            if (!GitIgnoreMatcher.IsSafeRelativePath(path))
            {
                continue;
            }

            var text = await RunAsync(checkout, ["cat-file", "blob", revision + ":" + path,], cancellationToken)
                .ConfigureAwait(false);
            if (text?.Contains('\0', StringComparison.Ordinal) != false)
            {
                continue;
            }

            var bytes = System.Text.Encoding.UTF8.GetByteCount(text);
            if (bytes > remaining)
            {
                continue;
            }

            remaining -= bytes;
            result[path] = text;
        }

        return result;
    }

    private static ProjectSetupObservation BuildUnavailableSetupObservation(
        string branch,
        string revision,
        bool hasSaved,
        ProjectSetupConfiguration baseConfig,
        ProjectSetupConfiguration resolvedBase,
        string effectiveDefaultBranch,
        IReadOnlyList<string> availableBranches)
    {
        var emptyCategories = Enum.GetValues<ProjectContextCategory>()
            .Select(category => new ProjectContextCategoryObservation(category, [], [],
                ProjectContextMapBuilder.NormalizePrompt(resolvedBase.PromptFor(category))))
            .ToArray();
        var unavailableMap = ProjectContextMapBuilder.BuildContextMap(branch, revision, false,
            resolvedBase.VerificationScript, false, emptyCategories, resolvedBase.VerificationPrompt);
        var unavailableDigest = ProjectContextMapBuilder.ComputeContextDigest(branch, revision, resolvedBase,
            resolvedBase.VerificationScript, null, emptyCategories);
        return new(branch, revision, false, hasSaved, baseConfig, resolvedBase.VerificationScript, false, null,
            emptyCategories, unavailableMap, unavailableDigest, effectiveDefaultBranch, availableBranches);
    }

    private static async Task<string?> ResolveLocalBranchRevisionCoreAsync(string checkout, string branch, string? remoteName,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return null;
        }

        var trimmed = branch.Trim();
        var candidates = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(remoteName))
        {
            candidates.Add($"refs/remotes/{remoteName}/{trimmed}^{{commit}}");
        }

        candidates.Add($"refs/heads/{trimmed}^{{commit}}");
        foreach (var candidate in candidates)
        {
            var resolved = await RunAsync(checkout, ["rev-parse", "--verify", "--quiet", candidate,], cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                var sha = resolved.Trim();
                if (ShaPattern().IsMatch(sha))
                {
                    return sha;
                }
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<string>> ListAvailableBranchesAsync(string checkout, string defaultBranch,
        string? remoteName, ProjectSetupConfiguration? config, CancellationToken cancellationToken)
    {
        var branches = new HashSet<string>(StringComparer.Ordinal);
        var output = await RunAsync(checkout, ["for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes",],
            cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(output))
        {
            var remotePrefix = string.IsNullOrWhiteSpace(remoteName) ? null : $"refs/remotes/{remoteName}/";
            foreach (var rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (rawLine.StartsWith("refs/heads/", StringComparison.Ordinal))
                {
                    var name = rawLine["refs/heads/".Length..];
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        branches.Add(name);
                    }
                }
                else if (remotePrefix is not null && rawLine.StartsWith(remotePrefix, StringComparison.Ordinal))
                {
                    var name = rawLine[remotePrefix.Length..];
                    if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, "HEAD", StringComparison.Ordinal))
                    {
                        branches.Add(name);
                    }
                }
                else if (remotePrefix is null && rawLine.StartsWith("refs/remotes/", StringComparison.Ordinal))
                {
                    var rest = rawLine["refs/remotes/".Length..];
                    var slash = rest.IndexOf('/', StringComparison.Ordinal);
                    if (slash > 0 && slash + 1 < rest.Length)
                    {
                        var name = rest[(slash + 1)..];
                        if (!string.Equals(name, "HEAD", StringComparison.Ordinal))
                        {
                            branches.Add(name);
                        }
                    }
                }
            }
        }

        if (config?.BranchOverrides is { Count: > 0, })
        {
            foreach (var overrideBranch in config.BranchOverrides.Keys)
            {
                if (!string.IsNullOrWhiteSpace(overrideBranch))
                {
                    branches.Add(overrideBranch.Trim());
                }
            }
        }

        var ordered = new List<string>(branches.Count + 1);
        if (!string.IsNullOrWhiteSpace(defaultBranch))
        {
            ordered.Add(defaultBranch);
            branches.Remove(defaultBranch);
        }

        ordered.AddRange(branches.OrderBy(item => item, StringComparer.Ordinal));
        return ordered;
    }

    private static async Task<Dictionary<string, string>?> ReadTreeBlobsAsync(string checkout, string revision,
        CancellationToken cancellationToken)
    {
        var treeOutput = await RunAsync(checkout, ["ls-tree", "-r", "--full-tree", "-z", revision,], cancellationToken)
            .ConfigureAwait(false);
        if (treeOutput is null)
        {
            return null;
        }

        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in treeOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            if (tab <= 0)
            {
                continue;
            }

            var header = entry[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (header.Length != 3 || header[1] != "blob" || header[0] is not ("100644" or "100755")
                || !ShaPattern().IsMatch(header[2]))
            {
                continue;
            }

            blobs[entry[(tab + 1)..]] = header[2];
        }

        return blobs;
    }

    private static async Task<Dictionary<string, (string? Title, bool IsBinary, bool IsOversized)>> ReadBlobMetadataAsync(
        string checkout, HashSet<string> previewPaths, Dictionary<string, string> blobs,
        CancellationToken cancellationToken)
    {
        const long maxFileBytes = 512_000;
        var metadata = new Dictionary<string, (string? Title, bool IsBinary, bool IsOversized)>(StringComparer.Ordinal);
        if (previewPaths.Count == 0)
        {
            return metadata;
        }

        var ordered = previewPaths.OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var batchInput = string.Join('\n', ordered.Select(path => blobs[path])) + "\n";
        var sizeOutput = await RunWithInputAsync(checkout, ["cat-file", "--batch-check=%(objecttype) %(objectsize)",],
            batchInput, cancellationToken).ConfigureAwait(false);
        var sizeLines = sizeOutput?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var markdownPaths = new List<string>();
        for (var i = 0; i < ordered.Length; i++)
        {
            var path = ordered[i];
            var oversized = false;
            if (sizeLines is not null && i < sizeLines.Length)
            {
                var parts = sizeLines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2 && long.TryParse(parts[1], CultureInfo.InvariantCulture, out var size)
                    && size > maxFileBytes)
                {
                    oversized = true;
                }
            }

            if (oversized)
            {
                metadata[path] = (null, false, true);
                continue;
            }

            if (!ProjectContextMapBuilder.IsSummaryReadablePath(path))
            {
                metadata[path] = (null, false, false);
                continue;
            }

            markdownPaths.Add(path);
        }

        if (markdownPaths.Count == 0)
        {
            return metadata;
        }

        var markdownInput = string.Join('\n', markdownPaths.Select(path => blobs[path])) + "\n";
        var batchBytes = await RunRawBytesWithInputAsync(checkout, ["cat-file", "--batch",], markdownInput, cancellationToken)
            .ConfigureAwait(false);
        if (batchBytes is null)
        {
            foreach (var path in markdownPaths)
            {
                metadata[path] = (null, false, false);
            }

            return metadata;
        }

        var offset = 0;
        foreach (var path in markdownPaths)
        {
            var newlineIndex = Array.IndexOf(batchBytes, (byte)'\n', offset);
            if (newlineIndex < 0)
            {
                metadata[path] = (null, false, false);
                continue;
            }

            var header = System.Text.Encoding.ASCII.GetString(batchBytes, offset, newlineIndex - offset).TrimEnd('\r');
            offset = newlineIndex + 1;
            var headerParts = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (headerParts.Length < 3 || !int.TryParse(headerParts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var size)
                || size < 0 || offset + size > batchBytes.Length)
            {
                metadata[path] = (null, false, false);
                continue;
            }

            var payload = batchBytes.AsSpan(offset, size);
            offset += size;
            if (offset < batchBytes.Length && batchBytes[offset] == (byte)'\n')
            {
                offset++;
            }

            var isBinary = payload.IndexOf((byte)0) >= 0;
            var text = isBinary
                ? null
                : System.Text.Encoding.UTF8.GetString(payload).Replace("\r\n", "\n", StringComparison.Ordinal);
            var title = text is null ? null : ProjectContextMapBuilder.ExtractSummary(path, text);
            metadata[path] = (title, isBinary, false);
        }

        return metadata;
    }
}