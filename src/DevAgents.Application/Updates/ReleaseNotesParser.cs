// -----------------------------------------------------------------------
// <copyright file="ReleaseNotesParser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.RegularExpressions;

namespace DevAgents.Application.Updates;

/// <summary>Extracts security highlights and bounded release notes from GitHub release markdown.</summary>
public static partial class ReleaseNotesParser
{
    private const int MAX_NOTES_LENGTH = 16 * 1024;

    public static string? SecurityOf(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var lines = body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var inSecurity = false;
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith('#', StringComparison.Ordinal))
            {
                if (inSecurity)
                {
                    break;
                }

                if (SecurityHeading().IsMatch(trimmed))
                {
                    inSecurity = true;
                }

                continue;
            }

            if (!inSecurity || string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            return trimmed.TrimStart('-', '*', ' ').Trim();
        }

        return inSecurity ? "" : null;
    }

    public static string? NormalizeBody(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var trimmed = body.Trim();
        return trimmed.Length <= MAX_NOTES_LENGTH ? trimmed : trimmed[..MAX_NOTES_LENGTH];
    }

    [GeneratedRegex(@"^#{1,6}\s+Security\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecurityHeading();
}