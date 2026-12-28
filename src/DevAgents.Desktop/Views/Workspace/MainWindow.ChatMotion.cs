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
    private int _chatTransitionVersion;

    private void ChangeChatView(Control detail, Func<Control?> findOrigin, bool expanding, Action update)
    {
        FinishChatTransition();
        var layer = ChatTransitionLayer;
        var version = _chatTransitionVersion;
        var animate = !_closing && IsVisible && CanAnimateChat();
        layer.IsImage = ReferenceEquals(detail, ChatImageSurface);
        var nested = layer.IsImage && FullChatEditor.IsVisible;
        var origin = expanding ? findOrigin() : null;
        layer.Radius = ReferenceEquals(detail, ChatComposer) ? 12 : 8;
        if (animate)
        {
            ChatHeaderFade.Capture(HeaderSlot(nested), RenderScaling);
            ChatActionsFade.Capture(TitleBarActions, RenderScaling, alignRight: true);
        }

        CaptureEndpoint(expanding, expanding ? origin : detail, animate);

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
        }

        CaptureEndpoint(!expanding, expanding ? detail : origin, animate);

        var duration = expanding ? 250 : 300;
        if (layer.Compact is null || layer.Expanded is null)
        {
            duration = 0;
            ReleaseChatFrames();
        }

        var size = ChatMotionRoot.Bounds.Size;
        TimeSpan? start = null;
        if (duration > 0)
        {
            ChatHeaderFade.Begin(HeaderSlot(nested));
            ChatActionsFade.Begin(TitleBarActions);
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
                ChatHeaderFade.Advance(eased);
                ChatActionsFade.Advance(eased);
                layer.ShowFrame(expanding ? eased : 1 - eased);
            }
            else if (!expanding && elapsed < duration + 1000 && ChatAnchor(origin) is { Width: > 0, } current)
            {
                if (layer.Compact is not null)
                {
                    ReleaseChatFrames();
                }

                layer.Origin = current;
                var remaining = duration + 1000 - elapsed;
                layer.ShowFrame(0, animate ? Math.Min(1, remaining / 400) : 1);
            }
            else
            {
                FinishChatTransition();
                return;
            }

            RequestAnimationFrame(Tick);
        }
    }

    private void CaptureEndpoint(bool compact, Control? element, bool animate)
    {
        var bounds = ChatAnchor(element);
        if (compact)
        {
            ChatTransitionLayer.Origin = bounds;
            ChatTransitionLayer.Compact = animate ? ChatViewTransition.Capture(ChatMotionRoot, RenderScaling) : null;
        }
        else
        {
            ChatTransitionLayer.Destination = bounds;
            ChatTransitionLayer.Expanded = animate ? ChatViewTransition.Capture(ChatMotionRoot, RenderScaling) : null;
        }
    }

    private Rect ChatAnchor(Control? origin)
    {
        if (origin is not { IsEffectivelyVisible: true, } || origin.TranslatePoint(default, ChatMotionRoot) is not { } point)
        {
            return default;
        }

        var visible = new Rect(point, origin.Bounds.Size).Intersect(new Rect(ChatMotionRoot.Bounds.Size));
        foreach (var viewport in origin.GetVisualAncestors().OfType<Control>().Where(parent => parent.ClipToBounds))
        {
            if (viewport.TranslatePoint(default, ChatMotionRoot) is { } topLeft)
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

    private Control HeaderSlot(bool nested)
    {
        if (nested)
        {
            return ChatImageViewer.IsVisible ? ChatImageTitleBar : ChatEditorTitleBar;
        }

        return ExpandedChatTitleBar.IsVisible ? ExpandedChatTitleBar : TitleBarNavigation;
    }

    private void ReleaseChatFrames()
    {
        ChatHeaderFade.Finish();
        ChatActionsFade.Finish();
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
        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        return !OperatingSystem.IsWindows()
            || (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) && enabled != 0);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);
}