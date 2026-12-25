// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Setup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private RepositoryIdentity? _setupProjectIdentity;

    private string? _lastSyncedSetupDigest;

    private string? _lastSyncedSetupBranch;

    private string? _lastSyncedSetupRevision;

    private bool _applyingSetup;

    public ObservableCollection<ProjectSetupCategoryViewModel> SetupCategories { get; } = [];

    public ProjectSetupCategoryViewModel SetupOtherCategory { get; private set; } = null!;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultBranchUrl))]
    public partial string DefaultBranchName { get; set; } = "";

    public Uri? DefaultBranchUrl
    {
        get
        {
            return WorkspaceNavigationBuilder.GetBranchUrl(SelectedEntry, DefaultBranchName);
        }
    }

    [ObservableProperty]
    public partial string SetupRevisionText { get; set; } = "";

    [ObservableProperty]
    public partial string VerificationScriptPath { get; set; } = "";

    [ObservableProperty]
    public partial string VerificationScriptStatusText { get; set; } = "";

    [ObservableProperty]
    public partial bool VerificationScriptIsFound { get; set; }

    [ObservableProperty]
    public partial bool VerificationScriptIsMissing { get; set; }

    [ObservableProperty]
    public partial string SetupContextMapPreview { get; set; } = "";

    [ObservableProperty]
    public partial string SetupStatusMessage { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectSetupCommand))]
    public partial bool HasUnsavedSetupChanges { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectSetupCommand))]
    [NotifyCanExecuteChangedFor(nameof(AutoDetectProjectSetupCommand))]
    public partial bool IsSetupBusy { get; set; }

    private void InitializeSetupCategories()
    {
        SetupCategories.Add(new(ProjectContextCategory.Product, Localization.Setup.CategoryProduct,
            Localization.Setup.CategoryProductDescription, "README.md\ndocs/product/**", MarkSetupDirty));
        SetupCategories.Add(new(ProjectContextCategory.Principles, Localization.Setup.CategoryPrinciples,
            Localization.Setup.CategoryPrinciplesDescription, "AGENTS.md\nCLAUDE.md\ndocs/principles/**", MarkSetupDirty));
        SetupCategories.Add(new(ProjectContextCategory.Architecture, Localization.Setup.CategoryArchitecture,
            Localization.Setup.CategoryArchitectureDescription, "docs/architecture/**\ndocs/adr/**", MarkSetupDirty));
        SetupCategories.Add(new(ProjectContextCategory.Testing, Localization.Setup.CategoryTesting,
            Localization.Setup.CategoryTestingDescription, "docs/development/verification.md\ndocs/testing/**", MarkSetupDirty));
        SetupCategories.Add(new(ProjectContextCategory.Delivery, Localization.Setup.CategoryDelivery,
            Localization.Setup.CategoryDeliveryDescription, "docs/development/commits.md\nCONTRIBUTING.md", MarkSetupDirty));
        SetupOtherCategory = new(ProjectContextCategory.Other, Localization.Setup.CategoryOther,
            Localization.Setup.CategoryOtherDescription, "docs/glossary.md\ndocs/changes/**", MarkSetupDirty);
    }

    private void SyncSetupFromProject(ProjectObservation? project)
    {
        if (project is null)
        {
            _setupProjectIdentity = null;
            _lastSyncedSetupDigest = null;
            _lastSyncedSetupBranch = null;
            _lastSyncedSetupRevision = null;
            _applyingSetup = true;
            try
            {
                DefaultBranchName = "";
                SetupRevisionText = "";
                VerificationScriptPath = "";
                VerificationScriptStatusText = Localization.Setup.ScriptNotConfigured;
                VerificationScriptIsFound = false;
                VerificationScriptIsMissing = false;
                SetupContextMapPreview = "";
                SetupStatusMessage = "";
                HasUnsavedSetupChanges = false;
                foreach (var category in AllSetupCategoryViewModels())
                {
                    category.Apply([], [], []);
                }
            }
            finally
            {
                _applyingSetup = false;
            }

            return;
        }

        var switchedProject = _setupProjectIdentity != project.Registration.Identity;
        _setupProjectIdentity = project.Registration.Identity;

        var setup = project.Setup;
        var nextBranch = setup?.Branch ?? project.Registration.LastKnownDefaultBranch;
        if (!switchedProject
            && string.Equals(_lastSyncedSetupBranch, nextBranch, StringComparison.Ordinal)
            && string.Equals(_lastSyncedSetupRevision, setup?.Revision, StringComparison.Ordinal)
            && string.Equals(_lastSyncedSetupDigest, setup?.ContextDigest, StringComparison.Ordinal))
        {
            return;
        }

        _applyingSetup = true;
        try
        {
            DefaultBranchName = nextBranch;
            OnPropertyChanged(nameof(DefaultBranchUrl));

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

            if (switchedProject || !HasUnsavedSetupChanges)
            {
                var config = setup?.Configuration ?? ProjectSetupConfiguration.Empty;
                VerificationScriptPath = config.VerificationScript ?? "";
                foreach (var category in AllSetupCategoryViewModels())
                {
                    var observation = setup?.Categories.FirstOrDefault(item => item.Category == category.Category);
                    category.Apply(
                        config.PatternsFor(category.Category),
                        observation?.Matches ?? [],
                        observation?.Warnings ?? []);
                }

                HasUnsavedSetupChanges = false;
                SetupStatusMessage = "";
            }

            _lastSyncedSetupBranch = nextBranch;
            _lastSyncedSetupRevision = setup?.Revision;
            _lastSyncedSetupDigest = setup?.ContextDigest;
        }
        finally
        {
            _applyingSetup = false;
        }
    }

    private void UpdateVerificationScriptBadge(ProjectSetupObservation? setup)
    {
        if (setup is null || string.IsNullOrWhiteSpace(setup.VerificationScriptPath))
        {
            VerificationScriptStatusText = Localization.Setup.ScriptNotConfigured;
            VerificationScriptIsFound = false;
            VerificationScriptIsMissing = false;
            return;
        }

        if (!setup.RevisionAvailable)
        {
            VerificationScriptStatusText = Localization.Setup.RevisionUnavailable;
            VerificationScriptIsFound = false;
            VerificationScriptIsMissing = false;
            return;
        }

        if (setup.VerificationScriptPresent)
        {
            VerificationScriptStatusText = Localization.Setup.ScriptFound;
            VerificationScriptIsFound = true;
            VerificationScriptIsMissing = false;
        }
        else
        {
            VerificationScriptStatusText = Localization.Setup.ScriptMissing;
            VerificationScriptIsFound = false;
            VerificationScriptIsMissing = true;
        }
    }

    partial void OnVerificationScriptPathChanged(string value)
    {
        if (!_applyingSetup)
        {
            MarkSetupDirty();
        }
    }

    private void MarkSetupDirty()
    {
        HasUnsavedSetupChanges = true;
        SetupStatusMessage = Localization.Setup.UnsavedChanges;
    }

    private IEnumerable<ProjectSetupCategoryViewModel> AllSetupCategoryViewModels()
    {
        return SetupCategories.Append(SetupOtherCategory);
    }

    private bool CanSaveProjectSetup()
    {
        return HasProject && !IsSetupBusy;
    }

    [RelayCommand(CanExecute = nameof(CanSaveProjectSetup))]
    private async Task SaveProjectSetupAsync()
    {
        if (SelectedProject is not { } project)
        {
            return;
        }

        IsSetupBusy = true;
        SetupStatusMessage = "";
        try
        {
            var config = BuildSetupConfiguration();
            var updated = await _workspace.SaveProjectSetupAsync(project.Registration.Identity, config, CancellationToken.None)
                .ConfigureAwait(true);
            HasUnsavedSetupChanges = false;
            SyncSetupFromProject(SelectedProject with { Setup = updated, });
            SetupStatusMessage = Localization.Setup.Saved;
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            SetupStatusMessage = exception.Message;
        }
        finally
        {
            IsSetupBusy = false;
        }
    }

    private bool CanAutoDetectProjectSetup()
    {
        return HasProject && !IsSetupBusy;
    }

    [RelayCommand(CanExecute = nameof(CanAutoDetectProjectSetup))]
    private async Task AutoDetectProjectSetupAsync()
    {
        if (SelectedProject is not { } project)
        {
            return;
        }

        IsSetupBusy = true;
        SetupStatusMessage = "";
        try
        {
            var detected = await _workspace.DetectProjectSetupAsync(project.Registration.Identity, CancellationToken.None)
                .ConfigureAwait(true);
            _applyingSetup = true;
            try
            {
                VerificationScriptPath = detected.VerificationScript ?? "";
                foreach (var category in AllSetupCategoryViewModels())
                {
                    category.Apply(detected.PatternsFor(category.Category), category.Matches, category.Warnings);
                }
            }
            finally
            {
                _applyingSetup = false;
            }

            MarkSetupDirty();
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            SetupStatusMessage = exception.Message;
        }
        finally
        {
            IsSetupBusy = false;
        }
    }

    private ProjectSetupConfiguration BuildSetupConfiguration()
    {
        var script = string.IsNullOrWhiteSpace(VerificationScriptPath) ? null : VerificationScriptPath.Trim();
        return new(
            script,
            SetupCategories.First(item => item.Category == ProjectContextCategory.Product).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Principles).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Architecture).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Testing).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Delivery).GetLines(),
            SetupOtherCategory.GetLines());
    }
}