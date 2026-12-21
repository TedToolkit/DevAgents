// -----------------------------------------------------------------------
// <copyright file="PrototypeSettingsWindow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype.Views;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeSettingsWindow : SukiWindow
{
    public PrototypeSettingsWindow()
    {
        InitializeComponent();
    }
}