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
            return Decode(Raw);
        }
    }

    public string Qualifier
    {
        get
        {
            var separator = FindSeparator(out _);
            return separator > 0 ? Decode(Raw[..separator]) : "";
        }
    }

    public string Value
    {
        get
        {
            var separator = FindSeparator(out _);
            return separator > 0 ? Decode(Raw[(separator + 1)..]) : Text;
        }
    }

    public bool HasClosedQuotes
    {
        get
        {
            FindSeparator(out var closed);
            return closed;
        }
    }

    public bool IsQuotedValue
    {
        get
        {
            var separator = FindSeparator(out _);
            return separator > 0 && Raw.Length > separator + 2 && Raw[separator + 1] == '"' && Raw[^1] == '"';
        }
    }

    private int FindSeparator(out bool closed)
    {
        var quoted = false;
        var separator = -1;
        for (var index = 0; index < Raw.Length; index++)
        {
            if (quoted && IsEscape(Raw, index))
            {
                index++;
                continue;
            }

            if (Raw[index] == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && separator < 0 && Raw[index] == ':')
            {
                separator = index;
            }
        }

        closed = !quoted;
        return separator;
    }

    private static string Decode(string raw)
    {
        if (!raw.Contains('"', StringComparison.Ordinal))
        {
            return raw;
        }

        var decoded = new System.Text.StringBuilder();
        var quoted = false;
        for (var index = 0; index < raw.Length; index++)
        {
            if (quoted && IsEscape(raw, index))
            {
                decoded.Append(raw[++index]);
            }
            else if (raw[index] == '"')
            {
                quoted = !quoted;
            }
            else
            {
                decoded.Append(raw[index]);
            }
        }

        return decoded.ToString();
    }

    internal static bool IsEscape(string text, int index)
    {
        return text[index] == '\\' && index + 1 < text.Length && text[index + 1] is '"' or '\\';
    }

    internal static string Quote(string value, bool quoteComma = false)
    {
        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"', StringComparison.Ordinal)
            && !value.Contains(':', StringComparison.Ordinal) && (!quoteComma || !value.Contains(',', StringComparison.Ordinal)))
        {
            return value;
        }

        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}