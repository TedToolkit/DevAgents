// -----------------------------------------------------------------------
// <copyright file="PrototypeSettingsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeSettingsViewModel(
    string Title, string Scope, string GuidanceSources, PrototypeWorkspaceSettings Workspace,
    PrototypeApplicationSettings Application, bool IsWorkspace = false,
    IReadOnlyList<PrototypeProject>? GroupProjects = null, bool IsApplication = false)
{
    public bool IsGroup
    {
        get
        {
            return GroupProjects is not null;
        }
    }
}