// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.ApplicationUpdateStage;

namespace DevAgents.Application.Updates;

[StateMachine<ApplicationUpdateStage>]
internal sealed partial class ApplicationUpdateMachine
{
    [TransitionTo(Checking, Idle, UpToDate, Available, Failed, Ready)]
    public partial ValueTask CheckAsync();

    [TransitionTo(UpToDate, Checking)]
    public partial ValueTask NoUpdateAsync();

    [TransitionTo(Ready, Checking, Guard = nameof(SamePackage))]
    [TransitionOtherwiseTo(Available, Checking)]
    public partial ValueTask OfferAsync(string? stagedVersion, string version);

    [TransitionTo(Failed, Checking)]
    public partial ValueTask CheckFailedAsync();

    [TransitionTo(Idle, Idle, Checking, UpToDate, Available, Failed, Ready)]
    public partial ValueTask ResetAsync();

    [TransitionTo(Downloading, Available, Failed)]
    public partial ValueTask DownloadAsync();

    [TransitionTo(Ready, Downloading, Guard = nameof(Prepared))]
    [TransitionTo(Available, Downloading, Guard = nameof(Unavailable))]
    [TransitionOtherwiseTo(Failed, Downloading)]
    public partial ValueTask FinishDownloadAsync(UpdaterPrepareStatus status);

    [TransitionTo(Restarting, Ready)]
    public partial ValueTask RestartAsync();

    private static bool SamePackage(string? stagedVersion, string version)
    {
        return stagedVersion is not null && stagedVersion == version;
    }

    private static bool Prepared(UpdaterPrepareStatus status)
    {
        return status == UpdaterPrepareStatus.Ready;
    }

    private static bool Unavailable(UpdaterPrepareStatus status)
    {
        return status == UpdaterPrepareStatus.Unavailable;
    }
}