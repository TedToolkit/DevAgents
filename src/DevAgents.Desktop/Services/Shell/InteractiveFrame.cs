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
    private static readonly ConditionalWeakTable<Compositor, InteractiveFrame> _signals = [];

    private readonly CompositionCustomVisual _signal;

    private readonly RenderWork _work = new();

    private volatile Thread? _renderer;

    private InteractiveFrame(Compositor compositor)
    {
        _signal = compositor.CreateCustomVisual(this);
    }

    public static void Request(Visual visual)
    {
        if (!OperatingSystem.IsWindows() || ElementComposition.GetElementVisual(visual)?.Compositor is not { } compositor)
        {
            return;
        }

        var signal = _signals.GetValue(compositor, static owner => new InteractiveFrame(owner));
        var rendered = compositor.RequestCompositionBatchCommitAsync().Rendered;

        // Boost the dedicated worker before the batch waits for it. An unattached custom
        // visual identifies the worker on the first frame and after a renderer restart.
        if (signal._renderer is { IsAlive: true, } thread)
        {
            _ = signal._work.RunAsync(rendered, thread);
            return;
        }

        signal._signal.SendHandlerMessage(rendered);
    }

    public override void OnMessage(object message)
    {
        var thread = Thread.CurrentThread;
        if (message is not Task rendered || thread.IsThreadPoolThread || Dispatcher.UIThread.CheckAccess())
        {
            return;
        }

        _renderer = thread;
        _ = _work.RunAsync(rendered, thread);
    }

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
    }

    /// <summary>Keep only the latest pending batch while an earlier one is drawing.</summary>
    internal sealed class RenderWork
    {
        private Task? _pending;

        public async Task RunAsync(Task rendered, Thread thread)
        {
            if (Interlocked.Exchange(ref _pending, rendered) is not null)
            {
                return;
            }

            while (true)
            {
                if (!rendered.IsCompleted)
                {
                    using var work = new UiWorkScope(thread);
                    if (work.IsActive)
                    {
                        // Use completion only as a lifetime signal. A hidden surface may never draw.
                        await rendered.WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    }
                }

                var next = Interlocked.CompareExchange(ref _pending, null, rendered);
                if (next == rendered)
                {
                    return;
                }

                rendered = next!;
            }
        }
    }
}