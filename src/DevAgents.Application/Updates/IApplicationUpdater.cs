// -----------------------------------------------------------------------
// <copyright file="IApplicationUpdater.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Updates;

public interface IApplicationUpdater
{
    bool CanSelfUpdate { get; }

    string? InstalledLocation { get; }

    string? ManualUpdateReason { get; }

    Task<UpdaterPrepareOutcome> PrepareAsync(
        AvailableReleaseInfo release,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        Action<int> progress,
        CancellationToken cancellationToken);

    Task DiscardAsync(CancellationToken cancellationToken);

    void Install(bool restart, Action<string> recordNotInstalled);
}