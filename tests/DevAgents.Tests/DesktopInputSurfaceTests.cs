// -----------------------------------------------------------------------
// <copyright file="DesktopInputSurfaceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;

namespace DevAgents.Tests;

internal sealed class DesktopInputSurfaceTests
{
    private static readonly string[] _branches = ["development", "main",];

    private static readonly string[] _inputTokenKeys =
    [
        "InputSurfaceBrush",
        "InputSurfaceHoverBrush",
        "InputSurfaceDisabledBrush",
        "InputBorderBrush",
        "InputBorderHoverBrush",
        "InputBorderFocusBrush",
    ];

    [Test]
    public async Task ThemeColorsDefineAllFormInputTokensInLightAndDarkThemesAsync()
    {
        var passed = await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var app = Avalonia.Application.Current!;
            foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
            {
                foreach (var key in _inputTokenKeys)
                {
                    await Assert.That(app.TryFindResource(key, variant, out var value)).IsTrue();
                    await Assert.That(value).IsTypeOf<ISolidColorBrush>();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(passed).IsTrue();
    }

    [Test]
    public async Task StandardInputsAndMarkdownEditableFieldShareUnifiedSurfaceAndBorderAsync()
    {
        var passed = await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var app = Avalonia.Application.Current!;
            var theme = app.ActualThemeVariant;
            var inputSurface = (ISolidColorBrush)app.FindResource(theme, "InputSurfaceBrush")!;
            var inputDisabled = (ISolidColorBrush)app.FindResource(theme, "InputSurfaceDisabledBrush")!;
            var inputBorder = (ISolidColorBrush)app.FindResource(theme, "InputBorderBrush")!;

            var titleBox = new TextBox() { Text = "Title", };
            var branchCombo = new ComboBox() { ItemsSource = _branches, SelectedIndex = 0, };
            var numericBox = new NumericUpDown() { Value = 5, };
            var mdField = new MarkdownEditableField() { Text = "Objective", };
            var composerInner = new TextBox() { Classes = { "composerInput", }, };
            var composerBorder = new Border() { Classes = { "composer", }, Child = composerInner, };

            var window = new Window()
            {
                Width = 500,
                Height = 500,
                Content = new StackPanel()
                {
                    Spacing = 10,
                    Children = { titleBox, branchCombo, numericBox, mdField, composerBorder, },
                },
            };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();

                var previewSurface = mdField.FindControl<Border>("PreviewSurface")!;
                var editorBox = mdField.FindControl<TextBox>("EditorBox")!;

                // Control-level unified tokens
                await Assert.That(((ISolidColorBrush)titleBox.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(((ISolidColorBrush)branchCombo.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(((ISolidColorBrush)numericBox.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(((ISolidColorBrush)previewSurface.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(((ISolidColorBrush)editorBox.Background!).Color).IsEqualTo(inputSurface.Color);

                await Assert.That(((ISolidColorBrush)titleBox.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                await Assert.That(((ISolidColorBrush)branchCombo.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                await Assert.That(((ISolidColorBrush)numericBox.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                await Assert.That(((ISolidColorBrush)previewSurface.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                await Assert.That(((ISolidColorBrush)editorBox.BorderBrush!).Color).IsEqualTo(inputBorder.Color);

                await Assert.That(titleBox.CornerRadius).IsEqualTo(new CornerRadius(8));
                await Assert.That(branchCombo.CornerRadius).IsEqualTo(new CornerRadius(8));
                await Assert.That(numericBox.CornerRadius).IsEqualTo(new CornerRadius(8));
                await Assert.That(previewSurface.CornerRadius).IsEqualTo(new CornerRadius(8));
                await Assert.That(editorBox.CornerRadius).IsEqualTo(new CornerRadius(8));

                // Template-level rendered borders inspection
                // Template-level rendered borders must strictly match InputSurfaceBrush and InputBorderBrush (no SukiUI leak)
                foreach (var ctrl in new Control[] { titleBox, branchCombo, numericBox, })
                {
                    var cardLight = ctrl.GetVisualDescendants()
                        .OfType<Border>()
                        .First(border => border.Name == "PART_BorderCardLight");
                    var cardDark = ctrl.GetVisualDescendants()
                        .OfType<Border>()
                        .First(border => border.Name == "PART_BorderCardDark");
                    await Assert.That(((ISolidColorBrush)cardLight.Background!).Color).IsEqualTo(inputSurface.Color);
                    await Assert.That(((ISolidColorBrush)cardLight.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                    await Assert.That(cardLight.BorderThickness).IsEqualTo(new Thickness(1));
                    await Assert.That(cardLight.CornerRadius).IsEqualTo(new CornerRadius(8));
                    await Assert.That(((ISolidColorBrush)cardDark.Background!).Color).IsEqualTo(inputSurface.Color);
                    await Assert.That(cardDark.BorderThickness).IsEqualTo(new Thickness(1));
                    await Assert.That(cardDark.CornerRadius).IsEqualTo(new CornerRadius(8));
                }

                // Enter edit mode on MarkdownEditableField and verify EditorBox's painted template border matches too
                var pointer = new Avalonia.Input.Pointer(Avalonia.Input.Pointer.GetNextFreeId(), Avalonia.Input.PointerType.Mouse, true);
                previewSurface.RaiseEvent(new Avalonia.Input.PointerPressedEventArgs(
                    previewSurface,
                    pointer,
                    window,
                    new Point(4, 4),
                    0,
                    new Avalonia.Input.PointerPointProperties(Avalonia.Input.RawInputModifiers.LeftMouseButton,
                        Avalonia.Input.PointerUpdateKind.LeftButtonPressed),
                    Avalonia.Input.KeyModifiers.None));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mdField.IsEditing).IsTrue();
                var editorCardLight = editorBox.GetVisualDescendants()
                    .OfType<Border>()
                    .First(border => border.Name == "PART_BorderCardLight");
                await Assert.That(((ISolidColorBrush)editorCardLight.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(editorCardLight.BorderThickness).IsEqualTo(new Thickness(1));
                await Assert.That(editorCardLight.CornerRadius).IsEqualTo(new CornerRadius(8));
                mdField.ExitEditing();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(((ISolidColorBrush)editorBox.BorderBrush!).Color).IsEqualTo(inputBorder.Color);

                // Disabled/read-only state updates the painted template border to InputSurfaceDisabledBrush
                titleBox.IsReadOnly = true;
                branchCombo.IsEnabled = false;
                Dispatcher.UIThread.RunJobs();
                var titleCardLight = titleBox.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_BorderCardLight");
                var comboCardLight = branchCombo.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_BorderCardLight");
                await Assert.That(((ISolidColorBrush)titleCardLight.Background!).Color).IsEqualTo(inputDisabled.Color);
                await Assert.That(((ISolidColorBrush)comboCardLight.Background!).Color).IsEqualTo(inputDisabled.Color);

                // Read-only MarkdownEditableField switches to recessed disabled surface
                mdField.IsReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(previewSurface.Classes.Contains("readonly")).IsTrue();
                await Assert.That(((ISolidColorBrush)previewSurface.Background!).Color).IsEqualTo(inputDisabled.Color);

                // Composite composer uses InputSurfaceBrush while nested composerInput stays borderless/transparent
                await Assert.That(((ISolidColorBrush)composerBorder.Background!).Color).IsEqualTo(inputSurface.Color);
                await Assert.That(((ISolidColorBrush)composerBorder.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                await Assert.That(composerInner.Background).IsEqualTo(Brushes.Transparent);
                await Assert.That(composerInner.BorderThickness).IsEqualTo(new Thickness(0));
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
}