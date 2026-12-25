// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.Setup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    public async Task<ProjectSetupObservation> SaveProjectSetupAsync(RepositoryIdentity identity,
        ProjectSetupConfiguration configuration, CancellationToken cancellationToken, string? branch = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        string checkout;
        ProjectRegistration registration;
        ProjectSetupObservation? existingSetup;
        GuidanceObservation? guidance;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireManifest();
            registration = Project(identity);
            checkout = WorkspacePaths.Resolve(_root!, registration.CheckoutPath);
            var currentSlot = _slots.TryGetValue(identity, out var slot) ? slot : null;
            existingSetup = currentSlot?.Observation.Setup;
            guidance = currentSlot?.Observation.Guidance;
        }
        finally
        {
            ReleaseGate();
        }

        await setupStore.WriteAsync(checkout, configuration, cancellationToken).ConfigureAwait(false);
        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false) ?? configuration;
        var (defaultBranch, defaultRevision) = ResolveDefaultBranchTarget(registration, existingSetup, guidance);
        var defaultInspected = await git.InspectProjectSetupAsync(checkout, defaultBranch, defaultRevision, saved,
            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root is not null && _slots.TryGetValue(identity, out var slot))
            {
                slot.Observation = slot.Observation with { Setup = defaultInspected, };
                Publish();
                ScheduleCacheWrite(slot);
            }
        }
        finally
        {
            ReleaseGate();
        }

        var requestedBranch = string.IsNullOrWhiteSpace(branch) ? defaultBranch : branch.Trim();
        if (!string.Equals(requestedBranch, defaultBranch, StringComparison.Ordinal))
        {
            return await InspectProjectSetupBranchAsync(identity, requestedBranch, cancellationToken).ConfigureAwait(false);
        }

        return defaultInspected;
    }

    public async Task<ProjectSetupObservation> InspectProjectSetupBranchAsync(RepositoryIdentity identity, string branch,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (setupStore is null)
        {
            throw new InvalidOperationException("Project setup storage is unavailable.");
        }

        string checkout;
        ProjectRegistration registration;
        CatalogConnection connection;
        ProjectSetupObservation? existingSetup;
        GuidanceObservation? guidance;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireManifest();
            registration = Project(identity);
            connection = Connection(registration.ConnectionId);
            checkout = WorkspacePaths.Resolve(_root!, registration.CheckoutPath);
            var currentSlot = _slots.TryGetValue(identity, out var slot) ? slot : null;
            existingSetup = currentSlot?.Observation.Setup;
            guidance = currentSlot?.Observation.Guidance;
        }
        finally
        {
            ReleaseGate();
        }

        var saved = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        var (defaultBranch, defaultRevision) = ResolveDefaultBranchTarget(registration, existingSetup, guidance);
        var targetBranch = string.IsNullOrWhiteSpace(branch) ? defaultBranch : branch.Trim();

        if (string.Equals(targetBranch, defaultBranch, StringComparison.Ordinal))
        {
            return await git.InspectProjectSetupAsync(checkout, targetBranch, defaultRevision, saved,
                cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
        }

        string? remoteRevision = null;
        var secret = await _connections.ReadCredentialAsync(connection, cancellationToken).ConfigureAwait(false);
        if (secret?.Token is { Length: > 0, } token)
        {
            try
            {
                remoteRevision = await Provider(identity.Provider)
                    .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, targetBranch, token, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
            {
                remoteRevision = null;
            }
            catch (InvalidOperationException exception) when (exception is not ProviderReadException)
            {
                remoteRevision = null;
            }

            if (!string.IsNullOrWhiteSpace(remoteRevision))
            {
                var remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                    cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
                if (!remoteInspected.RevisionAvailable && !string.IsNullOrWhiteSpace(registration.LastKnownFullName))
                {
                    var fetchUri = ProviderEndpoints.RepositoryFetchUri(identity, registration.LastKnownFullName);
                    if (await git.FetchRevisionAsync(checkout, fetchUri, remoteRevision, identity.Provider, token, cancellationToken)
                        .ConfigureAwait(false))
                    {
                        remoteInspected = await git.InspectProjectSetupAsync(checkout, targetBranch, remoteRevision, saved,
                            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
                    }
                }

                return remoteInspected;
            }
        }

        var localRevision = await git.ResolveLocalBranchRevisionAsync(checkout, targetBranch, registration.RemoteName,
            cancellationToken).ConfigureAwait(false);
        return await git.InspectProjectSetupAsync(checkout, targetBranch, localRevision ?? "", saved,
            cancellationToken, defaultBranch, registration.RemoteName).ConfigureAwait(false);
    }

    private async Task<ProjectSetupObservation?> InspectUnavailableSetupAsync(string? checkout, string branch, string remoteName,
        CancellationToken cancellationToken)
    {
        if (setupStore is null || string.IsNullOrWhiteSpace(checkout))
        {
            return null;
        }

        ProjectSetupConfiguration? savedSetup = null;
        try
        {
            savedSetup = await setupStore.ReadAsync(checkout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Text.Json.JsonException)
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