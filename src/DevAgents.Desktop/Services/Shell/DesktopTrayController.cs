// -----------------------------------------------------------------------
// <copyright file="DesktopTrayController.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;

using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Desktop.Services;

internal sealed class DesktopTrayController : IDisposable
{
    private static readonly List<DesktopTrayController> _activeControllers = [];

    static DesktopTrayController()
    {
        Control.LoadedEvent.AddClassHandler<MenuItem>(OnTrayMenuItemLoaded);
    }

    private readonly Avalonia.Application? _application;

    private readonly IClassicDesktopStyleApplicationLifetime? _lifetime;

    private readonly MainWindow _window;

    private readonly WorkspaceViewModel _viewModel;

    private readonly IAppearanceService? _appearance;

    private readonly ISingleInstanceLease? _singleInstance;

    private readonly TrayIcon? _trayIcon;

    private readonly NativeMenuItem _toggleVisibilityItem;

    private readonly NativeMenuItem _statusItem;

    private readonly NativeMenuItem _pendingDecisionsItem;

    private readonly NativeMenuItem _settingsItem;

    private readonly NativeMenuItem _updateItem;

    private readonly NativeMenuItem _exitItem;

    private bool _disposed;

    public DesktopTrayController(
        Avalonia.Application? application,
        IClassicDesktopStyleApplicationLifetime? lifetime,
        MainWindow window,
        WorkspaceViewModel viewModel,
        IAppearanceService? appearance = null,
        ISingleInstanceLease? singleInstance = null,
        bool allowPlatformTray = true)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(viewModel);

        _application = application;
        _lifetime = lifetime;
        _window = window;
        _viewModel = viewModel;
        _appearance = appearance;
        _singleInstance = singleInstance;

        _toggleVisibilityItem = new();
        _toggleVisibilityItem.Click += OnToggleVisibilityClicked;

        _statusItem = new() { IsEnabled = false, };

        _pendingDecisionsItem = new();
        _pendingDecisionsItem.Click += OnPendingDecisionsClicked;

        _settingsItem = new();
        _settingsItem.Click += OnSettingsClicked;

        _updateItem = new();
        _updateItem.Click += OnUpdateClicked;

        _exitItem = new();
        _exitItem.Click += OnExitClicked;
        _activeControllers.Add(this);

        var menu = new NativeMenu();
        var firstSeparator = new NativeMenuItemSeparator();
        var secondSeparator = new NativeMenuItemSeparator();
        menu.Add(_toggleVisibilityItem);
        menu.Add(firstSeparator);
        menu.Add(_statusItem);
        menu.Add(_pendingDecisionsItem);
        menu.Add(_settingsItem);
        menu.Add(_updateItem);
        menu.Add(secondSeparator);
        menu.Add(_exitItem);

        if (allowPlatformTray && application is not null)
        {
            _trayIcon = TryCreateTrayIcon(application, menu);
        }

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _window.VisibilityStateChanged += OnWindowVisibilityChanged;
        if (_appearance is not null)
        {
            _appearance.Changed += OnAppearanceChanged;
        }

        if (_singleInstance is not null)
        {
            _singleInstance.ActivationRequested += OnSingleInstanceActivationRequested;
        }

        if (_lifetime is not null)
        {
            _lifetime.ShutdownRequested += OnLifetimeShutdownRequested;
        }

