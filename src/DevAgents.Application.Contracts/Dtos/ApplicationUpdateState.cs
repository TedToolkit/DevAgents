// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ApplicationUpdateState(
    string CurrentVersion,
    bool CanSelfUpdate,
    string? InstallLocation,
    string? ManualUpdateReason,
    Uri ReleasesPageUri,
    ApplicationUpdatePreference Preference,
    ApplicationUpdateStage Stage,
    AvailableReleaseInfo? AvailableRelease,
    int DownloadProgressPercent,
    string? StatusMessage,
    string? FailureMessage,
    DateTimeOffset? LastCheckedAt)
{
    public bool HasNotice
    {
        get
        {
            return Stage is ApplicationUpdateStage.Available
                or ApplicationUpdateStage.Downloading
                or ApplicationUpdateStage.Ready
                or ApplicationUpdateStage.Restarting
                or ApplicationUpdateStage.Failed;
        }
    }
}