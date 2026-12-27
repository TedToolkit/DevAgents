// -----------------------------------------------------------------------
// <copyright file="TaskBulletEditor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class TaskBulletEditor(string text) : ObservableObject
{
    [ObservableProperty]
    public partial string Text { get; set; } = text;
}