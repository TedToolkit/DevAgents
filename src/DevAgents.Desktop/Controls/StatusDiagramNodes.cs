// -----------------------------------------------------------------------
// <copyright file="StatusDiagramNodes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Controls;
using Avalonia.Layout;

using DevAgents.Desktop.Models;

using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Controls;

internal sealed class StatusDiagramNodes<TStatus>(Action updateInspection)
    where TStatus : struct, Enum
{
    private readonly Dictionary<TStatus, (Button Button, Border Badge, TextBlock Count)> _nodes = [];

    private TStatus? _pinnedStatus;

    private TStatus? _hoveredStatus;

    public TStatus? InspectedStatus
    {
        get
        {
            return _hoveredStatus ?? _pinnedStatus;
        }
    }

    public void Pin(TStatus? status)
    {
        _pinnedStatus = status;
        updateInspection();
    }

    public Button Add(IStatusDiagramChoice<TStatus> choice, Func<MaterialIcon, TextBlock, Border, Button> createButton)
    {
        var status = choice.Status;
        var icon = new MaterialIcon()
        {
            Kind = choice.Icon,
            Foreground = choice.Brush,
            Width = 15,
            Height = 15,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var label = new TextBlock()
        {
            Text = choice.Label,
            FontSize = 11.5,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var countText = new TextBlock()
        {
            FontSize = 10.5,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badge = new Border()
        {
            IsVisible = false,
            Padding = new(4, 1),
            Child = countText,
        };
        badge.Classes.Add("metaBadge");

        var button = createButton(icon, label, badge);
        button.Tag = status;
        button.Classes.Add("statusDiagramNode");
        button.PointerEntered += (_, _) =>
        {
            _hoveredStatus = status;
            updateInspection();
        };
        button.PointerExited += (_, _) =>
        {
            if (!IsStatus(_hoveredStatus, status))
            {
                return;
            }

            _hoveredStatus = null;
            updateInspection();
        };
        button.Click += (_, _) => Pin(IsStatus(_pinnedStatus, status) ? null : status);

        _nodes.Add(status, (button, badge, countText));
        return button;
    }

    public void UpdateCounts(IEnumerable<IStatusDiagramChoice<TStatus>>? choices)
    {
        var counts = choices?.ToDictionary(item => item.Status, item => item.Count);
        foreach (var (status, (_, badge, countText)) in _nodes)
        {
            if (counts is not null && counts.TryGetValue(status, out var count) && count > 0)
            {
                countText.Text = count.ToString(CultureInfo.InvariantCulture);
                badge.IsVisible = true;
            }
            else
            {
                badge.IsVisible = false;
            }
        }
    }

    public void Highlight(TStatus? active, IReadOnlySet<TStatus>? reachable = null)
    {
        foreach (var (status, (button, _, _)) in _nodes)
        {
            button.Classes.Set("active", IsStatus(active, status));
            button.Classes.Set("reachable", reachable?.Contains(status) == true);
        }
    }

    private static bool IsStatus(TStatus? candidate, TStatus status)
    {
        return candidate is { } value && EqualityComparer<TStatus>.Default.Equals(value, status);
    }
}