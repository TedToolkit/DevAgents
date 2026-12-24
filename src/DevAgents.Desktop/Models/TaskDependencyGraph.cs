// -----------------------------------------------------------------------
// <copyright file="TaskDependencyGraph.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDependencyGraph(IReadOnlyList<TaskGraphNode> Nodes, IReadOnlyList<TaskGraphEdge> Edges,
    double Width, double Height)
{
    internal const double NODE_WIDTH = 292;

    private const double MIN_NODE_HEIGHT = 84;

    private const double COLUMN_GAP = 56;

    private const double ROW_GAP = 8;

    private const double PADDING = 10;

    internal static TaskDependencyGraph Empty { get; } = new([], [], 400, 300);

    public bool IsEmpty
    {
        get
        {
            return Nodes.Count == 0;
        }
    }

    internal static TaskDependencyGraph Create(IReadOnlyList<TaskGraphItem> available, IEnumerable<TaskSelectionKey> visible)
    {
        var tasks = available.ToDictionary(item => item.Key);
        var entries = new Dictionary<GraphKey, NodeInfo>();
        var prerequisites = new Dictionary<GraphKey, GraphKey[]>();
        foreach (var key in visible.Distinct())
        {
            if (tasks.TryGetValue(key, out var task))
            {
                AddTask(task);
            }
        }

        if (entries.Count == 0)
        {
            return Empty;
        }

        var levels = new Dictionary<GraphKey, int>();
        foreach (var key in entries.Keys)
        {
            GetLevel(key, []);
        }

        var nextRows = new Dictionary<int, double>();
        var nodes = new Dictionary<GraphKey, TaskGraphNode>();
        foreach (var key in entries.Keys.OrderBy(key => levels[key]))
        {
            var level = levels[key];
            var y = nextRows.GetValueOrDefault(level, PADDING);
            var entry = entries[key];
            var typeface = new Typeface(FontFamily.Default, weight: FontWeight.Bold);
            using var title = new TextLayout(entry.Title, typeface, 14, Brushes.Transparent,
                textWrapping: TextWrapping.Wrap, maxWidth: NODE_WIDTH - 18);
            var nodeHeight = Math.Max(MIN_NODE_HEIGHT, Math.Ceiling(title.Height) + 58);
            nodes.Add(key, new(entry.Reference, entry.Title, entry.Context, entry.Status,
                PADDING + (level * (NODE_WIDTH + COLUMN_GAP)), y, nodeHeight, entry.Open, entry.Row));
            nextRows[level] = y + nodeHeight + ROW_GAP;
        }

        var edges = prerequisites.SelectMany(pair => pair.Value.Select(source =>
        {
            var from = nodes[source];
            var to = nodes[pair.Key];
            return new TaskGraphEdge(new Point(from.X + NODE_WIDTH, from.Y + (from.Height / 2)),
                new Point(to.X, to.Y + (to.Height / 2)));
        })).ToArray();
        var width = Math.Max(400, nodes.Values.Max(node => node.X) + NODE_WIDTH + PADDING);
        var height = Math.Max(300, nodes.Values.Max(node => node.Y + node.Height) + PADDING);
        return new(nodes.Values.ToArray(), edges, width, height);

        void AddTask(TaskGraphItem item)
        {
            var key = new GraphKey(item.Key, null);
            var definition = item.Task.Current;
            var context = string.IsNullOrEmpty(item.ProjectPath)
                ? definition.TargetBranch : $"{item.ProjectPath} · {definition.TargetBranch}";
            if (!entries.TryAdd(key, new(item.Task.DisplayReference, definition.Title, context, item.Status, item.Open, item.Row)))
            {
                return;
            }

            var dependencies = new List<GraphKey>();
            foreach (var dependency in definition.Prerequisites)
            {
                var reference = item.Key with { TaskId = dependency.TaskId ?? 0, };
                var source = new GraphKey(reference, dependency.TaskId is null ? dependency.ExternalIssue : null);
                if (dependency.TaskId is not null && tasks.TryGetValue(reference, out var task))
                {
                    AddTask(task);
                }
                else
                {
                    entries.TryAdd(source, new(dependency.ExternalIssue ?? $"&{dependency.TaskId}",
                        dependency.RequiredOutcome, dependency.TargetBranch ?? item.ProjectPath,
                        Localization.Tasks.Prerequisites, null, null));
                    prerequisites.TryAdd(source, []);
                }

                dependencies.Add(source);
            }

            prerequisites[key] = dependencies.Distinct().ToArray();
        }

        int GetLevel(GraphKey key, HashSet<GraphKey> visiting)
        {
            if (levels.TryGetValue(key, out var existing))
            {
                return existing;
            }

            if (!visiting.Add(key))
            {
                return 0;
            }

            var sources = prerequisites[key];
            var level = sources.Length == 0 ? 0 : sources.Max(source => GetLevel(source, visiting)) + 1;
            visiting.Remove(key);
            levels[key] = level;
            return level;
        }
    }

    private sealed record GraphKey(TaskSelectionKey Owner, string? External);

    private sealed record NodeInfo(string Reference, string Title, string Context, string Status, ICommand? Open, object? Row);
}