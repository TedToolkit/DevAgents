// -----------------------------------------------------------------------
// <copyright file="IssueQueryOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record IssueQueryOption(string Qualifier, string Value, string? Color = null)
{
    public string Prefix
    {
        get
        {
            return Qualifier + ":";
        }
    }

    public string Term
    {
        get
        {
            return Prefix + (Value.Any(char.IsWhiteSpace) ? "\"" + Value + "\"" : Value);
        }
    }
}