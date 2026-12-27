// -----------------------------------------------------------------------
// <copyright file="DiagnosticState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed class DiagnosticState
{
    private readonly Dictionary<string, ScopeDiagnostic> _actions = [];

    public IReadOnlyCollection<ScopeDiagnostic> Actions
    {
        get
        {
            return _actions.Values;
        }
    }

    public bool MatchesAction(string source, string message)
    {
        return _actions.TryGetValue(source, out var action) && action.Message == message;
    }

    public bool SetAction(string source, string? message, DiagnosticSeverity severity)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return _actions.Remove(source);
        }

        var diagnostic = new ScopeDiagnostic(severity, message);
        if (_actions.GetValueOrDefault(source) == diagnostic)
        {
            return false;
        }

        _actions[source] = diagnostic;
        return true;
    }

    public void Clear()
    {
        _actions.Clear();
    }
}