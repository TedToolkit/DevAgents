// -----------------------------------------------------------------------
// <copyright file="WorkspaceBulkActionLayoutTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class WorkspaceBulkActionLayoutTests
{
    [Test]
    public Task SelectedCountHasAnAccessibleDescriptionAsync()
    {
        return WorkspaceBulkActionTests.WithSelectionAsync(BulkOperation.IssuePrepareOnly, false, async (browser, _) =>
        {
            var bar = new SelectionBar() { DataContext = browser, };
            var window = new Window() { Content = bar, Width = 360, Height = 480, };
            window.Show();
            try
            {
                Layout(window);
                var count = bar.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "SelectedCount");
                var name = AutomationProperties.GetName(count) ?? count.Text ?? "";
                await Assert.That(name).Contains("10");
                await Assert.That(name.Any(char.IsLetter)).IsTrue();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    [Arguments(BulkOperation.TaskStartOrQueue, false)]
    [Arguments(BulkOperation.ReviewStart, true)]
    [Arguments(BulkOperation.IssuePrepareAndQueue, false)]
    public Task NarrowBarRemainsInteractiveDuringDispatchAsync(BulkOperation operation, bool aggregate)
    {
        return WorkspaceBulkActionTests.WithSelectionAsync(operation, aggregate, async (browser, service) =>
        {
            var bar = new SelectionBar() { DataContext = browser, };
            var window = new Window() { Content = bar, Width = 360, Height = 480, };
            window.Show();
            try
            {
                Layout(window);
                var actions = bar.GetVisualDescendants().OfType<Button>()
                    .Where(button => button.CommandParameter is BulkActionPreview).ToArray();
                await Assert.That(actions.Length).IsEqualTo(service.Operations.Length);
                foreach (var button in actions)
                {
                    var origin = button.TranslatePoint(default, window)!.Value;
                    await Assert.That(origin.X >= 0 && origin.X + button.Bounds.Width <= window.ClientSize.Width).IsTrue();
                    await Assert.That(origin.Y >= 0 && origin.Y + button.Bounds.Height <= window.ClientSize.Height).IsTrue();
                    button.Focus();
                    await Assert.That(button.IsFocused).IsTrue();
                }

                var action = actions.Single(button => button.CommandParameter is BulkActionPreview p && p.Operation == operation);
                var center = action.TranslatePoint(new Point(action.Bounds.Width / 2, action.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                await WorkspaceBulkActionTests.EventuallyAsync(() => browser.BulkProgress?.Succeeded == 1).ConfigureAwait(true);
                Layout(window);
                await Assert.That(VisibleSummary(bar, browser.BulkSummary)).IsTrue();
                await Assert.That(action.IsEffectivelyEnabled).IsFalse();
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                var clear = bar.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "ClearSelection");
                clear.Focus();
                await Assert.That(clear.IsFocused).IsTrue();
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Layout(window);
                await Assert.That(browser.SelectedCount).IsEqualTo(0);
                await Assert.That(service.Calls.Count).IsEqualTo(1);
                service.Finish.TrySetResult();
                await WorkspaceBulkActionTests.EventuallyAsync(() => browser.BulkResults.Count == 10).ConfigureAwait(true);
                Layout(window);
                await Assert.That(VisibleSummary(bar, browser.BulkSummary)).IsTrue();
                await Assert.That(browser.BulkProgress).IsEqualTo(new BulkActionProgress(operation, 10, 6, 1, 3));
                var details = bar.GetVisualDescendants().OfType<Expander>().Single(item => item.IsEffectivelyVisible);
                details.IsExpanded = true;
                Layout(window);
                var reasons = details.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Text ?? "";
                await Assert.That(reasons).Contains("Dispatch rejected");
                await Assert.That(reasons).Contains("Inactive");
            }
            finally
            {
                service.Finish.TrySetResult();
                window.Close();
            }
        });
    }

    private static bool VisibleSummary(SelectionBar bar, string? summary)
    {
        return !string.IsNullOrWhiteSpace(summary) && bar.GetVisualDescendants().OfType<TextBlock>()
            .Any(text => text.IsEffectivelyVisible && text.Text == summary);
    }

    private static void Layout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}