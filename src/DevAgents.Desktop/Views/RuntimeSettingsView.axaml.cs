// -----------------------------------------------------------------------
// <copyright file="RuntimeSettingsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class RuntimeSettingsView : UserControl
{
    public event EventHandler? CloseRequested;

    public RuntimeSettingsView()
    {
        InitializeComponent();
        if (!OperatingSystem.IsWindows())
        {
            GeminiQuickInstallBlock.Label = "macOS / Linux";
            GeminiQuickInstallBlock.Command = "curl -fsSL https://antigravity.google/cli/install.sh | bash";
        }

        SelectGeneral();
    }

    public void SelectGeneral()
    {
        ShowSection(GeneralPanel, GeneralNavButton);
    }

    public void SelectAi()
    {
        ShowSection(AiPanel, AiNavButton);
    }

    public void SelectConnections()
    {
        ShowSection(ConnectionsPanel, ConnectionsNavButton);
    }

    private void ShowSection(Control panel, Button activeNav)
    {
        GeneralPanel.IsVisible = ReferenceEquals(panel, GeneralPanel);
        AiPanel.IsVisible = ReferenceEquals(panel, AiPanel);
        ConnectionsPanel.IsVisible = ReferenceEquals(panel, ConnectionsPanel);

        GeneralNavButton.Classes.Set("active", ReferenceEquals(activeNav, GeneralNavButton));
        AiNavButton.Classes.Set("active", ReferenceEquals(activeNav, AiNavButton));
        ConnectionsNavButton.Classes.Set("active", ReferenceEquals(activeNav, ConnectionsNavButton));
    }

    private void GeneralNavClicked(object? sender, RoutedEventArgs args)
    {
        SelectGeneral();
    }

    private void AiNavClicked(object? sender, RoutedEventArgs args)
    {
        SelectAi();
    }

    private void ConnectionsNavClicked(object? sender, RoutedEventArgs args)
    {
        SelectConnections();
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void PopupFlyoutOpening(object? sender, EventArgs args)
    {
        if (sender is not FlyoutBase flyout)
        {
            return;
        }

        PopupCoordinator.Register(flyout);
    }

    private void CloseConnectAiFlyout(object? sender, RoutedEventArgs args)
    {
        ConnectAiButton.Flyout?.Hide();
    }

    private async void OpenSetupGuideClicked(object? sender, RoutedEventArgs args)
    {
        await OpenSetupGuideAsync().ConfigureAwait(true);
    }

    private async void OpenGuideFromFlyoutClicked(object? sender, RoutedEventArgs args)
    {
        ConnectAiButton.Flyout?.Hide();
        await OpenSetupGuideAsync().ConfigureAwait(true);
    }

    private async Task OpenSetupGuideAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var initial = DataContext is WorkspaceViewModel viewModel
            ? viewModel.ConnectDialogProvider
            : Application.Contracts.Dtos.RuntimeKind.Codex;
        await RuntimeSetupGuideWindow.ShowGuideAsync(owner, initial).ConfigureAwait(true);
    }

    private void RenameAiClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { DataContext: ConnectedAiItem item, } anchor)
        {
            return;
        }

        var input = new TextBox()
        {
            Text = item.DisplayName,
            PlaceholderText = item.DefaultName,
            Width = 220,
        };
        var save = new Button()
        {
            Content = Localization.Agents.SaveName,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        save.Classes.Add("primary");

        var content = new StackPanel() { Spacing = 10, };
        content.Children.Add(new TextBlock()
        {
            Text = Localization.Agents.RenameAi,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
        });
        content.Children.Add(input);
        content.Children.Add(save);

        var card = new Border() { Child = content, Padding = new(14, 12), };
        card.Classes.Add("panel");

        var flyout = new Flyout()
        {
            Content = card,
            Placement = PlacementMode.BottomEdgeAlignedRight,
        };

        async Task CommitAsync()
        {
            flyout.Hide();
            await viewModel.RenameAiProfileAsync(item.ProfileId, input.Text).ConfigureAwait(true);
        }

        save.Click += async (_, _) => await CommitAsync().ConfigureAwait(true);
        input.KeyDown += async (_, keyArgs) =>
        {
            if (keyArgs.Key != Key.Enter)
            {
                return;
            }

            keyArgs.Handled = true;
            await CommitAsync().ConfigureAwait(true);
        };

        PopupCoordinator.Register(flyout);
        flyout.ShowAt(anchor, true);
        input.Focus();
        input.SelectAll();
    }

    private async void RemoveAiClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { DataContext: ConnectedAiItem item, }
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var request = new ConfirmationRequest(
            Localization.Agents.RemoveConfirmationTitle,
            Localization.Agents.RemoveConfirmationMessage(item.DisplayName, item.Subtitle),
            Localization.Connection.Remove,
            Localization.Connection.CancelEditor,
            true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true))
        {
            return;
        }

        await viewModel.RemoveAiProfileAsync(item.ProfileId).ConfigureAwait(true);
    }
}