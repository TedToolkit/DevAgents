// -----------------------------------------------------------------------
// <copyright file="PrototypeRoleRuntime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Desktop.Prototype.Services;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeRoleRuntime(string role, string inherited = "Use project default") : ObservableObject
{
    public string Role { get; } = role;

    public IReadOnlyList<string> Options { get; } = [inherited, "Codex", "Claude Code", "Antigravity",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelOptions))]
    public partial string Runtime { get; set; } = inherited;

    public IReadOnlyList<string> ModelOptions
    {
        get
        {
            return PrototypeModelCatalog.ForRuntime(Runtime);
        }
    }

    [ObservableProperty]
    public partial string Model { get; set; } = "Inherit model";

    partial void OnRuntimeChanged(string value)
    {
        Model = ModelOptions[0];
    }

    public static IReadOnlyList<PrototypeRoleRuntime> CreateProfiles(string inherited)
    {
        return [
            new("Planner", inherited), new("Architect", inherited), new("UX Designer", inherited),
            new("Test Engineer", inherited), new("Developer", inherited), new("Reviewer", inherited),
            new("PR/MR Reviewer", inherited), new("Delivery Agent", inherited), new("Issue Author", inherited),
            new("Discovery agent", inherited), new("Audit agent", inherited),
        ];
    }
}