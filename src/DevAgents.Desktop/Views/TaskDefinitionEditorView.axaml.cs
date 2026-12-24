// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditorView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDefinitionEditorView : UserControl
{
    public static readonly StyledProperty<bool> IsEditableProperty =
        AvaloniaProperty.Register<TaskDefinitionEditorView, bool>(nameof(IsEditable));

    public bool IsEditable
    {
        get
        {
            return GetValue(IsEditableProperty);
        }

        set
        {
            SetValue(IsEditableProperty, value);
        }
    }

    public TaskDefinitionEditorView()
    {
        InitializeComponent();
    }

    private void SectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        SectionScroll?.ScrollToHome();
    }
}