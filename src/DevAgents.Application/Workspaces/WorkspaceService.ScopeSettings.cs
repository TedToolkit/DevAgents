// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.ScopeSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    private IReadOnlyDictionary<string, WorkspaceScopeOverrides> _scopeOverrides = new Dictionary<string, WorkspaceScopeOverrides>();

    public async Task<WorkspaceScopeSettings> ReadScopeSettingsAsync(WorkspaceSettingsScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        await ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var project = State.Projects.FirstOrDefault(item => item.Registration.ProjectStateId == scope.ProjectStateId
            && (scope.ProjectIdentity is null || item.Registration.Identity == scope.ProjectIdentity))?.Registration;
        return ResolveScopeSettings(scope, project);
    }

    public async Task UpdateScopeSettingsAsync(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(overrides);
        if (overrides.IssueSyncIntervalSeconds is <= 0
            || (overrides.ConnectionId is null) != (overrides.ConnectionAccountId is null)
            || (overrides.ConnectionId is not null && scope.Provider is null)
            || (overrides.DefaultDeliveryMode is not null && !Enum.IsDefined(overrides.DefaultDeliveryMode.Value))
            || (overrides.OutputLanguage is not null && !Enum.IsDefined(overrides.OutputLanguage.Value))
            || !AreValidAgentAssignments(overrides.AgentAssignments))
        {
            throw new ArgumentException("The workspace scope settings are invalid.", nameof(overrides));
        }

        await history.SaveScopeOverridesAsync(ScopeKey(scope), overrides, cancellationToken).ConfigureAwait(false);
        await ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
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

    internal async Task ReloadScopeOverridesAsync(CancellationToken cancellationToken)
    {
        var values = await history.ReadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _scopeOverrides, values);
    }

    private WorkspaceScopeSettings ResolveScopeSettings(WorkspaceSettingsScope scope, ProjectRegistration? project = null)
    {
        var values = Volatile.Read(ref _scopeOverrides);
        var effective = new WorkspaceScopeOverrides(
            ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
            DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
            DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
            OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE);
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
                ?? FindLegacyGroupOverrides(values, current)
                ?? new(interval);
            hasExplicitConnection |= overrides.ConnectionId is not null;
            ConnectionObservation? automatic = null;
            if (overrides.ConnectionId is null && current is { ProjectStateId: null, Provider: { } provider, NamespacePath: { } path, }
                && !path.Contains('/', StringComparison.Ordinal))
            {
                automatic = State.Connections.FirstOrDefault(item => item.Connected && item.Connection.Provider == provider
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
                MergeAgentAssignments(effective.AgentAssignments, overrides.AgentAssignments));
        }

        if (project is not null && !hasExplicitConnection)
        {
            effective = effective with { ConnectionId = project.ConnectionId, ConnectionAccountId = project.ConnectionAccountId, };
        }

        return new(overrides, effective, parent);
    }

    internal ResolvedOutputLanguage ResolveEffectiveOutputLanguage(RepositoryIdentity project, string? uiCulture)
    {
        var state = State;
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(new(state.Root)).Effective;
        return OutputLanguageResolver.Resolve(effective.OutputLanguage, uiCulture);
    }

    internal TaskDeliveryMode ResolveEffectiveDefaultDeliveryMode(RepositoryIdentity project)
    {
        var state = State;
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(new(state.Root)).Effective;
        return effective.DefaultDeliveryMode ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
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

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(RepositoryIdentity project, AgentRole role)
    {
        var state = State;
        var registration = state.Projects.FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        var effective = registration is not null
            ? ResolveScopeSettings(ProjectScope(state.Root, registration), registration).Effective
            : ResolveScopeSettings(new(state.Root)).Effective;
        return SelectEffectiveAssignment(effective.AgentAssignments, role);
    }

    internal AgentRoleAssignment? ResolveEffectiveAgentAssignment(WorkspaceSettingsScope scope, AgentRole role)
    {
        var effective = ResolveScopeSettings(scope).Effective;
        return SelectEffectiveAssignment(effective.AgentAssignments, role);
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

    private WorkspaceScopeOverrides? FindLegacyGroupOverrides(IReadOnlyDictionary<string, WorkspaceScopeOverrides> values,
        WorkspaceSettingsScope scope)
    {
        if (scope.ProjectStateId is not null || scope.NamespacePath is null || scope.Server is not { } server
            || !Uri.TryCreate("https://" + server, UriKind.Absolute, out var endpoint) || endpoint.Host == server)
        {
            return null;
        }

        var instances = State.Manifest?.Projects.Where(project => project.Identity.Provider == scope.Provider
                && string.Equals(project.Identity.ApiBaseUri.Host, endpoint.Host, StringComparison.OrdinalIgnoreCase))
            .Select(project => RepositoryIdentity.ServerLabel(project.Identity.Provider, project.Identity.ApiBaseUri))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return instances is [var instance] && string.Equals(instance, server, StringComparison.OrdinalIgnoreCase)
            ? values.GetValueOrDefault(ScopeKey(scope with { Server = endpoint.Host, })) : null;
    }

    private int EffectiveInterval(ProjectRegistration project)
    {
        return ResolveScopeSettings(ProjectScope(_root, project), project).Effective.IssueSyncIntervalSeconds
            ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS;
    }

    private static WorkspaceSettingsScope ProjectScope(string? root, ProjectRegistration project)
    {
        var name = project.LastKnownFullName;
        var separator = name.LastIndexOf('/', StringComparison.Ordinal);
        var server = RepositoryIdentity.ServerLabel(project.Identity.Provider, project.Identity.ApiBaseUri);

        return new(root, project.Identity.Provider, server, separator > 0 ? name[..separator] : null, project.ProjectStateId,
            project.Identity);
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

        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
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
            var effective = ResolveScopeSettings(ProjectScope(root, project), project).Effective;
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