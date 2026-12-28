// -----------------------------------------------------------------------
// <copyright file="AgentCandidateViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class AgentCandidateViewModel : ObservableObject
{
    private readonly Action<AgentCandidateViewModel> _onChanged;

    private string _summary = "";

    private AgentModelChoice? _selectedModel;

    private AgentEffortChoice? _selectedEffort;

    public AgentCandidateViewModel(
        RuntimeKind runtime,
        RuntimeQuotaPool pool,
        IReadOnlyList<RuntimeSnapshot> profiles,
        AgentModelSelection? selection,
        bool allowCreditsOverage,
        Action<AgentCandidateViewModel> onChanged)
    {
        Runtime = runtime;
        Pool = pool;
        IconRuntime = RuntimeUsagePresenter.PoolIcon(runtime, pool);
        _onChanged = onChanged;
        ProviderName = RuntimeUsagePresenter.FormatPoolName(runtime, pool);

        var choices = new List<AgentModelChoice>();
        AgentProfileChoice? selectedProfile = null;
        foreach (var snapshot in profiles)
        {
            var baseLabel = string.IsNullOrWhiteSpace(snapshot.AccountName)
                ? ProviderName
                : $"{ProviderName} · {snapshot.AccountName}";
            var label = snapshot.BillingMode == RuntimeBillingMode.UserManaged
                ? $"{baseLabel} ({Localization.Agents.UserManagedBadge})"
                : baseLabel;
            var exhausted = snapshot.EffectiveCapabilities.SupportsQuotaTelemetry
                && snapshot.Usage.AllowsPool(pool) is false
                && !(allowCreditsOverage && snapshot.Usage.Credits is { CanUseForOverage: true, });
            var profile = new AgentProfileChoice(snapshot.ProfileId, runtime, label, exhausted);
            if (selection is not null && (selection.ProfileId is null || selection.ProfileId == snapshot.ProfileId))
            {
                selectedProfile ??= profile;
            }

            foreach (var model in snapshot.Models.Where(item => !string.IsNullOrWhiteSpace(item.Id)
                && RuntimeUsage.PoolForModel(runtime, item.Id) == pool))
            {
                choices.Add(new(profile, model.Id, model.DisplayName, model, profiles.Count > 1));
            }
        }

        if (!string.IsNullOrWhiteSpace(selection?.ModelId))
        {
            _selectedModel = choices.Find(item => item.Profile == selectedProfile && item.ModelId == selection.ModelId);
            if (_selectedModel is null)
            {
                selectedProfile ??= new(selection.ProfileId, runtime, ProviderName, IsUnavailable: true);
                _selectedModel = new(selectedProfile, selection.ModelId, Localization.Agents.OptionUnavailable(selection.ModelId), null);
                choices.Add(_selectedModel);
            }
        }
        else if (selectedProfile is not null)
        {
            _selectedModel = choices.Find(item => item.Profile == selectedProfile && item.Model?.IsDefault == true)
                ?? choices.Find(item => item.Profile == selectedProfile);
        }

        ModelOptions = choices;
        RebuildEfforts(selection?.ReasoningEffort);
    }

    public RuntimeKind Runtime { get; }

    public RuntimeQuotaPool Pool { get; }

    public RuntimeKind IconRuntime { get; }

    public bool ShowProviderBadge
    {
        get
        {
            return IconRuntime != Runtime;
        }
    }

    public string ProviderName { get; }

    public IReadOnlyList<AgentModelChoice> ModelOptions { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEffortOptions))]
    public partial List<AgentEffortChoice> EffortOptions { get; set; } = [];

    public bool HasEffortOptions
    {
        get
        {
            return EffortOptions.Count > 0;
        }
    }

    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    [ObservableProperty]
    public partial bool CanClear { get; set; }

    [ObservableProperty]
    public partial string? StatusWarningText { get; set; }

    [ObservableProperty]
    public partial bool HasStatusWarning { get; set; }

    [ObservableProperty]
    public partial bool ShowSeparator { get; set; }

    [ObservableProperty]
    public partial bool IsConfigured { get; set; }

    [ObservableProperty]
    public partial string AccountLabel { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip))]
    public partial string? NextChoice { get; set; }

    public string Tooltip
    {
        get
        {
            return NextChoice is null ? _summary : $"{_summary}\n{NextChoice}";
        }
    }

    public bool HasUnavailableSelection { get; private set; }

    public AgentModelChoice? SelectedModel
    {
        get
        {
            return _selectedModel;
        }

        set
        {
            if (!CanEdit || value is null || !ModelOptions.Contains(value) || !SetProperty(ref _selectedModel, value))
            {
                return;
            }

            RebuildEfforts(null);
            _onChanged(this);
        }
    }

    public AgentEffortChoice? SelectedEffort
    {
        get
        {
            return _selectedEffort;
        }

        set
        {
            if (!CanEdit || value is null || !EffortOptions.Contains(value) || !SetProperty(ref _selectedEffort, value))
            {
                return;
            }

            UpdateWarning();
            _onChanged(this);
        }
    }

    public AgentModelSelection? ToSelection()
    {
        return SelectedModel is { } choice
            ? new(choice.Profile.ProfileId, Runtime, choice.ModelId, SelectedEffort?.Effort)
            : null;
    }

    [RelayCommand]
    private void Clear()
    {
        if (!CanEdit || !CanClear)
        {
            return;
        }

        _selectedModel = null;
        OnPropertyChanged(nameof(SelectedModel));
        RebuildEfforts(null);
        _onChanged(this);
    }

    private void RebuildEfforts(string? desired)
    {
        var model = SelectedModel?.Model;
        var efforts = model?.ReasoningEfforts.Select(item => new AgentEffortChoice(item, item)).ToList() ?? [];
        _selectedEffort = efforts.Find(item => item.Effort == desired);
        if (_selectedEffort is null && !string.IsNullOrWhiteSpace(desired))
        {
            _selectedEffort = new(desired, Localization.Agents.OptionUnavailable(desired), IsUnavailable: true);
            efforts.Add(_selectedEffort);
        }

        _selectedEffort ??= efforts.Find(item => item.Effort == model?.DefaultReasoningEffort)
            ?? efforts.Find(item => string.Equals(item.Effort, "medium", StringComparison.OrdinalIgnoreCase))
            ?? efforts.FirstOrDefault();
        EffortOptions = efforts;
        OnPropertyChanged(nameof(SelectedEffort));
        UpdateWarning();
    }

    private void UpdateWarning()
    {
        HasUnavailableSelection = SelectedModel?.IsUnavailable is true || SelectedEffort?.IsUnavailable is true;
        StatusWarningText = SelectedModel?.Profile.IsExhausted is true ? Localization.Tasks.AgentQuotaExhausted : null;
        if (HasUnavailableSelection)
        {
            StatusWarningText = Localization.Agents.UnavailableSelectionWarning;
        }

        HasStatusWarning = StatusWarningText is not null;
        IsConfigured = SelectedModel is not null;
        AccountLabel = SelectedModel?.Profile.Label ?? ProviderName;
        _summary = string.Join("\n", new[]
        {
            AccountLabel,
            SelectedModel?.Model?.DisplayName ?? SelectedModel?.Label ?? Localization.ProjectSettings.AgentModelLabel,
            SelectedEffort?.Label,
            StatusWarningText,
        }.Where(item => !string.IsNullOrWhiteSpace(item)));
        OnPropertyChanged(nameof(Tooltip));
    }

    internal sealed record AgentModelChoice(
        AgentProfileChoice Profile, string ModelId, string Label, RuntimeModel? Model, bool ShowAccount = false)
    {
        public bool IsUnavailable
        {
            get
            {
                return Model is null;
            }
        }

        public override string ToString()
        {
            return Label;
        }
    }

    internal sealed record AgentEffortChoice(string Effort, string Label, bool IsUnavailable = false)
    {
        public override string ToString()
        {
            return Label;
        }
    }
}