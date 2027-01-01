// -----------------------------------------------------------------------
// <copyright file="ScopeDiagnosticsButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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