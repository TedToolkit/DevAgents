// -----------------------------------------------------------------------
// <copyright file="IssueDateFilter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace DevAgents.Desktop.Services;

internal readonly record struct IssueDateFilter(DateOnly First, DateOnly? Last, string Operator)
{
    public string Query
    {
        get
        {
            return Last is { } last ? Format(First) + ".." + Format(last) : Operator + Format(First);
        }
    }

    public static bool TryParse(string text, out IssueDateFilter filter)
    {
        filter = default;
        var range = text.IndexOf("..", StringComparison.Ordinal);
        if (range >= 0)
        {
            if (TryReadDate(text[..range], out var first) && TryReadDate(text[(range + 2)..], out var last) && first <= last)
            {
                filter = new(first, last, "");
                return true;
            }

            return false;
        }

        var operand = text.TrimStart('>', '<', '=');
        var comparison = text[..(text.Length - operand.Length)];
        if (comparison is not ("" or "=" or ">" or ">=" or "<" or "<=") || !TryReadDate(operand, out var date))
        {
            return false;
        }

        filter = new(date, null, comparison == "=" ? "" : comparison);
        return true;
    }

    public bool Matches(in DateOnly date)
    {
        if (Last is { } last)
        {
            return date >= First && date <= last;
        }

        return Operator switch
        {
            ">" => date > First,
            ">=" => date >= First,
            "<" => date < First,
            "<=" => date <= First,
            _ => date == First,
        };
    }

    public static string Format(in DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static bool TryReadDate(string text, out DateOnly value)
    {
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}