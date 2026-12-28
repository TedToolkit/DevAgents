// -----------------------------------------------------------------------
// <copyright file="ProjectSetupViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectSetupViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceService _workspace;

    private readonly Func<ProjectObservation?> _getSelectedProject;

    private readonly Func<WorkspaceProjectEntry?> _getSelectedEntry;

    private readonly Func<long> _getWorkspaceGeneration;

    private readonly BackgroundOperationScope _backgroundScope = new();

    private RepositoryIdentity? _setupProjectIdentity;

    private string? _lastSyncedSetupBranch;

    private ProjectSetupObservation? _lastSyncedSetup;

    private string? _lastSyncedProjectDiagnostic;

    private ProjectSetupConfiguration _fullSetupConfiguration = ProjectSetupConfiguration.Empty;

    private int _setupDebounceVersion;

    private int _setupBranchLoadVersion;

    private long _setupSaveGeneration;

    private Task _setupSave = Task.CompletedTask;

    private bool _applyingSetup;

    private bool _switchingSetupBranch;

    private bool _setupDirty;

    public ProjectSetupViewModel(
        IWorkspaceService workspace,
        Func<ProjectObservation?> getSelectedProject,
        Func<WorkspaceProjectEntry?> getSelectedEntry,
        Func<long> getWorkspaceGeneration)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(getSelectedProject);
        ArgumentNullException.ThrowIfNull(getSelectedEntry);
        ArgumentNullException.ThrowIfNull(getWorkspaceGeneration);

        _workspace = workspace;
        _getSelectedProject = getSelectedProject;
        _getSelectedEntry = getSelectedEntry;
        _getWorkspaceGeneration = getWorkspaceGeneration;

        InitializeSetupCategories();
    }

    public ObservableCollection<ProjectSetupCategoryViewModel> SetupCategories { get; } = [];

    public ObservableCollection<ProjectSetupBranchOption> SetupBranches { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultBranchUrl), nameof(SelectedSetupBranchUrl), nameof(CanInheritSetup),
        nameof(CanEditVerification), nameof(CanEditDeliveryArtifacts), nameof(SetupBranchInheritanceHint))]
    public partial string DefaultBranchName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSetupBranchUrl), nameof(CanInheritSetup), nameof(CanEditVerification),
        nameof(CanEditDeliveryArtifacts), nameof(SetupBranchInheritanceHint))]
    public partial string SelectedSetupBranch { get; set; } = "";

    [ObservableProperty]
    public partial ProjectSetupBranchOption? SelectedSetupBranchOption { get; set; }

    public Uri? DefaultBranchUrl
    {
        get
        {
            return WorkspaceNavigationBuilder.GetBranchUrl(_getSelectedEntry(), DefaultBranchName);
        }
    }

    public Uri? SelectedSetupBranchUrl
    {
        get
        {
            var branch = string.IsNullOrWhiteSpace(SelectedSetupBranch) ? DefaultBranchName : SelectedSetupBranch;
            return WorkspaceNavigationBuilder.GetBranchUrl(_getSelectedEntry(), branch);
        }
    }

    public bool CanInheritSetup
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SelectedSetupBranch)
                && !string.IsNullOrWhiteSpace(DefaultBranchName)
                && !string.Equals(SelectedSetupBranch, DefaultBranchName, StringComparison.Ordinal);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditVerification))]
    public partial bool IsVerificationInherited { get; set; } = true;

    public bool CanEditVerification
    {
        get
        {
            return !CanInheritSetup || !IsVerificationInherited;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDeliveryArtifacts))]
    public partial bool IsDeliveryArtifactsInherited { get; set; } = true;

    public bool CanEditDeliveryArtifacts
    {
        get
        {
            return !CanInheritSetup || !IsDeliveryArtifactsInherited;
        }
    }

    [ObservableProperty]
    public partial bool DeliveryArtifactsEnabled { get; set; }

    [ObservableProperty]
    public partial string DeliveryArtifactIncludePatterns { get; set; } = "";

    [ObservableProperty]
    public partial string DeliveryArtifactPackagingCommand { get; set; } = "";

    [ObservableProperty]
    public partial string DeliveryArtifactMaxSizeMegabytes { get; set; } =
        ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES.ToString(CultureInfo.InvariantCulture);

    public string SetupBranchInheritanceHint
    {
        get
        {
            return CanInheritSetup ? Localization.Setup.BranchInheritanceHint(DefaultBranchName) : "";
        }
    }

    [ObservableProperty]
    public partial string SetupRevisionText { get; set; } = "";

    [ObservableProperty]
    public partial string VerificationScriptPath { get; set; } = "";

    [ObservableProperty]
    public partial string VerificationPrompt { get; set; } = "";

    [ObservableProperty]
    public partial string VerificationScriptStatusText { get; set; } = "";

    [ObservableProperty]
    public partial string SetupContextMapPreview { get; set; } = "";

    [ObservableProperty]
    public partial string SetupStatusMessage { get; set; } = "";

    [ObservableProperty]
    public partial string SetupBranchDiagnostic { get; set; } = "";

    public void Dispose()
    {
        _backgroundScope.Dispose();
    }

    internal Task CommitProjectSetupAsync()
    {
        _setupDebounceVersion++;

        if (!_setupDirty || _getSelectedProject() is not { } project)
        {
            return _setupSave;
        }

        _setupDirty = false;
        var identity = project.Registration.Identity;
        var targetBranch = string.IsNullOrWhiteSpace(SelectedSetupBranch) ? DefaultBranchName : SelectedSetupBranch;
        var config = BuildSetupConfiguration();
        var generation = _getWorkspaceGeneration();
        var saveGeneration = ++_setupSaveGeneration;
        _setupSave = SaveSetupAfterAsync(_setupSave, identity, config, targetBranch, generation, saveGeneration);
        return _setupSave;
    }

    internal async Task SwitchSetupBranchAsync(string branch)
    {
        if (_getSelectedProject() is not { } project || string.IsNullOrWhiteSpace(branch))
        {
            return;
        }

        await CommitProjectSetupAsync().ConfigureAwait(true);

        var version = ++_setupBranchLoadVersion;
        var generation = _getWorkspaceGeneration();
        var identity = project.Registration.Identity;
        var targetBranch = branch.Trim();

        _switchingSetupBranch = true;
        try
        {
            SelectedSetupBranch = targetBranch;
            SelectedSetupBranchOption = SetupBranches
                .FirstOrDefault(item => string.Equals(item.Name, targetBranch, StringComparison.Ordinal))
                ?? SelectedSetupBranchOption;
        }
        finally
        {
            _switchingSetupBranch = false;
        }

        try
        {
            var observation = await _workspace.InspectProjectSetupBranchAsync(identity, targetBranch, CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _setupBranchLoadVersion || generation != _getWorkspaceGeneration()
                || _getSelectedProject() is not { } current || current.Registration.Identity != identity)
            {
                return;
            }

            ApplySetupObservation(observation, current.Diagnostic, forceFormUpdate: true);
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            SetupStatusMessage = exception.Message;
        }
    }

    internal void SyncFromProject(ProjectObservation? project)
    {
        if (project is null)
        {
            _setupDebounceVersion++;
            _setupBranchLoadVersion++;
            _setupProjectIdentity = null;
            _lastSyncedSetupBranch = null;
            _lastSyncedSetup = null;
            _lastSyncedProjectDiagnostic = null;
            _fullSetupConfiguration = ProjectSetupConfiguration.Empty;
            _setupDirty = false;
            _applyingSetup = true;
            try
            {
                DefaultBranchName = "";
                SelectedSetupBranch = "";
                SetupBranches.Clear();
                SelectedSetupBranchOption = null;
                IsVerificationInherited = true;
                SetupRevisionText = "";
                VerificationScriptPath = "";
                VerificationPrompt = "";
                VerificationScriptStatusText = Localization.Setup.ScriptNotConfigured;
                SetupContextMapPreview = "";
                SetupStatusMessage = "";
                SetupBranchDiagnostic = "";
                foreach (var category in SetupCategories)
                {
                    category.Apply([], null, [], null, false, true, [], []);
                }
            }
            finally
            {
                _applyingSetup = false;
            }

            return;
        }

        var switchedProject = _setupProjectIdentity != project.Registration.Identity;
        if (switchedProject)
        {
            _setupDebounceVersion++;
            _setupBranchLoadVersion++;
            _setupDirty = false;
        }

        _setupProjectIdentity = project.Registration.Identity;

        var setup = project.Setup;
        var nextDefaultBranch = setup?.DefaultBranch ?? setup?.Branch ?? project.Registration.LastKnownDefaultBranch;
        if (switchedProject || string.IsNullOrWhiteSpace(SelectedSetupBranch))
        {
            SelectedSetupBranch = nextDefaultBranch;
        }

        if (!switchedProject && CanInheritSetup)
        {
            if (setup is not null)
            {
                RefreshSetupBranches(nextDefaultBranch, setup);
                if (!_setupDirty && _setupSave.IsCompleted)
                {
                    _fullSetupConfiguration = setup.Configuration;
                    _backgroundScope.Run(_ => RefreshNonDefaultSetupBranchAsync(
                        project.Registration.Identity, SelectedSetupBranch, project.Diagnostic));
                }
            }

            return;
        }

        if (!switchedProject
            && string.Equals(_lastSyncedSetupBranch, nextDefaultBranch, StringComparison.Ordinal)
            && string.Equals(_lastSyncedProjectDiagnostic, project.Diagnostic, StringComparison.Ordinal)
            && AreSetupObservationsEquivalent(_lastSyncedSetup, setup))
        {
            return;
        }

        ApplySetupObservation(setup, project.Diagnostic, forceFormUpdate: switchedProject);
    }

    internal void NotifyEntryUrlsChanged()
    {
        OnPropertyChanged(nameof(DefaultBranchUrl));
        OnPropertyChanged(nameof(SelectedSetupBranchUrl));
    }

    [RelayCommand]
    private void ToggleVerificationInheritance()
    {
        if (!CanInheritSetup)
        {
            return;
        }

        _applyingSetup = true;
        try
        {
            IsVerificationInherited = !IsVerificationInherited;
            if (IsVerificationInherited)
            {
                VerificationScriptPath = _fullSetupConfiguration.VerificationScript ?? "";
                VerificationPrompt = _fullSetupConfiguration.VerificationPrompt
                    ?.Replace("\n", Environment.NewLine, StringComparison.Ordinal) ?? "";
            }
        }
        finally
        {
            _applyingSetup = false;
        }

        CommitSetupImmediately();
    }

    private void InitializeSetupCategories()
    {
        SetupCategories.Add(new(ProjectContextCategory.Product, Localization.Setup.CategoryProduct,
            Localization.Setup.CategoryProductDescription, "/README.md, docs/product/**",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Principles, Localization.Setup.CategoryPrinciples,
            Localization.Setup.CategoryPrinciplesDescription, "AGENTS.md, docs/principles/**",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Architecture, Localization.Setup.CategoryArchitecture,
            Localization.Setup.CategoryArchitectureDescription, "docs/architecture/**, docs/adr/**",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Testing, Localization.Setup.CategoryTesting,
            Localization.Setup.CategoryTestingDescription, "docs/testing/**",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Issues, Localization.Setup.CategoryIssues,
            Localization.Setup.CategoryIssuesDescription, ".github/ISSUE_TEMPLATE/**, .gitlab/issue_templates/**, docs/issues/**",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Delivery, Localization.Setup.CategoryDelivery,
            Localization.Setup.CategoryDeliveryDescription, "docs/development/commits.md",
            ScheduleSetupSave, CommitSetupImmediately));
        SetupCategories.Add(new(ProjectContextCategory.Other, Localization.Setup.CategoryOther,
            Localization.Setup.CategoryOtherDescription, "docs/glossary.md",
            ScheduleSetupSave, CommitSetupImmediately));
    }

    private async Task RefreshNonDefaultSetupBranchAsync(RepositoryIdentity identity, string branch, string? projectDiagnostic)
    {
        var version = ++_setupBranchLoadVersion;
        var generation = _getWorkspaceGeneration();
        var saveGeneration = _setupSaveGeneration;
        try
        {
            var observation = await _workspace.InspectProjectSetupBranchAsync(identity, branch, CancellationToken.None)
                .ConfigureAwait(true);
            if (version != _setupBranchLoadVersion || generation != _getWorkspaceGeneration()
                || saveGeneration != _setupSaveGeneration || _setupDirty || !_setupSave.IsCompleted
                || _getSelectedProject() is not { } current || current.Registration.Identity != identity
                || !string.Equals(SelectedSetupBranch, branch, StringComparison.Ordinal))
            {
                return;
            }

            ApplySetupObservation(observation, projectDiagnostic, forceFormUpdate: false);
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            SetupStatusMessage = exception.Message;
        }
    }

    private void ApplySetupObservation(
        ProjectSetupObservation? setup,
        string? projectDiagnostic,
        bool forceFormUpdate,
        bool allowDuringSave = false)
    {
        var defaultBranch = setup?.DefaultBranch
            ?? (string.IsNullOrWhiteSpace(DefaultBranchName)
                ? _getSelectedProject()?.Registration.LastKnownDefaultBranch ?? ""
                : DefaultBranchName);
        var activeBranch = setup?.Branch ?? (string.IsNullOrWhiteSpace(SelectedSetupBranch) ? defaultBranch : SelectedSetupBranch);

        _applyingSetup = true;
        try
        {
            DefaultBranchName = defaultBranch;
            SelectedSetupBranch = activeBranch;
            OnPropertyChanged(nameof(DefaultBranchUrl));
            OnPropertyChanged(nameof(SelectedSetupBranchUrl));

            if (setup is { RevisionAvailable: true, Revision: { Length: > 0, } revision, })
            {
                SetupRevisionText = revision.Length > 10 ? revision[..10] : revision;
            }
            else
            {
                SetupRevisionText = Localization.Setup.RevisionUnavailable;
            }

            UpdateVerificationScriptBadge(setup);
            SetupContextMapPreview = setup is { ContextMapPreview.Length: > 0, }
                ? setup.ContextMapPreview
                : Localization.Setup.ContextMapEmpty;

            if (!string.IsNullOrWhiteSpace(projectDiagnostic))
            {
                SetupBranchDiagnostic = projectDiagnostic;
            }
            else if (setup is { RevisionAvailable: false, })
            {
                SetupBranchDiagnostic = Localization.Setup.BranchUnavailableGuidance;
            }
            else
            {
                SetupBranchDiagnostic = "";
            }

            var fullConfig = setup?.Configuration ?? ProjectSetupConfiguration.Empty;
            var shouldUpdateForm = forceFormUpdate || (!_setupDirty && (allowDuringSave || _setupSave.IsCompleted));
            if (shouldUpdateForm)
            {
                _fullSetupConfiguration = fullConfig;
            }

            RefreshSetupBranches(defaultBranch, setup);

            if (shouldUpdateForm)
            {
                var canInherit = !string.IsNullOrWhiteSpace(activeBranch)
                    && !string.IsNullOrWhiteSpace(defaultBranch)
                    && !string.Equals(activeBranch, defaultBranch, StringComparison.Ordinal);
                ProjectSetupBranchOverride? branchOverride = null;
                if (canInherit && fullConfig.BranchOverrides is not null)
                {
                    fullConfig.BranchOverrides.TryGetValue(activeBranch, out branchOverride);
                }

                IsVerificationInherited = !canInherit || branchOverride?.OverrideVerification != true;
                IsDeliveryArtifactsInherited = !canInherit || branchOverride?.OverrideDeliveryArtifacts != true;

                var resolvedConfig = fullConfig.ResolveForBranch(activeBranch, defaultBranch);
                VerificationScriptPath = resolvedConfig.VerificationScript ?? "";
                VerificationPrompt = resolvedConfig.VerificationPrompt
                    ?.Replace("\n", Environment.NewLine, StringComparison.Ordinal) ?? "";

                var artifacts = resolvedConfig.DeliveryArtifacts;
                DeliveryArtifactsEnabled = artifacts?.Enabled == true;
                DeliveryArtifactIncludePatterns = artifacts?.IncludePatterns is { Count: > 0, } patterns
                    ? string.Join(Environment.NewLine, patterns)
                    : "";
                DeliveryArtifactPackagingCommand = artifacts?.PackagingCommand ?? "";
                DeliveryArtifactMaxSizeMegabytes = (artifacts?.MaxSizeMegabytes
                    ?? ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES)
                    .ToString(CultureInfo.InvariantCulture);

                foreach (var category in SetupCategories)
                {
                    var observation = setup?.Categories.FirstOrDefault(item => item.Category == category.Category);
                    var isCategoryInherited = !canInherit
                        || branchOverride?.Categories?.ContainsKey(category.Category) != true;
                    category.Apply(
                        resolvedConfig.PatternsFor(category.Category),
                        resolvedConfig.PromptFor(category.Category),
                        fullConfig.PatternsFor(category.Category),
                        fullConfig.PromptFor(category.Category),
                        canInherit,
                        isCategoryInherited,
                        observation?.Matches ?? [],
                        observation?.Warnings ?? []);
                }

                SetupStatusMessage = "";
            }

            _lastSyncedSetupBranch = activeBranch;
            _lastSyncedSetup = setup;
            _lastSyncedProjectDiagnostic = projectDiagnostic;
        }
        finally
        {
            _applyingSetup = false;
        }
    }

    private void RefreshSetupBranches(string defaultBranch, ProjectSetupObservation? setup)
    {
        var names = new List<string>();
        if (setup?.AvailableBranches is { Count: > 0, })
        {
            names.AddRange(setup.AvailableBranches);
        }
        else if (!string.IsNullOrWhiteSpace(defaultBranch))
        {
            names.Add(defaultBranch);
        }

        if (!string.IsNullOrWhiteSpace(SelectedSetupBranch)
            && !names.Contains(SelectedSetupBranch, StringComparer.Ordinal))
        {
            names.Add(SelectedSetupBranch);
        }

        var overrides = setup?.Configuration.BranchOverrides;
        var nextOptions = names.ConvertAll(name =>
        {
            var isDefault = string.Equals(name, defaultBranch, StringComparison.Ordinal);
            var hasOverrides = !isDefault && overrides is not null
                && overrides.TryGetValue(name, out var entry) && !entry.IsEmpty;
            return new ProjectSetupBranchOption(name, isDefault, hasOverrides);
        });

        if (!SetupBranches.SequenceEqual(nextOptions))
        {
            SetupBranches.Clear();
            foreach (var option in nextOptions)
            {
                SetupBranches.Add(option);
            }
        }

        var activeName = string.IsNullOrWhiteSpace(SelectedSetupBranch) ? defaultBranch : SelectedSetupBranch;
        SelectedSetupBranchOption = SetupBranches.FirstOrDefault(item => string.Equals(item.Name, activeName, StringComparison.Ordinal))
            ?? SetupBranches.FirstOrDefault();
    }

    private void UpdateVerificationScriptBadge(ProjectSetupObservation? setup)
    {
        if (setup is null || string.IsNullOrWhiteSpace(setup.VerificationScriptPath))
        {
            VerificationScriptStatusText = Localization.Setup.ScriptNotConfigured;
            return;
        }

        if (!setup.RevisionAvailable)
        {
            VerificationScriptStatusText = Localization.Setup.RevisionUnavailable;
            return;
        }

        VerificationScriptStatusText = setup.VerificationScriptPresent
            ? Localization.Setup.ScriptFound
            : Localization.Setup.ScriptMissing;
    }

    partial void OnSelectedSetupBranchOptionChanged(ProjectSetupBranchOption? value)
    {
        if (_applyingSetup || _switchingSetupBranch || value is null)
        {
            return;
        }

        if (!string.Equals(value.Name, SelectedSetupBranch, StringComparison.Ordinal))
        {
            _backgroundScope.Run(_ => SwitchSetupBranchAsync(value.Name));
        }
    }

    partial void OnVerificationScriptPathChanged(string value)
    {
        if (!_applyingSetup)
        {
            ScheduleSetupSave();
        }
    }

    partial void OnVerificationPromptChanged(string value)
    {
        if (!_applyingSetup)
        {
            ScheduleSetupSave();
        }
    }

    [RelayCommand]
    private void ToggleDeliveryArtifactsInheritance()
    {
        if (!CanInheritSetup)
        {
            return;
        }

        IsDeliveryArtifactsInherited = !IsDeliveryArtifactsInherited;
        if (IsDeliveryArtifactsInherited)
        {
            _applyingSetup = true;
            try
            {
                var artifacts = _fullSetupConfiguration.DeliveryArtifacts;
                DeliveryArtifactsEnabled = artifacts?.Enabled == true;
                DeliveryArtifactIncludePatterns = artifacts?.IncludePatterns is { Count: > 0, } patterns
                    ? string.Join(Environment.NewLine, patterns)
                    : "";
                DeliveryArtifactPackagingCommand = artifacts?.PackagingCommand ?? "";
                DeliveryArtifactMaxSizeMegabytes = (artifacts?.MaxSizeMegabytes
                    ?? ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES)
                    .ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _applyingSetup = false;
            }
        }

        CommitSetupImmediately();
    }

    partial void OnDeliveryArtifactsEnabledChanged(bool value)
    {
        if (!_applyingSetup)
        {
            CommitSetupImmediately();
        }
    }

    partial void OnDeliveryArtifactIncludePatternsChanged(string value)
    {
        if (!_applyingSetup)
        {
            ScheduleSetupSave();
        }
    }

    partial void OnDeliveryArtifactPackagingCommandChanged(string value)
    {
        if (!_applyingSetup)
        {
            ScheduleSetupSave();
        }
    }

    partial void OnDeliveryArtifactMaxSizeMegabytesChanged(string value)
    {
        if (!_applyingSetup)
        {
            ScheduleSetupSave();
        }
    }

    private void CommitSetupImmediately()
    {
        if (_getSelectedProject() is null)
        {
            return;
        }

        _setupDirty = true;
        SetupStatusMessage = "";
        _backgroundScope.Run(_ => CommitProjectSetupAsync());
    }

    private void ScheduleSetupSave()
    {
        if (_getSelectedProject() is null)
        {
            return;
        }

        _setupDirty = true;
        SetupStatusMessage = "";
        var version = ++_setupDebounceVersion;
        _backgroundScope.Run(ct => DebounceSaveSetupAsync(version, ct));
    }

    private async Task DebounceSaveSetupAsync(int version, CancellationToken cancellationToken)
    {
        await Task.Delay(400, cancellationToken).ConfigureAwait(true);
        if (version != _setupDebounceVersion)
        {
            return;
        }

        await CommitProjectSetupAsync().ConfigureAwait(true);
    }

    private async Task SaveSetupAfterAsync(Task previous, RepositoryIdentity identity, ProjectSetupConfiguration configuration,
        string targetBranch, long generation, long saveGeneration)
    {
        await previous.ConfigureAwait(true);
        if (generation != _getWorkspaceGeneration())
        {
            return;
        }

        try
        {
            var updated = await _workspace.SaveProjectSetupAsync(identity, configuration, CancellationToken.None, targetBranch)
                .ConfigureAwait(true);
            if (generation != _getWorkspaceGeneration() || saveGeneration != _setupSaveGeneration)
            {
                return;
            }

            if (_getSelectedProject() is { } current && current.Registration.Identity == identity
                && string.Equals(SelectedSetupBranch, updated.Branch, StringComparison.Ordinal))
            {
                ApplySetupObservation(updated, current.Diagnostic, forceFormUpdate: false, allowDuringSave: true);
            }

            SetupStatusMessage = "";
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            if (generation == _getWorkspaceGeneration() && saveGeneration == _setupSaveGeneration)
            {
                SetupStatusMessage = exception.Message;
            }
        }
    }

    private ProjectSetupConfiguration BuildSetupConfiguration()
    {
        var script = string.IsNullOrWhiteSpace(VerificationScriptPath) ? null : VerificationScriptPath.Trim();
        var verificationPrompt = string.IsNullOrWhiteSpace(VerificationPrompt)
            ? null
            : VerificationPrompt.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var deliveryArtifacts = BuildDeliveryArtifactsOptions();

        if (!CanInheritSetup)
        {
            var byCategory = SetupCategories.ToDictionary(item => item.Category);
            return new(
                script,
                byCategory[ProjectContextCategory.Product].GetLines(),
                byCategory[ProjectContextCategory.Principles].GetLines(),
                byCategory[ProjectContextCategory.Architecture].GetLines(),
                byCategory[ProjectContextCategory.Testing].GetLines(),
                byCategory[ProjectContextCategory.Delivery].GetLines(),
                byCategory[ProjectContextCategory.Other].GetLines(),
                verificationPrompt,
                byCategory[ProjectContextCategory.Product].GetPrompt(),
                byCategory[ProjectContextCategory.Principles].GetPrompt(),
                byCategory[ProjectContextCategory.Architecture].GetPrompt(),
                byCategory[ProjectContextCategory.Testing].GetPrompt(),
                byCategory[ProjectContextCategory.Delivery].GetPrompt(),
                byCategory[ProjectContextCategory.Other].GetPrompt(),
                _fullSetupConfiguration.BranchOverrides,
                deliveryArtifacts,
                byCategory[ProjectContextCategory.Issues].GetLines(),
                byCategory[ProjectContextCategory.Issues].GetPrompt());
        }

        var overrides = _fullSetupConfiguration.BranchOverrides is not null
            ? new Dictionary<string, ProjectSetupBranchOverride>(_fullSetupConfiguration.BranchOverrides, StringComparer.Ordinal)
            : new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal);

        var categoryOverrides = new Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride>();
        foreach (var category in SetupCategories)
        {
            if (!category.IsInherited)
            {
                categoryOverrides[category.Category] = new(category.GetLines(), category.GetPrompt());
            }
        }

        var branchOverride = new ProjectSetupBranchOverride(
            !IsVerificationInherited,
            !IsVerificationInherited ? script : null,
            !IsVerificationInherited ? verificationPrompt : null,
            categoryOverrides.Count > 0 ? categoryOverrides : null,
            !IsDeliveryArtifactsInherited,
            !IsDeliveryArtifactsInherited ? deliveryArtifacts : null);
        if (branchOverride.IsEmpty)
        {
            overrides.Remove(SelectedSetupBranch);
        }
        else
        {
            overrides[SelectedSetupBranch] = branchOverride;
        }

        return _fullSetupConfiguration with
        {
            BranchOverrides = overrides.Count > 0 ? overrides : null,
        };
    }

    private ProjectDeliveryArtifactOptions BuildDeliveryArtifactsOptions()
    {
        var patterns = (DeliveryArtifactIncludePatterns ?? "")
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
        var command = string.IsNullOrWhiteSpace(DeliveryArtifactPackagingCommand)
            ? null
            : DeliveryArtifactPackagingCommand.Trim();
        var maxMb = int.TryParse(DeliveryArtifactMaxSizeMegabytes, CultureInfo.InvariantCulture, out var parsed)
            && parsed is >= 1 and <= 10240
            ? parsed
            : ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES;
        return new(DeliveryArtifactsEnabled, patterns, command, maxMb);
    }

    private static bool AreSetupObservationsEquivalent(ProjectSetupObservation? left, ProjectSetupObservation? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        if (!string.Equals(left.Branch, right.Branch, StringComparison.Ordinal)
            || !string.Equals(left.DefaultBranch, right.DefaultBranch, StringComparison.Ordinal)
            || !string.Equals(left.Revision, right.Revision, StringComparison.Ordinal)
            || left.RevisionAvailable != right.RevisionAvailable
            || left.HasSavedConfiguration != right.HasSavedConfiguration
            || !string.Equals(left.VerificationScriptPath, right.VerificationScriptPath, StringComparison.Ordinal)
            || left.VerificationScriptPresent != right.VerificationScriptPresent
            || !string.Equals(left.Configuration.VerificationPrompt, right.Configuration.VerificationPrompt, StringComparison.Ordinal)
            || !string.Equals(left.ContextDigest, right.ContextDigest, StringComparison.Ordinal)
            || !string.Equals(left.ContextMapPreview, right.ContextMapPreview, StringComparison.Ordinal)
            || (left.Configuration.BranchOverrides?.Count ?? 0) != (right.Configuration.BranchOverrides?.Count ?? 0)
            || !(left.AvailableBranches ?? []).SequenceEqual(right.AvailableBranches ?? [], StringComparer.Ordinal)
            || left.Categories.Count != right.Categories.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Categories.Count; i++)
        {
            var leftCategory = left.Categories[i];
            var rightCategory = right.Categories[i];
            if (leftCategory.Category != rightCategory.Category
                || !string.Equals(leftCategory.Prompt, rightCategory.Prompt, StringComparison.Ordinal)
                || leftCategory.Matches.Count != rightCategory.Matches.Count
                || !leftCategory.Warnings.SequenceEqual(rightCategory.Warnings, StringComparer.Ordinal))
            {
                return false;
            }

            for (var j = 0; j < leftCategory.Matches.Count; j++)
            {
                var leftMatch = leftCategory.Matches[j];
                var rightMatch = rightCategory.Matches[j];
                if (!string.Equals(leftMatch.Path, rightMatch.Path, StringComparison.Ordinal)
                    || !string.Equals(leftMatch.Title, rightMatch.Title, StringComparison.Ordinal)
                    || !string.Equals(leftMatch.BlobSha, rightMatch.BlobSha, StringComparison.Ordinal)
                    || leftMatch.IsBinary != rightMatch.IsBinary
                    || leftMatch.IsOversized != rightMatch.IsOversized)
                {
                    return false;
                }
            }
        }

        return true;
    }
}