        Refresh();
    }

    public bool IsTrayAvailable
    {
        get
        {
            return _trayIcon is not null;
        }
    }

    internal string TooltipText { get; private set; } = "";

    internal string ToggleVisibilityHeader
    {
        get
        {
            return _toggleVisibilityItem.Header ?? "";
        }
    }

    internal string StatusHeader
    {
        get
        {
            return _statusItem.Header ?? "";
        }
    }

    internal string PendingDecisionsHeader
    {
        get
        {
            return _pendingDecisionsItem.Header ?? "";
        }
    }

    internal bool IsPendingDecisionsVisible
    {
        get
        {
            return _pendingDecisionsItem.IsVisible;
        }
    }

    internal string SettingsHeader
    {
        get
        {
            return _settingsItem.Header ?? "";
        }
    }

    internal string UpdateHeader
    {
        get
        {
            return _updateItem.Header ?? "";
        }
    }

    internal bool IsUpdateEnabled
    {
        get
        {
            return _updateItem.IsEnabled;
        }
    }

    internal string ExitHeader
    {
        get
        {
            return _exitItem.Header ?? "";
        }
    }

    internal static bool ApplyExitMenuItemStyle(MenuItem menuItem)
    {
        if (menuItem.Parent is not MenuFlyoutPresenter)
        {
            return false;
        }

        var root = TopLevel.GetTopLevel(menuItem);
        var isExit = false;
        foreach (var controller in _activeControllers)
        {
            if (ReferenceEquals(root, controller._window))
            {
                continue;
            }

            if (ReferenceEquals(menuItem.DataContext, controller._exitItem)
                || (!string.IsNullOrEmpty(controller.ExitHeader) && Equals(menuItem.Header, controller.ExitHeader)))
            {
                isExit = true;
                break;
            }
        }

        menuItem.Classes.Set("danger", isExit);
        return isExit;
    }

    internal void SimulateLeftClick()
    {
        OnTrayIconClicked(this, EventArgs.Empty);
    }

    internal void InvokeToggleVisibility()
    {
        OnToggleVisibilityClicked(this, EventArgs.Empty);
    }

    internal void InvokePendingDecisions()
    {
        OnPendingDecisionsClicked(this, EventArgs.Empty);
    }

    internal void InvokeSettings()
    {
        OnSettingsClicked(this, EventArgs.Empty);
    }

    internal void InvokeUpdate()
    {
        OnUpdateClicked(this, EventArgs.Empty);
    }

    internal void InvokeExit()
    {
        OnExitClicked(this, EventArgs.Empty);
    }

    internal void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        _toggleVisibilityItem.Header = _window.IsShownAndUnminimized
            ? Localization.Tray.Hide
            : Localization.Tray.Open;

        var runStatus = _viewModel.RunStatus;
        _statusItem.Header = string.IsNullOrWhiteSpace(runStatus)
            || string.Equals(runStatus, Localization.Common.Idle, StringComparison.Ordinal)
            ? Localization.Tray.StatusIdle
            : Localization.Tray.StatusRunning(runStatus);

        var pendingCount = _viewModel.PendingDecisionCount;
        _pendingDecisionsItem.IsVisible = pendingCount > 0;
        _pendingDecisionsItem.Header = pendingCount > 0
            ? Localization.Tray.PendingDecisions(pendingCount.ToString(CultureInfo.InvariantCulture))
            : "";

        _settingsItem.Header = Localization.Tray.Settings;
        UpdateUpdateMenuItem();
        _exitItem.Header = Localization.Tray.Exit;

        TooltipText = BuildTooltip(pendingCount, runStatus);
#if DEBUG
        TooltipText = $"{Localization.Tray.DebugSession} — {TooltipText}";
