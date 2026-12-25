// -----------------------------------------------------------------------
// <copyright file="ChatQuestionChoiceViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatQuestionChoiceViewModel : ObservableObject
{
    public ChatQuestionChoiceViewModel(
        string label,
        string? description,
        bool isRecommended,
        bool allowMultiple,
        bool isOther,
        Action onChanged)
    {
        Label = label;
        Description = description ?? "";
        IsRecommended = isRecommended;
        AllowMultiple = allowMultiple;
        IsOther = isOther;
        _onChanged = onChanged;
    }

    private readonly Action _onChanged;

    public string Label { get; }

    public string Description { get; }

    public bool HasDescription
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Description);
        }
    }

    public bool IsRecommended { get; }

    public bool AllowMultiple { get; }

    public bool IsOther { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionIcon))]
    public partial bool IsSelected { get; set; }

    public MaterialIconKind SelectionIcon
    {
        get
        {
            if (AllowMultiple)
            {
                return IsSelected ? MaterialIconKind.CheckboxMarked : MaterialIconKind.CheckboxBlankOutline;
            }

            return IsSelected ? MaterialIconKind.RadioboxMarked : MaterialIconKind.RadioboxBlank;
        }
    }

    partial void OnIsSelectedChanged(bool value)
    {
        _onChanged();
    }
}