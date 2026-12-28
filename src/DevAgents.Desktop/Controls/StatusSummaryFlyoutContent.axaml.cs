// -----------------------------------------------------------------------
// <copyright file="StatusSummaryFlyoutContent.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

using Material.Icons;

namespace DevAgents.Desktop.Controls;

internal sealed partial class StatusSummaryFlyoutContent : StackPanel
{
    public static readonly StyledProperty<string> HeaderTitleProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(HeaderTitle), defaultValue: "");

    public static readonly StyledProperty<string> ActiveCardTitleProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(ActiveCardTitle), defaultValue: "");

    public static readonly StyledProperty<string> ArchivedCardTitleProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(ArchivedCardTitle), defaultValue: "");

    public static readonly StyledProperty<MaterialIconKind> ActiveIconKindProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, MaterialIconKind>(nameof(ActiveIconKind));

    public static readonly StyledProperty<IBrush?> ActiveIconBrushProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, IBrush?>(nameof(ActiveIconBrush));

    public static readonly StyledProperty<int> ActiveCountProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, int>(nameof(ActiveCount));

    public static readonly StyledProperty<int> ArchivedCountProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, int>(nameof(ArchivedCount));

    public static readonly StyledProperty<bool> HasActiveProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, bool>(nameof(HasActive));

    public static readonly StyledProperty<bool> HasArchivedProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, bool>(nameof(HasArchived));

    public static readonly StyledProperty<string> NoActiveReasonProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(NoActiveReason), defaultValue: "");

    public static readonly StyledProperty<string> NoArchivedReasonProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(NoArchivedReason), defaultValue: "");

    public static readonly StyledProperty<string> NoItemsInStatusReasonProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, string>(nameof(NoItemsInStatusReason), defaultValue: "");

    public static readonly StyledProperty<IEnumerable?> ActiveItemsProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, IEnumerable?>(nameof(ActiveItems));

    public static readonly StyledProperty<IEnumerable?> ArchivedItemsProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, IEnumerable?>(nameof(ArchivedItems));

    public static readonly StyledProperty<bool> ShowDescriptionsProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, bool>(nameof(ShowDescriptions), defaultValue: false);

    public static readonly StyledProperty<double> FlyoutWidthProperty =
        AvaloniaProperty.Register<StatusSummaryFlyoutContent, double>(nameof(FlyoutWidth), defaultValue: 320);

    public StatusSummaryFlyoutContent()
    {
        InitializeComponent();
    }

    public event EventHandler<RoutedEventArgs>? ActiveHeaderClicked;

    public event EventHandler<RoutedEventArgs>? ArchivedHeaderClicked;

    public event EventHandler<object?>? StatusItemClicked;

    public string HeaderTitle
    {
        get
        {
            return GetValue(HeaderTitleProperty);
        }

        set
        {
            SetValue(HeaderTitleProperty, value);
        }
    }

    public string ActiveCardTitle
    {
        get
        {
            return GetValue(ActiveCardTitleProperty);
        }

        set
        {
            SetValue(ActiveCardTitleProperty, value);
        }
    }

    public string ArchivedCardTitle
    {
        get
        {
            return GetValue(ArchivedCardTitleProperty);
        }

        set
        {
            SetValue(ArchivedCardTitleProperty, value);
        }
    }

    public MaterialIconKind ActiveIconKind
    {
        get
        {
            return GetValue(ActiveIconKindProperty);
        }

        set
        {
            SetValue(ActiveIconKindProperty, value);
        }
    }

    public IBrush? ActiveIconBrush
    {
        get
        {
            return GetValue(ActiveIconBrushProperty);
        }

        set
        {
            SetValue(ActiveIconBrushProperty, value);
        }
    }

    public int ActiveCount
    {
        get
        {
            return GetValue(ActiveCountProperty);
        }

        set
        {
            SetValue(ActiveCountProperty, value);
        }
    }

    public int ArchivedCount
    {
        get
        {
            return GetValue(ArchivedCountProperty);
        }

        set
        {
            SetValue(ArchivedCountProperty, value);
        }
    }

    public bool HasActive
    {
        get
        {
            return GetValue(HasActiveProperty);
        }

        set
        {
            SetValue(HasActiveProperty, value);
        }
    }

    public bool HasArchived
    {
        get
        {
            return GetValue(HasArchivedProperty);
        }

        set
        {
            SetValue(HasArchivedProperty, value);
        }
    }

    public string NoActiveReason
    {
        get
        {
            return GetValue(NoActiveReasonProperty);
        }

        set
        {
            SetValue(NoActiveReasonProperty, value);
        }
    }

    public string NoArchivedReason
    {
        get
        {
            return GetValue(NoArchivedReasonProperty);
        }

        set
        {
            SetValue(NoArchivedReasonProperty, value);
        }
    }

    public string NoItemsInStatusReason
    {
        get
        {
            return GetValue(NoItemsInStatusReasonProperty);
        }

        set
        {
            SetValue(NoItemsInStatusReasonProperty, value);
        }
    }

    public IEnumerable? ActiveItems
    {
        get
        {
            return GetValue(ActiveItemsProperty);
        }

        set
        {
            SetValue(ActiveItemsProperty, value);
        }
    }

    public IEnumerable? ArchivedItems
    {
        get
        {
            return GetValue(ArchivedItemsProperty);
        }

        set
        {
            SetValue(ArchivedItemsProperty, value);
        }
    }

    public bool ShowDescriptions
    {
        get
        {
            return GetValue(ShowDescriptionsProperty);
        }

        set
        {
            SetValue(ShowDescriptionsProperty, value);
        }
    }

    public double FlyoutWidth
    {
        get
        {
            return GetValue(FlyoutWidthProperty);
        }

        set
        {
            SetValue(FlyoutWidthProperty, value);
        }
    }

    private void OnActiveHeaderClicked(object? sender, RoutedEventArgs args)
    {
        ActiveHeaderClicked?.Invoke(this, args);
    }

    private void OnArchivedHeaderClicked(object? sender, RoutedEventArgs args)
    {
        ArchivedHeaderClicked?.Invoke(this, args);
    }

    private void OnStatusItemClicked(object? sender, RoutedEventArgs args)
    {
        StatusItemClicked?.Invoke(this, (sender as Button)?.CommandParameter);
    }
}