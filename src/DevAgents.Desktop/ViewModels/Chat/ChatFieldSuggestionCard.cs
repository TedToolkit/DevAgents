// -----------------------------------------------------------------------
// <copyright file="ChatFieldSuggestionCard.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatFieldSuggestionCard(
    Guid id,
    ChatContext context,
    TaskSelectionKey taskKey,
    string affectedArea,
    IReadOnlyList<TaskConfirmationItem> issues) : ObservableObject
{
    public Guid Id { get; } = id;

    public bool IsQueued { get; set; }

    public ChatContext Context { get; } = context;

    public TaskSelectionKey TaskKey { get; } = taskKey;

    public string AffectedArea { get; } = affectedArea;

    public IReadOnlyList<TaskConfirmationItem> Issues { get; } = issues;

    [ObservableProperty]
    public partial bool IsLoading { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExplanation))]
    public partial string Explanation { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOptions))]
    public partial IReadOnlyList<TaskFieldSuggestionOptionItem> Options { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAppliedOption))]
    [NotifyPropertyChangedFor(nameof(AppliedMessage))]
    public partial string? AppliedOptionLabel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    public bool HasExplanation
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Explanation);
        }
    }

    public bool HasOptions
    {
        get
        {
            return Options.Count > 0;
        }
    }

    public bool HasAppliedOption
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AppliedOptionLabel);
        }
    }

    public string AppliedMessage
    {
        get
        {
            return string.IsNullOrWhiteSpace(AppliedOptionLabel)
                ? ""
                : string.Format(CultureInfo.CurrentCulture,
                    CompositeFormat.Parse(Localization.Tasks.AppliedSuggestionFormat),
                    AppliedOptionLabel);
        }
    }

    public bool HasError
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ErrorMessage);
        }
    }
}