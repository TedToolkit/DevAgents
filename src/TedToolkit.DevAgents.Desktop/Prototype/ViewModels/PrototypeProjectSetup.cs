// -----------------------------------------------------------------------
// <copyright file="PrototypeProjectSetup.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeProjectSetup : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStart), nameof(StartAction))]
    public partial string State { get; set; } = "Ready";

    public bool CanStart
    {
        get
        {
            return State is "Ready" or "Not started";
        }
    }

    public string StartAction
    {
        get
        {
            return State == "Ready" ? "Review setup" : "Start setup";
        }
    }

    public IReadOnlyList<PrototypeSetupQuestion> Questions { get; } =
        [
            new("Purpose and principles", "docs/principles/README.md",
                "What should this repository achieve and what principles should guide changes?"),
            new("Architecture and technology", "docs/architecture/README.md",
                "What languages, components and architecture boundaries should changes respect?"),
            new("Engineering and verification", "docs/development/verification.md",
                "What development conventions, tests and verification commands are required?"),
            new("Executable verification", "build/verify.ps1",
                "Which existing build, test and lint tools should the verification script call?"),
            new("Delivery and commits", "docs/development/commits.md", "What commit and contribution conventions should apply?"),
        ];

    public int NextQuestion { get; set; }
}