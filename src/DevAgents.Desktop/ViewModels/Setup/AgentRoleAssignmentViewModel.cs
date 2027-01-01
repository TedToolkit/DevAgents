// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AgentRoleAssignmentViewModel : ObservableObject
{
    private readonly Action _onChanged;

    private IReadOnlyList<RuntimeSnapshot> _snapshots = [];

    private AgentRoleAssignment? _parentEffective;

    private IRuntimeService? _runtime;

    private List<AgentModelSelection> _selections = [];

    private bool _allowCreditsOverage;

    private bool _applying;

    public AgentRoleAssignmentViewModel(AgentRole role, Action onChanged)
    {
        Role = role;
        _onChanged = onChanged;
    }

    public AgentRole Role { get; }

    public AgentRoleAssignment? OverrideForSave { get; private set; }

    public AgentModelSelection? ExpectedCandidate { get; private set; }

    [ObservableProperty]
    public partial List<AgentCandidateViewModel> Providers { get; set; } = [];

    [ObservableProperty]
    public partial bool HasMultipleModels { get; set; }

    [ObservableProperty]
    public partial bool NeedsModel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsInherited { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool CanInherit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsControlEnabled { get; set; }

    public bool CanEdit
    {
        get
        {
            return IsControlEnabled && (!IsInherited || !CanInherit);
        }
    }

    public void Load(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        AgentRoleAssignment? currentOverride,
        AgentRoleAssignment? parentEffective,
        bool canInherit,
        bool isControlEnabled,
        bool allowCreditsOverage = false,
        IRuntimeService? runtime = null)
    {
        _applying = true;
        try
        {
            // Saving one role also serializes its siblings. Preserve their settings until explicitly edited.
            OverrideForSave = currentOverride;
            _runtime = runtime;
            _snapshots = snapshots;
            _parentEffective = parentEffective;
            _allowCreditsOverage = allowCreditsOverage;
            CanInherit = canInherit;
            IsControlEnabled = isControlEnabled;
            IsInherited = canInherit && currentOverride is null;
            LoadProviders(IsInherited ? parentEffective : currentOverride);
        }
        finally
        {
            _applying = false;
        }
    }

    public AgentRoleAssignment? ToOverride()
    {
        if ((CanInherit && IsInherited) || _selections.Count == 0)
        {
            return null;
        }

        var primary = _selections[0];
        var fallbacks = _selections.Count > 1 ? _selections.Skip(1).ToArray() : null;
        return new(Role, primary.ProfileId, primary.Runtime, primary.ModelId, primary.ReasoningEffort, fallbacks);
    }

    public void MoveProvider(AgentCandidateViewModel provider, int target)
    {
        var index = Providers.IndexOf(provider);
        if (!CanEdit || index < 0 || index == target || target < 0 || target >= Providers.Count
            || provider.SelectedModel is null || Providers[target].SelectedModel is null)
        {
            return;
        }

        var ordered = Providers.ToList();
        ordered.RemoveAt(index);
        ordered.Insert(target, provider);
        _selections = _selections.OrderBy(item => ordered.FindIndex(row => (row.Runtime, row.Pool) == SlotOf(item))).ToList();
        Providers = ordered;
        RefreshState();
        SaveOverride();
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
                LoadProviders(_parentEffective);
            }
            else
            {
                RefreshState();
            }
        }
        finally
        {
            _applying = false;
        }

        if (value || !NeedsModel)
        {
            SaveOverride();
        }
    }

    private void SaveOverride()
    {
        OverrideForSave = ToOverride();
        _onChanged();
    }

    private (RuntimeKind Runtime, RuntimeQuotaPool Pool)? SlotOf(AgentModelSelection selection)
    {
        var profile = selection.ProfileId is { } id
            ? _snapshots.FirstOrDefault(item => item.ProfileId == id)
            : _snapshots.FirstOrDefault(item => item.Runtime == selection.Runtime);
        if ((profile?.Runtime ?? selection.Runtime) is not { } runtime)
        {
            return null;
        }

        var model = selection.ModelId ?? profile?.Models.FirstOrDefault(item => item.IsDefault)?.Id;
        return (runtime, RuntimeUsage.PoolForModel(runtime, model));
    }

    private static IEnumerable<(RuntimeKind Runtime, RuntimeQuotaPool Pool)> AvailableSlots(RuntimeSnapshot profile)
    {
        yield return (profile.Runtime, RuntimeUsage.PoolForModel(profile.Runtime, null));
        if (profile.Runtime is not (RuntimeKind.Gemini or RuntimeKind.Antigravity)
            || (!profile.Models.Any(model => RuntimeUsage.PoolForModel(profile.Runtime, model.Id) == RuntimeQuotaPool.ClaudeAndGpt)
                && !profile.Usage.Windows.Any(window => RuntimeUsage.PoolForBucket(window.Bucket) == RuntimeQuotaPool.ClaudeAndGpt)))
        {
            yield break;
        }

        yield return (profile.Runtime, RuntimeQuotaPool.ClaudeAndGpt);
    }

    private void LoadProviders(AgentRoleAssignment? assignment)
    {
        _selections = assignment?.ResolveCandidates().ToList() ?? [];
        var profiles = _snapshots.Where(item => item.IsRegistered || item.Connection == RuntimeConnection.Connected).ToList();
        if (_selections.Count == 0)
        {
            var initial = profiles.Where(item => item.Models.Any(model => !string.IsNullOrWhiteSpace(model.Id)))
                .OrderBy(item => item.EffectiveCapabilities.SupportsQuotaTelemetry && item.Usage.OrdinaryUsageAllowed is false
                    && !(_allowCreditsOverage && item.Usage.Credits is { CanUseForOverage: true, }))
                .FirstOrDefault();
            if (initial is not null)
            {
                _selections.Add(new(initial.ProfileId, initial.Runtime));
            }
        }

        var providers = _selections.Select(SlotOf).Where(item => item.HasValue).Select(item => item.GetValueOrDefault())
            .Concat(profiles.SelectMany(AvailableSlots)).Distinct().ToArray();
        var rows = new List<AgentCandidateViewModel>();
        foreach (var provider in providers)
        {
            var index = _selections.FindIndex(item => SlotOf(item) == provider);
            var selection = index < 0 ? null : _selections[index];
            var row = new AgentCandidateViewModel(provider.Runtime, provider.Pool,
                profiles.Where(item => item.Runtime == provider.Runtime).ToList(), selection, _allowCreditsOverage, OnProviderChanged);
            rows.Add(row);
            if (index >= 0 && string.IsNullOrWhiteSpace(selection?.ModelId) && row.ToSelection() is { } resolved)
            {
                _selections[index] = resolved;
            }
        }

        _selections.RemoveAll(item => string.IsNullOrWhiteSpace(item.ModelId));
        Providers = rows;
        RefreshState();
    }

    private void OnProviderChanged(AgentCandidateViewModel row)
    {
        if (_applying || !CanEdit || !Providers.Contains(row))
        {
            return;
        }

        // A sibling quota pool can use the same account and have its own position in the chain.
        var index = _selections.FindIndex(item => SlotOf(item) == (row.Runtime, row.Pool));
        _selections.RemoveAll(item => SlotOf(item) == (row.Runtime, row.Pool));
        if (row.ToSelection() is { } choice)
        {
            _selections.Insert(index < 0 ? _selections.Count : index, choice);
        }

        var ordered = Providers.OrderBy(item => item.SelectedModel is null).ToList();
        if (!ordered.SequenceEqual(Providers))
        {
            Providers = ordered;
        }

        RefreshState();
        SaveOverride();
    }

    private void RefreshState()
    {
        var count = Providers.Count(item => item.SelectedModel is not null);
        NeedsModel = count == 0;
        HasMultipleModels = count > 1;
        for (var i = 0; i < Providers.Count; i++)
        {
            var row = Providers[i];
            row.NextChoice = null;
            row.ShowSeparator = i > 0 && i < count;
            row.CanEdit = CanEdit;
            row.CanClear = CanEdit && HasMultipleModels && row.SelectedModel is not null;
        }

        ExpectedCandidate = _selections.FirstOrDefault();
        var assignment = IsInherited ? _parentEffective : ToOverride();
        if (assignment is null || _runtime?.PreviewAssignment(assignment) is not { Selection.Runtime: { } provider, } preview
            || Providers.Find(item => (item.Runtime, item.Pool) == SlotOf(preview.Selection)) is not { } selected)
        {
            return;
        }

        ExpectedCandidate = preview.Selection;
        var label = RuntimeUsagePresenter.FormatRuntimeName(provider);
        var detail = preview.UsesCredits ? $" · {Localization.Agents.UsingCredits}" : "";
        if (preview.PriorityWindow is { UsedPercent: { } used, } window)
        {
            var left = Localization.Agents.PercentLeft((100 - used).ToString("0", CultureInfo.CurrentCulture));
            var reset = RuntimeUsagePresenter.FormatResetDuration(window.ResetsAt, DateTimeOffset.UtcNow);
            detail = $" · {left} · {reset}";
        }

        selected.NextChoice = $"{Localization.Agents.NextChoice} · {label} · {preview.Selection.ModelId}{detail}";
    }
}