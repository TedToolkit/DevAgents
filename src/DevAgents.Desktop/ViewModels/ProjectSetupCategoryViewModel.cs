// -----------------------------------------------------------------------
// <copyright file="ProjectSetupCategoryViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ProjectSetupCategoryViewModel : ObservableObject
{
    private readonly Action _onEdited;

    private bool _applying;

    public ProjectSetupCategoryViewModel(ProjectContextCategory category, string title, string description,
        string placeholder, Action onEdited)
    {
        Category = category;
        Title = title;
        Description = description;
        Placeholder = placeholder;
        _onEdited = onEdited;
    }

    public ProjectContextCategory Category { get; }

    public string Title { get; }

    public string Description { get; }

    public string Placeholder { get; }

    [ObservableProperty]
    public partial string PatternsText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatches), nameof(MatchCountText), nameof(MatchSummary))]
    public partial IReadOnlyList<ProjectContextMatch> Matches { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    public partial IReadOnlyList<string> Warnings { get; set; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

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

    public void Apply(IReadOnlyList<string> patterns, IReadOnlyList<ProjectContextMatch> matches, IReadOnlyList<string> warnings)
    {
        _applying = true;
        try
        {
            PatternsText = string.Join(Environment.NewLine, patterns);
            Matches = matches;
            Warnings = warnings;
            if (Category == ProjectContextCategory.Other && (patterns.Count > 0 || matches.Count > 0 || warnings.Count > 0))
            {
                IsExpanded = true;
            }
        }
        finally
        {
            _applying = false;
        }
    }

    partial void OnPatternsTextChanged(string value)
    {
        if (!_applying)
        {
            _onEdited();
        }
    }
}