// -----------------------------------------------------------------------
// <copyright file="PrototypeCapability.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeCapability(string name, string mode) : ObservableObject
{
    public string Name { get; } = name;

    public IReadOnlyList<string> Options { get; } = ["Automatic", "Ask for approval", "Disabled",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAvailable))]
    public partial string Mode { get; set; } = mode;

    public bool IsAvailable
    {
        get
        {
            return Mode != "Disabled";
        }
    }
}