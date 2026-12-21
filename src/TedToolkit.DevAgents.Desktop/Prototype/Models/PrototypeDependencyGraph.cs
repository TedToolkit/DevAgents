// -----------------------------------------------------------------------
// <copyright file="PrototypeDependencyGraph.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Media;

using CommunityToolkit.Mvvm.Input;

using Material.Icons;

using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed record PrototypeDependencyGraph(
    IReadOnlyList<PrototypeGraphNode> Nodes, IReadOnlyList<PrototypeGraphEdge> Edges, double Width, double Height)
{
    private const double NODE_WIDTH = 220;
    private const double NODE_HEIGHT = 88;
    private const double COLUMN_GAP = 80;
    private const double ROW_GAP = 14;
    private const double PADDING = 14;

    public static PrototypeDependencyGraph Create(IReadOnlyList<PrototypeTask> tasks, Action<PrototypeTask> open)
    {
        var references = tasks.ToDictionary(task => task.Reference, StringComparer.Ordinal);
        var prerequisites = tasks.ToDictionary(task => task.Reference, task => task.Prerequisites.Select(reference =>
        {
            var number = reference.Split(' ')[0];
            return references.ContainsKey(number) ? number : reference;
        }).ToArray(), StringComparer.Ordinal);
        var prerequisiteOrder = prerequisites.Values.SelectMany(items => items).Distinct().ToArray();
        var external = prerequisiteOrder.Where(reference => !references.ContainsKey(reference)).ToArray();
        var levels = external.ToDictionary(reference => reference, _ => 0, StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            GetLevel(task.Reference, []);
        }

        var nodes = new List<PrototypeGraphNode>();
        var rowByLevel = new Dictionary<int, int>();
        foreach (var reference in prerequisiteOrder.Concat(tasks.Select(task => task.Reference)).Distinct()
                     .OrderBy(reference => levels[reference]))
        {
            var level = levels[reference];
            var row = rowByLevel.GetValueOrDefault(level);
            rowByLevel[level] = row + 1;
            var x = PADDING + (level * (NODE_WIDTH + COLUMN_GAP));
            var y = PADDING + (row * (NODE_HEIGHT + ROW_GAP));
            if (references.TryGetValue(reference, out var task))
            {
                nodes.Add(new(reference, task.Title, task.State, task.StateIcon, task.StateBrush, x, y,
                    new RelayCommand(() => open(task))));
            }
            else
            {
                nodes.Add(new(reference, "External issue", "External prerequisite", MaterialIconKind.LinkVariant,
                    Brushes.SlateGray, x, y, null));
            }
        }

        var nodeByReference = nodes.ToDictionary(node => node.Reference, StringComparer.Ordinal);
        var edges = prerequisites.SelectMany(pair => pair.Value.Select(reference =>
        {
            var source = nodeByReference[reference];
            var target = nodeByReference[pair.Key];
            return new PrototypeGraphEdge(new Point(source.X + NODE_WIDTH, source.Y + (NODE_HEIGHT / 2)),
                new Point(target.X, target.Y + (NODE_HEIGHT / 2)));
        })).ToArray();
        var width = nodes.Count == 0 ? 900 : Math.Max(900, nodes.Max(node => node.X) + NODE_WIDTH + PADDING);
        var height = nodes.Count == 0 ? 650 : Math.Max(650, nodes.Max(node => node.Y) + NODE_HEIGHT + PADDING);
        return new(nodes, edges, width, height);

        int GetLevel(string reference, HashSet<string> visiting)
        {
            if (levels.TryGetValue(reference, out var existing))
            {
                return existing;
            }

            if (!visiting.Add(reference))
            {
                return 0;
            }

            var dependencies = prerequisites[reference];
            var level = dependencies.Length == 0 ? 0 : dependencies.Max(item => GetLevel(item, visiting)) + 1;
            visiting.Remove(reference);
            levels[reference] = level;
            return level;
        }
    }
}