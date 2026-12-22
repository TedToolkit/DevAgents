// -----------------------------------------------------------------------
// <copyright file="IssueQueryToken.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record IssueQueryToken(string Raw, int Start)
{
    public string Text
    {
        get
        {
            return Raw.Replace("\"", "", StringComparison.Ordinal);
        }
    }

    public string Qualifier
    {
        get
        {
            var separator = Text.IndexOf(':', StringComparison.Ordinal);
            return separator > 0 ? Text[..separator] : "";
        }
    }

    public string Value
    {
        get
        {
            return Qualifier.Length == 0 ? Text : Text[(Qualifier.Length + 1)..];
        }
    }
}