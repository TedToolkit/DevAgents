// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ProviderPriority.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private IReadOnlyList<AgentRoleAssignment> _applicationAssignments = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTemporaryPriority))]
    public partial string? TemporaryPriorityText { get; set; }

    public bool HasTemporaryPriority
    {
        get
        {
            return TemporaryPriorityText is not null;
        }
    }

    public Task TogglePreferredProviderAsync(RuntimeKind provider)
    {
        return UpdatePreferenceAsync(current => current with
        {
            Priority = current.Priority?.PreferredProvider == provider ? null : new ProviderPriority(provider),
        });
    }

    [RelayCommand]
    private Task PreferUntilResetAsync(PreferredUsageWindow window)
    {
        return ChangePriorityAsync(priority => priority with { Temporary = window, });
    }

    [RelayCommand]
    private Task CancelTemporaryPriorityAsync()
    {
        return ChangePriorityAsync(priority => priority with { Temporary = null, });
    }

    private Task ChangePriorityAsync(Func<ProviderPriority, ProviderPriority> update)
    {
        return UpdatePreferenceAsync(current => current with { Priority = update(current.Priority ?? new()), });
    }

    internal void RefreshUsagePresentation(RuntimeSettingsState state)
    {
        var pin = state.Preference.Priority?.Temporary;
        string? summary = null;
        if (pin is not null)
        {
            var profile = state.AllRuntimes.FirstOrDefault(item => item.ProfileId == pin.ProfileId);
            var provider = profile is null ? pin.Bucket : RuntimeUsagePresenter.FormatRuntimeName(profile.Runtime);
            var name = profile?.AccountName ?? provider;
            summary = $"{name} · {pin.Name} · {pin.ExpiresAt.ToLocalTime():g}\n{AffectedRoles(pin)}";
        }

        TemporaryPriorityText = summary;
        var sections = RuntimeUsagePresenter.BuildPopupSections(
            state.AllRuntimes, DateTimeOffset.UtcNow, state.Preference.AllowCreditsOverage, state.Preference);
        if (sections.Count != UsagePopupSections.Count || sections.Where((item, i) => !item.HasSameContent(UsagePopupSections[i])).Any())
        {
            UsagePopupSections = sections;
        }
    }

    internal string GetUsagePreferenceTip(PreferredUsageWindow window)
    {
        return $"{Localization.Agents.PreferUntilReset} · {window.ExpiresAt.ToLocalTime():g}\n{AffectedRoles(window)}";
    }

    private string AffectedRoles(PreferredUsageWindow window)
    {
        var assignments = Browser.IsAtRoot || !Browser.ScopeSettings.IsScopeSettingsReady
            ? _applicationAssignments
            : Browser.ScopeSettings.EffectiveOverrides.AgentAssignments ?? [];
        var roles = assignments
            .Where(item => _runtime.PreviewAssignment(item, window)?.IsTemporary == true)
            .Select(item => item.Role switch
            {
                AgentRole.Chat => Localization.ProjectSettings.ChatAgentRole,
                AgentRole.Prepare => Localization.ProjectSettings.PrepareAgentRole,
                AgentRole.Developer => Localization.ProjectSettings.DeveloperAgentRole,
                AgentRole.Validation => Localization.ProjectSettings.ValidationAgentRole,
                AgentRole.Reviewer => Localization.ProjectSettings.ReviewerAgentRole,
                _ => item.Role.ToString(),
            }).ToArray();
        return roles.Length == 0 ? Localization.Agents.NoMatchingRoles : string.Join(", ", roles);
    }
}