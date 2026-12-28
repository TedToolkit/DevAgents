// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.ScopeSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    public Task<WorkspaceScopeSettings> ReadScopeSettingsAsync(WorkspaceSettingsScope scope,
        CancellationToken cancellationToken)
    {
        return _scopeSettings.ReadAsync(State, scope, cancellationToken);
    }

    public async Task UpdateScopeSettingsAsync(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        CancellationToken cancellationToken)
    {
        await _scopeSettings.ValidateAndSaveAsync(scope, overrides, cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var slot in _slots.Values.Where(slot => slot.Observation.Issues.FinishedAt is not null))
            {
                slot.Due = slot.Observation.Issues.FinishedAt!.Value.AddSeconds(EffectiveInterval(slot.Observation.Registration));
            }
        }
        finally
        {
            ReleaseGate();
        }

        if (State.Root is not { } root)
        {
            return;
        }

        await ApplyInheritedConnectionsAsync(root, true, cancellationToken).ConfigureAwait(false);
    }

    internal Task ReloadScopeOverridesAsync(in CancellationToken cancellationToken)
    {
        return _scopeSettings.ReloadAsync(cancellationToken);
    }

    internal ResolvedOutputLanguage ResolveEffectiveOutputLanguage(RepositoryIdentity project, string? uiCulture)
    {
        return _scopeSettings.ResolveEffectiveOutputLanguage(State, project, uiCulture);
    }

    internal bool RequiresDeliveryApproval(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveProjectSettings(State, project).RequireDeliveryApproval == true;
    }

    internal TaskDeliveryMode ResolveEffectiveDefaultDeliveryMode(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDefaultDeliveryMode(State, project);
    }

    internal bool ResolveEffectiveDeleteRemoteBranchAfterMerge(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDeleteRemoteBranchAfterMerge(State, project);
    }

    internal DeliveryDetailLevel ResolveEffectiveDeliveryDetailLevel(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDeliveryDetailLevel(State, project);
    }

    internal int ResolveEffectiveDeliveryArtifactRetentionHours(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDeliveryArtifactRetentionHours(State, project);
    }

    internal DeliveryReviewCleanupAction ResolveEffectiveDeliveryReviewCleanupAction(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDeliveryReviewCleanupAction(State, project);
    }

    internal int ResolveEffectiveDeliveryArtifactQuotaMegabytes(RepositoryIdentity project)
    {
        return _scopeSettings.ResolveEffectiveDeliveryArtifactQuotaMegabytes(State, project);
    }

    internal static (RuntimeKind? Runtime, string? ModelId, string? ReasoningEffort) PreviewExecutor(
        AgentRoleAssignment? assignment)
    {
        return WorkspaceScopeSettingsCoordinator.PreviewExecutor(assignment);
    }

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(RepositoryIdentity project, AgentRole role)
    {
        return _scopeSettings.ResolveEffectiveAgentAssignment(State, project, role);
    }

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(WorkspaceSettingsScope scope, AgentRole role)
    {
        return _scopeSettings.ResolveEffectiveAgentAssignment(State, scope, role);
    }

    private WorkspaceScopeSettings ResolveScopeSettings(WorkspaceSettingsScope scope, ProjectRegistration? project = null)
    {
        return _scopeSettings.ResolveScopeSettings(State, scope, project);
    }

    private int EffectiveInterval(ProjectRegistration project)
    {
        return _scopeSettings.EffectiveInterval(State, _root, project);
    }

    private async Task ApplyInheritedConnectionsAsync(string root, bool reportFailures, CancellationToken cancellationToken)
    {
        var state = State;
        if (!string.Equals(state.Root, root, StringComparison.Ordinal))
        {
            return;
        }

        var failures = new List<string>();
        foreach (var project in state.Projects.Select(item => item.Registration))
        {
            var effective = _scopeSettings.ResolveScopeSettings(
                state, WorkspaceScopeSettingsCoordinator.ProjectScope(root, project), project).Effective;
            if (effective.ConnectionId is not { } id || effective.ConnectionAccountId is not { } accountId
                || (id == project.ConnectionId && accountId == project.ConnectionAccountId))
            {
                continue;
            }

            if (!string.Equals(State.Root, root, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                await UpdateSettingsCoreAsync(project with { ConnectionId = id, ConnectionAccountId = accountId, }, root, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException
                or ArgumentException)
            {
                failures.Add($"{project.LastKnownFullName}: {exception.Message}");
            }
        }

        if (!reportFailures || failures.Count == 0)
        {
            return;
        }

        throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
    }
}