// -----------------------------------------------------------------------
// <copyright file="DesktopDisabledTooltipTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class DesktopDisabledTooltipTests
{
    [Test]
    public async Task DisabledTooltipSwapsAndRestoresEnabledTipAcrossDirectAndAncestorStatesAsync()
    {
        var passed = await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            var button = new Button();
            ToolTip.SetTip(button, "Normal action");
            DisabledTooltip.SetReason(button, "Busy right now");

            if (!Equals(ToolTip.GetTip(button), "Normal action") || !ToolTip.GetShowOnDisabled(button))
            {
                return Task.FromResult(false);
            }

            button.IsEnabled = false;
            if (!Equals(ToolTip.GetTip(button), "Busy right now"))
            {
                return Task.FromResult(false);
            }

            DisabledTooltip.SetReason(button, "Still busy");
            if (!Equals(ToolTip.GetTip(button), "Still busy"))
            {
                return Task.FromResult(false);
            }

            button.IsEnabled = true;
            if (!Equals(ToolTip.GetTip(button), "Normal action"))
            {
                return Task.FromResult(false);
            }

            var host = new StackPanel() { Children = { button, }, IsEnabled = false, };
            _ = host;
            if (!Equals(ToolTip.GetTip(button), "Still busy"))
            {
                return Task.FromResult(false);
            }

            host.IsEnabled = true;
            return Task.FromResult(Equals(ToolTip.GetTip(button), "Normal action"));
        }, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(passed).IsTrue();
    }

    [Test]
    public async Task MainWindowDisabledButtonsExposeShowOnDisabledAndReasonTooltipsAsync()
    {
        var passed = await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fixture = new RuntimeFixture();
            using var runtime = fixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubPassenger()),
                workspace.Service,
                appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();

                var sendButton = window.FindControl<Button>("SendChatButton")!;
                var clearButton = window.FindControl<Button>("ClearChatButton")!;
                var sendShowOnDisabled = ToolTip.GetShowOnDisabled(sendButton);
                var clearShowOnDisabled = ToolTip.GetShowOnDisabled(clearButton);
                var sendDisabled = !sendButton.IsEnabled;
                var clearDisabled = !clearButton.IsEnabled;
                var sendTip = ToolTip.GetTip(sendButton) as string;
                var clearTip = ToolTip.GetTip(clearButton) as string;

                var split = new ChoiceSplitButton() { IsEnabled = false, };
                window.Content = new StackPanel() { Children = { split, }, };
                Dispatcher.UIThread.RunJobs();
                var splitShowOnDisabled = ToolTip.GetShowOnDisabled(split);

                await Assert.That(sendShowOnDisabled).IsTrue();
                await Assert.That(clearShowOnDisabled).IsTrue();
                await Assert.That(splitShowOnDisabled).IsTrue();
                await Assert.That(sendDisabled).IsTrue();
                await Assert.That(clearDisabled).IsTrue();
                await Assert.That(sendTip).IsNotNull().And.IsNotEmpty();
                await Assert.That(clearTip).IsNotNull().And.IsNotEmpty();
                await Assert.That(model.SendChatDisabledReason).IsNotNull().And.IsNotEmpty();
                await Assert.That(model.ClearChatDisabledReason).IsNotNull().And.IsNotEmpty();
                await Assert.That(model.PrepareIssueDisabledReason).IsNotNull().And.IsNotEmpty();
                return true;
            }
            finally
            {
                window.Close();
                await closed.Task.ConfigureAwait(true);
            }
        }, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(passed).IsTrue();
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}