// -----------------------------------------------------------------------
// <copyright file="ReviewThreadTriageItem.cs" company="TedToolkit">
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

internal sealed partial class ReviewThreadTriageItem : ObservableObject
{
    private readonly Action? _onSelectionChanged;

    public ReviewThreadTriageItem(
        ReviewNativeThread thread,
        ReviewThreadEvaluation? evaluation,
        Action? onSelectionChanged = null)
    {
        Thread = thread;
        Evaluation = evaluation;
        _onSelectionChanged = onSelectionChanged;
        SelectedToResolve = evaluation?.SelectedToResolve ?? false;
    }

    public ReviewNativeThread Thread { get; }

    public ReviewThreadEvaluation? Evaluation { get; }

    public string ThreadId
    {
        get
        {
            return Thread.ThreadId;
        }
    }

    public string AuthorText
    {
        get
        {
            return Thread.Author is { } author ? $"@{author.Login}" : "Reviewer";
        }
    }

    public string LocationText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Thread.FilePath))
            {
                return "General";
            }

            var line = Thread.Line ?? Thread.OriginalLine;
            return line is { } num
                ? string.Create(CultureInfo.InvariantCulture, $"{Thread.FilePath}:{num}")
                : Thread.FilePath;
        }
    }

    public string CommentPreview
    {
        get
        {
            return Thread.Comments.Count > 0 ? Thread.Comments[0].Body : "";
        }
    }

    public ReviewThreadEvaluationStatus EvaluationStatus
    {
        get
        {
            return Evaluation?.Status ?? ReviewThreadEvaluationStatus.Uncertain;
        }
    }

    public string EvaluationStatusLabel
    {
        get
        {
            return Evaluation is null
                ? "Pending"
                : Evaluation.Status switch
                {
                    ReviewThreadEvaluationStatus.Addressed => "Addressed",
                    ReviewThreadEvaluationStatus.StillOpen => "Still Open",
                    _ => "Uncertain",
                };
        }
    }

    public IBrush EvaluationStatusBrush
    {
        get
        {
            if (Evaluation is null)
            {
                return ThemeBrushes.StatusNeutral;
            }

            return Evaluation.Status switch
            {
                ReviewThreadEvaluationStatus.Addressed => ThemeBrushes.StatusSuccess,
                ReviewThreadEvaluationStatus.StillOpen => ThemeBrushes.StatusDanger,
                _ => ThemeBrushes.StatusWarning,
            };
        }
    }

    public string EvidenceSummary
    {
        get
        {
            return Evaluation?.EvidenceSummary ?? "";
        }
    }

    public bool HasEvidenceSummary
    {
        get
        {
            return !string.IsNullOrWhiteSpace(EvidenceSummary);
        }
    }

    public bool ResolvedRemotely
    {
        get
        {
            return Evaluation?.ResolvedRemotely ?? false;
        }
    }

    public bool IsAuthoredByCurrentUser
    {
        get
        {
            return Thread.IsAuthoredByCurrentUser;
        }
    }

    [ObservableProperty]
    public partial bool SelectedToResolve { get; set; }

    partial void OnSelectedToResolveChanged(bool value)
    {
        _onSelectionChanged?.Invoke();
    }
}