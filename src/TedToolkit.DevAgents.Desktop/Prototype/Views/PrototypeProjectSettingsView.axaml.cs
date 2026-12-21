// -----------------------------------------------------------------------
// <copyright file="PrototypeProjectSettingsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype.Views;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Created by Avalonia XAML.")]
internal sealed partial class PrototypeProjectSettingsView : UserControl
{
    public PrototypeProjectSettingsView()
    {
        InitializeComponent();
    }
}