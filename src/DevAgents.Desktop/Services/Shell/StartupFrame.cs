// -----------------------------------------------------------------------
// <copyright file="StartupFrame.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace DevAgents.Desktop.Services;

/// <summary>Cover the first window draw without changing the scheduler for later scrolling.</summary>
internal sealed class StartupFrame : CompositionCustomVisualHandler
{
    public static void Request(Visual visual)
    {
        if (!OperatingSystem.IsWindows() || ElementComposition.GetElementVisual(visual)?.Compositor is not { } compositor)
        {
            return;
        }

        // The message runs on the compositor that owns this window. No worker or
        // visual needs to be retained by the application after the opening batch.
        var signal = compositor.CreateCustomVisual(new StartupFrame());
        signal.SendHandlerMessage(compositor.RequestCompositionBatchCommitAsync().Rendered);
    }

    public override void OnMessage(object message)
    {
        if (message is not Task rendered || Thread.CurrentThread.IsThreadPoolThread || Dispatcher.UIThread.CheckAccess())
        {
            return;
        }

        _ = CoverAsync(rendered);
    }

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
    }

    internal static async Task CoverAsync(Task rendered)
    {
        using var work = new UiWorkScope();
        if (!work.IsActive || rendered.IsCompleted)
        {
            return;
        }

        // A hidden or closed window may never complete its opening batch.
        await rendered.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}