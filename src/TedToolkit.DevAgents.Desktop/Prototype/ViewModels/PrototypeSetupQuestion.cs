// -----------------------------------------------------------------------
// <copyright file="PrototypeSetupQuestion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeSetupQuestion(string title, string path, string prompt) : ObservableObject
{
    public string Title { get; } = title;

    public string Path { get; } = path;

    public string Prompt { get; } = prompt;

    [ObservableProperty]
    public partial string Answer { get; set; } = "Awaiting discussion";
}