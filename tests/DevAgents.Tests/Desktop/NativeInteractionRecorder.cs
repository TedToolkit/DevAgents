// -----------------------------------------------------------------------
// <copyright file="NativeInteractionRecorder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevAgents.Tests;

internal sealed class NativeInteractionRecorder
{
    private readonly FrameMarker _marker = NewMarker();

    private readonly List<string> _samples = ["interaction,iteration,scale,elapsedMs,dispatchMs,x,y,width,height,outcome",];

    private readonly string _directory;

    private readonly Window _window;

    private string[] _startup = [];

    public NativeInteractionRecorder(Window window, Panel root)
    {
        _window = window;
        var path = Path.Combine(AppContext.BaseDirectory, "TestResults", $"desktop-{Guid.NewGuid():N}");
        _directory = Directory.CreateDirectory(path).FullName;
        root.Children.Add(_marker);
    }

    public int Iteration { get; set; } = 1;

    public void RecordStartup(long start, long model, long app, long window)
    {
        long[] phases = [start, model, app, window,];
        string[] labels = ["model", "app", "window",];
        var durations = labels.Select((label, i) =>
            FormattableString.Invariant($"{label},{Stopwatch.GetElapsedTime(phases[i], phases[i + 1]).TotalMilliseconds:F3}"));
        _startup = durations.ToArray();
    }

    public void RecordList(string name, ItemsControl list)
    {
        if (list.ItemsPanelRoot is not VirtualizingStackPanel panel)
        {
            return;
        }

        var count = panel.GetVisualDescendants().Count();
        var details = $"{name},{panel.CacheLength},{panel.FirstRealizedIndex},{panel.LastRealizedIndex},{count}";
        File.AppendAllLines(Path.Combine(_directory, "panels.csv"), [details,]);
    }

    public void Save()
    {
        File.WriteAllLines(Path.Combine(_directory, "startup.csv"), _startup);
        File.WriteAllLines(Path.Combine(_directory, "samples.csv"), _samples);
    }

    public void Capture(string name, Control control)
    {
        var scale = _window.RenderScaling;
        using var image = new RenderTargetBitmap(PixelSize.FromSize(control.Bounds.Size, scale), new Vector(96 * scale, 96 * scale));
        image.Render(control);
        image.Save(Path.Combine(_directory, name + ".png"), new PngBitmapEncoderOptions());
    }

    public async Task MeasureAsync(string name, Action invoke, Func<bool> ready, Control? target = null,
        Panel? popup = null, long? since = null, Func<Panel>? popupContent = null)
    {
        var marker = popup is null && popupContent is null ? _marker : NewMarker();
        popup?.Children.Add(marker);
        var start = since ?? Stopwatch.GetTimestamp();
        var dispatched = start;
        try
        {
            invoke();
            dispatched = Stopwatch.GetTimestamp();
            await UntilAsync(ready, name).ConfigureAwait(true);
            if (popupContent is not null)
            {
                var panel = popupContent();
                target = panel;
                popup = panel.Children.OfType<Grid>().FirstOrDefault() ?? panel;
                popup.Children.Add(marker);
            }

            var frame = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            marker.Frame = frame;
            marker.InvalidateVisual();
            var end = await frame.Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(true);
            if (!ready())
            {
                throw new InvalidOperationException($"Transient result for {name}");
            }

            Record(name, start, dispatched, end, target ?? _window, "ok");
        }
        catch (Exception error)
        {
            Record(name, start, dispatched, Stopwatch.GetTimestamp(), target ?? _window, error.GetType().Name);
            Save();
            throw new InvalidOperationException($"Native interaction failed: {name}", error);
        }
        finally
        {
            marker.Frame = null;
            popup?.Children.Remove(marker);
        }
    }

    /// <summary>Post input independently of layout. Intermediate updates may share a draw.</summary>
    public async Task ScrollContinuouslyAsync(string name, ScrollViewer scroll)
    {
        const int steps = 30;
        const int distance = 36;
        var frames = Enumerable.Range(0, steps).Select(_ =>
            new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var start = Stopwatch.GetTimestamp();
        try
        {
            await Task.Run(async () =>
            {
                for (var i = 0; i < steps; i++)
                {
                    var index = i;
                    var remaining = TimeSpan.FromMilliseconds(i * 16) - Stopwatch.GetElapsedTime(start);
                    if (remaining > TimeSpan.Zero)
                    {
                        await Task.Delay(remaining).ConfigureAwait(false);
                    }

                    Dispatcher.UIThread.Post(() =>
                    {
                        scroll.Offset = new(0, (index + 1) * distance);
                        _marker.Frame = frames[index];
                        _marker.InvalidateVisual();
                    }, DispatcherPriority.Input);
                }
            }).ConfigureAwait(true);

            var end = await frames[^1].Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(true);
            if (scroll.Offset.Y < steps * distance)
            {
                throw new InvalidOperationException($"Incomplete scroll for {name}");
            }

            var previous = start;
            var gaps = new List<double>();
            foreach (var frame in frames)
            {
                if (frame.Task.IsCompletedSuccessfully)
                {
                    var draw = await frame.Task.ConfigureAwait(true);
                    gaps.Add(Stopwatch.GetElapsedTime(previous, draw).TotalMilliseconds);
                    previous = draw;
                }
            }

            Record(name + "-burst", start, start, end, scroll, "ok");
            var times = gaps.Select(ms => ms.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
            var line = $"{name},{Iteration},{string.Join(' ', times)}";
            await File.AppendAllLinesAsync(Path.Combine(_directory, "draws.csv"), [line,]).ConfigureAwait(true);
        }
        finally
        {
            _marker.Frame = null;
        }
    }

    public static async Task UntilAsync(Func<bool> ready, string name)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(8))
            {
                throw new TimeoutException(name);
            }

            await Task.Delay(5).ConfigureAwait(true);
        }
    }

    private void Record(string name, long start, long dispatched, long end, Control target, string outcome)
    {
        var elapsed = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
        var synchronous = Stopwatch.GetElapsedTime(start, dispatched).TotalMilliseconds;
        var bounds = target.Bounds;
        var position = target.TranslatePoint(default, _window) ?? bounds.Position;
        var scale = _window.RenderScaling;
        var timing = FormattableString.Invariant($"{name},{Iteration},{scale},{elapsed:F3},{synchronous:F3}");
        _samples.Add(FormattableString.Invariant(
            $"{timing},{position.X:F1},{position.Y:F1},{bounds.Width:F1},{bounds.Height:F1},{outcome}"));
    }

    private static FrameMarker NewMarker()
    {
        return new() { Width = 1, Height = 1, IsHitTestVisible = false, };
    }

    internal sealed class FrameMarker : Control
    {
        public TaskCompletionSource<long>? Frame { get; set; }

        [SuppressMessage("Reliability", "CA2000", Justification = "Avalonia owns and disposes each submitted draw operation.")]
        public override void Render(DrawingContext context)
        {
            if (Frame is not { } frame)
            {
                return;
            }

            context.Custom(new FrameDraw(frame));
        }
    }

    private sealed class FrameDraw(TaskCompletionSource<long> frame) : ICustomDrawOperation
    {
        public Rect Bounds { get; } = new(0, 0, 1, 1);

        public bool HitTest(Point p)
        {
            return false;
        }

        public bool Equals(ICustomDrawOperation? other)
        {
            return false;
        }

        public void Render(ImmediateDrawingContext context)
        {
            frame.TrySetResult(Stopwatch.GetTimestamp());
        }

        public void Dispose()
        {
        }
    }
}