// -----------------------------------------------------------------------
// <copyright file="PrototypeApplicationSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.Services;

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeApplicationSettings : ObservableObject
{
    [ObservableProperty]
    public partial int MaxAgents { get; set; } = 4;

    public IReadOnlyList<string> Runtimes { get; } = ["Codex", "Claude Code", "Antigravity",];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultUsage), nameof(ModelOptions))]
    public partial string DefaultRuntime { get; set; } = "Codex";

    public IReadOnlyList<string> ModelOptions
    {
        get
        {
            return PrototypeModelCatalog.ForRuntime(DefaultRuntime);
        }
    }

    [ObservableProperty]
    public partial string DefaultModel { get; set; } = "Provider default";

    public IReadOnlyList<string> AgentAllocationModes { get; } = ["Per task", "Per TDD slice", "Per role", "Per stage",];

    [ObservableProperty]
    public partial string AgentAllocation { get; set; } = "Per TDD slice";

    public IReadOnlyList<PrototypeRoleRuntime> RoleRuntimes { get; } = PrototypeRoleRuntime.CreateProfiles("Use application default");

    public IReadOnlyList<string> Languages { get; } = ["System", "English", "简体中文",];

    [ObservableProperty]
    public partial string Language { get; set; } = "English";

    public IReadOnlyList<string> Themes { get; } = ["System", "Light", "Dark",];

    [ObservableProperty]
    public partial string Theme { get; set; } = "Light";

    partial void OnDefaultRuntimeChanged(string value)
    {
        DefaultModel = ModelOptions[0];
    }

    partial void OnThemeChanged(string value)
    {
        if (Avalonia.Application.Current is { } application)
        {
            application.RequestedThemeVariant = value switch
            {
                "Dark" => Avalonia.Styling.ThemeVariant.Dark,
                "Light" => Avalonia.Styling.ThemeVariant.Light,
                _ => Avalonia.Styling.ThemeVariant.Default,
            };
        }
    }

    public IReadOnlyList<PrototypeRuntimeUsage> Usage { get; } =
        [new("Codex", "24%", "42%", "Sample · next reset in 2h 10m"),
            new("Claude Code", "41%", "63%", "Sample · next reset in 1h 20m"),
            new("Antigravity", "18%", "35%", "Sample · next reset in 3h 40m"),];

    public PrototypeRuntimeUsage DefaultUsage
    {
        get
        {
            return Usage.First(item => item.Runtime == DefaultRuntime);
        }
    }
}