// -----------------------------------------------------------------------
// <copyright file="QueryOption.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed record QueryOption(string Qualifier, string Value, string? Color = null, string? DisplayOverride = null,
    string? FullName = null, bool IsAny = false)
{
    public string Prefix
    {
        get
        {
            var fieldName = StructuredQueryEngine.GetFieldName(Qualifier);
            if (fieldName is not null && Qualifier.TrimStart('-').StartsWith("field.", StringComparison.OrdinalIgnoreCase))
            {
                var negation = Qualifier.StartsWith('-', StringComparison.Ordinal) ? "-" : "";
                return negation + "field." + QueryToken.Quote(fieldName) + ":";
            }

            return Qualifier + ":";
        }
    }

    public string DisplayValue
    {
        get
        {
            var name = StructuredQueryEngine.GetFieldName(Qualifier == "no" ? Value : Qualifier) ?? Qualifier switch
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
            var quoteField = StructuredQueryEngine.GetFieldName(Qualifier) is not null || Value == "*";
            return Prefix + (IsAny ? "*" : QueryToken.Quote(Value, quoteField));
        }
    }
}