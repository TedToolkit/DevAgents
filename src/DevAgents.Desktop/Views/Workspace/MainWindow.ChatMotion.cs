// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatMotion.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private Control? _movingChatSurface;

    private void ChangeChatView(Control surface, Control? origin, bool expanding, Action update)
    {
        FinishChatTransition();
        ChatTransitionLayer.Source = CaptureChatSurface();
        var snapshot = ChatTransitionLayer.Source;
        var anchor = expanding ? ChatAnchor(origin) : default;
        update();
        UpdateChatFocusMode();
        if (snapshot is null)
        {
            return;
        }

        // Only the outgoing frame is frozen. Focus, shortcuts and the underlying layout switch immediately.
        ChatTransitionLayer.ZIndex = expanding ? -1 : 1;
        ChatTransitionLayer.IsVisible = true;
        OpenWorkspaceSurface.UpdateLayout();
        if (!expanding)
        {
            anchor = ChatAnchor(origin);
        }

        var moving = expanding ? surface : ChatTransitionLayer;
        _movingChatSurface = moving;
        var size = moving.Bounds.Size;
        var transform = new MatrixTransform();
        moving.RenderTransform = transform;
        TimeSpan? start = null;
        ApplyFrame(0);
        RequestAnimationFrame(Tick);

        void Tick(TimeSpan now)
        {
            if (!ReferenceEquals(ChatTransitionLayer.Source, snapshot))
            {
                return;
            }

            start ??= now;
            var progress = (now - start.Value).TotalMilliseconds / 210;
            if (progress >= 1 || moving.Bounds.Size != size)
            {
                FinishChatTransition();
                return;
            }

            ApplyFrame(progress);
            RequestAnimationFrame(Tick);
        }

        void ApplyFrame(double progress)
        {
            var eased = progress * progress * (3 - (2 * progress));
            var zoom = expanding ? eased : 1 - eased;
            transform.Matrix = ChatZoomTransform(size, anchor, zoom);
            moving.Opacity = anchor == default ? zoom : Math.Min(1, zoom * 5);
        }
    }

    internal static Matrix ChatZoomTransform(in Size size, in Rect anchor, double zoom)
    {
        if (anchor == default || size.Width <= 0 || size.Height <= 0)
        {
            return Matrix.Identity;
        }

        var scale = Math.Min(anchor.Width / size.Width, anchor.Height / size.Height);
        var offset = anchor.Center - new Rect(size).Center;
        var factor = scale + ((1 - scale) * zoom);
        return Matrix.CreateScale(factor, factor)
            * Matrix.CreateTranslation(offset.X * (1 - zoom), offset.Y * (1 - zoom));
    }

    private Rect ChatAnchor(Control? origin)
    {
        if (origin is not { IsEffectivelyVisible: true, } || origin.TranslatePoint(default, OpenWorkspaceSurface) is not { } point)
        {
            return default;
        }

        var visible = new Rect(point, origin.Bounds.Size).Intersect(new Rect(OpenWorkspaceSurface.Bounds.Size));
        foreach (var viewport in origin.GetVisualAncestors().OfType<ScrollContentPresenter>())
        {
            if (viewport.TranslatePoint(default, OpenWorkspaceSurface) is { } topLeft)
            {
                visible = visible.Intersect(new Rect(topLeft, viewport.Bounds.Size));
            }
        }

        return visible.Width > 0 && visible.Height > 0 ? visible : default;
    }

    private RenderTargetBitmap? CaptureChatSurface()
    {
        var size = OpenWorkspaceSurface.Bounds.Size;
        if (_closing || !IsVisible || size.Width <= 0 || size.Height <= 0 || !CanAnimateChat())
        {
            return null;
        }

        // Bound the temporary texture even on high-DPI or very large displays.
        var scale = Math.Min(RenderScaling, Math.Min(1920 / size.Width, 1200 / size.Height));
        var snapshot = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
        try
        {
            snapshot.Render(OpenWorkspaceSurface);
            return snapshot;
        }
        catch (InvalidOperationException)
        {
            snapshot.Dispose();
            return null;
        }
    }

    internal void FinishChatTransition()
    {
        if (_movingChatSurface is not { } moving)
        {
            return;
        }

        _movingChatSurface = null;
        moving.RenderTransform = null;
        moving.Opacity = 1;
        var snapshot = ChatTransitionLayer.Source as RenderTargetBitmap;
        ChatTransitionLayer.Source = null;
        ChatTransitionLayer.IsVisible = false;
        snapshot?.Dispose();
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