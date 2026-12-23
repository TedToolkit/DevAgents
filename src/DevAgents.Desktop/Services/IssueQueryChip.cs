// -----------------------------------------------------------------------
// <copyright file="IssueQueryChip.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record IssueQueryChip(IssueQueryToken Token, string? Color, string? DisplayOverride = null, string? FullName = null)
{
    public string Prefix
    {
        get
        {
            return Token.Qualifier + ":";
        }
    }

    public string Value
    {
        get
        {
            return Token.Value;
        }
    }

    public string DisplayValue
    {
        get
        {
            return DisplayOverride ?? Value;
        }
    }

    public string? Tooltip
    {
        get
        {
            return FullName != DisplayValue ? FullName : null;
        }
    }
}