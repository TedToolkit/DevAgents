// -----------------------------------------------------------------------
// <copyright file="RuntimeSettingsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class RuntimeSettingsView : UserControl
{
    private readonly List<(Control Panel, Button Navigation)> _sections;

    private CustomThemeColorItem? _activeColorPickerItem;

    public event EventHandler? CloseRequested;

    public RuntimeSettingsView()
    {
        InitializeComponent();
        _sections =
        [
            (GeneralPanel, GeneralNavButton),
            (AppearancePanel, AppearanceNavButton),
            (ShortcutsPanel, ShortcutsNavButton),
            (AiPanel, AiNavButton),
            (AgentsPanel, AgentsNavButton),
            (ConnectionsPanel, ConnectionsNavButton),
            (NotificationsPanel, NotificationsNavButton),
        ];

        if (!OperatingSystem.IsWindows())
        {
            GeminiQuickInstallBlock.Label = "macOS / Linux";
            GeminiQuickInstallBlock.Command = "curl -fsSL https://antigravity.google/cli/install.sh | bash";
        }

        SectionHost.Children.Clear();
        AddHandler(KeyDownEvent, OnSettingsKeyDown, RoutingStrategies.Tunnel);
        SelectGeneral();
    }

    public void SelectGeneral()
    {
        SelectSection(RuntimeSettingsSection.General);
    }

    public void SelectAppearance()
    {
        SelectSection(RuntimeSettingsSection.Appearance);
    }

    public void SelectShortcuts()
    {
        SelectSection(RuntimeSettingsSection.Shortcuts);
    }

    public void SelectAi()
    {
        SelectSection(RuntimeSettingsSection.Ai);
    }

    public void SelectAgents()
    {
        SelectSection(RuntimeSettingsSection.Agents);
    }

    public void SelectConnections()
    {
        SelectSection(RuntimeSettingsSection.Connections);
    }

    public void SelectNotifications()
    {
        SelectSection(RuntimeSettingsSection.Notifications);
    }

    public void SelectSection(RuntimeSettingsSection section)
    {
        if (section != RuntimeSettingsSection.Shortcuts && DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.CancelShortcutRecording();
            if (section == RuntimeSettingsSection.Appearance)
            {
                viewModel.LoadFontsCommand.Execute(null);
            }
        }

        foreach (var (panel, navigation) in _sections)
        {
            var active = Equals(navigation.Tag, section);
            if (active && panel.Parent is null)
            {
                SectionHost.Children.Add(panel);
            }

            panel.IsVisible = active;
            navigation.Classes.Set("active", active);
        }
    }

    internal static async Task HandleShortcutRecordingKeyDownAsync(KeyEventArgs args, WorkspaceViewModel viewModel)
    {
        if (args.Handled || !viewModel.IsRecordingShortcut)
        {
            return;
        }

        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            viewModel.CancelShortcutRecording();
            args.Handled = true;
            return;
        }

        if ((args.Key is Key.Back or Key.Delete) && args.KeyModifiers == KeyModifiers.None)
        {
            args.Handled = true;
            await viewModel.ClearRecordingShortcutAsync().ConfigureAwait(true);
            return;
        }

        if (!DesktopShortcuts.TryCapture(args, out var canonical))
        {
            args.Handled = true;
            return;
        }

        args.Handled = true;
        await viewModel.ApplyRecordedShortcutAsync(canonical).ConfigureAwait(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.CancelShortcutRecording();
    }

    private void SectionClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: RuntimeSettingsSection section, })
        {
            return;
        }

        SelectSection(section);
    }

    private async void OpenUpdateReleasePageClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel { UpdateReleasesPageUri: { } pageUri, })
        {
            return;
        }

        await NavigationLinks.OpenExternalUriAsync(this, pageUri).ConfigureAwait(true);
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.CancelShortcutRecording();
        }

        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void OnSettingsKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled || DataContext is not WorkspaceViewModel { IsRecordingShortcut: true, } viewModel)
        {
            return;
        }

        await HandleShortcutRecordingKeyDownAsync(args, viewModel).ConfigureAwait(true);
    }

    private void ShortcutRecordClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { DataContext: DesktopShortcutItem item, })
        {
            return;
        }

        viewModel.BeginShortcutRecordingCommand.Execute(item.Id);
        if (!viewModel.IsRecordingShortcut)
        {
            return;
        }

        Focus();
    }

    private async void ShortcutResetClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { DataContext: DesktopShortcutItem item, })
        {
            return;
        }

        await viewModel.ResetShortcutCommand.ExecuteAsync(item.Id).ConfigureAwait(true);
    }

    private void CloseConnectAiFlyout(object? sender, RoutedEventArgs args)
    {
        ConnectAiButton.Flyout?.Hide();
    }

    private async void OpenDocsClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string url, })
        {
            return;
        }

        await NavigationLinks.OpenExternalUrlAsync(this, url).ConfigureAwait(true);
    }

    private void EditAiClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { DataContext: ConnectedAiItem item, })
        {
            return;
        }

        viewModel.BeginEditAcpProfileCommand.Execute(item.ProfileId);
        ConnectAiButton.Flyout?.ShowAt(ConnectAiButton);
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

    private async void ProfileCreditsOverageChanged(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not ToggleSwitch { DataContext: ConnectedAiItem item, IsChecked: { } isChecked, }
            || isChecked == item.AllowCreditsOverage)
        {
            return;
        }

        await viewModel.SetProfileCreditsOverageAsync(item.ProfileId, isChecked).ConfigureAwait(true);
    }

    private void CustomColorHexLostFocus(object? sender, RoutedEventArgs args)
    {
        if (sender is not TextBox { DataContext: CustomThemeColorItem item, })
        {
            return;
        }

        item.CommitHexText();
    }

    private void CustomColorHexKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || sender is not TextBox { DataContext: CustomThemeColorItem item, })
        {
            return;
        }

        item.CommitHexText();
        args.Handled = true;
    }

    private void CustomColorSwatchClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: CustomThemeColorItem item, } button
            || !Resources.TryGetValue("SharedColorPickerFlyout", out var resource)
            || resource is not Flyout flyout
            || flyout.Content is not Control content)
        {
            return;
        }

        item.PreparePicker();
        _activeColorPickerItem = item;
        content.DataContext = item;
        flyout.ShowAt(button);
    }

    private void CustomColorFlyoutClosed(object? sender, EventArgs args)
    {
        _activeColorPickerItem?.CommitPending();
        _activeColorPickerItem = null;
    }

    private async void ExportCustomThemeClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true, } storage)
        {
            return;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions()
        {
            Title = Localization.Appearance.CustomExport,
            SuggestedFileName = "devagents-theme.json",
            DefaultExtension = "json",
            FileTypeChoices =
            [
                new FilePickerFileType("JSON") { Patterns = ["*.json",], },
            ],
        }).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        var json = viewModel.ExportCustomThemeJson();
        var stream = await file.OpenWriteAsync().ConfigureAwait(true);
        await using (stream.ConfigureAwait(true))
        {
            var writer = new StreamWriter(stream);
            await using (writer.ConfigureAwait(true))
            {
                await writer.WriteAsync(json).ConfigureAwait(true);
                await writer.FlushAsync().ConfigureAwait(true);
            }
        }

        viewModel.ReportCustomThemeExported();
    }

    private async void ImportCustomThemeClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true, } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions()
        {
            Title = Localization.Appearance.CustomImport,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("JSON") { Patterns = ["*.json",], },
            ],
        }).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return;
        }

        var stream = await files[0].OpenReadAsync().ConfigureAwait(true);
        string json;
        await using (stream.ConfigureAwait(true))
        {
            using var reader = new StreamReader(stream);
            json = await reader.ReadToEndAsync().ConfigureAwait(true);
        }

        await viewModel.ImportCustomThemeJsonAsync(json).ConfigureAwait(true);
    }
}