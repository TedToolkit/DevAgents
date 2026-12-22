// -----------------------------------------------------------------------
// <copyright file="ConnectionAccountView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConnectionAccountView : UserControl
{
    public static readonly StyledProperty<bool> ShowProviderDetailsProperty =
        AvaloniaProperty.Register<ConnectionAccountView, bool>(nameof(ShowProviderDetails), true);

    public ConnectionAccountView()
    {
        InitializeComponent();
    }

    public bool ShowProviderDetails
    {
        get
        {
            return GetValue(ShowProviderDetailsProperty);
        }

        set
        {
            SetValue(ShowProviderDetailsProperty, value);
        }
    }
}