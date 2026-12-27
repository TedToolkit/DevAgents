// -----------------------------------------------------------------------
// <copyright file="DesktopDiagnosticsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Activity;
using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Diagnostics;

namespace DevAgents.Tests;

internal sealed class DesktopDiagnosticsTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task CaptureDiagnosticsButtonAndViewModelCaptureSnapshotInHeadlessWindowAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-desktop-diag-{Guid.NewGuid():N}");
        var logsDir = Path.Combine(root, "logs");
        var diagDir = Path.Combine(root, "diagnostics");
        var activityPath = Path.Combine(root, "activity.json");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            Directory.CreateDirectory(logsDir);
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 27, 14, 0, 0, TimeSpan.Zero));
            var options = new DiagnosticsStoreOptions(logsDir, diagDir, "2026.12.27-test");
            var diagnostics = new DiagnosticsService(
                new DiagnosticSnapshotStore(options, clock),
                new DiagnosticLogReader(options, clock),
                new AiRunDiagnosticStore(options, clock),
                clock);

            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var activity = new AgentActivityService(
                    new AgentActivityStore(new AgentActivityStoreOptions(activityPath)),
                    clock);
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();

                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    new EngineeringToolsService(new StubPassenger()),
                    workspace.Service,
                    appearance,
                    activity: activity,
                    diagnostics: diagnostics);

                var window = new MainWindow() { DataContext = model, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    var captureButton = window.FindControl<Button>("CaptureDiagnosticsButton");
                    await Assert.That(captureButton).IsNotNull();
                    await Assert.That(captureButton!.IsVisible).IsTrue();

                    model.RefreshDiagnosticContextPreview();
                    await Assert.That(model.DiagnosticContextPreview).IsNotNull();
                    await Assert.That(model.CanCaptureDiagnostics).IsTrue();

                    model.DiagnosticCategory = DiagnosticFeedbackCategory.UiUx;
                    model.DiagnosticNote = "Button alignment looks off";
                    var result = await model.CaptureDiagnosticSnapshotAsync(CancellationToken.None).ConfigureAwait(true);

                    await Assert.That(result).IsNotNull();
                    await Assert.That(File.Exists(result!.SummaryMarkdownPath)).IsTrue();
                    await Assert.That(model.HasLastDiagnosticSnapshot).IsTrue();
                    await Assert.That(model.DiagnosticNote).IsEqualTo("");
                    await Assert.That(model.HasDiagnosticError).IsFalse();
                    await Assert.That(model.LastDiagnosticSnapshot!.SnapshotId).IsEqualTo(result.SnapshotId);
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }

                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "passenger";
        }
    }
}