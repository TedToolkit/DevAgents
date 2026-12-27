// -----------------------------------------------------------------------
// <copyright file="ProjectSetupBranchOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.ViewModels;

internal sealed record ProjectSetupBranchOption(string Name, bool IsDefault, bool HasCustomOverrides)
{
    public string DisplayLabel
    {
        get
        {
            if (IsDefault)
            {
                return $"{Name} ({Localization.Setup.DefaultBranchTag})";
            }

            return HasCustomOverrides
                ? $"{Name} · {Localization.ProjectSettings.Custom}"
                : Name;
        }
    }
}