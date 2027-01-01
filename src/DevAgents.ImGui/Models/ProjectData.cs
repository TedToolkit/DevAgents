// -----------------------------------------------------------------------
// <copyright file="ProjectData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

internal sealed class ProjectData(ProjectObservation project)
{
    private readonly Dictionary<TaskIssueSelection, string> _coverage = [];

    private readonly Dictionary<TaskIssueSelection, string> _sampleCoverage = [];

    private TaskProjectView? _tasks;

    public string ShortName { get; } = project.Registration.LastKnownFullName.Split('/')[^1];

    public ProjectObservation Project { get; } = project;

    public ProjectRegistration Registration
    {
        get
        {
            return Project.Registration;
        }
    }

    public RepositoryIdentity Identity
    {
        get
        {
            return Registration.Identity;
        }
    }

    public string Name
    {
        get
        {
            return Registration.LastKnownFullName;
        }
    }

    public IReadOnlyList<ManagedIssue> Issues { get; set; } = [];

    public IReadOnlyList<ManagedReview> Reviews { get; set; } = [];

    public TaskProjectView? Tasks
    {
        get
        {
            return _tasks;
        }

        set
        {
            _tasks = value;
            _coverage.Clear();
            _sampleCoverage.Clear();
            foreach (var item in value?.Tasks ?? [])
            {
                if (!item.Task.RetainsIssueCoverage)
                {
                    continue;
                }

                var map = item.IsSample ? _sampleCoverage : _coverage;
                foreach (var source in item.Task.Current.Sources)
                {
                    map.TryAdd(source.Source, $"Covered by {item.Task.DisplayReference}");
                }
            }
        }
    }

    public string? Coverage(TaskIssueSelection source, bool aggregate)
    {
        return _coverage.GetValueOrDefault(source) ?? (aggregate ? _sampleCoverage.GetValueOrDefault(source) : null);
    }

    public Dictionary<int, ReviewExecutionStatus> ReviewStatuses { get; } = [];

    public ReviewExecutionStatus ReviewStatus(int number)
    {
        return ReviewStatuses.GetValueOrDefault(number, ReviewExecutionStatus.Idle);
    }

    public ManagedIssue? Issue(long? nativeId)
    {
        return Issues.FirstOrDefault(issue => issue.Source.Issue.Id == nativeId);
    }

    public ManagedReview? Review(long? nativeId)
    {
        return Reviews.FirstOrDefault(review => review.NativeId == nativeId);
    }
}