// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Collections.Specialized;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AgentRoleAssignmentViewModel : ObservableObject
{
    public const int MAX_CANDIDATES = 4;

    private readonly Action _onChanged;

    private IReadOnlyList<RuntimeSnapshot> _snapshots = [];

    private AgentRoleAssignment? _parentEffective;

    private bool _allowCreditsOverage;

    private bool _applying;

    public AgentRoleAssignmentViewModel(AgentRole role, Action onChanged)
    {
        Role = role;
        _onChanged = onChanged;
        Candidates.CollectionChanged += CandidatesCollectionChanged;
    }

    public AgentRole Role { get; }

    public ObservableCollection<AgentCandidateViewModel> Candidates { get; } = [];

    public ObservableCollection<AgentProfileChoice> ProfileOptions
    {
        get
        {
            return Candidates.FirstOrDefault()?.ProfileOptions ?? [];
        }
    }

    public ObservableCollection<AgentCandidateViewModel.AgentModelChoice> ModelOptions
    {
        get
        {
            return Candidates.FirstOrDefault()?.ModelOptions ?? [];
        }
    }

    public ObservableCollection<AgentCandidateViewModel.AgentEffortChoice> EffortOptions
    {
        get
        {
            return Candidates.FirstOrDefault()?.EffortOptions ?? [];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanAddCandidate))]
    [NotifyPropertyChangedFor(nameof(CanRemoveCandidate))]
    [NotifyPropertyChangedFor(nameof(CanReorderCandidates))]
    public partial bool IsInherited { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanAddCandidate))]
    [NotifyPropertyChangedFor(nameof(CanRemoveCandidate))]
    [NotifyPropertyChangedFor(nameof(CanReorderCandidates))]
    public partial bool CanInherit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyPropertyChangedFor(nameof(CanAddCandidate))]
    [NotifyPropertyChangedFor(nameof(CanRemoveCandidate))]
    [NotifyPropertyChangedFor(nameof(CanReorderCandidates))]
    public partial bool IsControlEnabled { get; set; }

    public bool CanEdit
    {
        get
        {
            return IsControlEnabled && (!IsInherited || !CanInherit);
        }
    }

    public bool CanAddCandidate
    {
        get
        {
            return CanEdit
                && Candidates.Count < MAX_CANDIDATES
                && _snapshots.Any(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected);
        }
    }

    public bool CanRemoveCandidate
    {
        get
        {
            return CanEdit && Candidates.Count > 1;
        }
    }

    public int SelectedProfileIndex
    {
        get
        {
            return Candidates.Count > 0 ? Candidates[0].SelectedProfileIndex : -1;
        }
    }

    public bool CanReorderCandidates
    {
        get
        {
            return CanEdit && Candidates.Count > 1;
        }
    }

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
            _allowCreditsOverage = allowCreditsOverage;
            CanInherit = canInherit;
            IsControlEnabled = isControlEnabled;
            IsInherited = canInherit && currentOverride is null;
            LoadCandidates(IsInherited ? parentEffective : currentOverride);
            UpdateUnavailableSelectionState();
            NotifyAllStateChanged();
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

        var selections = Candidates
            .Select(item => item.ToSelection())
            .Where(item => item is not null)
            .Cast<AgentModelSelection>()
            .ToArray();
        if (selections.Length == 0)
        {
            return null;
        }

        var primary = selections[0];
        var fallbacks = selections.Length > 1 ? selections[1..] : null;
        return new(Role, primary.ProfileId, primary.Runtime, primary.ModelId, primary.ReasoningEffort, fallbacks);
    }

    public AgentCandidateViewModel? AddFallbackCandidate()
    {
        if (!CanAddCandidate)
        {
            return null;
        }

        var registered = _snapshots
            .Where(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected)
            .ToArray();
        if (registered.Length == 0)
        {
            return null;
        }

        var usedProfileIds = new HashSet<Guid>();
        var usedRuntimes = new HashSet<RuntimeKind>();
        foreach (var existing in Candidates)
        {
            if (existing.ToSelection() is not { } itemSelection)
            {
                continue;
            }

            if (itemSelection.ProfileId is { } id)
            {
                usedProfileIds.Add(id);
            }
            else if (itemSelection.Runtime is { } runtime)
            {
                usedRuntimes.Add(runtime);
            }
        }

        bool IsUnused(RuntimeSnapshot item)
        {
            return item.ProfileId is { } id
                ? !usedProfileIds.Contains(id)
                : !usedRuntimes.Contains(item.Runtime);
        }

        var chosen = registered.FirstOrDefault(item => IsUnused(item) && !IsSnapshotExhausted(item))
            ?? registered.FirstOrDefault(IsUnused)
            ?? registered.FirstOrDefault(item => !IsSnapshotExhausted(item))
            ?? registered[0];

        var defaultModel = chosen.Models.FirstOrDefault(item => item.IsDefault)
            ?? (chosen.Models.Count > 0 ? chosen.Models[0] : null);
        var defaultEffort = defaultModel?.DefaultReasoningEffort
            ?? defaultModel?.ReasoningEfforts.FirstOrDefault(item => string.Equals(item, "medium", StringComparison.OrdinalIgnoreCase))
            ?? (defaultModel?.ReasoningEfforts is { Count: > 0, } efforts ? efforts[0] : null);

        var selection = new AgentModelSelection(chosen.ProfileId, chosen.Runtime, defaultModel?.Id, defaultEffort);
        var candidate = CreateCandidateViewModel();
        candidate.Load(
            _snapshots,
            selection,
            _allowCreditsOverage,
            CanEdit,
            canRemove: true,
            showSeparatorBefore: Candidates.Count > 0,
            canReorder: Candidates.Count > 0);
        Candidates.Add(candidate);
        UpdateCandidateContexts();
        UpdateUnavailableSelectionState();
        NotifyAllStateChanged();
        _onChanged();
        return candidate;
    }

    public bool RemoveCandidate(AgentCandidateViewModel candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!CanRemoveCandidate || !Candidates.Remove(candidate))
        {
            return false;
        }

        UpdateCandidateContexts();
        UpdateUnavailableSelectionState();
        NotifyAllStateChanged();
        _onChanged();
        return true;
    }

    public bool MoveCandidate(int fromIndex, int toIndex)
    {
        if (!CanReorderCandidates
            || fromIndex < 0
            || fromIndex >= Candidates.Count
            || toIndex < 0
            || toIndex >= Candidates.Count
            || fromIndex == toIndex)
        {
            return false;
        }

        Candidates.Move(fromIndex, toIndex);
        UpdateCandidateContexts();
        UpdateUnavailableSelectionState();
        NotifyAllStateChanged();
        _onChanged();
        return true;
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
                LoadCandidates(_parentEffective);
            }
            else
            {
                UpdateCandidateContexts();
            }

            UpdateUnavailableSelectionState();
            NotifyAllStateChanged();
        }
        finally
        {
            _applying = false;
        }

        _onChanged();
    }

    private void LoadCandidates(AgentRoleAssignment? assignment)
    {
        ClearCandidates();
        var selections = assignment?.ResolveCandidates() ?? [];
        if (selections.Count > 0)
        {
            for (var i = 0; i < Math.Min(selections.Count, MAX_CANDIDATES); i++)
            {
                var candidate = CreateCandidateViewModel();
                candidate.Load(
                    _snapshots,
                    selections[i],
                    _allowCreditsOverage,
                    CanEdit,
                    canRemove: CanEdit && selections.Count > 1,
                    showSeparatorBefore: i > 0,
                    canReorder: CanEdit && selections.Count > 1);
                Candidates.Add(candidate);
            }
        }
        else if (_snapshots.Any(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected))
        {
            var candidate = CreateCandidateViewModel();
            candidate.Load(
                _snapshots,
                null,
                _allowCreditsOverage,
                CanEdit,
                canRemove: false,
                showSeparatorBefore: false,
                canReorder: false);
            Candidates.Add(candidate);
        }

        UpdateCandidateContexts();
    }

    private AgentCandidateViewModel CreateCandidateViewModel()
    {
        return new(OnCandidateChanged);
    }

    private void ClearCandidates()
    {
        Candidates.Clear();
    }

    private void OnCandidateChanged()
    {
        if (_applying)
        {
            return;
        }

        UpdateUnavailableSelectionState();
        _onChanged();
    }

    private void CandidatesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CanAddCandidate));
        OnPropertyChanged(nameof(CanRemoveCandidate));
        OnPropertyChanged(nameof(CanReorderCandidates));
    }

    private void UpdateCandidateContexts()
    {
        var canEdit = CanEdit;
        var canRemove = canEdit && Candidates.Count > 1;
        var canReorder = canEdit && Candidates.Count > 1;
        for (var i = 0; i < Candidates.Count; i++)
        {
            Candidates[i].UpdateContext(canEdit, canRemove, i > 0, canReorder);
        }
    }

    private void UpdateUnavailableSelectionState()
    {
        HasUnavailableSelection = Candidates.Any(item => item.HasUnavailableSelection);
        UnavailableSelectionDiagnostic = Candidates.FirstOrDefault(item => item.HasUnavailableSelection)?.UnavailableSelectionDiagnostic;
    }

    private void NotifyAllStateChanged()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanAddCandidate));
        OnPropertyChanged(nameof(CanRemoveCandidate));
        OnPropertyChanged(nameof(CanReorderCandidates));
        OnPropertyChanged(nameof(ProfileOptions));
        OnPropertyChanged(nameof(ModelOptions));
        OnPropertyChanged(nameof(EffortOptions));
    }

    private bool IsSnapshotExhausted(RuntimeSnapshot snapshot)
    {
        return snapshot.Usage.OrdinaryUsageAllowed is false
            && !(_allowCreditsOverage && snapshot.Usage.Credits is { CanUseForOverage: true, });
    }
}