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
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class NativeInteractionRecorder
{
    private readonly FrameMarker _marker = NewMarker();

    private readonly List<string> _samples = ["interaction,iteration,scale,elapsedMs,dispatchMs,x,y,width,height,outcome",];

    private readonly List<string> _milestones = ["interaction,iteration,readyMs,recordedMs,drawnMs",];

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

    public bool IndependentInput { get; init; }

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
        File.WriteAllLines(Path.Combine(_directory, "milestones.csv"), _milestones);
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
        var timing = new FrameTiming();
        long readyAt = 0;
        try
        {
            invoke();
            dispatched = Stopwatch.GetTimestamp();
            await UntilAsync(ready, name).ConfigureAwait(true);
            readyAt = Stopwatch.GetTimestamp();
            if (popupContent is not null)
            {
                var panel = popupContent();
                target = panel;
                popup = panel.Children.OfType<Grid>().FirstOrDefault() ?? panel;
                popup.Children.Add(marker);
            }

            var frame = new TaskCompletionSource<long>(timing, TaskCreationOptions.RunContinuationsAsynchronously);
            marker.Frame = frame;
            marker.InvalidateVisual();
            var end = await frame.Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(true);
            if (!ready())
            {
                throw new InvalidOperationException($"Transient result for {name}");
            }

            RecordMilestones();
            Record(name, start, dispatched, end, target ?? _window, "ok");
        }
        catch (Exception error)
        {
            RecordMilestones();
            Record(name, start, dispatched, Stopwatch.GetTimestamp(), target ?? _window, error.GetType().Name);
            Save();
            throw new InvalidOperationException($"Native interaction failed: {name}", error);
        }
        finally
        {
            marker.Frame = null;
            popup?.Children.Remove(marker);
        }

        void RecordMilestones()
        {
            // A timeout can happen after model readiness or after UI recording.
            // Preserve missing milestones instead of substituting the timeout.
            double? Elapsed(long timestamp)
            {
                return timestamp == 0 ? null : Stopwatch.GetElapsedTime(start, timestamp).TotalMilliseconds;
            }

            _milestones.Add(FormattableString.Invariant(
                $"{name},{Iteration},{Elapsed(readyAt):F3},{Elapsed(timing.Recorded == 0 ? timing.FirstRecorded : timing.Recorded):F3},{Elapsed(timing.Drawn):F3}"));
        }
    }

    /// <summary>Post input independently of layout. Intermediate updates may share a draw.</summary>
    public async Task ScrollContinuouslyAsync(string name, ScrollViewer scroll, ItemsControl list)
    {
        const int steps = 30;
        const int distance = 36;
        var timings = Enumerable.Range(0, steps).Select(static _ => new FrameTiming()).ToArray();
        var frames = timings.Select(static timing =>
            new TaskCompletionSource<long>(timing, TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var removed = 0;
        var children = ((ILogical)list).LogicalChildren;
        children.CollectionChanged += CountRemoved;
        var posted = new long[steps];
        var dispatched = new long[steps];
        var sentGC = new CollectionSample[steps];
        var receivedGC = new CollectionSample[steps];
        var paused = GC.GetTotalPauseDuration();
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        try
        {
            if (IndependentInput)
            {
                // A pool timer can be starved by the same work as the application. Keep
                // the original producer as a separate stress case and record both clocks.
                await Task.Factory.StartNew(SendIndependently, CancellationToken.None, TaskCreationOptions.LongRunning,
                    TaskScheduler.Default).ConfigureAwait(true);
            }
            else
            {
                await Task.Run(SendFromPoolAsync).ConfigureAwait(true);
            }

            var end = await frames[^1].Task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(true);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var pause = GC.GetTotalPauseDuration() - paused;
            if (scroll.Offset.Y < steps * distance || dispatched.Contains(0L))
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

            // Keep scheduling delay, dispatcher backlog and coalesced draws distinct.
            var inputs = Enumerable.Range(0, steps).Select(i =>
            {
                var sent = Stopwatch.GetElapsedTime(start, posted[i]).TotalMilliseconds;
                var queued = Stopwatch.GetElapsedTime(posted[i], dispatched[i]).TotalMilliseconds;
                return FormattableString.Invariant($"{name},{Iteration},{i},{sent:F3},{queued:F3}");
            });
            await File.AppendAllLinesAsync(Path.Combine(_directory, "input.csv"), inputs).ConfigureAwait(true);

            // One pause may overlap many queued inputs. Do not sum these intervals across inputs.
            var collections = Enumerable.Range(0, steps).Select(i =>
            {
                var delta = receivedGC[i].Since(sentGC[i]);
                return FormattableString.Invariant(
                    $"{name},{Iteration},{i},{delta.Pause.TotalMilliseconds:F3},{delta.Gen0},{delta.Gen1},{delta.Gen2}");
            });
            await File.AppendAllLinesAsync(Path.Combine(_directory, "collections.csv"), collections).ConfigureAwait(true);

            var stages = Enumerable.Range(0, steps).Where(i => frames[i].Task.IsCompletedSuccessfully).Select(i =>
            {
                var timing = timings[i];
                var offset = Stopwatch.GetElapsedTime(dispatched[i], timing.OffsetSet).TotalMilliseconds;
                var prepare = Stopwatch.GetElapsedTime(timing.OffsetSet, timing.Recorded).TotalMilliseconds;
                var render = Stopwatch.GetElapsedTime(timing.Recorded, timing.Drawn).TotalMilliseconds;
                var gc = timing.Collections.Since(receivedGC[i]);
                return FormattableString.Invariant(
                    $"{name},{Iteration},{i},{offset:F3},{prepare:F3},{render:F3},{gc.Pause.TotalMilliseconds:F3},{timing.Priority},{gc.Gen0},{gc.Gen1},{gc.Gen2}");
            });
            await File.AppendAllLinesAsync(Path.Combine(_directory, "stages.csv"), stages).ConfigureAwait(true);

            // A newer offset can replace a pending one before the compositor draws it.
            // Charge each post up to the first marker that includes or supersedes it.
            var responses = new string[steps];
            var shown = steps - 1;
            for (var i = steps - 1; i >= 0; i--)
            {
                if (frames[i].Task.IsCompletedSuccessfully)
                {
                    shown = i;
                }

                var late = Stopwatch.GetElapsedTime(start, posted[i]).TotalMilliseconds - (i * 16);
                var response = Stopwatch.GetElapsedTime(posted[i], timings[shown].Drawn).TotalMilliseconds;
                responses[i] = FormattableString.Invariant($"{name},{Iteration},{i},{shown},{late:F3},{response:F3}");
            }

            await File.AppendAllLinesAsync(Path.Combine(_directory, "response.csv"), responses).ConfigureAwait(true);
            var clock = FormattableString.Invariant($"{name},{Iteration},{start},{Stopwatch.Frequency}");
            await File.AppendAllLinesAsync(Path.Combine(_directory, "clock.csv"), [clock,]).ConfigureAwait(true);
            var pressure = FormattableString.Invariant($"{name},{Iteration},{bytes},{pause.TotalMilliseconds:F3},{removed}");
            await File.AppendAllLinesAsync(Path.Combine(_directory, "pressure.csv"), [pressure,]).ConfigureAwait(true);
        }
        catch (TimeoutException)
        {
            // Capture the partial burst before unwinding. A missing draw can follow a complete dispatch.
            var stopped = Stopwatch.GetTimestamp();
            var pauseMs = (GC.GetTotalPauseDuration() - paused).TotalMilliseconds;
            var handled = dispatched.Count(static timestamp => timestamp != 0);
            var drawn = frames.Count(static frame => frame.Task.IsCompletedSuccessfully);
            var timeout = FormattableString.Invariant($"{name},{Iteration},{handled},{drawn},{pauseMs:F3}");
            Record(name + "-burst", start, start, stopped, scroll, "TimeoutException");
            Save();
            await File.AppendAllLinesAsync(Path.Combine(_directory, "timeouts.csv"), [timeout,]).ConfigureAwait(true);
            throw;
        }
        finally
        {
            children.CollectionChanged -= CountRemoved;
            _marker.Frame = null;
        }

        TimeSpan Remaining(int index)
        {
            return TimeSpan.FromMilliseconds(index * 16) - Stopwatch.GetElapsedTime(start);
        }

        async Task SendFromPoolAsync()
        {
            for (var i = 0; i < steps; i++)
            {
                var remaining = Remaining(i);
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining).ConfigureAwait(false);
                }

                Post(i);
            }
        }

        void SendIndependently()
        {
            using var work = new UiWorkScope();
            for (var i = 0; i < steps; i++)
            {
                var remaining = Remaining(i);
                if (remaining > TimeSpan.Zero)
                {
                    Thread.Sleep(remaining);
                }

                Post(i);
            }
        }

        void Post(int index)
        {
            sentGC[index] = CollectionSample.Read();
            posted[index] = Stopwatch.GetTimestamp();
            Dispatcher.UIThread.Post(() =>
            {
                dispatched[index] = Stopwatch.GetTimestamp();
                receivedGC[index] = CollectionSample.Read();
                scroll.Offset = new(0, (index + 1) * distance);
                timings[index].OffsetSet = Stopwatch.GetTimestamp();
                _marker.Frame = frames[index];
                _marker.InvalidateVisual();
            }, DispatcherPriority.Input);
        }

        void CountRemoved(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
        {
            removed += args.OldItems?.Count ?? 0;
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

    private readonly record struct CollectionSample(TimeSpan Pause, int Gen0, int Gen1, int Gen2)
    {
        public static CollectionSample Read()
        {
            return new(GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        }

        public CollectionSample Since(in CollectionSample earlier)
        {
            return new(Pause - earlier.Pause, Gen0 - earlier.Gen0, Gen1 - earlier.Gen1, Gen2 - earlier.Gen2);
        }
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

            if (frame.Task.AsyncState is FrameTiming { FirstRecorded: 0, } timing)
            {
                timing.FirstRecorded = Stopwatch.GetTimestamp();
            }

            context.Custom(new FrameDraw(frame));
        }
    }

    private sealed class FrameTiming
    {
        public long OffsetSet { get; set; }

        public long FirstRecorded { get; set; }

        public long Recorded { get; set; }

        public long Drawn { get; set; }

        public CollectionSample Collections { get; set; }

        public ThreadPriority Priority { get; set; }
    }

    private sealed class FrameDraw(TaskCompletionSource<long> frame) : ICustomDrawOperation
    {
        private readonly long _recorded = Stopwatch.GetTimestamp();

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
            var now = Stopwatch.GetTimestamp();
            if (frame.Task.AsyncState is FrameTiming { Drawn: 0, } timing)
            {
                timing.Recorded = _recorded;
                timing.Drawn = now;
                timing.Collections = CollectionSample.Read();
                timing.Priority = Thread.CurrentThread.Priority;
            }

            frame.TrySetResult(now);
        }

        public void Dispose()
        {
        }
    }
}