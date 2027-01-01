// -----------------------------------------------------------------------
// <copyright file="SdlWindowChrome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Numerics;

using Hexa.NET.SDL3;

namespace DevAgents.ImGui.Controls;

/// <summary>Routes native move and resize gestures to SDL and leaves client controls to ImGui.</summary>
public sealed unsafe class SdlWindowChrome
{
    public const float HEIGHT = 44;

    public const float BUTTON_WIDTH = 34;

    private readonly SDLHitTest _hitTest;

    private SDLWindowPtr _window;

    private Vector2 _size;

    private float _scale;

    private float _dragStart;

    private float _rightInset;

    public SdlWindowChrome()
    {
        _hitTest = HitTest;
    }

    public bool Integrated { get; private set; }

    public bool Maximized { get; private set; }

    public float ControlsWidth
    {
        get
        {
            return Integrated ? 3 * BUTTON_WIDTH * _scale : 0;
        }
    }

    public void Layout(Vector2 size, float dragStart, float dragEnd)
    {
        _size = size;
        _dragStart = dragStart;
        _rightInset = size.X - dragEnd;
    }

    public void Minimize()
    {
        SDL.MinimizeWindow(_window);
    }

    public void ToggleMaximized()
    {
        if (Maximized)
        {
            SDL.RestoreWindow(_window);
            return;
        }

        SDL.MaximizeWindow(_window);
    }

    internal void Attach(SDLWindowPtr window, float scale)
    {
        _window = window;
        _scale = scale;
        Integrated = SDL.SetWindowHitTest(window, _hitTest, (void*)null);
        if (!Integrated && !SDL.SetWindowBordered(window, true))
        {
            throw new InvalidOperationException(SDL.GetErrorS());
        }

        Refresh();
    }

    internal void Refresh()
    {
        Maximized = (SDL.GetWindowFlags(_window) & (ulong)SDLWindowFlags.Maximized) != 0;
    }

#if DEBUG
    internal void CheckRegions()
    {
        if (!Integrated)
        {
            Expect(1, 1, SDLHitTestResult.Normal);
            return;
        }

        var middle = _size.X / 2;
        var center = _size.Y / 2;
        var right = _size.X - 1;
        var bottom = _size.Y - 1;
        var toolbar = HEIGHT * _scale / 2;
        Expect(1, 1, SDLHitTestResult.ResizeTopleft);
        Expect(middle, 1, SDLHitTestResult.ResizeTop);
        Expect(right, 1, SDLHitTestResult.ResizeTopright);
        Expect(right, center, SDLHitTestResult.ResizeRight);
        Expect(right, bottom, SDLHitTestResult.ResizeBottomright);
        Expect(middle, bottom, SDLHitTestResult.ResizeBottom);
        Expect(1, bottom, SDLHitTestResult.ResizeBottomleft);
        Expect(1, center, SDLHitTestResult.ResizeLeft);
        Expect(30 * _scale, toolbar, SDLHitTestResult.Normal);
        Expect(middle, toolbar, SDLHitTestResult.Draggable);
        Expect(middle, HEIGHT * _scale, SDLHitTestResult.Normal);
        Expect(_size.X - ControlsWidth - (24 * _scale), toolbar, SDLHitTestResult.Normal);
        for (var i = 0; i < 3; i++)
        {
            Expect(_size.X - ((i + 0.5f) * BUTTON_WIDTH * _scale), toolbar, SDLHitTestResult.Normal);
        }

        void Expect(float x, float y, SDLHitTestResult expected)
        {
            var result = Region(x, y);
            if (result == expected)
            {
                return;
            }

            throw new InvalidOperationException($"Hit test at ({x}, {y}) returned {result}, expected {expected}.");
        }
    }
#endif

    private SDLHitTestResult Region(float x, float y)
    {
        if (!Integrated || x < 0 || y < 0 || x >= _size.X || y >= _size.Y)
        {
            return SDLHitTestResult.Normal;
        }

        if (!Maximized)
        {
            var edge = 5 * _scale;
            var corner = 12 * _scale;
            var left = x < edge;
            var right = x >= _size.X - edge;
            var top = y < edge;
            var bottom = y >= _size.Y - edge;
            if (left || right || top || bottom)
            {
                return ResizeRegion(x, y, corner, left, right, top);
            }
        }

        return y < HEIGHT * _scale && x >= _dragStart && x < _size.X - _rightInset
            ? SDLHitTestResult.Draggable : SDLHitTestResult.Normal;
    }

    private SDLHitTestResult ResizeRegion(float x, float y, float corner, bool left, bool right, bool top)
    {
        if (y < corner && x < corner)
        {
            return SDLHitTestResult.ResizeTopleft;
        }

        if (y < corner && x >= _size.X - corner)
        {
            return SDLHitTestResult.ResizeTopright;
        }

        if (y >= _size.Y - corner && x < corner)
        {
            return SDLHitTestResult.ResizeBottomleft;
        }

        if (y >= _size.Y - corner && x >= _size.X - corner)
        {
            return SDLHitTestResult.ResizeBottomright;
        }

        if (left || right)
        {
            return left ? SDLHitTestResult.ResizeLeft : SDLHitTestResult.ResizeRight;
        }

        return top ? SDLHitTestResult.ResizeTop : SDLHitTestResult.ResizeBottom;
    }

    private SDLHitTestResult HitTest(SDLWindow* window, SDLPoint* point, void* data)
    {
        return Region(point->X, point->Y);
    }
}