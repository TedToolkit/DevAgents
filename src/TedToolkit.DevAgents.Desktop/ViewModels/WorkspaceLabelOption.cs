// -----------------------------------------------------------------------
// <copyright file="WorkspaceLabelOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceLabelOption(long id, string title, bool selected, Action changed) : ObservableObject
{
    public long Id { get; } = id;

    public string Title { get; } = title;

    [ObservableProperty]
    public partial bool Selected { get; set; } = selected;

    partial void OnSelectedChanged(bool value)
    {
        changed();
    }
}