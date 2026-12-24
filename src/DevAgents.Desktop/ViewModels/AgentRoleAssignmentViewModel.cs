// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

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

    public void Load(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        AgentRoleAssignment? currentOverride,
        AgentRoleAssignment? parentEffective,
        bool canInherit,
        bool isControlEnabled)
    {
        _applying = true;
        try
        {
            _snapshots = snapshots;
            _parentEffective = parentEffective;
            CanInherit = canInherit;
            IsControlEnabled = isControlEnabled;
            IsInherited = canInherit && currentOverride is null;
            RebuildProfiles();
            ApplyAssignment(IsInherited ? parentEffective : currentOverride);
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

        var profile = SelectedProfileIndex >= 0 && SelectedProfileIndex < ProfileOptions.Count
            ? ProfileOptions[SelectedProfileIndex]
            : null;
        if (profile is null || (profile.ProfileId is null && profile.Runtime is null))
        {
            return null;
        }

        var model = SelectedModelIndex >= 0 && SelectedModelIndex < ModelOptions.Count
            ? ModelOptions[SelectedModelIndex].ModelId
            : null;
        var effort = HasEffortOptions && SelectedEffortIndex >= 0 && SelectedEffortIndex < EffortOptions.Count
            ? EffortOptions[SelectedEffortIndex].Effort
            : null;

        return new(Role, profile.ProfileId, profile.Runtime, model, effort);
    }

    partial void OnIsInheritedChanged(bool value)
    {
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            if (value)
            {
                ApplyAssignment(_parentEffective);
            }

            OnPropertyChanged(nameof(CanEdit));
        }
        finally
        {
            _applying = false;
        }

        _onChanged();
    }

    partial void OnSelectedProfileIndexChanged(int value)
    {
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            RebuildModels(null, null);
        }
        finally
        {
            _applying = false;
        }

        _onChanged();
    }

    partial void OnSelectedModelIndexChanged(int value)
    {
        if (_applying)
        {
            return;
        }

        _applying = true;
        try
        {
            RebuildEfforts(null);
        }
        finally
        {
            _applying = false;
        }

        _onChanged();
    }

    partial void OnSelectedEffortIndexChanged(int value)
    {
        if (_applying)
        {
            return;
        }

        _onChanged();
    }

    private void RebuildProfiles()
    {
        ProfileOptions.Clear();
        ProfileOptions.Add(new(null, null, Localization.ProjectSettings.UseGlobalRuntimeDefault));
        foreach (var snapshot in _snapshots.Where(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected))
        {
            var label = string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? snapshot.Runtime.ToString()
                : $"{snapshot.Runtime} · {snapshot.AccountName}";
            ProfileOptions.Add(new(snapshot.ProfileId, snapshot.Runtime, label));
        }
    }

    private void ApplyAssignment(AgentRoleAssignment? assignment)
    {
        var profileIndex = 0;
        if (assignment is not null)
        {
            for (var i = 1; i < ProfileOptions.Count; i++)
            {
                var item = ProfileOptions[i];
                if ((assignment.ProfileId is not null && item.ProfileId == assignment.ProfileId)
                    || (assignment.ProfileId is null && assignment.Runtime is not null && item.Runtime == assignment.Runtime))
                {
                    profileIndex = i;
                    break;
                }
            }
        }

        SelectedProfileIndex = profileIndex;
        RebuildModels(assignment?.ModelId, assignment?.ReasoningEffort);
    }

    private void RebuildModels(string? desiredModelId, string? desiredEffort)
    {
        ModelOptions.Clear();
        ModelOptions.Add(new(null, Localization.ProjectSettings.RuntimeDefaultModel));
        var profile = SelectedProfileIndex >= 0 && SelectedProfileIndex < ProfileOptions.Count
            ? ProfileOptions[SelectedProfileIndex]
            : null;
        var snapshot = ResolveSnapshotForChoice(profile);
        if (snapshot is not null)
        {
            foreach (var model in snapshot.Models)
            {
                ModelOptions.Add(new(model.Id, model.DisplayName));
            }
        }

        var modelIndex = 0;
        if (!string.IsNullOrWhiteSpace(desiredModelId))
        {
            for (var i = 1; i < ModelOptions.Count; i++)
            {
                if (string.Equals(ModelOptions[i].ModelId, desiredModelId, StringComparison.Ordinal))
                {
                    modelIndex = i;
                    break;
                }
            }
        }

        SelectedModelIndex = modelIndex;
        RebuildEfforts(desiredEffort);
    }

    private void RebuildEfforts(string? desiredEffort)
    {
        EffortOptions.Clear();
        var profile = SelectedProfileIndex >= 0 && SelectedProfileIndex < ProfileOptions.Count
            ? ProfileOptions[SelectedProfileIndex]
            : null;
        var snapshot = ResolveSnapshotForChoice(profile);
        var modelId = SelectedModelIndex > 0 && SelectedModelIndex < ModelOptions.Count
            ? ModelOptions[SelectedModelIndex].ModelId
            : null;
        var model = ResolveModelForSnapshot(snapshot, modelId);

        if (model is { ReasoningEfforts.Count: > 0, })
        {
            EffortOptions.Add(new(null, Localization.ProjectSettings.RuntimeDefaultModel));
            foreach (var effort in model.ReasoningEfforts)
            {
                EffortOptions.Add(new(effort, effort));
            }

            HasEffortOptions = true;
            var effortIndex = 0;
            if (!string.IsNullOrWhiteSpace(desiredEffort))
            {
                for (var i = 1; i < EffortOptions.Count; i++)
                {
                    if (string.Equals(EffortOptions[i].Effort, desiredEffort, StringComparison.Ordinal))
                    {
                        effortIndex = i;
                        break;
                    }
                }
            }

            SelectedEffortIndex = effortIndex;
        }
        else
        {
            HasEffortOptions = false;
            SelectedEffortIndex = -1;
        }
    }

    private RuntimeSnapshot? ResolveSnapshotForChoice(AgentProfileChoice? profile)
    {
        if (profile?.ProfileId is { } id)
        {
            return _snapshots.FirstOrDefault(item => item.ProfileId == id);
        }

        return profile?.Runtime is { } runtime
            ? _snapshots.FirstOrDefault(item => item.Runtime == runtime)
            : null;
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

    internal sealed record AgentProfileChoice(Guid? ProfileId, RuntimeKind? Runtime, string Label)
    {
        public override string ToString()
        {
            return Label;
        }
    }

    internal sealed record AgentModelChoice(string? ModelId, string Label)
    {
        public override string ToString()
        {
            return Label;
        }
    }

    internal sealed record AgentEffortChoice(string? Effort, string Label)
    {
        public override string ToString()
        {
            return Label;
        }
    }
}