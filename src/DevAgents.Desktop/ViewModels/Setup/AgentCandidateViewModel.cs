// -----------------------------------------------------------------------
// <copyright file="AgentCandidateViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AgentCandidateViewModel : ObservableObject
{
    private readonly Action _onChanged;

    private IReadOnlyList<RuntimeSnapshot> _snapshots = [];

    private bool _applying;

    private bool _canReorder;

    public AgentCandidateViewModel(Action onChanged)
    {
        _onChanged = onChanged;
    }

    public ObservableCollection<AgentProfileChoice> ProfileOptions { get; } = [];

    public ObservableCollection<AgentModelChoice> ModelOptions { get; } = [];

    public ObservableCollection<AgentEffortChoice> EffortOptions { get; } = [];

    [ObservableProperty]
    public partial int SelectedProfileIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedModelIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedEffortIndex { get; set; }

    [ObservableProperty]
    public partial bool HasEffortOptions { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExhaustedBadgeOnly))]
    public partial bool HasUnavailableSelection { get; set; }

    [ObservableProperty]
    public partial string? UnavailableSelectionDiagnostic { get; set; }

    [ObservableProperty]
    public partial RuntimeKind Runtime { get; set; }

    [ObservableProperty]
    public partial string ShortModelLabel { get; set; } = "";

    [ObservableProperty]
    public partial string ProfileDisplayLabel { get; set; } = "";

    [ObservableProperty]
    public partial string FullModelLabel { get; set; } = "";

    [ObservableProperty]
    public partial string? EffortDisplayLabel { get; set; }

    [ObservableProperty]
    public partial bool HasEffortDisplay { get; set; }

    [ObservableProperty]
    public partial string? StatusWarningText { get; set; }

    [ObservableProperty]
    public partial bool HasStatusWarning { get; set; }

    [ObservableProperty]
    public partial string InteractionHintText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowExhaustedBadgeOnly))]
    public partial bool IsExhausted { get; set; }

    public bool ShowExhaustedBadgeOnly
    {
        get
        {
            return IsExhausted && !HasUnavailableSelection;
        }
    }

    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    public partial bool CanRemove { get; set; }

    [ObservableProperty]
    public partial bool ShowSeparatorBefore { get; set; }

    public void Load(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        AgentModelSelection? selection,
        bool allowCreditsOverage,
        bool canEdit,
        bool canRemove,
        bool showSeparatorBefore,
        bool canReorder)
    {
        _applying = true;
        try
        {
            _snapshots = snapshots;
            CanEdit = canEdit;
            CanRemove = canRemove;
            ShowSeparatorBefore = showSeparatorBefore;
            _canReorder = canReorder;
            RebuildProfiles(allowCreditsOverage);
            ApplySelection(selection);
            UpdatePresentationState();
        }
        finally
        {
            _applying = false;
        }
    }

    public void UpdateContext(bool canEdit, bool canRemove, bool showSeparatorBefore, bool canReorder)
    {
        CanEdit = canEdit;
        CanRemove = canRemove;
        ShowSeparatorBefore = showSeparatorBefore;
        _canReorder = canReorder;
        InteractionHintText = ResolveInteractionHint();
    }

    public AgentModelSelection? ToSelection()
    {
        var profile = SelectedOrDefault(ProfileOptions, SelectedProfileIndex);
        if (profile is null)
        {
            return null;
        }

        var model = SelectedOrDefault(ModelOptions, SelectedModelIndex)?.ModelId;
        var effort = HasEffortOptions ? SelectedOrDefault(EffortOptions, SelectedEffortIndex)?.Effort : null;
        return new(profile.ProfileId, profile.Runtime, model, effort);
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
            UpdatePresentationState();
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
            var baseLabel = string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? RuntimeUsagePresenter.FormatRuntimeName(snapshot.Runtime)
                : $"{RuntimeUsagePresenter.FormatRuntimeName(snapshot.Runtime)} · {snapshot.AccountName}";
            var label = snapshot.BillingMode == RuntimeBillingMode.UserManaged
                ? $"{baseLabel} ({Localization.Agents.UserManagedBadge})"
                : baseLabel;
            var isExhausted = snapshot.EffectiveCapabilities.SupportsQuotaTelemetry
                && snapshot.Usage.OrdinaryUsageAllowed is false
                && !(allowCreditsOverage && snapshot.Usage.Credits is { CanUseForOverage: true, });
            ProfileOptions.Add(new(snapshot.ProfileId, snapshot.Runtime, label, isExhausted));
        }
    }

    private void ApplySelection(AgentModelSelection? selection)
    {
        var profileIndex = -1;
        if (selection is not null)
        {
            profileIndex = FindIndex(ProfileOptions, item =>
                (selection.ProfileId is not null && item.ProfileId == selection.ProfileId)
                || (selection.ProfileId is null && selection.Runtime is not null && item.Runtime == selection.Runtime));

            if (profileIndex < 0 && (selection.ProfileId is not null || selection.Runtime is not null))
            {
                var runtimeName = selection.Runtime is { } runtime
                    ? RuntimeUsagePresenter.FormatRuntimeName(runtime)
                    : Localization.Common.Unavailable;
                ProfileOptions.Add(new(
                    selection.ProfileId,
                    selection.Runtime ?? RuntimeKind.Codex,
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
        RebuildModels(selection?.ModelId, selection?.ReasoningEffort);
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

    private void UpdatePresentationState()
    {
        var profile = SelectedOrDefault(ProfileOptions, SelectedProfileIndex);
        var modelChoice = SelectedOrDefault(ModelOptions, SelectedModelIndex);
        var effortChoice = HasEffortOptions ? SelectedOrDefault(EffortOptions, SelectedEffortIndex) : null;

        Runtime = profile?.Runtime ?? RuntimeKind.Codex;
        IsExhausted = profile?.IsExhausted is true;

        var runtimeName = RuntimeUsagePresenter.FormatRuntimeName(Runtime);
        ProfileDisplayLabel = profile?.Label ?? runtimeName;
        FullModelLabel = modelChoice?.Label ?? (profile is not null ? runtimeName : Localization.Agents.RuntimeDefault);

        var shortName = modelChoice is not null
            ? AgentModelShortNameFormatter.Format(modelChoice.ModelId, modelChoice.Label, modelChoice.IsUnavailable)
            : "";
        ShortModelLabel = string.IsNullOrWhiteSpace(shortName) ? runtimeName : shortName;

        EffortDisplayLabel = effortChoice?.Label;
        HasEffortDisplay = !string.IsNullOrWhiteSpace(EffortDisplayLabel);

        var profileUnavailable = profile?.IsUnavailable is true;
        var modelUnavailable = modelChoice?.IsUnavailable is true;
        var effortUnavailable = effortChoice?.IsUnavailable is true;
        HasUnavailableSelection = profileUnavailable || modelUnavailable || effortUnavailable;
        UnavailableSelectionDiagnostic = HasUnavailableSelection
            ? Localization.Agents.UnavailableSelectionWarning
            : null;

        if (IsExhausted)
        {
            StatusWarningText = Localization.Tasks.AgentQuotaExhausted;
        }
        else if (HasUnavailableSelection)
        {
            StatusWarningText = Localization.Agents.UnavailableSelectionWarning;
        }
        else
        {
            StatusWarningText = null;
        }

        HasStatusWarning = !string.IsNullOrWhiteSpace(StatusWarningText);
        InteractionHintText = ResolveInteractionHint();
    }

    private string ResolveInteractionHint()
    {
        if (!CanEdit)
        {
            return Localization.ProjectSettings.AgentCandidateInheritedHint;
        }

        return _canReorder
            ? Localization.ProjectSettings.AgentCandidateClickDragHint
            : Localization.ProjectSettings.AgentCandidateClickHint;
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