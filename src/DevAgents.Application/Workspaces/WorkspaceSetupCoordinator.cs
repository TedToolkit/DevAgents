// -----------------------------------------------------------------------
// <copyright file="WorkspaceSetupCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Workspaces;

internal sealed class WorkspaceSetupCoordinator(IGitCheckoutInspector git, IProjectSetupStore? setupStore)
{
    internal bool IsAvailable
    {
        get
        {
            return setupStore is not null;
        }
    }

    internal async Task<(ProjectSetupObservation DefaultInspected, string DefaultBranch)> WriteAndInspectDefaultAsync(
        string checkout,
        ProjectRegistration registration,
        ProjectSetupObservation? existingSetup,
        GuidanceObservation? guidance,
        ProjectSetupConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        await setupStore.WriteAsync(checkout, configuration, cancellationToken).ConfigureAwait(false);
        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false) ?? configuration;
        var (defaultBranch, defaultRevision) = ResolveDefaultBranchTarget(registration, existingSetup, guidance);
        var defaultInspected = await git.InspectProjectSetupAsync(checkout, defaultBranch, defaultRevision, saved,
            cancellationToken, defaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
        return (defaultInspected, defaultBranch);
    }

    internal async Task<ProjectSetupObservation> InspectBranchAsync(
        string checkout,
        ProjectRegistration registration,
        ProjectSetupObservation? existingSetup,
        GuidanceObservation? guidance,
        string branch,
        Func<string, CancellationToken, Task<(string? Token, string? RemoteRevision)>> readRemoteRevisionAsync,
        CancellationToken cancellationToken)
    {
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        var (defaultBranch, defaultRevision) = ResolveDefaultBranchTarget(registration, existingSetup, guidance);
        var targetBranch = string.IsNullOrWhiteSpace(branch) ? defaultBranch : branch.Trim();

        if (string.Equals(targetBranch, defaultBranch, StringComparison.Ordinal))
        {
            return await git.InspectProjectSetupAsync(checkout, targetBranch, defaultRevision, saved,
                cancellationToken, defaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
        }

        var (token, remoteRevision) = await readRemoteRevisionAsync(targetBranch, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(remoteRevision) && !string.IsNullOrWhiteSpace(token))
        {
            var remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                cancellationToken, defaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
            if (!remoteInspected.RevisionAvailable && !string.IsNullOrWhiteSpace(registration.LastKnownFullName))
            {
                var fetchUri = ProviderEndpoints.RepositoryFetchUri(registration.Identity, registration.LastKnownFullName);
                if (await git.FetchRevisionAsync(checkout, fetchUri, remoteRevision, registration.Identity.Provider,
                    token, cancellationToken).ConfigureAwait(false))
                {
                    remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                        cancellationToken, defaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
                }
            }

            return remoteInspected;
        }

        var localRevision = await git.ResolveLocalBranchRevisionAsync(checkout, targetBranch, registration.RemoteName,
            cancellationToken).ConfigureAwait(false);
        return await git.InspectProjectSetupAsync(checkout, targetBranch, localRevision ?? "", saved,
            cancellationToken, defaultBranch, registration.RemoteName, registration.Identity.Provider).ConfigureAwait(false);
    }

    internal async Task<ProjectSetupObservation?> InspectUnavailableAsync(
        string? checkout,
        string branch,
        string remoteName,
        CancellationToken cancellationToken)
    {
        if (setupStore is null || string.IsNullOrWhiteSpace(checkout))
        {
            return null;
        }

        ProjectSetupConfiguration? savedSetup;
        try
        {
            savedSetup = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException)
        {
            savedSetup = null;
        }

        try
        {
            return await git.InspectProjectSetupAsync(checkout, branch, "", savedSetup, cancellationToken, branch, remoteName)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or InvalidDataException)
        {
            return null;
        }
    }

    private static (string Branch, string Revision) ResolveDefaultBranchTarget(
        ProjectRegistration registration, ProjectSetupObservation? existingSetup, GuidanceObservation? guidance)
    {
        var defaultBranch = !string.IsNullOrWhiteSpace(registration.LastKnownDefaultBranch)
            ? registration.LastKnownDefaultBranch
            : existingSetup?.DefaultBranch ?? existingSetup?.Branch ?? "";

        var defaultRevision = "";
        if (string.Equals(existingSetup?.Branch, defaultBranch, StringComparison.Ordinal))
        {
            defaultRevision = existingSetup?.Revision ?? "";
        }
        else if (string.Equals(guidance?.Branch, defaultBranch, StringComparison.Ordinal))
        {
            defaultRevision = guidance?.Revision ?? "";
        }

        return (defaultBranch, defaultRevision);
    }
}