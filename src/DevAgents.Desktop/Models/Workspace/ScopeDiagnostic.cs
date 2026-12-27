// -----------------------------------------------------------------------
// <copyright file="ScopeDiagnostic.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ScopeDiagnostic(DiagnosticSeverity Severity, string Message, string? SourceName = null,
    string? SourceFullName = null, MaterialIconKind? SourceIcon = null, Bitmap? SourceAvatar = null)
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

    public string? SourceTooltip
    {
        get
        {
            return SourceFullName ?? SourceName;
        }
    }

    public bool HasSource
    {
        get
        {
            return SourceName is not null;
        }
    }

    public MaterialIconKind DisplaySourceIcon
    {
        get
        {
            return SourceIcon ?? MaterialIconKind.SourceRepository;
        }
    }
}