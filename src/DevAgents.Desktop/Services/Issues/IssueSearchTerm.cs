// -----------------------------------------------------------------------
// <copyright file="IssueSearchTerm.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class IssueSearchTerm : SearchTerm<ObservedIssue>
{
    private readonly IReadOnlyList<(string Value, bool Quoted)> _fieldValues;

    private readonly string? _fieldName;

    public IssueSearchTerm(QueryToken token)
        : base(token, IssueQuery.Engine)
    {
        _fieldName = StructuredQueryEngine.GetFieldName(Qualifier);
        _fieldValues = _fieldName is not null ? token.FieldValues() : [];
    }

    protected override bool MatchesSpecific(ObservedIssue row, string? reference, string? currentLogin)
    {
        var issue = row.Issue;
        return _fieldName is not null ? MatchesField(issue) : Qualifier switch
        {
            "TYPE" => Equal(issue.IssueType, Value),
            _ => MatchesText(issue, reference),
        };
    }

    protected override bool HasSpecificValue(ObservedIssue row, string qualifier)
    {
        var issue = row.Issue;
        return qualifier switch
        {
            "TYPE" => !string.IsNullOrWhiteSpace(issue.IssueType),
            _ => StructuredQueryEngine.GetFieldName(qualifier) is { } name && issue.Fields?.Any(field => Equal(field.Name, name)
                && !string.IsNullOrWhiteSpace(field.Value)) == true,
        };
    }

    private bool MatchesField(NativeIssue issue)
    {
        return issue.Fields?.Any(field => Equal(field.Name, _fieldName) && _fieldValues.Any(value =>
            !value.Quoted && value.Value == "*" ? !string.IsNullOrWhiteSpace(field.Value)
                : MatchesFieldValue(field, value.Value))) == true;
    }

    private static bool MatchesFieldValue(NativeIssueField field, string value)
    {
        if (Equal(field.Value, value))
        {
            return true;
        }

        return field.DataType switch
        {
            "number" => TryReadNumber(field.Value, out var number) && MatchesNumber(number, value),
            "date" => QueryDateFilter.TryParse(field.Value, out var date) && QueryDateFilter.TryParse(value, out var filter)
                && filter.Matches(date.First),
            _ => false,
        };
    }

    private static bool MatchesNumber(decimal actual, string filter)
    {
        var range = filter.IndexOf("..", StringComparison.Ordinal);
        if (range >= 0)
        {
            return TryReadNumber(filter[..range], out var first) && TryReadNumber(filter[(range + 2)..], out var last)
                && actual >= first && actual <= last;
        }

        var operand = filter.TrimStart('>', '<', '=');
        if (!TryReadNumber(operand, out var expected))
        {
            return false;
        }

        var result = actual.CompareTo(expected);
        return filter[..(filter.Length - operand.Length)] switch
        {
            ">" => result > 0,
            ">=" => result >= 0,
            "<" => result < 0,
            "<=" => result <= 0,
            "" or "=" => result == 0,
            _ => false,
        };
    }

    private static bool TryReadNumber(string text, out decimal value)
    {
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private bool MatchesText(NativeIssue issue, string? reference)
    {
        var number = issue.Number.ToString(CultureInfo.InvariantCulture);
        if (Value.StartsWith('#', StringComparison.Ordinal))
        {
            return Equal(reference, Value) || Equal("#" + number, Value);
        }

        return Contains(issue.Title) || Contains(issue.Body) || Contains(number) || Contains(reference)
            || Contains(issue.Author?.Login) || Contains(issue.IssueType) || issue.Labels.Any(item => Contains(item.Name))
            || issue.Fields?.Any(field => Contains(field.Name) || Contains(field.Value)) == true;
    }
}