// -----------------------------------------------------------------------
// <copyright file="PrepareButtonUiTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class PrepareButtonUiTests
{
    [Test]
    public async Task PrimarySplitButtonKeepsReadableForegroundAndHoverBackgroundOnPointerOverAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark, })
            {
                var button = new ChoiceSplitButton()
                {
                    Classes = { "primary", },
                    Choices = [new MenuChoice("Prepare only", false),],
                    SelectedValue = false,
                    Height = 32,
                };
                var window = new Window()
                {
                    Width = 420,
                    Height = 160,
                    RequestedThemeVariant = theme,
                    Content = new StackPanel() { Children = { button, }, },
                };
                window.Show();
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();

                    var primary = button.GetVisualDescendants().OfType<Button>()
                        .First(item => item.Name == "PART_PrimaryButton");
                    var secondary = button.GetVisualDescendants().OfType<Button>()
                        .First(item => item.Name == "PART_SecondaryButton");

                    foreach (var part in new[] { primary, secondary, })
                    {
                        ((IPseudoClasses)part.Classes).Set(":pointerover", true);
                        Dispatcher.UIThread.RunJobs();
                        window.UpdateLayout();

                        var bg = part.Background as ISolidColorBrush;
                        var fg = part.Foreground as ISolidColorBrush;
                        await Assert.That(bg).IsNotNull();
                        await Assert.That(fg).IsNotNull();
                        await Assert.That(fg!.Color).IsEqualTo(Colors.White);
                        await Assert.That(bg!.Color).IsNotEqualTo(Colors.White);
                        await Assert.That(bg.Color.A).IsEqualTo((byte)255);
                        await Assert.That(bg.Color.B).IsGreaterThan(bg.Color.R);

                        ((IPseudoClasses)part.Classes).Set(":pointerover", false);
                    }
                }
                finally
                {
                    window.Close();
                }
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task PrepareMenuButtonHasShowOnDisabledToolTipAndReasonTextAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var view = new WorkspaceBrowserView();
            var window = new Window()
            {
                Width = 900,
                Height = 600,
                Content = view,
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var prepareButton = view.FindControl<ChoiceSplitButton>("PrepareMenuButton");
                await Assert.That(prepareButton).IsNotNull();
                await Assert.That(ToolTip.GetShowOnDisabled(prepareButton!)).IsTrue();
                var issuePrepBadges = view.GetVisualDescendants().OfType<Button>()
                    .Where(item => item.Name == "IssuePreparationBadge").ToArray();
                await Assert.That(issuePrepBadges.Length).IsEqualTo(0);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TaskDetailUsesBranchComboBoxAndInlineValidationBadgesWithoutBannerAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var detail = new TaskDetailView();
            var badge = new TaskFieldValidationBadge()
            {
                FieldArea = "Objective",
                Issues = [new("Objective needs detail", "Add outcome", "Objective"),],
                ShowAiAssist = true,
                CanResolve = true,
            };
            var window = new Window()
            {
                Width = 900,
                Height = 600,
                Content = new StackPanel() { Children = { detail, badge, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                await Assert.That(detail.FindControl<ComboBox>("TaskTargetBranchSelector")).IsNotNull();
                await Assert.That(detail.FindControl<Border>("TaskConfirmationBanner")).IsNull();
                await Assert.That(badge.HasIssues).IsTrue();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }
}