// -----------------------------------------------------------------------
// <copyright file="DesktopShortcutActions.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record DesktopShortcutActions(
    Action NavigateBack,
    Action NavigateForward,
    Action SearchNavigation,
    Action RefreshScope,
    Action ToggleNavigation,
    Action ToggleChat,
    Action SendChat,
    Action OpenSettings,
    Action ToggleShortcuts,
    Action CloseWindow,
    Action ExitApplication,
    Func<bool> DismissOverlayOrDetail,
    Action? CaptureDiagnosticSnapshot = null);