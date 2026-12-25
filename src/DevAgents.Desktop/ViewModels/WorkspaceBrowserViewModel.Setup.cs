// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Setup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private RepositoryIdentity? _setupProjectIdentity;

    private string? _lastSyncedSetupBranch;

    private ProjectSetupObservation? _lastSyncedSetup;

    private string? _lastSyncedProjectDiagnostic;

    private int _setupDebounceVersion;

    private Task _setupSave = Task.CompletedTask;

    private bool _applyingSetup;

    private bool _setupDirty;

    public ObservableCollection<ProjectSetupCategoryViewModel> SetupCategories { get; } = [];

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
    public partial string VerificationPrompt { get; set; } = "";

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
    public partial string SetupBranchDiagnostic { get; set; } = "";

    internal Task CommitProjectSetupAsync()
    {
        _setupDebounceVersion++;

        if (!_setupDirty || SelectedProject is not { } project)
        {
            return _setupSave;
        }

        _setupDirty = false;
        var identity = project.Registration.Identity;
        var config = BuildSetupConfiguration();
        var generation = _workspaceGeneration;
        _setupSave = SaveSetupAfterAsync(_setupSave, identity, config, generation);
        return _setupSave;
    }

    private void InitializeSetupCategories()
    {
        SetupCategories.Add(new(ProjectContextCategory.Product, Localization.Setup.CategoryProduct,
            Localization.Setup.CategoryProductDescription, "/README.md, docs/product/**", ScheduleSetupSave));
        SetupCategories.Add(new(ProjectContextCategory.Principles, Localization.Setup.CategoryPrinciples,
            Localization.Setup.CategoryPrinciplesDescription, "AGENTS.md, docs/principles/**", ScheduleSetupSave));
        SetupCategories.Add(new(ProjectContextCategory.Architecture, Localization.Setup.CategoryArchitecture,
            Localization.Setup.CategoryArchitectureDescription, "docs/architecture/**, docs/adr/**", ScheduleSetupSave));
        SetupCategories.Add(new(ProjectContextCategory.Testing, Localization.Setup.CategoryTesting,
            Localization.Setup.CategoryTestingDescription, "docs/testing/**", ScheduleSetupSave));
        SetupCategories.Add(new(ProjectContextCategory.Delivery, Localization.Setup.CategoryDelivery,
            Localization.Setup.CategoryDeliveryDescription, "docs/development/commits.md", ScheduleSetupSave));
        SetupCategories.Add(new(ProjectContextCategory.Other, Localization.Setup.CategoryOther,
            Localization.Setup.CategoryOtherDescription, "docs/glossary.md", ScheduleSetupSave));
    }

    private void SyncSetupFromProject(ProjectObservation? project)
    {
        if (project is null)
        {
            _setupDebounceVersion++;
            _setupProjectIdentity = null;
            _lastSyncedSetupBranch = null;
            _lastSyncedSetup = null;
            _lastSyncedProjectDiagnostic = null;
            _setupDirty = false;
            _applyingSetup = true;
            try
            {
                DefaultBranchName = "";
                SetupRevisionText = "";
                VerificationScriptPath = "";
                VerificationPrompt = "";
                VerificationScriptStatusText = Localization.Setup.ScriptNotConfigured;
                VerificationScriptIsFound = false;
                VerificationScriptIsMissing = false;
                SetupContextMapPreview = "";
                SetupStatusMessage = "";
                SetupBranchDiagnostic = "";
                foreach (var category in SetupCategories)
                {
                    category.Apply([], null, [], []);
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
            _setupDirty = false;
        }

        _setupProjectIdentity = project.Registration.Identity;

        var setup = project.Setup;
        var nextBranch = setup?.Branch ?? project.Registration.LastKnownDefaultBranch;
        if (!switchedProject
            && string.Equals(_lastSyncedSetupBranch, nextBranch, StringComparison.Ordinal)
            && string.Equals(_lastSyncedProjectDiagnostic, project.Diagnostic, StringComparison.Ordinal)
            && AreSetupObservationsEquivalent(_lastSyncedSetup, setup))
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

            if (!string.IsNullOrWhiteSpace(project.Diagnostic))
            {
                SetupBranchDiagnostic = project.Diagnostic;
            }
            else if (setup is { RevisionAvailable: false, })
            {
                SetupBranchDiagnostic = Localization.Setup.BranchUnavailableGuidance;
            }
            else
            {
                SetupBranchDiagnostic = "";
            }

            if (switchedProject || !_setupDirty)
            {
                var config = setup?.Configuration ?? ProjectSetupConfiguration.Empty;
                VerificationScriptPath = config.VerificationScript ?? "";
                VerificationPrompt = config.VerificationPrompt?.Replace("\n", Environment.NewLine, StringComparison.Ordinal) ?? "";
                foreach (var category in SetupCategories)
                {
                    var observation = setup?.Categories.FirstOrDefault(item => item.Category == category.Category);
                    category.Apply(
                        config.PatternsFor(category.Category),
                        config.PromptFor(category.Category),
                        observation?.Matches ?? [],
                        observation?.Warnings ?? []);
                }

                SetupStatusMessage = "";
            }

            _lastSyncedSetupBranch = nextBranch;
            _lastSyncedSetup = setup;
            _lastSyncedProjectDiagnostic = project.Diagnostic;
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

    private void ScheduleSetupSave()
    {
        if (!HasProject)
        {
            return;
        }

        _setupDirty = true;
        SetupStatusMessage = "";
        var version = ++_setupDebounceVersion;
        _ = DebounceSaveSetupAsync(version);
    }

    private async Task DebounceSaveSetupAsync(int version)
    {
        await Task.Delay(400).ConfigureAwait(true);
        if (version != _setupDebounceVersion)
        {
            return;
        }

        await CommitProjectSetupAsync().ConfigureAwait(true);
    }

    private async Task SaveSetupAfterAsync(Task previous, RepositoryIdentity identity, ProjectSetupConfiguration configuration,
        long generation)
    {
        await previous.ConfigureAwait(true);
        if (generation != _workspaceGeneration)
        {
            return;
        }

        try
        {
            var updated = await _workspace.SaveProjectSetupAsync(identity, configuration, CancellationToken.None)
                .ConfigureAwait(true);
            if (generation != _workspaceGeneration)
            {
                return;
            }

            if (SelectedProject is { } current && current.Registration.Identity == identity)
            {
                SyncSetupFromProject(current with { Setup = updated, });
            }

            SetupStatusMessage = "";
        }
        catch (Exception exception)
            when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException)
        {
            SetupStatusMessage = exception.Message;
        }
    }

    private ProjectSetupConfiguration BuildSetupConfiguration()
    {
        var script = string.IsNullOrWhiteSpace(VerificationScriptPath) ? null : VerificationScriptPath.Trim();
        var verificationPrompt = string.IsNullOrWhiteSpace(VerificationPrompt)
            ? null
            : VerificationPrompt.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        return new(
            script,
            SetupCategories.First(item => item.Category == ProjectContextCategory.Product).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Principles).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Architecture).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Testing).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Delivery).GetLines(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Other).GetLines(),
            verificationPrompt,
            SetupCategories.First(item => item.Category == ProjectContextCategory.Product).GetPrompt(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Principles).GetPrompt(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Architecture).GetPrompt(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Testing).GetPrompt(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Delivery).GetPrompt(),
            SetupCategories.First(item => item.Category == ProjectContextCategory.Other).GetPrompt());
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
            || !string.Equals(left.Revision, right.Revision, StringComparison.Ordinal)
            || left.RevisionAvailable != right.RevisionAvailable
            || left.HasSavedConfiguration != right.HasSavedConfiguration
            || !string.Equals(left.VerificationScriptPath, right.VerificationScriptPath, StringComparison.Ordinal)
            || left.VerificationScriptPresent != right.VerificationScriptPresent
            || !string.Equals(left.Configuration.VerificationPrompt, right.Configuration.VerificationPrompt, StringComparison.Ordinal)
            || !string.Equals(left.ContextDigest, right.ContextDigest, StringComparison.Ordinal)
            || !string.Equals(left.ContextMapPreview, right.ContextMapPreview, StringComparison.Ordinal)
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