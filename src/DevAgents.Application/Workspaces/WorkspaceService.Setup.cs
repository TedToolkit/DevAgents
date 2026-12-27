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
        if (!_setup.IsAvailable)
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

        var (defaultInspected, defaultBranch) = await _setup.WriteAndInspectDefaultAsync(
            checkout, registration, existingSetup, guidance, configuration, cancellationToken).ConfigureAwait(false);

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
        if (!_setup.IsAvailable)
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

        return await _setup.InspectBranchAsync(checkout, registration, existingSetup, guidance, branch,
            async (targetBranch, ct) =>
            {
                var secret = await _connections.ReadCredentialAsync(connection, ct).ConfigureAwait(false);
                if (secret?.Token is not { Length: > 0, } token)
                {
                    return (null, null);
                }

                try
                {
                    var remoteRevision = await Provider(identity.Provider)
                        .GetTargetRevisionAsync(identity.ApiBaseUri, identity.RepositoryId, targetBranch, token, ct)
                        .ConfigureAwait(false);
                    return (token, remoteRevision);
                }
                catch (ProviderReadException exception) when (!exception.AuthorityInvalid && !exception.Transient)
                {
                    return (token, null);
                }
                catch (InvalidOperationException exception) when (exception is not ProviderReadException)
                {
                    return (token, null);
                }
            }, cancellationToken).ConfigureAwait(false);
    }

    private Task<ProjectSetupObservation?> InspectUnavailableSetupAsync(string? checkout, string branch, string remoteName,
        in CancellationToken cancellationToken)
    {
        return _setup.InspectUnavailableAsync(checkout, branch, remoteName, cancellationToken);
    }
}