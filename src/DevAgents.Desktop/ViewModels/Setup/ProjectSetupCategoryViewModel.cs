// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoryViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectSetupCategoryViewModel : ObservableObject
{
    private readonly Action _onEdited;

    private readonly Action _onCommitImmediate;

    private IReadOnlyList<string> _inheritedPatterns = [];

    private string? _inheritedPrompt;

    private bool _applying;

    public ProjectSetupCategoryViewModel(ProjectContextCategory category, string title, string description,
        string placeholder, Action onEdited, Action onCommitImmediate)
    {
        Category = category;
        Title = title;
        Description = description;
        Placeholder = placeholder;
        _onEdited = onEdited;
        _onCommitImmediate = onCommitImmediate;
    }

    public ProjectContextCategory Category { get; }

    public string Title { get; }

    public string Description { get; }

    public string Placeholder { get; }

    [ObservableProperty]
    public partial string PatternsText { get; set; } = "";

    [ObservableProperty]
    public partial string PromptText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool CanInherit { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    public partial bool IsInherited { get; set; } = true;

    public bool CanEdit
    {
        get
        {
            return !CanInherit || !IsInherited;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatches), nameof(MatchCountText), nameof(MatchSummary))]
    public partial IReadOnlyList<ProjectContextMatch> Matches { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    public partial IReadOnlyList<string> Warnings { get; set; } = [];

    public bool HasMatches
    {
        get
        {
            return Matches.Count > 0;
        }
    }

    public bool HasWarnings
    {
        get
        {
            return Warnings.Count > 0;
        }
    }

    public string MatchCountText
    {
        get
        {
            return Matches.Count.ToString(CultureInfo.InvariantCulture);
        }
    }

    public string MatchSummary
    {
        get
        {
            return Matches.Count == 0
                ? Localization.Setup.NoMatches
                : Localization.Setup.MatchedFilesCount(MatchCountText);
        }
    }

    public IReadOnlyList<string> GetLines()
    {
        if (string.IsNullOrEmpty(PatternsText))
        {
            return [];
        }

        return PatternsText.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n')
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
    }

    public string? GetPrompt()
    {
        return string.IsNullOrWhiteSpace(PromptText)
            ? null
            : PromptText.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }

    public void Apply(
        IReadOnlyList<string> patterns,
        string? prompt,
        IReadOnlyList<string> inheritedPatterns,
        string? inheritedPrompt,
        bool canInherit,
        bool isInherited,
        IReadOnlyList<ProjectContextMatch> matches,
        IReadOnlyList<string> warnings)
    {
        _applying = true;
        try
        {
            _inheritedPatterns = inheritedPatterns;
            _inheritedPrompt = inheritedPrompt;
            CanInherit = canInherit;
            IsInherited = isInherited;
            PatternsText = string.Join(Environment.NewLine, patterns);
            PromptText = prompt?.Replace("\n", Environment.NewLine, StringComparison.Ordinal) ?? "";
            Matches = matches;
            Warnings = warnings;
        }
        finally
        {
            _applying = false;
        }
    }

    [RelayCommand]
    private void ToggleInheritance()
    {
        if (!CanInherit)
        {
            return;
        }

        _applying = true;
        try
        {
            IsInherited = !IsInherited;
            if (IsInherited)
            {
                PatternsText = string.Join(Environment.NewLine, _inheritedPatterns);
                PromptText = _inheritedPrompt?.Replace("\n", Environment.NewLine, StringComparison.Ordinal) ?? "";
            }
        }
        finally
        {
            _applying = false;
        }

        _onCommitImmediate();
    }

    partial void OnPatternsTextChanged(string value)
    {
        if (!_applying)
        {
            _onEdited();
        }
    }

    partial void OnPromptTextChanged(string value)
    {
        if (!_applying)
        {
            _onEdited();
        }
    }
}