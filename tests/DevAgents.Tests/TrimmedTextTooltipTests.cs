// -----------------------------------------------------------------------
// <copyright file="TrimmedTextTooltipTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevAgents.Tests;

internal sealed class TrimmedTextTooltipTests
{
    private static readonly string[] _languageItems = ["Follow interface language",];

    [Test]
    public async Task ComboBoxTrimsWithEllipsisAndShowsFullTextToolTipOnHoverAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var combo = new ComboBox()
            {
                Width = 140,
                ItemsSource = _languageItems,
                SelectedIndex = 0,
            };
            var window = new Window()
            {
                Width = 480,
                Height = 200,
                Content = new StackPanel() { Children = { combo, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var rendered = combo.GetVisualDescendants().OfType<TextBlock>()
                    .First(block => block.IsEffectivelyVisible && block.Text == "Follow interface language");
                await Assert.That(rendered.TextTrimming).IsEqualTo(TextTrimming.CharacterEllipsis);
                await Assert.That(rendered.TextLayout.TextLines.Any(line => line.HasCollapsed)).IsTrue();

                combo.RaiseEvent(new PointerEventArgs(
                    InputElement.PointerEnteredEvent,
                    combo,
                    new Pointer(1, PointerType.Mouse, true),
                    window,
                    new Point(10, 10),
                    0,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.Other),
                    KeyModifiers.None));
                var openArgs = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, combo);
                combo.RaiseEvent(openArgs);
                await Assert.That(openArgs.Cancel).IsFalse();
                await Assert.That(ToolTip.GetTip(combo)).IsEqualTo("Follow interface language");

                combo.Width = 420;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(rendered.TextLayout.TextLines.Any(line => line.HasCollapsed)).IsFalse();
                var widenedArgs = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, combo);
                combo.RaiseEvent(widenedArgs);
                await Assert.That(widenedArgs.Cancel).IsTrue();
                await Assert.That(ToolTip.GetTip(combo)).IsNull();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TrimmedTextBlockShowsAutoToolTipOnlyWhenTrimmedAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            const string fullText = "Very long repository or branch name for ellipsis check";
            var textBlock = new TextBlock()
            {
                Text = fullText,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Width = 90,
            };
            var window = new Window()
            {
                Width = 600,
                Height = 160,
                Content = new StackPanel() { Children = { textBlock, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(textBlock.TextLayout.TextLines.Any(line => line.HasCollapsed)).IsTrue();
                var openArgs = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, textBlock);
                textBlock.RaiseEvent(openArgs);
                await Assert.That(openArgs.Cancel).IsFalse();
                await Assert.That(ToolTip.GetTip(textBlock)).IsEqualTo(fullText);

                textBlock.Width = 520;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(textBlock.TextLayout.TextLines.Any(line => line.HasCollapsed)).IsFalse();
                var widenedArgs = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, textBlock);
                textBlock.RaiseEvent(widenedArgs);
                await Assert.That(widenedArgs.Cancel).IsTrue();
                await Assert.That(ToolTip.GetTip(textBlock)).IsNull();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task ComboBoxWithCustomToolTipPrependsFullTrimmedTextWithoutDuplicatingAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            const string modelId = "claude-sonnet-4-5-20250929-very-long-model-id";
            var combo = new ComboBox()
            {
                Width = 100,
                ItemsSource = new string[] { modelId, },
                SelectedIndex = 0,
            };
            ToolTip.SetTip(combo, "Model");
            var window = new Window()
            {
                Width = 600,
                Height = 160,
                Content = new StackPanel() { Children = { combo, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var openArgs = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, combo);
                combo.RaiseEvent(openArgs);
                await Assert.That(openArgs.Cancel).IsFalse();
                var firstTip = (string?)ToolTip.GetTip(combo);
                await Assert.That(firstTip).IsNotNull();
                await Assert.That(firstTip!).Contains(modelId);
                await Assert.That(firstTip).Contains("Model");

                combo.RaiseEvent(new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, combo));
                await Assert.That(ToolTip.GetTip(combo)).IsEqualTo(firstTip);

                combo.Width = 520;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                combo.RaiseEvent(new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, combo));
                await Assert.That(ToolTip.GetTip(combo)).IsEqualTo("Model");
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}