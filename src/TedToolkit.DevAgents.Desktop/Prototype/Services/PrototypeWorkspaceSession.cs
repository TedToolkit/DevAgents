// -----------------------------------------------------------------------
// <copyright file="PrototypeWorkspaceSession.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;

using Avalonia.Controls;
using Avalonia.Threading;

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;
using TedToolkit.DevAgents.Desktop.Prototype.Views;

namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed class PrototypeWorkspaceSession
{
    private readonly Dictionary<PrototypeWorkspace, PrototypeWindow> _windows = [];

    private readonly List<PrototypeWorkspace> _recent;

    private readonly DispatcherTimer _mergeTimer = new() { Interval = TimeSpan.FromSeconds(30), };

    public PrototypeWorkspaceSession()
    {
        _recent = [.. Workspaces,];
        foreach (var workspace in Workspaces)
        {
            workspace.Conversation.Add(new("DevAgents", "Select a project to focus its work, or ask for a workspace summary."));
        }

        ApplicationSettings.PropertyChanged += (_, _) => RefreshGlobalStatus();
        PendingDecisions.CollectionChanged += (_, _) => RefreshGlobalStatus();
        _mergeTimer.Tick += (_, _) => CheckPendingMerges();
    }

    public IReadOnlyList<PrototypeWorkspace> Workspaces { get; } =
        [new("Development", "C:/Workspaces/Development", PrototypeData.CreateGroups()),
            new("Research Lab", "C:/Workspaces/Research", PrototypeData.CreateLabGroups()),];

    public IReadOnlyList<PrototypeWorkspace> OpenWorkspaces
    {
        get
        {
            return _windows.Keys.ToArray();
        }
    }

    public IReadOnlyList<PrototypeWorkspace> RecentWorkspaces
    {
        get
        {
            return _recent.Where(workspace => !_windows.ContainsKey(workspace)).ToArray();
        }
    }

    public PrototypeApplicationSettings ApplicationSettings { get; } = new();

    public ObservableCollection<PrototypePendingDecision> PendingDecisions { get; } = [];

    public PrototypeWindow CreateInitialWindow()
    {
        return CreateWindow(Workspaces[0]);
    }

    public void OpenWorkspace(PrototypeWorkspace workspace, Action<PrototypeViewModel>? navigate = null)
    {
        if (!_windows.TryGetValue(workspace, out var window))
        {
            window = CreateWindow(workspace);
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
        navigate?.Invoke((PrototypeViewModel)window.DataContext!);
    }

    public void RemoveRecent(PrototypeWorkspace workspace)
    {
        _recent.Remove(workspace);
    }

    public void CloseWorkspace(PrototypeWorkspace workspace)
    {
        _windows.GetValueOrDefault(workspace)?.Close();
    }

    public void Exit()
    {
        foreach (var window in _windows.Values.ToArray())
        {
            window.Close();
        }
    }

    public void RefreshViews(PrototypeViewModel source)
    {
        foreach (var window in _windows.Values)
        {
            var model = (PrototypeViewModel)window.DataContext!;
            if (ReferenceEquals(model, source))
            {
                continue;
            }

            if (model.SelectedWorkspace == source.SelectedWorkspace)
            {
                model.RefreshWorkspace();
            }

            model.RefreshGlobalStatus();
        }
    }

    public void CheckPendingMerges()
    {
        foreach (var workspace in Workspaces)
        {
            var completed = false;
            foreach (var project in workspace.Groups.SelectMany(group => group.AllProjects))
            {
                foreach (var task in project.Tasks.Where(task => task.IsAwaitingMerge))
                {
                    task.LastMergeCheck = DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                    task.ObservedMergeState = task.SampleMergeState;
                    if (task.ObservedMergeState == "Merged")
                    {
                        RecordMerge(project, task);
                        completed = true;
                    }
                }
            }

            if (completed && _windows.TryGetValue(workspace, out var window))
            {
                ((PrototypeViewModel)window.DataContext!).RefreshWorkspace();
            }
        }

        RefreshGlobalStatus();
    }

    private PrototypeWindow CreateWindow(PrototypeWorkspace workspace)
    {
        var model = new PrototypeViewModel(this, workspace);
        var window = new PrototypeWindow() { DataContext = model, Title = $"{workspace.Name} - DevAgents", };
        _windows.Add(workspace, window);
        _recent.Remove(workspace);
        _recent.Insert(0, workspace);
        window.Closed += (_, _) =>
        {
            _windows.Remove(workspace);
            model.Detach();
            if (_windows.Count != 0)
            {
                return;
            }

            _mergeTimer.Stop();
        };
        _mergeTimer.Start();
        CheckPendingMerges();
        return window;
    }

    private void RefreshGlobalStatus()
    {
        foreach (var window in _windows.Values)
        {
            ((PrototypeViewModel)window.DataContext!).RefreshGlobalStatus();
        }
    }

    private static void RecordMerge(PrototypeProject project, PrototypeTask task)
    {
        task.PriorWorkflowSteps = PrototypeWorkflowData.ForTask(task).Select(step => step.Stage == "Merge"
            ? step with { State = "Completed", Summary = "Observed integration into the target branch.", }
            : step).ToArray();
        task.Delivery = $"{task.NativeProposal} · Merged";
        task.State = "Completed";
        foreach (var dependent in project.Tasks.Where(item => item.State == "Blocked" && item.Prerequisites.Count > 0))
        {
            if (dependent.Prerequisites.All(reference => project.Tasks.Any(item => item.State == "Completed"
                && reference.StartsWith(item.Reference + " ·", StringComparison.Ordinal))))
            {
                dependent.State = "Ready";
            }
        }
    }
}