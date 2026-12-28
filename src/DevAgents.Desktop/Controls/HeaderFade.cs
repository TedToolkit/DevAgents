// -----------------------------------------------------------------------
// <copyright file="HeaderFade.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

namespace DevAgents.Desktop.Controls;

/// <summary>Fades the live title and workspace actions without compositing old and new glyphs.</summary>
internal sealed class HeaderFade
{
    private Control? _title;

    private Control? _actions;

    internal void Begin(Control title, Control actions)
    {
        Finish();
        _title = title;
        _actions = actions;
        Advance(0);
    }

    internal void Advance(double progress)
    {
        if (_title is null || _actions is null)
        {
            return;
        }

        var opacity = Math.Clamp(progress * 1.25, 0, 1);
        _title.Opacity = opacity;
        _actions.Opacity = opacity;
    }

    internal void Finish()
    {
        Advance(1);
        _title = null;
        _actions = null;
    }
}