// -----------------------------------------------------------------------
// <copyright file="HeaderCrossFade.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace DevAgents.Desktop.Controls;

/// <summary>Fades a header slot without delaying layout or intercepting title bar input.</summary>
internal sealed class HeaderCrossFade : Canvas
{
    private readonly Image _previous = new() { IsVisible = false, };

    private Control? _current;

    public HeaderCrossFade()
    {
        IsHitTestVisible = false;
        Children.Add(_previous);
    }

    internal void Capture(Control outgoing, double scaling, bool alignRight = false)
    {
        if (!outgoing.IsEffectivelyVisible || outgoing.TranslatePoint(default, this) is not { } offset)
        {
            return;
        }

        _previous.Width = outgoing.Bounds.Width;
        _previous.Height = outgoing.Bounds.Height;
        if (alignRight)
        {
            SetRight(_previous, 0);
        }
        else
        {
            SetLeft(_previous, offset.X);
        }

        SetTop(_previous, offset.Y);
        _previous.Source = ChatViewTransition.Capture(outgoing, scaling);
        _previous.IsVisible = _previous.Source is not null;
    }

    internal void Begin(Control incoming)
    {
        _current = incoming;
        Advance(0);
    }

    internal void Advance(double progress)
    {
        _previous.Opacity = Math.Max(0, 1 - (progress * 2));
        if (_current is null)
        {
            return;
        }

        _current.Opacity = Math.Clamp((progress - 0.25) * 1.5, 0, 1);
    }

    internal void Finish()
    {
        if (_current is not null)
        {
            _current.Opacity = 1;
            _current = null;
        }

        var old = _previous.Source as RenderTargetBitmap;
        _previous.IsVisible = false;
        _previous.Source = null;
        old?.Dispose();
    }
}