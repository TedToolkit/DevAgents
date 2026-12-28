// -----------------------------------------------------------------------
// <copyright file="DesktopUsagePopupProbe.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;

using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.SceneGraph;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using TUnit.Core.Executors;

namespace DevAgents.Tests;

internal sealed class DesktopUsagePopupProbe
{
    [Test]
    [Explicit]
    [SupportedOSPlatform("windows")]
    [STAThreadExecutor]
    public async Task MeasureUsagePopupAsync()
    {
        using var lifetime = new ClassicDesktopStyleApplicationLifetime() { ShutdownMode = ShutdownMode.OnExplicitShutdown, };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        var now = DateTimeOffset.UtcNow;
        var codex = new RuntimeFixture();
        codex.Snapshot = codex.Snapshot with
        {
            CatalogObservedAt = now,
            Usage = new(ObservationState.Current, now, [new("Codex", "Weekly", 40, 10080, now.AddDays(6)),],
                true, true, now, new(true, false, 3276.84m, false)),
        };
        codex.KnownProfiles =
        [
            new(Guid.NewGuid(), RuntimeKind.Codex, IsDefaultProfile: true),
            new(Guid.NewGuid(), RuntimeKind.Gemini, IsDefaultProfile: true),
        ];
        var gemini = new RuntimeFixture()
        {
            Kind = RuntimeKind.Gemini,
            Snapshot = new(RuntimeKind.Gemini, RuntimeConnection.Connected, "gemini", "dev@example.com",
                ObservationState.Current, now,
                [new("gemini-2.5-pro", "Gemini", [], null, true), new("claude-opus", "Claude Opus", ["low", "high",], "low", false),],
                new(ObservationState.Current, now,
                [
                    new("Gemini Models", "Weekly", 7, 10080, now.AddDays(6)),
                    new("Gemini Models", "5h", 6, 300, now.AddHours(4)),
                    new("Claude and GPT models", "Weekly", 59, 10080, now.AddDays(6)),
                    new("Claude and GPT models", "5h", 100, 300, now.AddHours(1)),
                ], true, true, now), null),
        };
        using var runtime = codex.CreateService(new RuntimeTestClock(now), null, gemini);
        using var appearance = new AppearanceFixture().CreateService();
        using var workspace = new WorkspaceFixture();
        using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, workspace.Service, appearance);
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State, model.ShortcutOverrides);
        await RunWindowAsync(lifetime, model).ConfigureAwait(false);
    }

    private static Task RunWindowAsync(ClassicDesktopStyleApplicationLifetime lifetime, WorkspaceViewModel model)
    {
        var window = new MainWindow() { DataContext = model, };
        lifetime.MainWindow = window;
        Task? run = null;
        window.Opened += (_, _) => run = MeasureAsync(window, model);
        window.Closed += (_, _) => lifetime.Shutdown();
        lifetime.Start([]);
        return run!;
    }

    private static async Task MeasureAsync(MainWindow window, WorkspaceViewModel model)
    {
        try
        {
            var button = window.StatusBar.FindControl<Button>("RuntimeUsageButton")!;
            var ready = Stopwatch.StartNew();
            while ((!button.IsEffectivelyVisible || model.UsagePopupSections.Count != 2 || !model.CanRefreshRuntime)
                && ready.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(100).ConfigureAwait(true);
            }

            await Assert.That(model.CanRefreshRuntime).IsTrue();
            await Assert.That(button.IsEffectivelyVisible).IsTrue();
            await Assert.That(model.UsagePopupSections.Count).IsEqualTo(2);
            await Assert.That(model.UsagePopupSections.Sum(section => section.Groups.Sum(group => group.Rows.Count))).IsEqualTo(5);
            var flyout = (WorkspaceFlyout)button.Flyout!;
            var panel = (StackPanel)flyout.Content!;
            var marker = new FrameMarker() { Width = 1, Height = 1, IsHitTestVisible = false, };
            ((Grid)panel.Children[0]).Children.Add(marker);
            var peer = new ButtonAutomationPeer(button);
            var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "TestResults", $"usage-{Guid.NewGuid():N}"));
            var samples = new List<string>() { "open,scale,milliseconds", };
            for (var index = 1; index <= 7; index++)
            {
                await Task.Delay(430).ConfigureAwait(true);
                var frame = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                marker.Frame = frame;
                marker.InvalidateVisual();
                var start = Stopwatch.GetTimestamp();
                peer.Invoke();
                var end = await frame.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(true);
                var elapsed = Stopwatch.GetElapsedTime(start, end).TotalMilliseconds;
                await Assert.That(flyout.IsOpen && panel.IsEffectivelyVisible).IsTrue();
                samples.Add(FormattableString.Invariant($"{index},{window.RenderScaling},{elapsed:F3}"));
                await Task.Delay(180).ConfigureAwait(true);
                if (index == 7)
                {
                    Capture(panel, window.RenderScaling, Path.Combine(directory.FullName, "usage.png"));
                }

                flyout.Hide();
                await Assert.That(flyout.IsOpen).IsFalse();
                await Assert.That(panel.IsEffectivelyVisible && TopLevel.GetTopLevel(panel) is not null).IsFalse();
            }

            await File.WriteAllLinesAsync(Path.Combine(directory.FullName, "samples.csv"), samples).ConfigureAwait(true);
            var footer = (Border)button.Parent!.Parent!;
            Capture(footer, window.RenderScaling, Path.Combine(directory.FullName, "normal.png"));
            await model.TogglePreferredProviderAsync(RuntimeKind.Codex).ConfigureAwait(true);
            await Task.Delay(200).ConfigureAwait(true);
            Capture(footer, window.RenderScaling, Path.Combine(directory.FullName, "codex.png"));
            await model.TogglePreferredProviderAsync(RuntimeKind.Gemini).ConfigureAwait(true);
            await Task.Delay(200).ConfigureAwait(true);
            Capture(footer, window.RenderScaling, Path.Combine(directory.FullName, "gemini.png"));
            await CaptureAssignmentsAsync(window, model, directory.FullName).ConfigureAwait(true);
        }
        finally
        {
            window.RequestExplicitExit();
        }
    }

    private static async Task CaptureAssignmentsAsync(MainWindow window, WorkspaceViewModel model, string directory)
    {
        var settings = new RuntimeSettingsView() { DataContext = model, };
        var host = new Window() { Content = settings, Width = 780, Height = 620, ShowInTaskbar = false, };
        host.Show(window);
        try
        {
            settings.SelectAgents();
            var role = model.ApplicationPrepareAgentRole;
            await Assert.That(role.Providers.Count).IsEqualTo(3);
            var gemini = role.Providers.Single(item => item.Pool == RuntimeQuotaPool.Gemini);
            var partner = role.Providers.Single(item => item.Pool == RuntimeQuotaPool.ClaudeAndGpt);
            gemini.SelectedModel = gemini.ModelOptions.Single();
            partner.SelectedModel = partner.ModelOptions.Single();
            await Task.Delay(350).ConfigureAwait(true);
            var row = settings.FindControl<SettingRow>("PrepareAgentAssignmentRow")!;
            Capture(row, host.RenderScaling, Path.Combine(directory, "assignments.png"));
        }
        finally
        {
            host.Close();
        }
    }

    private static void Capture(Control control, double scale, string path)
    {
        using var image = new RenderTargetBitmap(PixelSize.FromSize(control.Bounds.Size, scale), new Vector(96 * scale, 96 * scale));
        image.Render(control);
        image.Save(path, new PngBitmapEncoderOptions());
    }

    private sealed class FrameMarker : Control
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