// -----------------------------------------------------------------------
// <copyright file="ScopeDiagnostic.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record ScopeDiagnostic(DiagnosticSeverity Severity, string Message)
{
    public bool IsError
    {
        get
        {
            return Severity == DiagnosticSeverity.Error;
        }
    }

    public bool IsWarning
    {
        get
        {
            return Severity == DiagnosticSeverity.Warning;
        }
    }

    public bool IsInfo
    {
        get
        {
            return Severity == DiagnosticSeverity.Info;
        }
    }
}