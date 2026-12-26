// -----------------------------------------------------------------------
// <copyright file="ScopeDiagnosticsButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class ScopeDiagnosticsButton : UserControl
{
    public ScopeDiagnosticsButton()
    {
        InitializeComponent();
        PopupCoordinator.Register(DiagnosticsButton.Flyout);
    }
}