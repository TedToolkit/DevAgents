// -----------------------------------------------------------------------
// <copyright file="DesktopInputSurfaceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
    public async Task StandardInputsAndMarkdownEditableFieldShareOpaqueUnifiedSurfaceAndForegroundAsync()
    {
        var passed = await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var app = Avalonia.Application.Current!;
            var previousTheme = app.RequestedThemeVariant;
            try
            {
                foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
                {
                    app.RequestedThemeVariant = variant;
                    var inputSurface = (ISolidColorBrush)app.FindResource(variant, "InputSurfaceBrush")!;
                    var inputDisabled = (ISolidColorBrush)app.FindResource(variant, "InputSurfaceDisabledBrush")!;
                    var inputBorder = (ISolidColorBrush)app.FindResource(variant, "InputBorderBrush")!;
                    var primaryText = (ISolidColorBrush)app.FindResource(variant, "TextPrimaryBrush")!;

                    var titleBox = new TextBox() { Text = "Title", };
                    var branchCombo = new ComboBox() { ItemsSource = _branches, SelectedIndex = 0, };
                    var mdField = new MarkdownEditableField() { Text = "Objective", };
                    var composerInner = new TextBox() { Classes = { "composerInput", }, };
                    var composerBorder = new Border() { Classes = { "composer", }, Child = composerInner, };
                    var activityInner = new TextBox() { Classes = { "activitySearchInput", }, };
                    var activityBorder = new Border() { Classes = { "activitySearchBar", }, Child = activityInner, };

                    var window = new Window()
                    {
                        Width = 500,
                        Height = 500,
                        Content = new StackPanel()
                        {
                            Spacing = 10,
                            Children = { titleBox, branchCombo, mdField, composerBorder, activityBorder, },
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

                        // No translucent SukiUI GlassCard borders inside TextBox or ComboBox
                        await Assert.That(titleBox.GetVisualDescendants().OfType<Border>()
                            .Any(border => border.Name is "PART_BorderCardLight" or "PART_BorderCardDark")).IsFalse();
                        await Assert.That(branchCombo.GetVisualDescendants().OfType<Border>()
                            .Any(border => border.Name is "PART_BorderCardLight" or "PART_BorderCardDark")).IsFalse();

                        // Opaque PART_BorderElement and PreviewSurface share identical surface, border, radius, margin, opacity, and foreground
                        var titleBorder = titleBox.GetVisualDescendants().OfType<Border>()
                            .First(border => border.Name == "PART_BorderElement");
                        var comboBorder = branchCombo.GetVisualDescendants().OfType<Border>()
                            .First(border => border.Name == "PART_BorderElement");

                        await Assert.That(((ISolidColorBrush)titleBorder.Background!).Color).IsEqualTo(inputSurface.Color);
                        await Assert.That(((ISolidColorBrush)comboBorder.Background!).Color).IsEqualTo(inputSurface.Color);
                        await Assert.That(((ISolidColorBrush)previewSurface.Background!).Color).IsEqualTo(inputSurface.Color);

                        await Assert.That(((ISolidColorBrush)titleBorder.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                        await Assert.That(((ISolidColorBrush)comboBorder.BorderBrush!).Color).IsEqualTo(inputBorder.Color);
                        await Assert.That(((ISolidColorBrush)previewSurface.BorderBrush!).Color).IsEqualTo(inputBorder.Color);

                        await Assert.That(titleBorder.CornerRadius).IsEqualTo(new CornerRadius(8));
                        await Assert.That(comboBorder.CornerRadius).IsEqualTo(new CornerRadius(8));
                        await Assert.That(previewSurface.CornerRadius).IsEqualTo(new CornerRadius(8));

                        await Assert.That(titleBox.Margin).IsEqualTo(new Thickness(0));
                        await Assert.That(branchCombo.Margin).IsEqualTo(new Thickness(0));
                        await Assert.That(previewSurface.Margin).IsEqualTo(new Thickness(0));

                        await Assert.That(GetEffectiveOpacity(titleBorder, titleBox)).IsEqualTo(1.0);
                        await Assert.That(GetEffectiveOpacity(comboBorder, branchCombo)).IsEqualTo(1.0);
                        await Assert.That(GetEffectiveOpacity(previewSurface, mdField)).IsEqualTo(1.0);

                        await Assert.That(((ISolidColorBrush)titleBox.Foreground!).Color).IsEqualTo(primaryText.Color);
                        await Assert.That(((ISolidColorBrush)branchCombo.Foreground!).Color).IsEqualTo(primaryText.Color);

                        // Edit mode EditorBox matches too
                        var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
                        previewSurface.RaiseEvent(new PointerPressedEventArgs(
                            previewSurface,
                            pointer,
                            window,
                            new Point(4, 4),
                            0,
                            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed),
                            KeyModifiers.None));
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(mdField.IsEditing).IsTrue();
                        var editorBorder = editorBox.GetVisualDescendants().OfType<Border>()
                            .First(border => border.Name == "PART_BorderElement");
                        await Assert.That(((ISolidColorBrush)editorBorder.Background!).Color).IsEqualTo(inputSurface.Color);
                        await Assert.That(GetEffectiveOpacity(editorBorder, editorBox)).IsEqualTo(1.0);
                        mdField.ExitEditing();
                        Dispatcher.UIThread.RunJobs();

                        // Read-only / disabled states switch to recessed InputSurfaceDisabledBrush
                        titleBox.IsReadOnly = true;
                        branchCombo.IsEnabled = false;
                        mdField.IsReadOnly = true;
                        Dispatcher.UIThread.RunJobs();
                        await Assert.That(((ISolidColorBrush)titleBorder.Background!).Color).IsEqualTo(inputDisabled.Color);
                        await Assert.That(((ISolidColorBrush)comboBorder.Background!).Color).IsEqualTo(inputDisabled.Color);
                        await Assert.That(((ISolidColorBrush)previewSurface.Background!).Color).IsEqualTo(inputDisabled.Color);

                        // Embedded composerInput & activitySearchInput stay transparent & borderless inside their host frames
                        var composerInnerBorder = composerInner.GetVisualDescendants().OfType<Border>()
                            .First(border => border.Name == "PART_BorderElement");
                        var activityInnerBorder = activityInner.GetVisualDescendants().OfType<Border>()
                            .First(border => border.Name == "PART_BorderElement");
                        await Assert.That(((ISolidColorBrush)composerBorder.Background!).Color).IsEqualTo(inputSurface.Color);
                        await Assert.That(composerInnerBorder.Background).IsEqualTo(Brushes.Transparent);
                        await Assert.That(composerInnerBorder.BorderThickness).IsEqualTo(new Thickness(0));
                        await Assert.That(activityInnerBorder.Background).IsEqualTo(Brushes.Transparent);
                        await Assert.That(activityInnerBorder.BorderThickness).IsEqualTo(new Thickness(0));
                    }
                    finally
                    {
                        window.Close();
                        await closed.Task.ConfigureAwait(true);
                    }
                }

                return true;
            }
            finally
            {
                app.RequestedThemeVariant = previousTheme;
            }
        }, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(passed).IsTrue();
    }

    private static double GetEffectiveOpacity(Visual leaf, Visual stopAt)
    {
        var opacity = 1.0;
        for (Visual? current = leaf; current is not null; current = current.GetVisualParent())
        {
            opacity *= current.Opacity;
            if (ReferenceEquals(current, stopAt))
            {
                break;
            }
        }

        return opacity;
    }
}