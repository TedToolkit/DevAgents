// -----------------------------------------------------------------------
// <copyright file="DesktopShortcutItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record DesktopShortcutItem(
    DesktopShortcutId Id,
    string Label,
    string DisplayGesture,
    IReadOnlyList<DesktopShortcutKeyToken> DisplayTokens,
    bool IsAssigned,
    bool IsCustomized,
    bool IsRecording)
{
    public bool ShowKeyTokens
    {
        get
        {
            return !IsRecording && IsAssigned && DisplayTokens.Count > 0;
        }
    }
}