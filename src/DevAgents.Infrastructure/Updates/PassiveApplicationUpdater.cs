// -----------------------------------------------------------------------
// <copyright file="PassiveApplicationUpdater.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;

namespace DevAgents.Infrastructure.Updates;

internal sealed class PassiveApplicationUpdater(
    string? installedLocation,
    string manualUpdateReason) : IApplicationUpdater
{
    public bool CanSelfUpdate
    {
        get
        {
            return false;
        }
    }

    public string? InstalledLocation { get; } = installedLocation;

    public string? ManualUpdateReason { get; } = manualUpdateReason;

    public Task<UpdaterPrepareOutcome> PrepareAsync(
        AvailableReleaseInfo release,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        Action<int> progress,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(UpdaterPrepareOutcome.Unavailable(ManualUpdateReason!));
    }

    public Task DiscardAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public void Install(bool restart, Action<string> recordNotInstalled)
    {
    }
}