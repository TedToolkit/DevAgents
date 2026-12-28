// -----------------------------------------------------------------------
// <copyright file="ReviewFindingTriageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ReviewFindingTriageItem : ObservableObject
{
    private readonly Action? _onSelectionChanged;

    public ReviewFindingTriageItem(ReviewFinding finding, Action? onSelectionChanged = null)
    {
        Finding = finding;
        _onSelectionChanged = onSelectionChanged;
        IsSelected = finding.IsSelected;
        IsDismissed = finding.IsDismissed;
        EditedBody = finding.EffectiveBody;
    }

    public ReviewFinding Finding { get; }

    public string Id
    {
        get
        {
            return Finding.Id;
        }
    }

    public ReviewFindingSeverity Severity
    {
        get
        {
            return Finding.Severity;
        }
    }

    public ReviewFindingCategory Category
    {
        get
        {
            return Finding.Category;
        }
    }

    public string CategoryLabel
    {
        get
        {
            return Finding.Category switch
            {
                ReviewFindingCategory.Architecture => Localization.Reviews.CategoryArchitecture,
                ReviewFindingCategory.MissingRequirement => Localization.Reviews.CategoryMissingRequirement,
                ReviewFindingCategory.MissingVerification => Localization.Reviews.CategoryMissingVerification,
                ReviewFindingCategory.ThreadFollowUp => Localization.Reviews.CategoryThreadFollowUp,
                _ => Localization.Reviews.CategoryCodeDefect,
            };
        }
    }

    public IBrush CategoryBrush
    {
        get
        {
            return Finding.Category switch
            {
                ReviewFindingCategory.MissingRequirement or ReviewFindingCategory.MissingVerification => ThemeBrushes.StatusWarning,
                ReviewFindingCategory.Architecture or ReviewFindingCategory.ThreadFollowUp => ThemeBrushes.StatusInfo,
                _ => ThemeBrushes.StatusNeutral,
            };
        }
    }

    public string SeverityLabel
    {
        get
        {
            return Finding.Severity.ToString();
        }
    }

    public IBrush SeverityBrush
    {
        get
        {
            return Finding.Severity switch
            {
                ReviewFindingSeverity.Blocking => ThemeBrushes.StatusDanger,
                ReviewFindingSeverity.Warning => ThemeBrushes.StatusWarning,
                ReviewFindingSeverity.Suggestion => ThemeBrushes.StatusInfo,
                _ => ThemeBrushes.StatusNeutral,
            };
        }
    }

    public string Title
    {
        get
        {
            return Finding.Title;
        }
    }

    public string LocationText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Finding.FilePath))
            {
                return "General";
            }

            if (Finding.StartLine is { } start)
            {
                return Finding.EndLine is { } end && end != start
                    ? string.Create(CultureInfo.InvariantCulture, $"{Finding.FilePath}:{start}-{end}")
                    : string.Create(CultureInfo.InvariantCulture, $"{Finding.FilePath}:{start}");
            }

            return Finding.FilePath;
        }
    }

    public string? SuggestedFix
    {
        get
        {
            return Finding.SuggestedFix;
        }
    }

    public bool HasSuggestedFix
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Finding.SuggestedFix);
        }
    }

    public bool PublishedAsGeneralFallback
    {
        get
        {
            return Finding.PublishedAsGeneralFallback;
        }
    }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial bool IsDismissed { get; set; }

    [ObservableProperty]
    public partial string EditedBody { get; set; } = "";

    partial void OnIsSelectedChanged(bool value)
    {
        _onSelectionChanged?.Invoke();
    }

    partial void OnIsDismissedChanged(bool value)
    {
        if (value)
        {
            IsSelected = false;
        }

        _onSelectionChanged?.Invoke();
    }

    public ReviewFindingTriageInput ToInput()
    {
        return new(Finding.Id, EditedBody, IsSelected && !IsDismissed, IsDismissed);
    }
}