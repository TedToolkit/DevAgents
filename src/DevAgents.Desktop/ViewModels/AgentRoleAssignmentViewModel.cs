// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AgentRoleAssignmentViewModel : ObservableObject
{
    private readonly Action _onChanged;

    private IReadOnlyList<RuntimeSnapshot> _snapshots = [];

    private AgentRoleAssignment? _parentEffective;

    private bool _applying;

    public AgentRoleAssignmentViewModel(AgentRole role, Action onChanged)
    {
        Role = role;
        _onChanged = onChanged;
    }

    public AgentRole Role { get; }

    public ObservableCollection<AgentProfileChoice> ProfileOptions { get; } = [];

    public ObservableCollection<AgentModelChoice> ModelOptions { get; } = [];

    public ObservableCollection<AgentEffortChoice> EffortOptions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsInherited { get; set; } = true;

    [ObservableProperty]
    public partial bool CanInherit { get; set; }

    [ObservableProperty]
    public partial bool IsControlEnabled { get; set; }

    public bool CanEdit
    {
        get
        {
            return IsControlEnabled && (!IsInherited || !CanInherit);
        }
    }

    [ObservableProperty]
    public partial int SelectedProfileIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedModelIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedEffortIndex { get; set; }

    [ObservableProperty]
    public partial bool HasEffortOptions { get; set; }

    [ObservableProperty]
    public partial bool HasUnavailableSelection { get; set; }

    [ObservableProperty]
    public partial string? UnavailableSelectionDiagnostic { get; set; }

    public void Load(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        AgentRoleAssignment? currentOverride,
        AgentRoleAssignment? parentEffective,
        bool canInherit,
        bool isControlEnabled,
        bool allowCreditsOverage = false)
    {
        _applying = true;
        try
        {
            _snapshots = snapshots;
            _parentEffective = parentEffective;
            CanInherit = canInherit;
            IsControlEnabled = isControlEnabled;
            IsInherited = canInherit && currentOverride is null;
            RebuildProfiles(allowCreditsOverage);
            ApplyAssignment(IsInherited ? parentEffective : currentOverride);
            UpdateUnavailableSelectionState();
            OnPropertyChanged(nameof(CanEdit));
        }
        finally
        {
            _applying = false;
        }
    }

    public AgentRoleAssignment? ToOverride()
    {
        if (IsInherited && CanInherit)
        {
            return null;
        }

        var profile = SelectedOrDefault(ProfileOptions, SelectedProfileIndex);
        if (profile is null)
        {
            return null;
        }

        var model = SelectedOrDefault(ModelOptions, SelectedModelIndex)?.ModelId;
        var effort = HasEffortOptions ? SelectedOrDefault(EffortOptions, SelectedEffortIndex)?.Effort : null;

        return new(Role, profile.ProfileId, profile.Runtime, model, effort);
    }

    partial void OnIsInheritedChanged(bool value)
    {
        ApplySelectionChange(() =>
        {
            if (value)
            {
                ApplyAssignment(_parentEffective);
            }

            OnPropertyChanged(nameof(CanEdit));
        });
    }

    partial void OnSelectedProfileIndexChanged(int value)
    {
        ApplySelectionChange(() => RebuildModels(null, null));
    }

    partial void OnSelectedModelIndexChanged(int value)
    {
        ApplySelectionChange(() => RebuildEfforts(null));
    }

    partial void OnSelectedEffortIndexChanged(int value)
    {
        ApplySelectionChange(static () => { });
    }

    private void ApplySelectionChange(Action update)
    {
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            update();
            UpdateUnavailableSelectionState();
        }
        finally
        {
            _applying = false;
        }

        _onChanged();
    }

    private void RebuildProfiles(bool allowCreditsOverage)
    {
        ProfileOptions.Clear();
        foreach (var snapshot in _snapshots.Where(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected))
        {
            var label = string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? RuntimeUsagePresenter.FormatRuntimeName(snapshot.Runtime)
                : $"{RuntimeUsagePresenter.FormatRuntimeName(snapshot.Runtime)} · {snapshot.AccountName}";
            var isExhausted = snapshot.Usage.OrdinaryUsageAllowed is false
                && !(allowCreditsOverage && snapshot.Usage.Credits is { CanUseForOverage: true, });
            ProfileOptions.Add(new(snapshot.ProfileId, snapshot.Runtime, label, isExhausted));
        }
    }

    private void ApplyAssignment(AgentRoleAssignment? assignment)
    {
        var profileIndex = -1;
        if (assignment is not null)
        {
            profileIndex = FindIndex(ProfileOptions, item =>
                (assignment.ProfileId is not null && item.ProfileId == assignment.ProfileId)
                || (assignment.ProfileId is null && assignment.Runtime is not null && item.Runtime == assignment.Runtime));

            if (profileIndex < 0 && (assignment.ProfileId is not null || assignment.Runtime is not null))
            {
                var runtimeName = assignment.Runtime is { } runtime
                    ? RuntimeUsagePresenter.FormatRuntimeName(runtime)
                    : Localization.Common.Unavailable;
                ProfileOptions.Add(new(
                    assignment.ProfileId,
                    assignment.Runtime ?? RuntimeKind.Codex,
                    Localization.Agents.OptionUnavailable(runtimeName),
                    IsExhausted: false,
                    IsUnavailable: true));
                profileIndex = ProfileOptions.Count - 1;
            }
        }

        if (profileIndex < 0 && ProfileOptions.Count > 0)
        {
            var healthy = FindIndex(ProfileOptions, item => !item.IsExhausted);
            profileIndex = healthy >= 0 ? healthy : 0;
        }

        SelectedProfileIndex = profileIndex;
        RebuildModels(assignment?.ModelId, assignment?.ReasoningEffort);
    }

    private void RebuildModels(string? desiredModelId, string? desiredEffort)
    {
        ModelOptions.Clear();
        var profile = SelectedOrDefault(ProfileOptions, SelectedProfileIndex);
        var snapshot = profile?.IsUnavailable is true ? null : ResolveSnapshotForChoice(profile);
        if (snapshot is not null)
        {
            foreach (var model in snapshot.Models)
            {
                ModelOptions.Add(new(model.Id, model.DisplayName));
            }
        }

        var modelIndex = -1;
        if (!string.IsNullOrWhiteSpace(desiredModelId))
        {
            modelIndex = FindIndex(ModelOptions, item => string.Equals(item.ModelId, desiredModelId, StringComparison.Ordinal));
            if (modelIndex < 0)
            {
                ModelOptions.Add(new(desiredModelId, Localization.Agents.OptionUnavailable(desiredModelId), IsUnavailable: true));
                modelIndex = ModelOptions.Count - 1;
            }
        }

        if (modelIndex < 0 && snapshot is not null && ModelOptions.Count > 0)
        {
            var defaultModel = snapshot.Models.FirstOrDefault(item => item.IsDefault)?.Id;
            if (defaultModel is not null)
            {
                modelIndex = FindIndex(ModelOptions, item => string.Equals(item.ModelId, defaultModel, StringComparison.Ordinal));
            }

            if (modelIndex < 0)
            {
                modelIndex = 0;
            }
        }

        SelectedModelIndex = modelIndex;
        RebuildEfforts(desiredEffort);
    }

    private void RebuildEfforts(string? desiredEffort)
    {
        EffortOptions.Clear();
        var profile = SelectedOrDefault(ProfileOptions, SelectedProfileIndex);
        var snapshot = profile?.IsUnavailable is true ? null : ResolveSnapshotForChoice(profile);
        var modelChoice = SelectedOrDefault(ModelOptions, SelectedModelIndex);
        var model = modelChoice?.IsUnavailable is true ? null : ResolveModelForSnapshot(snapshot, modelChoice?.ModelId);

        if (model is { ReasoningEfforts.Count: > 0, })
        {
            foreach (var effort in model.ReasoningEfforts)
            {
                EffortOptions.Add(new(effort, effort));
            }
        }

        var effortIndex = -1;
        if (!string.IsNullOrWhiteSpace(desiredEffort))
        {
            effortIndex = FindIndex(EffortOptions, item => string.Equals(item.Effort, desiredEffort, StringComparison.Ordinal));
            if (effortIndex < 0)
            {
                EffortOptions.Add(new(desiredEffort, Localization.Agents.OptionUnavailable(desiredEffort), IsUnavailable: true));
                effortIndex = EffortOptions.Count - 1;
            }
        }

        if (EffortOptions.Count > 0)
        {
            HasEffortOptions = true;
            if (effortIndex < 0)
            {
                effortIndex = FindIndex(EffortOptions, item => string.Equals(item.Effort, "medium", StringComparison.OrdinalIgnoreCase));
            }

            if (effortIndex < 0)
            {
                effortIndex = 0;
            }

            SelectedEffortIndex = effortIndex;
        }
        else
        {
            HasEffortOptions = false;
            SelectedEffortIndex = -1;
        }
    }

    private void UpdateUnavailableSelectionState()
    {
        var profileUnavailable = SelectedOrDefault(ProfileOptions, SelectedProfileIndex)?.IsUnavailable is true;
        var modelUnavailable = SelectedOrDefault(ModelOptions, SelectedModelIndex)?.IsUnavailable is true;
        var effortUnavailable = HasEffortOptions && SelectedOrDefault(EffortOptions, SelectedEffortIndex)?.IsUnavailable is true;
        HasUnavailableSelection = profileUnavailable || modelUnavailable || effortUnavailable;
        UnavailableSelectionDiagnostic = HasUnavailableSelection
            ? Localization.Agents.UnavailableSelectionWarning
            : null;
    }

    private static T? SelectedOrDefault<T>(ObservableCollection<T> options, int index)
    {
        return index >= 0 && index < options.Count ? options[index] : default;
    }

    private static int FindIndex<T>(ObservableCollection<T> options, Func<T, bool> predicate)
    {
        for (var i = 0; i < options.Count; i++)
        {
            if (predicate(options[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private RuntimeSnapshot? ResolveSnapshotForChoice(AgentProfileChoice? profile)
    {
        if (profile is null)
        {
            return null;
        }

        if (profile.ProfileId is { } id)
        {
            return _snapshots.FirstOrDefault(item => item.ProfileId == id);
        }

        return _snapshots.FirstOrDefault(item => item.Runtime == profile.Runtime);
    }

    private static RuntimeModel? ResolveModelForSnapshot(RuntimeSnapshot? snapshot, string? modelId)
    {
        if (snapshot is null)
        {
            return null;
        }

        return modelId is not null
            ? snapshot.Models.FirstOrDefault(item => item.Id == modelId)
            : snapshot.Models.FirstOrDefault(item => item.IsDefault);
    }

    internal sealed record AgentModelChoice(string? ModelId, string Label, bool IsUnavailable = false)
    {
        public override string ToString()
        {
            return Label;
        }
    }

    internal sealed record AgentEffortChoice(string? Effort, string Label, bool IsUnavailable = false)
    {
        public override string ToString()
        {
            return Label;
        }
    }
}