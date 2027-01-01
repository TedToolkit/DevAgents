// -----------------------------------------------------------------------
// <copyright file="MarkdownEditableField.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Controls;

internal sealed partial class MarkdownEditableField : UserControl
{
    public static readonly StyledProperty<bool> UsePreviewProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(UsePreview), true);

    public static readonly StyledProperty<bool> ShowMicrophoneProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(ShowMicrophone), true);

    public static readonly StyledProperty<double> EditorMaxHeightProperty =
        AvaloniaProperty.Register<MarkdownEditableField, double>(nameof(EditorMaxHeight), 160d);

    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<MarkdownEditableField, string>(nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<MarkdownEditableField, string>(nameof(PlaceholderText), "");

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<bool> AcceptsReturnProperty =
        AvaloniaProperty.Register<MarkdownEditableField, bool>(nameof(AcceptsReturn), true);

    public static readonly StyledProperty<double> FieldMinHeightProperty =
        AvaloniaProperty.Register<MarkdownEditableField, double>(nameof(FieldMinHeight), 36d);

    public static readonly DirectProperty<MarkdownEditableField, bool> IsEditingProperty =
        AvaloniaProperty.RegisterDirect<MarkdownEditableField, bool>(nameof(IsEditing), o => o.IsEditing);

    private WorkspaceViewModel? _recording;

    private bool _isEditing;

    public MarkdownEditableField()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => StopRecording();
        DataContextChanged += (_, _) => StopRecording();
        UpdateCursor();
    }

    public event EventHandler? EditingFinished;

    public bool UsePreview
    {
        get
        {
            return GetValue(UsePreviewProperty);
        }

        set
        {
            SetValue(UsePreviewProperty, value);
        }
    }

    public bool ShowMicrophone
    {
        get
        {
            return GetValue(ShowMicrophoneProperty);
        }

        set
        {
            SetValue(ShowMicrophoneProperty, value);
        }
    }

    public double EditorMaxHeight
    {
        get
        {
            return GetValue(EditorMaxHeightProperty);
        }

        set
        {
            SetValue(EditorMaxHeightProperty, value);
        }
    }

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
        if ((change.Property == ShowMicrophoneProperty && !ShowMicrophone) || (change.Property == IsReadOnlyProperty && IsReadOnly))
        {
            StopRecording();
        }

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

    internal void FocusEditor()
    {
        if (UsePreview && !IsReadOnly)
        {
            IsEditing = true;
        }

        EditorBox.Focus();
    }

    private void StopRecording()
    {
        _recording?.StopDictationCommand.Execute(null);
    }

    private async void Dictate(object? sender, RoutedEventArgs args)
    {
        if (IsReadOnly || !ShowMicrophone || !IsEffectivelyEnabled || DataContext is not { } target
            || TopLevel.GetTopLevel(this)?.DataContext is not WorkspaceViewModel { IsDictating: false, } model)
        {
            return;
        }

        FocusEditor();
        _recording = model;
        StopNoteButton.IsVisible = true;
        try
        {
            await model.DictateFieldAsync(target, Append, message => NoteDiagnostic.Text = message).ConfigureAwait(true);
        }
        finally
        {
            StopNoteButton.IsVisible = false;
            _recording = null;
        }

        void Append(string transcript)
        {
            if (!ReferenceEquals(DataContext, target) || IsReadOnly || !IsEffectivelyEnabled)
            {
                return;
            }

            var value = WorkspaceViewModel.AppendSpeech(Text, transcript);
            SetCurrentValue(TextProperty, value);
            EditorBox.CaretIndex = value.Length;
        }
    }

    internal void ExitEditing()
    {
        StopRecording();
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
        StopRecording();
        if (!IsEditing)
        {
            return;
        }

        IsEditing = false;
        EditingFinished?.Invoke(this, EventArgs.Empty);
    }

    private void EditorKeyDown(object? sender, KeyEventArgs args)
    {
        if (!UsePreview || args.Key != Key.Escape)
        {
            return;
        }

        ExitEditing();
        args.Handled = true;
    }
}