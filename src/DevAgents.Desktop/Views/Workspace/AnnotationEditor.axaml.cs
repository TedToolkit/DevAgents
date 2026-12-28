// -----------------------------------------------------------------------
// <copyright file="AnnotationEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class AnnotationEditor : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<AnnotationEditor, string>(nameof(Text), "", defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> PlaceholderTextProperty =
        AvaloniaProperty.Register<AnnotationEditor, string>(nameof(PlaceholderText), "");

    public static readonly StyledProperty<bool> IsSelectedProperty =
        AvaloniaProperty.Register<AnnotationEditor, bool>(nameof(IsSelected));

    private WorkspaceViewModel? _recording;

    public AnnotationEditor()
    {
        InitializeComponent();
        PropertyChanged += (_, change) =>
        {
            if (change.Property != IsSelectedProperty || IsSelected)
            {
                return;
            }

            _recording?.StopDictationCommand.Execute(null);
        };
        DetachedFromVisualTree += (_, _) => _recording?.StopDictationCommand.Execute(null);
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

    public bool IsSelected
    {
        get
        {
            return GetValue(IsSelectedProperty);
        }

        set
        {
            SetValue(IsSelectedProperty, value);
        }
    }

    internal void FocusEditor()
    {
        EditorBox.Focus();
    }

    internal static bool IsCardTap(object? source, Border card)
    {
        // Let editors keep their caret and buttons handle their own action.
        return source is Visual visual && !visual.GetSelfAndVisualAncestors()
            .TakeWhile(control => control != card).Any(control => control is Button or TextBox or ScrollBar);
    }

    internal static bool IsBackground(object? source, Visual? surface = null)
    {
        return source is Visual visual && !visual.GetSelfAndVisualAncestors()
            .Any(control => control is Button or ScrollBar || control == surface
                || (control is Border border && border.Classes.Contains("annotationCard")));
    }

    private async void Dictate(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not { } target
            || TopLevel.GetTopLevel(this)?.DataContext is not WorkspaceViewModel { IsDictating: false, } model)
        {
            return;
        }

        FocusEditor();
        _recording = model;
        StopNoteButton.IsVisible = true;
        try
        {
            await model.DictateAnnotationAsync(target, message => NoteDiagnostic.Text = message).ConfigureAwait(true);
        }
        finally
        {
            StopNoteButton.IsVisible = false;
            _recording = null;
        }
    }
}