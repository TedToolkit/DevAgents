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

    private const int MAX_SPARES = 4;

    private readonly Stack<RowHost> _spares = [];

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
            foreach (var host in Items.Cast<RowHost>().Concat(_spares))
            {
                LogicalChildren.Remove(host.Row);
            }

            Items.Clear();
            _spares.Clear();
        }

        if (ItemTemplate is not { } template)
        {
            return;
        }

        var values = Values ?? [];
        while (Items.Count > values.Count)
        {
            var host = (RowHost)Items[^1]!;
            Items.RemoveAt(Items.Count - 1);
            host.Row.DataContext = null;
            if (_spares.Count < MAX_SPARES)
            {
                _spares.Push(host);
            }
            else
            {
                LogicalChildren.Remove(host.Row);
            }
        }

        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (index < Items.Count)
            {
                ((RowHost)Items[index]!).Row.DataContext = value;
                continue;
            }

            if (!_spares.TryPop(out var host))
            {
                var child = template.Build(value) ?? throw new InvalidOperationException("A metadata template is required.");
                host = new(child);
                child.DataContext = value;
                LogicalChildren.Add(child);
            }
            else
            {
                host.Row.DataContext = value;
            }

            Items.Add(host);
        }
    }
}