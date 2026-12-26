// -----------------------------------------------------------------------
// <copyright file="IssueQueryOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record IssueQueryOption(string Qualifier, string Value, string? Color = null, string? DisplayOverride = null,
    string? FullName = null, bool IsAny = false)
{
    public string Prefix
    {
        get
        {
            var fieldName = IssueQuery.GetFieldName(Qualifier);
            if (fieldName is not null && Qualifier.TrimStart('-').StartsWith("field.", StringComparison.OrdinalIgnoreCase))
            {
                var negation = Qualifier.StartsWith('-', StringComparison.Ordinal) ? "-" : "";
                return negation + "field." + IssueQueryToken.Quote(fieldName) + ":";
            }

            return Qualifier + ":";
        }
    }

    public string DisplayValue
    {
        get
        {
            var name = IssueQuery.GetFieldName(Qualifier == "no" ? Value : Qualifier) ?? Qualifier switch
            {
                "created" => Localization.Issues.Created,
                "updated" => Localization.Issues.Updated,
                _ => null,
            };
            var value = DisplayOverride ?? Value;
            return name is null ? value : name + ": " + value;
        }
    }

    public string SuggestionValue
    {
        get
        {
            return Qualifier.TrimStart('-') == "no" ? Value : DisplayOverride ?? Value;
        }
    }

    public bool HasAdditionalTooltip
    {
        get
        {
            return FullName is not null && FullName != DisplayValue;
        }
    }

    public string Tooltip
    {
        get
        {
            return HasAdditionalTooltip ? FullName! : DisplayValue;
        }
    }

    public string Term
    {
        get
        {
            return Prefix + (IsAny ? "*" : IssueQueryToken.Quote(Value, IssueQuery.IsFieldQualifier(Qualifier) || Value == "*"));
        }
    }
}