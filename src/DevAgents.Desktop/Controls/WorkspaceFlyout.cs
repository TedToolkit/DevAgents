// -----------------------------------------------------------------------
// <copyright file="WorkspaceFlyout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Provides a themed surface and shared outside-click dismissal for workspace content flyouts.</summary>
internal sealed class WorkspaceFlyout : Flyout
{
    public WorkspaceFlyout()
    {
        FlyoutPresenterClasses.Add("workspacePopup");
        PopupCoordinator.Register(this);
    }
}