// -----------------------------------------------------------------------
// <copyright file="RowMetadata.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

namespace DevAgents.Desktop.Controls;

/// <summary>Rebinds the fixed template for each position in a small, immutable row metadata snapshot.</summary>
internal sealed class RowMetadata : ItemsControl
{
    public static readonly StyledProperty<IReadOnlyList<object>?> ValuesProperty =
        AvaloniaProperty.Register<RowMetadata, IReadOnlyList<object>?>(nameof(Values));

    public IReadOnlyList<object>? Values
    {
        get
        {
            return GetValue(ValuesProperty);
        }

        set
        {
            SetValue(ValuesProperty, value);
        }
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(ItemsControl);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ValuesProperty && change.Property != ItemTemplateProperty)
        {
            return;
        }

        if (change.Property == ItemTemplateProperty)
        {
            Items.Clear();
        }

        if (ItemTemplate is not { } template)
        {
            return;
        }

        var values = Values ?? [];
        while (Items.Count > values.Count)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (index < Items.Count)
            {
                ((Control)Items[index]!).DataContext = value;
                continue;
            }

            var child = template.Build(value) ?? throw new InvalidOperationException("A metadata template is required.");
            child.DataContext = value;
            Items.Add(child);
        }
    }
}