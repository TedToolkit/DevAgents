// -----------------------------------------------------------------------
// <copyright file="DeliveryFeedbackEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class DeliveryFeedbackEditor(Guid request, DeliveryFeedbackNote original) : ObservableObject
{
    public Guid Request { get; } = request;

    public DeliveryFeedbackNote Original { get; } = original;

    public string DisplayText { get; } = original.ImageCount == 0 ? original.Text : ChatImagePacket.DisplayText(original.Text);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    public partial string Text { get; set; } = original.Text;

    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [RelayCommand]
    private void Edit()
    {
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel()
    {
        Text = Original.Text;
        IsEditing = false;
    }

    public bool IsDirty
    {
        get
        {
            return Text.Trim() != Original.Text;
        }
    }
}