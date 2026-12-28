// -----------------------------------------------------------------------
// <copyright file="SearchTerm.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal abstract class SearchTerm<TRow>
{
    private readonly bool _negated;

    private readonly string[]? _labels;

    private readonly QueryDateFilter? _dateFilter;

    private readonly bool _isMe;

    private readonly string _normalizedLogin;

    protected SearchTerm(QueryToken token, StructuredQueryEngine engine)
    {
        _negated = token.Raw.Length > 1 && token.Raw[0] == '-';
        var qualifier = token.Qualifier.TrimStart('-').ToUpperInvariant();
        if (qualifier != "SORT" && engine.IsQualifier(qualifier) && token.Value.Length > 0)
        {
            Qualifier = qualifier;
            Value = token.Value;
        }
        else
        {
            Qualifier = "";
            Value = _negated ? token.Text[1..] : token.Text;
        }

        _labels = Qualifier == "LABEL" ? Value.Split(',') : null;
        _dateFilter = Qualifier is "CREATED" or "UPDATED" && QueryDateFilter.TryParse(Value, out var filter) ? filter : null;
        _isMe = Equal(Value, "@me");
        _normalizedLogin = Value.TrimStart('@');
        if (Qualifier == "NO" && engine.SupportsPresence(Value))
        {
            MissingField = Value.ToUpperInvariant();
        }

        IsPresence = token.IsAnyValue && engine.SupportsPresence(Qualifier) && !engine.IsFieldQualifier(Qualifier);
    }

    protected string Qualifier { get; }

    protected string Value { get; }

    private string? MissingField { get; }

    private bool IsPresence { get; }

    public string? IncludedProject
    {
        get
        {
            return Qualifier == "PROJECT" && !_negated ? Value : null;
        }
    }

    public bool NeedsReference
    {
        get
        {
            return Qualifier.Length == 0;
        }
    }

    public bool Matches(TRow row, in SearchFields fields, string? reference, string? currentLogin, string? projectPath)
    {
        var matches = IsPresence ? HasValue(row, fields, Qualifier) : Qualifier switch
        {
            "AUTHOR" => MatchesLogin(fields.Author?.Login, currentLogin),
            "ASSIGNEE" => MatchesAnyAccount(fields.Assignees, currentLogin),
            "LABEL" => MatchesAnyLabel(fields.Labels),
            "MILESTONE" => Equal(fields.Milestone?.Title, Value),
            "CREATED" => MatchesTimestamp(fields.Created),
            "UPDATED" => MatchesTimestamp(fields.Updated),
            "PROJECT" => Equal(projectPath, Value),
            "NO" => MissingField is not null && !HasValue(row, fields, MissingField),
            _ => MatchesSpecific(row, reference, currentLogin),
        };
        return matches != _negated;
    }

    protected abstract bool MatchesSpecific(TRow row, string? reference, string? currentLogin);

    protected abstract bool HasSpecificValue(TRow row, string qualifier);

    private bool HasValue(TRow row, in SearchFields fields, string qualifier)
    {
        return qualifier switch
        {
            "AUTHOR" => !string.IsNullOrWhiteSpace(fields.Author?.Login),
            "ASSIGNEE" => fields.Assignees.Count > 0,
            "LABEL" => fields.Labels.Count > 0,
            "MILESTONE" => fields.Milestone is not null,
            _ => HasSpecificValue(row, qualifier),
        };
    }

    protected bool MatchesAnyAccount(IReadOnlyList<NativeAccount> accounts, string? currentLogin)
    {
        foreach (var account in accounts)
        {
            if (MatchesLogin(account.Login, currentLogin))
            {
                return true;
            }
        }

        return false;
    }

    private bool MatchesAnyLabel(IReadOnlyList<NativeLabel> labels)
    {
        if (_labels is null)
        {
            return false;
        }

        foreach (var label in _labels)
        {
            foreach (var item in labels)
            {
                if (Equal(item.Name, label))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool MatchesTimestamp(DateTimeOffset? timestamp)
    {
        return timestamp is { } time && _dateFilter is { } filter
            && filter.Matches(DateOnly.FromDateTime(time.LocalDateTime));
    }

    private bool MatchesLogin(string? login, string? currentLogin)
    {
        return login is not null && Equal(login, _isMe ? currentLogin : _normalizedLogin);
    }

    protected bool Contains(string? text)
    {
        return text?.Contains(Value, StringComparison.OrdinalIgnoreCase) == true;
    }

    protected static bool Equal(string? left, string? right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}