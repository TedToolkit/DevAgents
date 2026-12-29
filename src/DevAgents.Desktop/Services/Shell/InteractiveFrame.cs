// -----------------------------------------------------------------------
// <copyright file="InteractiveFrame.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace DevAgents.Desktop.Services;

/// <summary>Let the compositor finish an interactive frame under CPU contention.</summary>
internal sealed class InteractiveFrame : CompositionCustomVisualHandler
{
    private static readonly ConditionalWeakTable<Compositor, CompositionCustomVisual> _signals = [];

    public static void Request(Visual visual)
    {
        if (!OperatingSystem.IsWindows() || ElementComposition.GetElementVisual(visual)?.Compositor is not { } compositor)
        {
            return;
        }

        // Deliver the message on the compositor thread without inserting a visual into the window.
        var signal = _signals.GetValue(compositor, static owner => owner.CreateCustomVisual(new InteractiveFrame()));
        signal.SendHandlerMessage(compositor.RequestCompositionBatchCommitAsync().Rendered);
    }

    public override void OnMessage(object message)
    {
        if (message is not Task rendered || rendered.IsCompleted || Thread.CurrentThread.IsThreadPoolThread
            || Dispatcher.UIThread.CheckAccess() || Thread.CurrentThread.Priority != ThreadPriority.Normal)
        {
            return;
        }

        _ = FinishAsync(rendered);
    }

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
    }

    internal static async Task FinishAsync(Task rendered)
    {
        using var work = new UiWorkScope();

        // Treat the batch only as a lifetime signal. A hidden surface may never draw.
        await rendered.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}