#endif
        if (_trayIcon is null)
        {
            return;
        }

        _trayIcon.ToolTipText = TooltipText;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _window.VisibilityStateChanged -= OnWindowVisibilityChanged;
        if (_appearance is not null)
        {
            _appearance.Changed -= OnAppearanceChanged;
        }

        if (_singleInstance is not null)
        {
            _singleInstance.ActivationRequested -= OnSingleInstanceActivationRequested;
        }

        if (_lifetime is not null)
        {
            _lifetime.ShutdownRequested -= OnLifetimeShutdownRequested;
        }

        _toggleVisibilityItem.Click -= OnToggleVisibilityClicked;
        _pendingDecisionsItem.Click -= OnPendingDecisionsClicked;
        _settingsItem.Click -= OnSettingsClicked;
        _updateItem.Click -= OnUpdateClicked;
        _exitItem.Click -= OnExitClicked;
        _activeControllers.Remove(this);

        if (_trayIcon is null)
        {
            return;
        }

        _trayIcon.Clicked -= OnTrayIconClicked;
        if (_application is not null)
        {
            try
            {
                TrayIcon.SetIcons(_application, []);
            }
            catch (Exception exception) when (IsTrayIntegrationFailure(exception))
            {
                // Ignore platform tray teardown errors.
            }
        }

        _trayIcon.Dispose();
    }

    private TrayIcon? TryCreateTrayIcon(Avalonia.Application application, NativeMenu menu)
    {
        try
        {
            var icon = LoadPlatformTrayIcon();
            var trayIcon = new TrayIcon()
            {
                Icon = icon,
                ToolTipText = Localization.Tray.TooltipIdle,
                Menu = menu,
                IsVisible = true,
            };
            trayIcon.Clicked += OnTrayIconClicked;
            TrayIcon.SetIcons(application, [trayIcon,]);
            return trayIcon;
        }
        catch (Exception exception) when (IsTrayIntegrationFailure(exception))
        {
            return null;
        }
    }

    private static WindowIcon? LoadPlatformTrayIcon()
    {
        var uri = OperatingSystem.IsWindows()
            ? new Uri("avares://DevAgents.Desktop/Assets/icon.ico")
            : new Uri("avares://DevAgents.Desktop/Assets/icon.png");
        if (!AssetLoader.Exists(uri))
        {
            return null;
        }

        using var stream = AssetLoader.Open(uri);
        return new(stream);
    }

    private static void OnTrayMenuItemLoaded(MenuItem menuItem, RoutedEventArgs args)
    {
        ApplyExitMenuItemStyle(menuItem);
    }

    private static bool IsTrayIntegrationFailure(Exception exception)
    {
        return exception is InvalidOperationException
            or NotSupportedException
            or PlatformNotSupportedException
            or Win32Exception
            or IOException;
    }

    private void UpdateUpdateMenuItem()
    {
        if (_viewModel.CanRestartToUpdate)
        {
            _updateItem.Header = Localization.Tray.RestartToUpdate(_viewModel.AvailableUpdateVersion);
            _updateItem.IsEnabled = true;
            return;
        }

        if (_viewModel.CanDownloadUpdate)
        {
            _updateItem.Header = Localization.Updates.DownloadUpdate;
            _updateItem.IsEnabled = true;
            return;
        }

        if (_viewModel.IsUpdateChecking)
        {
            _updateItem.Header = Localization.Tray.CheckingForUpdates;
            _updateItem.IsEnabled = false;
            return;
        }

        if (_viewModel.IsUpdateDownloading)
        {
            _updateItem.Header = Localization.Tray.DownloadingUpdate(
                _viewModel.UpdateDownloadProgressPercent.ToString(CultureInfo.InvariantCulture));
            _updateItem.IsEnabled = false;
            return;
        }

        _updateItem.Header = Localization.Tray.CheckForUpdates;
        _updateItem.IsEnabled = true;
    }

    private string BuildTooltip(int pendingCount, string runStatus)
    {
        var actionableCount = Math.Max(pendingCount, _viewModel.ActionRequiredActivityCount);
        if (actionableCount > 0)
        {
            return Localization.Tray.TooltipWithStatus(
                Localization.Tray.PendingDecisions(actionableCount.ToString(CultureInfo.InvariantCulture)));
        }

        if (_viewModel.CanRestartToUpdate)
        {
            return Localization.Tray.TooltipWithStatus(
                Localization.Tray.RestartToUpdate(_viewModel.AvailableUpdateVersion));
        }

        if (!string.IsNullOrWhiteSpace(runStatus)
            && !string.Equals(runStatus, Localization.Common.Idle, StringComparison.Ordinal))
        {
            return Localization.Tray.TooltipWithStatus(runStatus);
        }

        return Localization.Tray.TooltipIdle;
    }

    private void OnTrayIconClicked(object? sender, EventArgs args)
    {
        _window.RestoreFromTray();
    }

    private void OnToggleVisibilityClicked(object? sender, EventArgs args)
    {
        if (_window.IsShownAndUnminimized)
        {
            _window.HideToTray();
        }
        else
        {
            _window.RestoreFromTray();
        }
    }

    private void OnPendingDecisionsClicked(object? sender, EventArgs args)
    {
        _window.OpenPendingDecisionsFromTray();
    }

    private void OnSettingsClicked(object? sender, EventArgs args)
    {
        _window.OpenSettingsFromTray();
    }

    private void OnUpdateClicked(object? sender, EventArgs args)
    {
        var command = _viewModel.CanRestartToUpdate || _viewModel.CanDownloadUpdate
            ? _viewModel.ActivateUpdateIndicatorCommand
            : _viewModel.CheckForUpdatesCommand;
        if (!command.CanExecute(null))
        {
            return;
        }

        command.Execute(null);
    }

    private void OnExitClicked(object? sender, EventArgs args)
    {
        _window.RequestExplicitExit();
    }

    private void OnWindowVisibilityChanged(object? sender, EventArgs args)
    {
        Refresh();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(WorkspaceViewModel.RunStatus)
            or nameof(WorkspaceViewModel.PendingDecisionCount)
            or nameof(WorkspaceViewModel.ActionRequiredActivityCount)
            or nameof(WorkspaceViewModel.CanDownloadUpdate)
            or nameof(WorkspaceViewModel.CanRestartToUpdate)
            or nameof(WorkspaceViewModel.IsUpdateChecking)
            or nameof(WorkspaceViewModel.IsUpdateDownloading)
            or nameof(WorkspaceViewModel.UpdateDownloadProgressPercent)
            or nameof(WorkspaceViewModel.AvailableUpdateVersion)))
        {
            return;
        }

        Refresh();
    }

    private void OnAppearanceChanged(object? sender, AppearanceStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(Refresh);
    }

    private void OnSingleInstanceActivationRequested(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(_window.RestoreFromTray);
    }

    private void OnLifetimeShutdownRequested(object? sender, ShutdownRequestedEventArgs args)
    {
        _window.RequestExplicitExit();
    }
}