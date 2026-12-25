// -----------------------------------------------------------------------
// <copyright file="SearchFilterComposer.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevAgents.Desktop.Controls;

internal sealed partial class SearchFilterComposer : UserControl
{
    public static readonly StyledProperty<object?> QueryContentProperty =
        AvaloniaProperty.Register<SearchFilterComposer, object?>(nameof(QueryContent));

    public static readonly StyledProperty<object?> SuggestionsContentProperty =
        AvaloniaProperty.Register<SearchFilterComposer, object?>(nameof(SuggestionsContent));

    public static readonly StyledProperty<object?> FilterActionsProperty =
        AvaloniaProperty.Register<SearchFilterComposer, object?>(nameof(FilterActions));

    public static readonly StyledProperty<object?> TrailingActionsProperty =
        AvaloniaProperty.Register<SearchFilterComposer, object?>(nameof(TrailingActions));

    public static readonly StyledProperty<bool> HasClearableQueryProperty =
        AvaloniaProperty.Register<SearchFilterComposer, bool>(nameof(HasClearableQuery));

    public static readonly StyledProperty<ICommand?> ClearCommandProperty =
        AvaloniaProperty.Register<SearchFilterComposer, ICommand?>(nameof(ClearCommand));

    public static readonly StyledProperty<string?> ClearToolTipProperty =
        AvaloniaProperty.Register<SearchFilterComposer, string?>(nameof(ClearToolTip));

    public static readonly StyledProperty<string?> ClearAutomationNameProperty =
        AvaloniaProperty.Register<SearchFilterComposer, string?>(nameof(ClearAutomationName));

    public static readonly StyledProperty<string?> ClearButtonNameProperty =
        AvaloniaProperty.Register<SearchFilterComposer, string?>(nameof(ClearButtonName));

    public SearchFilterComposer()
    {
        InitializeComponent();
    }

    public event EventHandler<RoutedEventArgs>? ClearRequested;

    public object? QueryContent
    {
        get
        {
            return GetValue(QueryContentProperty);
        }

        set
        {
            SetValue(QueryContentProperty, value);
        }
    }

    public object? SuggestionsContent
    {
        get
        {
            return GetValue(SuggestionsContentProperty);
        }

        set
        {
            SetValue(SuggestionsContentProperty, value);
        }
    }

    public object? FilterActions
    {
        get
        {
            return GetValue(FilterActionsProperty);
        }

        set
        {
            SetValue(FilterActionsProperty, value);
        }
    }

    public object? TrailingActions
    {
        get
        {
            return GetValue(TrailingActionsProperty);
        }

        set
        {
            SetValue(TrailingActionsProperty, value);
        }
    }

    public bool HasClearableQuery
    {
        get
        {
            return GetValue(HasClearableQueryProperty);
        }

        set
        {
            SetValue(HasClearableQueryProperty, value);
        }
    }

    public ICommand? ClearCommand
    {
        get
        {
            return GetValue(ClearCommandProperty);
        }

        set
        {
            SetValue(ClearCommandProperty, value);
        }
    }

    public string? ClearToolTip
    {
        get
        {
            return GetValue(ClearToolTipProperty);
        }

        set
        {
            SetValue(ClearToolTipProperty, value);
        }
    }

    public string? ClearAutomationName
    {
        get
        {
            return GetValue(ClearAutomationNameProperty);
        }

        set
        {
            SetValue(ClearAutomationNameProperty, value);
        }
    }

    public string? ClearButtonName
    {
        get
        {
            return GetValue(ClearButtonNameProperty);
        }

        set
        {
            SetValue(ClearButtonNameProperty, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == QueryContentProperty)
        {
            QueryHost.Content = change.NewValue;
        }
        else if (change.Property == SuggestionsContentProperty)
        {
            SuggestionsHost.Content = change.NewValue;
            SuggestionsHost.IsVisible = change.NewValue is not null;
        }
        else if (change.Property == FilterActionsProperty)
        {
            FilterActionsHost.Content = change.NewValue;
        }
        else if (change.Property == TrailingActionsProperty)
        {
            TrailingActionsHost.Content = change.NewValue;
            TrailingActionsHost.IsVisible = change.NewValue is not null;
        }
        else if (change.Property == HasClearableQueryProperty)
        {
            ClearButton.IsVisible = change.NewValue is true;
        }
        else if (change.Property == ClearCommandProperty)
        {
            ClearButton.Command = change.NewValue as ICommand;
        }
        else if (change.Property == ClearToolTipProperty)
        {
            ToolTip.SetTip(ClearButton, change.NewValue);
        }
        else if (change.Property == ClearAutomationNameProperty)
        {
            AutomationProperties.SetName(ClearButton, change.NewValue as string);
        }
        else if (change.Property == ClearButtonNameProperty)
        {
            ClearButton.Name = change.NewValue as string;
        }
    }

    private void ClearButtonClicked(object? sender, RoutedEventArgs args)
    {
        ClearRequested?.Invoke(this, args);
    }
}