using System.Diagnostics.CodeAnalysis;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TedToolkit.DevAgents.Desktop.Prototype;

[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Created by Avalonia XAML.")]
internal sealed class PrototypeGraphEdges : Control
{
    public static readonly StyledProperty<IReadOnlyList<PrototypeGraphEdge>?> EdgesProperty =
        AvaloniaProperty.Register<PrototypeGraphEdges, IReadOnlyList<PrototypeGraphEdge>?>(nameof(Edges));

    static PrototypeGraphEdges()
    {
        AffectsRender<PrototypeGraphEdges>(EdgesProperty);
    }

    public IReadOnlyList<PrototypeGraphEdge>? Edges
    {
        get
        {
            return GetValue(EdgesProperty);
        }

        set
        {
            SetValue(EdgesProperty, value);
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Edges is null)
        {
            return;
        }

        var pen = new Pen(Brushes.SlateGray, 1.5);
        foreach (var edge in Edges)
        {
            var midX = (edge.Start.X + edge.End.X) / 2;
            var first = new Point(midX, edge.Start.Y);
            var second = new Point(midX, edge.End.Y);
            context.DrawLine(pen, edge.Start, first);
            context.DrawLine(pen, first, second);
            context.DrawLine(pen, second, edge.End);
            context.DrawLine(pen, edge.End, new Point(edge.End.X - 7, edge.End.Y - 4));
            context.DrawLine(pen, edge.End, new Point(edge.End.X - 7, edge.End.Y + 4));
        }
    }
}