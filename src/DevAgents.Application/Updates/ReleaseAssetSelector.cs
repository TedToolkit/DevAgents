// -----------------------------------------------------------------------
// <copyright file="ReleaseAssetSelector.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Updates;

/// <summary>Selects eligible releases and platform-specific installable assets.</summary>
public static partial class ReleaseAssetSelector
{
    public static string? ThisSystemsAsset()
    {
        var platform = UpdatePlatformKind.Other;
        if (OperatingSystem.IsMacOS())
        {
            platform = UpdatePlatformKind.MacOS;
        }
        else if (OperatingSystem.IsWindows())
        {
            platform = UpdatePlatformKind.Windows;
        }
        else if (OperatingSystem.IsLinux())
        {
            platform = UpdatePlatformKind.Linux;
        }

        return AssetNameFor(platform, RuntimeInformation.OSArchitecture);
    }

    public static string? AssetNameFor(UpdatePlatformKind platform, Architecture architecture)
    {
        var processor = architecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X64 => "x64",
            _ => null,
        };
        if (processor is null)
        {
            return null;
        }

        return platform switch
        {
            UpdatePlatformKind.MacOS => $"DevAgents-macos-{processor}.dmg",
            UpdatePlatformKind.Windows => $"DevAgents-windows-{processor}.exe",
            UpdatePlatformKind.Linux => $"DevAgents-linux-{processor}.tar.gz",
            _ => null,
        };
    }

    public static ReleaseSelectionResult Evaluate(
        IReadOnlyList<GitHubReleaseRecord?> listed,
        string currentVersion,
        UpdateChannel channel,
        Uri releasesPageUri,
        string? preferredAssetName)
    {
        ArgumentNullException.ThrowIfNull(listed);
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        ArgumentNullException.ThrowIfNull(releasesPageUri);

        var offered = new List<(GitHubReleaseRecord Release, string Version, bool IsPrerelease)>();
        foreach (var listing in listed)
        {
            if (listing is not null && Offered(listing, channel) is { } parsed)
            {
                offered.Add((listing, parsed.Version, parsed.IsPrerelease));
            }
        }

        if (offered.Count == 0)
        {
            return ReleaseSelectionResult.Current(listed.Count == 0
                ? "No GitHub release is published yet."
                : "No eligible GitHub release was found for the selected channel.");
        }

        offered = [.. offered.OrderByDescending(item => item.Version, VersionOrder.Instance),];
        var (release, number, isPrerelease) = offered[0];
        if (VersionOrder.Instance.Compare(number, currentVersion) <= 0)
        {
            return ReleaseSelectionResult.Current($"DevAgents {currentVersion} is up to date (latest is {release.TagName}).");
        }

        string? securitySummary = null;
        foreach (var (newer, _, _) in offered.TakeWhile(item => VersionOrder.Instance.Compare(item.Version, currentVersion) > 0))
        {
            if (newer.Body is { } body && ReleaseNotesParser.SecurityOf(body) is { } fixes)
            {
                securitySummary = fixes;
                break;
            }
        }

        var assets = (release.Assets ?? [])
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Name) && IsWebUri(asset.DownloadUri))
            .ToArray();
        var matchedAsset = preferredAssetName is null
            ? null
            : assets.FirstOrDefault(asset => string.Equals(asset.Name, preferredAssetName, StringComparison.Ordinal));
        var pageUri = IsWebUri(release.HtmlUri) ? release.HtmlUri! : releasesPageUri;
        var linkUri = matchedAsset?.DownloadUri ?? pageUri;
        var info = new AvailableReleaseInfo(
            number,
            release.TagName!,
            pageUri,
            linkUri,
            matchedAsset is null ? null : preferredAssetName,
            ReleaseNotesParser.NormalizeBody(release.Body),
            securitySummary,
            isPrerelease);

        return ReleaseSelectionResult.Newer(info, assets, $"DevAgents {number} is available (running {currentVersion}).");
    }

    private static (string Version, bool IsPrerelease)? Offered(GitHubReleaseRecord release, UpdateChannel channel)
    {
        if (release.Draft)
        {
            return null;
        }

        var match = Tag().Match(release.TagName ?? "");
        if (!match.Success)
        {
            return null;
        }

        var hasLabel = match.Groups["label"].Success;
        var isPrerelease = release.Prerelease || hasLabel;
        if (channel == UpdateChannel.Stable && isPrerelease)
        {
            return null;
        }

        var version = match.Groups["version"].Value;
        if (hasLabel)
        {
            version += match.Groups["label"].Value;
        }

        return (version, isPrerelease);
    }

    private static bool IsWebUri(Uri? uri)
    {
        return uri is { IsAbsoluteUri: true, }
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"^[vV]?(?<version>\d+(?:\.\d+){1,3})(?<label>-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex Tag();
}