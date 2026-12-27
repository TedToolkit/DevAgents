// -----------------------------------------------------------------------
// <copyright file="ProjectSetupBranchOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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