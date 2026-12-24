// -----------------------------------------------------------------------
// <copyright file="ReleaseSelectionAndIntegrityTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;

namespace DevAgents.Tests.Updates;

internal sealed class ReleaseSelectionAndIntegrityTests
{
    private static readonly Uri _releasesPage = new("https://github.com/TedToolkit/DevAgents/releases");

    [Test]
    public async Task AssetNamesMatchExpectedPlatformAndArchitectureAsync()
    {
        await Assert.That(ReleaseAssetSelector.AssetNameFor(UpdatePlatformKind.Windows, Architecture.X64))
            .IsEqualTo("DevAgents-windows-x64.exe");
        await Assert.That(ReleaseAssetSelector.AssetNameFor(UpdatePlatformKind.MacOS, Architecture.Arm64))
            .IsEqualTo("DevAgents-macos-arm64.dmg");
        await Assert.That(ReleaseAssetSelector.AssetNameFor(UpdatePlatformKind.Linux, Architecture.X64))
            .IsEqualTo("DevAgents-linux-x64.tar.gz");
        await Assert.That(ReleaseAssetSelector.AssetNameFor(UpdatePlatformKind.Windows, Architecture.X86))
            .IsNull();
    }

    [Test]
    public async Task EvaluatesChannelsDraftsAndSecurityHighlightsAsync()
    {
        var rcDownload = new Uri(
            "https://github.com/TedToolkit/DevAgents/releases/download/2026.12.23.2-rc.1/DevAgents-windows-x64.exe");
        var stableDownload = new Uri(
            "https://github.com/TedToolkit/DevAgents/releases/download/2026.12.23.1/DevAgents-windows-x64.exe");
        var releases = new GitHubReleaseRecord[]
        {
            new("v2026.12.24.0-draft", new("https://github.com/TedToolkit/DevAgents/releases/tag/v2026.12.24.0"), true, false, [], null),
            new("2026.12.23.2-rc.1", new("https://github.com/TedToolkit/DevAgents/releases/tag/2026.12.23.2-rc.1"), false, true,
                [new("DevAgents-windows-x64.exe", rcDownload, 100),],
                "Preview notes"),
            new("2026.12.23.1", new("https://github.com/TedToolkit/DevAgents/releases/tag/2026.12.23.1"), false, false,
                [new("DevAgents-windows-x64.exe", stableDownload, 100),],
                "## Security\n- Fixes token leak in logs.\n## Changes\n- Other fixes"),
            new("not-a-version", null, false, false, [], null),
        };

        var stable = ReleaseAssetSelector.Evaluate(
            releases, "2026.12.21.40", UpdateChannel.Stable, _releasesPage, "DevAgents-windows-x64.exe");
        await Assert.That(stable.IsNewer).IsTrue();
        await Assert.That(stable.Release!.Version).IsEqualTo("2026.12.23.1");
        await Assert.That(stable.Release.SecuritySummary).IsEqualTo("Fixes token leak in logs.");
        await Assert.That(stable.Release.AssetName).IsEqualTo("DevAgents-windows-x64.exe");

        var prerelease = ReleaseAssetSelector.Evaluate(
            releases, "2026.12.21.40", UpdateChannel.Prerelease, _releasesPage, "DevAgents-windows-x64.exe");
        await Assert.That(prerelease.IsNewer).IsTrue();
        await Assert.That(prerelease.Release!.Version).IsEqualTo("2026.12.23.2-rc.1");
        await Assert.That(prerelease.Release.IsPrerelease).IsTrue();

        var current = ReleaseAssetSelector.Evaluate(
            releases, "2026.12.23.1", UpdateChannel.Stable, _releasesPage, "DevAgents-windows-x64.exe");
        await Assert.That(current.IsNewer).IsFalse();
    }
}