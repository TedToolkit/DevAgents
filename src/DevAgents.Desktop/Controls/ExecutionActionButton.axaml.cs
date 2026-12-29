// -----------------------------------------------------------------------
// <copyright file="ExecutionActionButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class ExecutionActionButton : UserControl
{
    public static readonly StyledProperty<string?> PrimaryButtonNameProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string?>(nameof(PrimaryButtonName));

    public static readonly StyledProperty<string?> MenuButtonNameProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string?>(nameof(MenuButtonName));

    public static readonly StyledProperty<string> PrimaryTextProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string>(nameof(PrimaryText), defaultValue: "");

    public static readonly StyledProperty<MaterialIconKind> PrimaryIconProperty =
        AvaloniaProperty.Register<ExecutionActionButton, MaterialIconKind>(nameof(PrimaryIcon));

    public static readonly StyledProperty<IBrush?> PrimaryIconBrushProperty =
        AvaloniaProperty.Register<ExecutionActionButton, IBrush?>(nameof(PrimaryIconBrush));

    public static readonly StyledProperty<ICommand?> PrimaryCommandProperty =
        AvaloniaProperty.Register<ExecutionActionButton, ICommand?>(nameof(PrimaryCommand));

    public static readonly StyledProperty<object?> PrimaryCommandParameterProperty =
        AvaloniaProperty.Register<ExecutionActionButton, object?>(nameof(PrimaryCommandParameter));

    public static readonly StyledProperty<bool> IsPrimaryEnabledProperty =
        AvaloniaProperty.Register<ExecutionActionButton, bool>(nameof(IsPrimaryEnabled), defaultValue: true);

    public static readonly StyledProperty<string?> PrimaryDisabledReasonProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string?>(nameof(PrimaryDisabledReason));

    public static readonly StyledProperty<bool> IsMenuEnabledProperty =
        AvaloniaProperty.Register<ExecutionActionButton, bool>(nameof(IsMenuEnabled), defaultValue: true);

    public static readonly StyledProperty<string?> MenuDisabledReasonProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string?>(nameof(MenuDisabledReason));

    public static readonly StyledProperty<string?> MenuToolTipProperty =
        AvaloniaProperty.Register<ExecutionActionButton, string?>(nameof(MenuToolTip));

    public static readonly StyledProperty<FlyoutBase?> MenuFlyoutProperty =
        AvaloniaProperty.Register<ExecutionActionButton, FlyoutBase?>(nameof(MenuFlyout));

    public static readonly StyledProperty<double> PrimaryMinWidthProperty =
        AvaloniaProperty.Register<ExecutionActionButton, double>(nameof(PrimaryMinWidth), defaultValue: 70);

    public ExecutionActionButton()
    {
        InitializeComponent();
    }

    public string? PrimaryButtonName
    {
        get
        {
            return GetValue(PrimaryButtonNameProperty);
        }

        set
        {
            SetValue(PrimaryButtonNameProperty, value);
        }
    }

    public string? MenuButtonName
    {
        get
        {
            return GetValue(MenuButtonNameProperty);
        }

        set
        {
            SetValue(MenuButtonNameProperty, value);
        }
    }

    public string PrimaryText
    {
        get
        {
            return GetValue(PrimaryTextProperty);
        }

        set
        {
            SetValue(PrimaryTextProperty, value);
        }
    }

    public MaterialIconKind PrimaryIcon
    {
        get
        {
            return GetValue(PrimaryIconProperty);
        }

        set
        {
            SetValue(PrimaryIconProperty, value);
        }
    }

    public IBrush? PrimaryIconBrush
    {
        get
        {
            return GetValue(PrimaryIconBrushProperty);
        }

        set
        {
            SetValue(PrimaryIconBrushProperty, value);
        }
    }

    public ICommand? PrimaryCommand
    {
        get
        {
            return GetValue(PrimaryCommandProperty);
        }

        set
        {
            SetValue(PrimaryCommandProperty, value);
        }
    }

    public object? PrimaryCommandParameter
    {
        get
        {
            return GetValue(PrimaryCommandParameterProperty);
        }

        set
        {
            SetValue(PrimaryCommandParameterProperty, value);
        }
    }

    public bool IsPrimaryEnabled
    {
        get
        {
            return GetValue(IsPrimaryEnabledProperty);
        }

        set
        {
            SetValue(IsPrimaryEnabledProperty, value);
        }
    }

    public string? PrimaryDisabledReason
    {
        get
        {
            return GetValue(PrimaryDisabledReasonProperty);
        }

        set
        {
            SetValue(PrimaryDisabledReasonProperty, value);
        }
    }

    public bool IsMenuEnabled
    {
        get
        {
            return GetValue(IsMenuEnabledProperty);
        }

        set
        {
            SetValue(IsMenuEnabledProperty, value);
        }
    }

    public string? MenuDisabledReason
    {
        get
        {
            return GetValue(MenuDisabledReasonProperty);
        }

        set
        {
            SetValue(MenuDisabledReasonProperty, value);
        }
    }

    public string? MenuToolTip
    {
        get
        {
            return GetValue(MenuToolTipProperty);
        }

        set
        {
            SetValue(MenuToolTipProperty, value);
        }
    }

    public FlyoutBase? MenuFlyout
    {
        get
        {
            return GetValue(MenuFlyoutProperty);
        }

        set
        {
            SetValue(MenuFlyoutProperty, value);
        }
    }

    public double PrimaryMinWidth
    {
        get
        {
            return GetValue(PrimaryMinWidthProperty);
        }

        set
        {
            SetValue(PrimaryMinWidthProperty, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PrimaryButtonNameProperty && !string.IsNullOrWhiteSpace(PrimaryButtonName))
        {
            PrimaryActionButton.Name = PrimaryButtonName;
        }
        else if (change.Property == MenuButtonNameProperty && !string.IsNullOrWhiteSpace(MenuButtonName))
        {
            MenuActionButton.Name = MenuButtonName;
        }
        else if (change.Property == PrimaryDisabledReasonProperty)
        {
            DisabledTooltip.SetReason(PrimaryActionButton, PrimaryDisabledReason);
        }
        else if (change.Property == MenuDisabledReasonProperty)
        {
            DisabledTooltip.SetReason(MenuActionButton, MenuDisabledReason);
        }
        else if (change.Property == MenuFlyoutProperty)
        {
            MenuActionButton.Flyout = MenuFlyout;
            PopupCoordinator.Register(MenuFlyout);
        }
    }
}