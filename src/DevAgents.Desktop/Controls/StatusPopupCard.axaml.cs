// -----------------------------------------------------------------------
// <copyright file="StatusPopupCard.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class StatusPopupCard : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<StatusPopupCard, string?>(nameof(Title));

    public static readonly StyledProperty<MaterialIconKind?> IconKindProperty =
        AvaloniaProperty.Register<StatusPopupCard, MaterialIconKind?>(nameof(IconKind));

    public static readonly StyledProperty<IBrush?> IconBrushProperty =
        AvaloniaProperty.Register<StatusPopupCard, IBrush?>(nameof(IconBrush));

    public static readonly StyledProperty<string?> CountTextProperty =
        AvaloniaProperty.Register<StatusPopupCard, string?>(nameof(CountText));

    public static readonly StyledProperty<bool> IsHeaderInteractiveProperty =
        AvaloniaProperty.Register<StatusPopupCard, bool>(nameof(IsHeaderInteractive));

    public static readonly StyledProperty<bool> IsHeaderEnabledProperty =
        AvaloniaProperty.Register<StatusPopupCard, bool>(nameof(IsHeaderEnabled), defaultValue: true);

    public static readonly StyledProperty<string?> DisabledHeaderReasonProperty =
        AvaloniaProperty.Register<StatusPopupCard, string?>(nameof(DisabledHeaderReason));

    public static readonly StyledProperty<object?> CardContentProperty =
        AvaloniaProperty.Register<StatusPopupCard, object?>(nameof(CardContent));

    public StatusPopupCard()
    {
        InitializeComponent();
    }

    public event EventHandler<RoutedEventArgs>? HeaderClicked;

    public string? Title
    {
        get
        {
            return GetValue(TitleProperty);
        }

        set
        {
            SetValue(TitleProperty, value);
        }
    }

    public MaterialIconKind? IconKind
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

    public IBrush? IconBrush
    {
        get
        {
            return GetValue(IconBrushProperty);
        }

        set
        {
            SetValue(IconBrushProperty, value);
        }
    }

    public string? CountText
    {
        get
        {
            return GetValue(CountTextProperty);
        }

        set
        {
            SetValue(CountTextProperty, value);
        }
    }

    public bool IsHeaderInteractive
    {
        get
        {
            return GetValue(IsHeaderInteractiveProperty);
        }

        set
        {
            SetValue(IsHeaderInteractiveProperty, value);
        }
    }

    public bool IsHeaderEnabled
    {
        get
        {
            return GetValue(IsHeaderEnabledProperty);
        }

        set
        {
            SetValue(IsHeaderEnabledProperty, value);
        }
    }

    public string? DisabledHeaderReason
    {
        get
        {
            return GetValue(DisabledHeaderReasonProperty);
        }

        set
        {
            SetValue(DisabledHeaderReasonProperty, value);
        }
    }

    public object? CardContent
    {
        get
        {
            return GetValue(CardContentProperty);
        }

        set
        {
            SetValue(CardContentProperty, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty)
        {
            var title = change.NewValue as string ?? "";
            InteractiveTitle.Text = title;
            StaticTitle.Text = title;
        }
        else if (change.Property == IconKindProperty)
        {
            if (change.NewValue is MaterialIconKind kind)
            {
                InteractiveIcon.Kind = kind;
                InteractiveIcon.IsVisible = true;
            }
            else
            {
                InteractiveIcon.IsVisible = false;
            }
        }
        else if (change.Property == IconBrushProperty)
        {
            InteractiveIcon.Foreground = change.NewValue as IBrush;
        }
        else if (change.Property == CountTextProperty)
        {
            var text = change.NewValue as string ?? "";
            var hasCount = !string.IsNullOrEmpty(text);
            InteractiveCount.Text = text;
            StaticCount.Text = text;
            InteractiveBadge.IsVisible = hasCount;
            StaticBadge.IsVisible = hasCount;
        }
        else if (change.Property == IsHeaderInteractiveProperty)
        {
            var interactive = change.NewValue is true;
            InteractiveHeader.IsVisible = interactive;
            StaticHeader.IsVisible = !interactive;
        }
        else if (change.Property == IsHeaderEnabledProperty)
        {
            InteractiveHeader.IsEnabled = change.NewValue is true;
        }
        else if (change.Property == DisabledHeaderReasonProperty)
        {
            DisabledTooltip.SetReason(InteractiveHeader, change.NewValue);
        }
        else if (change.Property == CardContentProperty)
        {
            BodyHost.Content = change.NewValue;
        }
    }

    private void HeaderButtonClicked(object? sender, RoutedEventArgs args)
    {
        HeaderClicked?.Invoke(this, args);
    }
}