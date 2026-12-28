// -----------------------------------------------------------------------
// <copyright file="WorkspaceScopeSettingsCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

internal sealed class WorkspaceScopeSettingsCoordinator(IWorkspaceHistoryStore history)
{
    private IReadOnlyDictionary<string, WorkspaceScopeOverrides> _scopeOverrides = new Dictionary<string, WorkspaceScopeOverrides>();

    internal async Task ReloadAsync(CancellationToken cancellationToken)
    {
        var values = await history.ReadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _scopeOverrides, values);
    }

    internal async Task<WorkspaceScopeSettings> ReadAsync(WorkspaceState state, WorkspaceSettingsScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await ReloadAsync(cancellationToken).ConfigureAwait(false);
        var project = state.Projects.FirstOrDefault(item => item.Registration.ProjectStateId == scope.ProjectStateId
            && (scope.ProjectIdentity is null || item.Registration.Identity == scope.ProjectIdentity))?.Registration;
        return ResolveScopeSettings(state, scope, project);
    }

    internal async Task ValidateAndSaveAsync(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(overrides);
        if (overrides.IssueSyncIntervalSeconds is <= 0
            || (overrides.ConnectionId is null) != (overrides.ConnectionAccountId is null)
            || (overrides.ConnectionId is not null && scope.Provider is null)
            || (overrides.DefaultDeliveryMode is not null && !Enum.IsDefined(overrides.DefaultDeliveryMode.Value))
            || (overrides.OutputLanguage is not null && !Enum.IsDefined(overrides.OutputLanguage.Value))
            || !AreValidAgentAssignments(overrides.AgentAssignments)
            || (overrides.DefaultDeliveryDetailLevel is not null && !Enum.IsDefined(overrides.DefaultDeliveryDetailLevel.Value))
            || overrides.DeliveryArtifactRetentionHours is < 0
            || (overrides.DeliveryReviewCleanupAction is not null && !Enum.IsDefined(overrides.DeliveryReviewCleanupAction.Value))
            || overrides.DeliveryArtifactQuotaMegabytes is < 0)
        {
            throw new ArgumentException("The workspace scope settings are invalid.", nameof(overrides));
        }

        await history.SaveScopeOverridesAsync(ScopeKey(scope), overrides, cancellationToken).ConfigureAwait(false);
        await ReloadAsync(cancellationToken).ConfigureAwait(false);
    }

    internal WorkspaceScopeSettings ResolveScopeSettings(WorkspaceState state, WorkspaceSettingsScope scope,
        ProjectRegistration? project = null)
    {
        var values = Volatile.Read(ref _scopeOverrides);
        var effective = new WorkspaceScopeOverrides(
            ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
            DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
            DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
            OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE,
            DeleteRemoteBranchAfterMerge: WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE,
            DefaultDeliveryDetailLevel: WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL,
            DeliveryArtifactRetentionHours: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS,
            DeliveryReviewCleanupAction: WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION,
            DeliveryArtifactQuotaMegabytes: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES,
            DefaultReviewQuery: WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY);
        var parent = effective;
        var overrides = new WorkspaceScopeOverrides();
        var hasExplicitConnection = false;
        foreach (var current in ScopeAncestors(scope).Reverse())
        {
            parent = effective;
            var interval = current.ProjectStateId is not null
                && project?.IssueSyncIntervalSeconds != ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS
                ? project?.IssueSyncIntervalSeconds : null;
            overrides = values.GetValueOrDefault(ScopeKey(current))
                ?? (current.ProjectIdentity is null ? null : values.GetValueOrDefault(ScopeKey(current with { ProjectIdentity = null, })))
                ?? FindLegacyGroupOverrides(state, values, current)
                ?? new(interval);
            hasExplicitConnection |= overrides.ConnectionId is not null;
            ConnectionObservation? automatic = null;
            if (overrides.ConnectionId is null && current is { ProjectStateId: null, Provider: { } provider, NamespacePath: { } path, }
                && !path.Contains('/', StringComparison.Ordinal))
            {
                automatic = state.Connections.FirstOrDefault(item => item.Connected && item.Connection.Provider == provider
                    && string.Equals(RepositoryIdentity.ServerLabel(provider, item.Connection.ApiBaseUri), current.Server,
                        StringComparison.OrdinalIgnoreCase));
            }

            effective = new(overrides.IssueSyncIntervalSeconds ?? effective.IssueSyncIntervalSeconds,
                overrides.ConnectionId ?? automatic?.Connection.Id ?? effective.ConnectionId,
                overrides.ConnectionId is not null ? overrides.ConnectionAccountId
                    : automatic?.Connection.AccountId ?? effective.ConnectionAccountId,
                overrides.DefaultIssueQuery ?? effective.DefaultIssueQuery,
                overrides.DefaultDeliveryMode ?? effective.DefaultDeliveryMode,
                overrides.OutputLanguage ?? effective.OutputLanguage,
                MergeAgentAssignments(effective.AgentAssignments, overrides.AgentAssignments),
                overrides.DeleteRemoteBranchAfterMerge ?? effective.DeleteRemoteBranchAfterMerge,
                overrides.DefaultDeliveryDetailLevel ?? effective.DefaultDeliveryDetailLevel,
                overrides.DeliveryArtifactRetentionHours ?? effective.DeliveryArtifactRetentionHours,
                overrides.DeliveryReviewCleanupAction ?? effective.DeliveryReviewCleanupAction,
                overrides.DeliveryArtifactQuotaMegabytes ?? effective.DeliveryArtifactQuotaMegabytes,
                overrides.DefaultReviewQuery ?? effective.DefaultReviewQuery,
                overrides.RequireDeliveryApproval ?? effective.RequireDeliveryApproval);
        }

        if (project is not null && !hasExplicitConnection)
        {
            effective = effective with { ConnectionId = project.ConnectionId, ConnectionAccountId = project.ConnectionAccountId, };
        }

        return new(overrides, effective, parent);
    }

    internal ResolvedOutputLanguage ResolveEffectiveOutputLanguage(WorkspaceState state, RepositoryIdentity project, string? uiCulture)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return OutputLanguageResolver.Resolve(effective.OutputLanguage, uiCulture);
    }

    internal WorkspaceScopeOverrides ResolveProjectSettings(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        return registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
    }

    internal TaskDeliveryMode ResolveEffectiveDefaultDeliveryMode(WorkspaceState state, RepositoryIdentity project)
    {
        return ResolveProjectSettings(state, project).DefaultDeliveryMode ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
    }

    internal bool ResolveEffectiveDeleteRemoteBranchAfterMerge(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return effective.DeleteRemoteBranchAfterMerge ?? WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE;
    }

    internal DeliveryDetailLevel ResolveEffectiveDeliveryDetailLevel(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return effective.DefaultDeliveryDetailLevel ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL;
    }

    internal int ResolveEffectiveDeliveryArtifactRetentionHours(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return effective.DeliveryArtifactRetentionHours ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS;
    }

    internal DeliveryReviewCleanupAction ResolveEffectiveDeliveryReviewCleanupAction(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return effective.DeliveryReviewCleanupAction ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION;
    }

    internal int ResolveEffectiveDeliveryArtifactQuotaMegabytes(WorkspaceState state, RepositoryIdentity project)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return effective.DeliveryArtifactQuotaMegabytes ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES;
    }

    internal static (RuntimeKind? Runtime, string? ModelId, string? ReasoningEffort) PreviewExecutor(
        AgentRoleAssignment? assignment)
    {
        if (assignment is null)
        {
            return (null, null, null);
        }

        var candidates = assignment.ResolveCandidates();
        if (candidates.Count > 0)
        {
            return (candidates[0].Runtime, candidates[0].ModelId, candidates[0].ReasoningEffort);
        }

        return (assignment.Runtime, assignment.ModelId, assignment.ReasoningEffort);
    }

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(WorkspaceState state, RepositoryIdentity project, AgentRole role)
    {
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(state, ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(state, new(state.Root)).Effective;
        return SelectEffectiveAssignment(effective.AgentAssignments, role);
    }

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(WorkspaceState state, WorkspaceSettingsScope scope, AgentRole role)
    {
        var effective = ResolveScopeSettings(state, scope).Effective;
        return SelectEffectiveAssignment(effective.AgentAssignments, role);
    }

    internal int EffectiveInterval(WorkspaceState state, string? root, ProjectRegistration project)
    {
        return ResolveScopeSettings(state, ProjectScope(root, project), project).Effective.IssueSyncIntervalSeconds
            ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS;
    }

    internal static WorkspaceSettingsScope ProjectScope(string? root, ProjectRegistration project)
    {
        var name = project.LastKnownFullName;
        var separator = name.LastIndexOf('/', StringComparison.Ordinal);
        var server = RepositoryIdentity.ServerLabel(project.Identity.Provider, project.Identity.ApiBaseUri);

        return new(root, project.Identity.Provider, server, separator > 0 ? name[..separator] : null, project.ProjectStateId,
            project.Identity);
    }

    private static AgentRoleAssignment? SelectEffectiveAssignment(IReadOnlyList<AgentRoleAssignment>? assignments, AgentRole role)
    {
        if (assignments is not { Count: > 0, })
        {
            return null;
        }

        return assignments.FirstOrDefault(item => item.Role == role)
            ?? (role != AgentRole.Default ? assignments.FirstOrDefault(item => item.Role == AgentRole.Default) : null);
    }

    private static bool AreValidAgentAssignments(IReadOnlyList<AgentRoleAssignment>? assignments)
    {
        if (assignments is null)
        {
            return true;
        }

        var seen = new HashSet<AgentRole>();
        foreach (var assignment in assignments)
        {
            if (assignment is null || !Enum.IsDefined(assignment.Role) || !seen.Add(assignment.Role)
                || (assignment.Runtime is not null && !Enum.IsDefined(assignment.Runtime.Value))
                || (assignment.Fallbacks?.Any(fallback =>
                    fallback is null || (fallback.Runtime is not null && !Enum.IsDefined(fallback.Runtime.Value))) == true))
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<AgentRoleAssignment>? MergeAgentAssignments(
        IReadOnlyList<AgentRoleAssignment>? parent,
        IReadOnlyList<AgentRoleAssignment>? child)
    {
        if (child is not { Count: > 0, })
        {
            return parent;
        }

        if (parent is not { Count: > 0, })
        {
            return child;
        }

        var merged = parent.ToDictionary(item => item.Role);
        foreach (var item in child)
        {
            merged[item.Role] = item;
        }

        return merged.Values.OrderBy(item => item.Role).ToArray();
    }

    private static WorkspaceScopeOverrides? FindLegacyGroupOverrides(
        WorkspaceState state,
        IReadOnlyDictionary<string, WorkspaceScopeOverrides> values,
        WorkspaceSettingsScope scope)
    {
        if (scope.ProjectStateId is not null || scope.NamespacePath is null || scope.Server is not { } server
            || !Uri.TryCreate("https://" + server, UriKind.Absolute, out var endpoint) || endpoint.Host == server)
        {
            return null;
        }

        var instances = state.Manifest?.Projects.Where(project => project.Identity.Provider == scope.Provider
                && string.Equals(project.Identity.ApiBaseUri.Host, endpoint.Host, StringComparison.OrdinalIgnoreCase))
            .Select(project => RepositoryIdentity.ServerLabel(project.Identity.Provider, project.Identity.ApiBaseUri))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return instances is [var instance] && string.Equals(instance, server, StringComparison.OrdinalIgnoreCase)
            ? values.GetValueOrDefault(ScopeKey(scope with { Server = endpoint.Host, })) : null;
    }

    private static IEnumerable<WorkspaceSettingsScope> ScopeAncestors(WorkspaceSettingsScope scope)
    {
        if (scope.ProjectStateId is not null)
        {
            yield return scope;
            scope = scope with { ProjectStateId = null, ProjectIdentity = null, };
        }

        while (scope.NamespacePath is { Length: > 0, } group)
        {
            yield return scope;
            var separator = group.LastIndexOf('/', StringComparison.Ordinal);
            scope = scope with { NamespacePath = separator > 0 ? group[..separator] : null, };
        }

        if (scope.WorkspacePath is { } path)
        {
            yield return new(path);
        }

        yield return new(null);
    }

    private static string ScopeKey(WorkspaceSettingsScope scope)
    {
        if (scope.ProjectStateId is { } id)
        {
            var key = "project:" + id.ToString("N");
            return scope.ProjectIdentity is { } identity
                ? $"{key}:{identity.Provider}:{Uri.EscapeDataString(identity.ApiBaseUri.AbsoluteUri)}:{identity.RepositoryId}" : key;
        }

        if (scope.WorkspacePath is not { } path)
        {
            return "application";
        }

        path = WorkspacePaths.NormalizeScopePath(path);
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            path = path.ToUpperInvariant();
        }

        if (scope.NamespacePath is not { } group)
        {
            return "workspace:" + path;
        }

        return $"group:{Uri.EscapeDataString(path)}:{scope.Provider}:{scope.Server?.ToUpperInvariant()}:{group.ToUpperInvariant()}";
    }
}