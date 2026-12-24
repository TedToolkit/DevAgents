// -----------------------------------------------------------------------
// <copyright file="VelopackApplicationUpdater.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;

using Velopack;
using Velopack.Exceptions;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace DevAgents.Infrastructure.Updates;

internal sealed class VelopackApplicationUpdater(
    IVelopackLocator locator,
    IReleaseFeedClient feedClient) : IApplicationUpdater
{
    private UpdateManager? _manager;

    private VelopackAsset? _package;

    public bool CanSelfUpdate
    {
        get
        {
            return true;
        }
    }

    public string? InstalledLocation
    {
        get
        {
            return locator.RootAppDir ?? AppContext.BaseDirectory;
        }
    }

    public string? ManualUpdateReason
    {
        get
        {
            return null;
        }
    }

    public async Task<UpdaterPrepareOutcome> PrepareAsync(
        AvailableReleaseInfo release,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        Action<int> progress,
        CancellationToken cancellationToken)
    {
        _manager = null;
        _package = null;

        var feedName = $"releases.{locator.Channel ?? "win-x64"}.json";
        if (!assets.Any(asset => string.Equals(asset.Name, feedName, StringComparison.Ordinal)))
        {
            return UpdaterPrepareOutcome.Unavailable(
                $"DevAgents {release.Version} does not include {feedName}; open the release page to download manually.");
        }

        try
        {
            var source = new ReleaseSource(feedName, assets, feedClient, cancellationToken);
            var updates = new UpdateManager(source, new UpdateOptions(), locator);
            var found = await updates.CheckForUpdatesAsync().ConfigureAwait(false);
            if (found is null)
            {
                return UpdaterPrepareOutcome.Unavailable(
                    $"Feed {feedName} does not offer a version newer than {locator.CurrentlyInstalledVersion}.");
            }

            var target = found.TargetFullRelease;
            var expectedVelopackVersion = VersionOrder.ToVelopackVersion(release.Version);
            if (VersionOrder.Instance.Compare(target.Version.ToString(), expectedVelopackVersion) != 0
                && VersionOrder.Instance.Compare(target.Version.ToString(), release.Version) != 0)
            {
                await DiscardAsync(CancellationToken.None).ConfigureAwait(false);
                return UpdaterPrepareOutcome.Failed(
                    $"Feed {feedName} offered version {target.Version} instead of {release.Version}.");
            }

            var local = Path.Combine(locator.PackagesDir!, target.FileName);
            if (File.Exists(local))
            {
                var existingSha = await ComputeSha256Async(local, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(existingSha, target.SHA256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(local);
                }
            }

            await updates.DownloadUpdatesAsync(found, progress, cancellationToken).ConfigureAwait(false);
            _manager = updates;
            _package = target;
            return UpdaterPrepareOutcome.Ready(
                $"DevAgents {release.Version} downloaded and verified ({target.SHA256}).");
        }
        catch (UpdateRefusedException refused)
        {
            await DiscardAsync(CancellationToken.None).ConfigureAwait(false);
            return UpdaterPrepareOutcome.Failed(refused.Message);
        }
        catch (ChecksumFailedException failed)
        {
            await DiscardAsync(CancellationToken.None).ConfigureAwait(false);
            return UpdaterPrepareOutcome.Failed(
                $"Downloaded package failed checksum verification ({failed.Message}).");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException
            or HttpRequestException or Win32Exception or JsonException)
        {
            await DiscardAsync(CancellationToken.None).ConfigureAwait(false);
            return UpdaterPrepareOutcome.Failed(
                $"Could not download DevAgents {release.Version}: {exception.Message}");
        }
    }

    public Task DiscardAsync(CancellationToken cancellationToken)
    {
        _manager = null;
        _package = null;
        if (locator.PackagesDir is not { } packages || !Directory.Exists(packages))
        {
            return Task.CompletedTask;
        }

        foreach (var newer in locator.GetLocalPackages().Where(p => p.Version > locator.CurrentlyInstalledVersion))
        {
            DeleteQuietly(Path.Combine(packages, newer.FileName));
        }

        foreach (var partial in Directory.EnumerateFiles(packages, "*.partial"))
        {
            DeleteQuietly(partial);
        }

        return Task.CompletedTask;
    }

    public void Install(bool restart, Action<string> recordNotInstalled)
    {
        if (_manager is null || _package is null)
        {
            return;
        }

        try
        {
            _manager.WaitExitThenApplyUpdates(_package, silent: !restart, restart: restart);
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or InvalidOperationException)
        {
            recordNotInstalled($"Could not start update installer: {exception.Message}");
        }
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken cancellationToken)
    {
        var stream = File.OpenRead(filePath);
        await using (stream.ConfigureAwait(false))
        {
            return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    private sealed class ReleaseSource(
        string feedName,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        IReleaseFeedClient feedClient,
        CancellationToken cancel) : IUpdateSource
    {
        public async Task<VelopackAssetFeed> GetReleaseFeed(
            IVelopackLogger logger,
            string? appId,
            string channel,
            Guid? stagingId = null,
            VelopackAsset? latestLocalRelease = null)
        {
            var feedAsset = assets.FirstOrDefault(item => string.Equals(item.Name, feedName, StringComparison.Ordinal))
                ?? throw new UpdateRefusedException($"Release is missing {feedName}.");
            var json = await feedClient.ReadAssetTextAsync(feedAsset, cancel).ConfigureAwait(false);
            VelopackAssetFeed parsed;
            try
            {
                parsed = VelopackAssetFeed.FromJson(json);
            }
            catch (JsonException error)
            {
                throw new UpdateRefusedException($"Could not parse {feedName}: {error.Message}");
            }

            var full = parsed.Assets.Where(asset => asset.Type == VelopackAssetType.Full).ToArray();
            if (full.FirstOrDefault(asset => string.IsNullOrWhiteSpace(asset.SHA256)) is { } unhashed)
            {
                throw new UpdateRefusedException($"Feed {feedName} does not include a SHA-256 for {unhashed.FileName}.");
            }

            return parsed with { Assets = full, };
        }

        public async Task DownloadReleaseEntry(
            IVelopackLogger logger,
            VelopackAsset releaseEntry,
            string localFile,
            Action<int> progress,
            CancellationToken cancelToken = default)
        {
            var asset = assets.FirstOrDefault(item => string.Equals(item.Name, releaseEntry.FileName, StringComparison.Ordinal))
                ?? throw new UpdateRefusedException($"Release does not contain {releaseEntry.FileName} named by {feedName}.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, cancelToken);
            var actualSha = await feedClient.DownloadAssetAsync(asset, localFile, progress, linked.Token)
                .ConfigureAwait(false);
            if (string.Equals(actualSha, releaseEntry.SHA256, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            DeleteQuietly(localFile);
            throw new ChecksumFailedException(localFile);
        }
    }
}