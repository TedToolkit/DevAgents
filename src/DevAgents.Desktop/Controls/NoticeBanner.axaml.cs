// -----------------------------------------------------------------------
// <copyright file="NoticeBanner.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class NoticeBanner : UserControl
{
    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<NoticeBanner, string?>(nameof(Message));

    public static readonly StyledProperty<MaterialIconKind> IconKindProperty =
        AvaloniaProperty.Register<NoticeBanner, MaterialIconKind>(nameof(IconKind), MaterialIconKind.InformationOutline);

    public NoticeBanner()
    {
        InitializeComponent();
    }

    public string? Message
    {
        get
        {
            return GetValue(MessageProperty);
        }

        set
        {
            SetValue(MessageProperty, value);
        }
    }

    public MaterialIconKind IconKind
    {
        get
        {
            return GetValue(IconKindProperty);
        }

        set
        {
            SetValue(IconKindProperty, value);
        }
    }
}