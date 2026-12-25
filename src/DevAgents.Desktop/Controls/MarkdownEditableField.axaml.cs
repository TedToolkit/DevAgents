// -----------------------------------------------------------------------
// <copyright file="MarkdownEditableField.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DevAgents.Desktop.Controls;

internal sealed partial class MarkdownEditableField : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<MarkdownEditableField, string>(nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<MarkdownEditableField, string>(nameof(PlaceholderText), "");

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<bool> AcceptsReturnProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(AcceptsReturn), true);

    public static readonly StyledProperty<double> FieldMinHeightProperty =
        AvaloniaProperty.Register<MarkdownEditableField, double>(nameof(FieldMinHeight), 42.0);

    public static readonly DirectProperty<MarkdownEditableField, bool> IsEditingProperty =
        AvaloniaProperty.RegisterDirect<MarkdownEditableField, bool>(nameof(IsEditing), o => o.IsEditing);

    private bool _isEditing;

    public MarkdownEditableField()
    {
        InitializeComponent();
        UpdateCursor();
    }

    public event EventHandler? EditingFinished;

    public string Text
    {
        get
        {
            return GetValue(TextProperty);
        }

        set
        {
            SetValue(TextProperty, value);
        }
    }

    public string PlaceholderText
    {
        get
        {
            return GetValue(PlaceholderTextProperty);
        }

        set
        {
            SetValue(PlaceholderTextProperty, value);
        }
    }

    public bool IsReadOnly
    {
        get
        {
            return GetValue(IsReadOnlyProperty);
        }

        set
        {
            SetValue(IsReadOnlyProperty, value);
        }
    }

    public bool AcceptsReturn
    {
        get
        {
            return GetValue(AcceptsReturnProperty);
        }

        set
        {
            SetValue(AcceptsReturnProperty, value);
        }
    }

    public double FieldMinHeight
    {
        get
        {
            return GetValue(FieldMinHeightProperty);
        }

        set
        {
            SetValue(FieldMinHeightProperty, value);
        }
    }

    public bool IsEditing
    {
        get
        {
            return _isEditing;
        }

        private set
        {
            SetAndRaise(IsEditingProperty, ref _isEditing, value);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsReadOnlyProperty)
        {
            return;
        }

        UpdateCursor();
        IsEditing &= !IsReadOnly;
    }

    private void UpdateCursor()
    {
        PreviewSurface.Cursor = new(IsReadOnly ? StandardCursorType.Arrow : StandardCursorType.Ibeam);
    }

    private void PreviewPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (IsReadOnly || !args.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        IsEditing = true;
        Dispatcher.UIThread.Post(() =>
        {
            EditorBox.Focus();
            EditorBox.CaretIndex = EditorBox.Text?.Length ?? 0;
        });
    }

    internal void ExitEditing()
    {
        var wasEditing = IsEditing;
        IsEditing = false;
        if (EditorBox.IsFocused)
        {
            TopLevel.GetTopLevel(this)?.FocusManager?.Focus(null);
        }

        if (!wasEditing)
        {
            return;
        }

        EditingFinished?.Invoke(this, EventArgs.Empty);
    }

    private void EditorLostFocus(object? sender, RoutedEventArgs args)
    {
        var wasEditing = IsEditing;
        IsEditing = false;
        if (!wasEditing)
        {
            return;
        }

        EditingFinished?.Invoke(this, EventArgs.Empty);
    }

    private void EditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Escape)
        {
            return;
        }

        ExitEditing();
        args.Handled = true;
    }
}