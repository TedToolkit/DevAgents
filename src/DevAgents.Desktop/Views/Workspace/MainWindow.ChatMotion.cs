// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatMotion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private readonly HeaderFade _headerFade = new();

    private int _chatTransitionVersion;

    private void ChangeChatView(Control detail, Func<Control?> findOrigin, bool expanding, Action update)
    {
        FinishChatTransition();
        var layer = ChatTransitionLayer;
        var version = _chatTransitionVersion;
        var animate = !_closing && IsVisible && CanAnimateChat();
        layer.IsImage = ReferenceEquals(detail, ChatImageSurface);
        var origin = expanding ? findOrigin() : null;
        layer.Radius = ReferenceEquals(detail, ChatComposer) ? 12 : 8;
        if (expanding)
        {
            layer.Origin = ChatAnchor(origin);
            layer.Compact = animate ? ChatViewTransition.Capture(ChatMotionRoot, RenderScaling) : null;
        }
        else
        {
            // On collapse the live workspace already supplies the background.
            layer.Destination = ChatAnchor(detail);
            layer.Expanded = animate ? ChatViewTransition.Capture(ChatMotionRoot, RenderScaling) : null;
        }

        update();
        UpdateChatFocusMode();
        if (version != _chatTransitionVersion)
        {
            return;
        }

        if (_closing || !IsVisible)
        {
            FinishChatTransition();
            return;
        }

        ChatMotionRoot.UpdateLayout();
        if (!expanding)
        {
            origin = findOrigin();
            if (origin is { IsEffectivelyVisible: true, })
            {
                origin.BringIntoView();
                ChatMotionRoot.UpdateLayout();
            }

            layer.Origin = ChatAnchor(origin);
        }
        else
        {
            layer.Destination = ChatAnchor(detail);

            // Reveal the live viewer behind the moving thumbnail without a second workspace snapshot.
            layer.Thumbnail = animate && layer.IsImage ? _previewedChatImage?.Preview : null;
            layer.Expanded = animate && layer.Thumbnail is null ? ChatViewTransition.Capture(ChatMotionRoot, RenderScaling) : null;
        }

        var duration = expanding ? 250 : 300;
        if (!animate || (expanding && layer.Compact is null) || (layer.Expanded is null && layer.Thumbnail is null))
        {
            duration = 0;
            ReleaseChatFrames();
        }

        var size = ChatMotionRoot.Bounds.Size;
        TimeSpan? start = null;
        if (duration > 0)
        {
            _headerFade.Begin(HeaderSlot(), TitleBarActions);
            layer.ShowFrame(expanding ? 0 : 1);
        }

        RequestAnimationFrame(Tick);

        void Tick(TimeSpan now)
        {
            if (version != _chatTransitionVersion)
            {
                return;
            }

            start ??= now;
            var elapsed = (now - start.Value).TotalMilliseconds;
            if (!IsVisible || ChatMotionRoot.Bounds.Size != size)
            {
                FinishChatTransition();
                return;
            }

            if (elapsed < duration)
            {
                var fraction = elapsed / duration;
                var eased = fraction * fraction * (3 - (2 * fraction));
                _headerFade.Advance(eased);
                layer.ShowFrame(expanding ? eased : 1 - eased);
            }
            else if (!expanding && elapsed < duration + 1000 && ChatAnchor(origin) is { Width: > 0, } current)
            {
                if (layer.Expanded is not null)
                {
                    ReleaseChatFrames();
                }

                var remaining = duration + 1000 - elapsed;
                layer.ShowHighlight(current, animate ? Math.Min(1, remaining / 400) : 1);
            }
            else
            {
                FinishChatTransition();
                return;
            }

            RequestAnimationFrame(Tick);
        }
    }

    private Rect ChatAnchor(Control? origin)
    {
        if (origin is not { IsEffectivelyVisible: true, } || origin.TranslatePoint(default, ChatMotionRoot) is not { } point)
        {
            return default;
        }

        var visible = new Rect(point, origin.Bounds.Size).Intersect(new Rect(ChatMotionRoot.Bounds.Size));
        for (var viewport = origin.GetVisualParent(); viewport is not null; viewport = viewport.GetVisualParent())
        {
            if (viewport.ClipToBounds && viewport.TranslatePoint(default, ChatMotionRoot) is { } topLeft)
            {
                visible = visible.Intersect(new Rect(topLeft, viewport.Bounds.Size));
            }

            if (ReferenceEquals(viewport, ChatMotionRoot))
            {
                break;
            }
        }

        return visible.Width > 0 && visible.Height > 0 ? visible : default;
    }

    private Control HeaderSlot()
    {
        if (ChatImageViewer.IsVisible)
        {
            return ChatImageTitleBar;
        }

        if (ChatReaderTitleHost.IsVisible)
        {
            return ChatReaderTitleHost;
        }

        return ChatEditorTitleBar.IsVisible ? ChatEditorTitleBar : TitleBarNavigation;
    }

    private void ReleaseChatFrames()
    {
        _headerFade.Finish();
        ChatTransitionLayer.ReleaseFrames();
    }

    internal void FinishChatTransition()
    {
        _chatTransitionVersion++;
        ChatTransitionLayer.IsVisible = false;
        ReleaseChatFrames();
    }

    private static bool CanAnimateChat()
    {
        const uint getClientAreaAnimation = 0x1042;
        return !OperatingSystem.IsWindows()
            || (SystemParametersInfo(getClientAreaAnimation, 0, out var enabled, 0) && enabled != 0);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}