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
            if (separator <= 0)
            {
                return Text;
            }

            var value = Decode(Raw[(separator + 1)..].Trim());
            return IssueQuery.IsTimeQualifier(Qualifier) ? string.Concat(value.Where(character => !char.IsWhiteSpace(character))) : value;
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

    public bool IsAnyValue
    {
        get
        {
            return Value == "*" && FieldValues() is [("*", false),];
        }
    }

    public IReadOnlyList<(string Value, bool Quoted)> FieldValues()
    {
        var separator = FindSeparator(out _);
        var values = new List<(string Value, bool Quoted)>();
        if (separator < 0)
        {
            return values;
        }

        var start = separator + 1;
        var quoted = false;
        for (var index = start; index < Raw.Length; index++)
        {
            if (quoted && IsEscape(Raw, index))
            {
                index++;
            }
            else if (Raw[index] == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && Raw[index] == ',')
            {
                AddValue(values, Raw[start..index]);
                start = index + 1;
            }
        }

        AddValue(values, Raw[start..]);
        return values;
    }

    private static void AddValue(List<(string Value, bool Quoted)> values, string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        values.Add((Decode(trimmed), trimmed[0] == '"' && trimmed[^1] == '"'));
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

    internal static string Quote(string value, bool quoteFieldValue = false)
    {
        if (!value.Any(char.IsWhiteSpace) && !value.Contains('"', StringComparison.Ordinal)
            && !value.Contains(':', StringComparison.Ordinal)
            && (!quoteFieldValue || (value != "*" && !value.Contains(',', StringComparison.Ordinal))))
        {
            return value;
        }

        return "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}