// -----------------------------------------------------------------------
// <copyright file="DesktopSampleDataTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Samples;

namespace DevAgents.Tests;

internal sealed class DesktopSampleDataTests
{
    [Test]
    public async Task SharedCatalogCoversLinkedTasksAndStatusExamplesAsync()
    {
        var account = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, ProviderEndpoints.GitHubApiBaseUri, 1, "alex");
        var directory = Path.Combine(AppContext.BaseDirectory, "samples", "desktop");
        var projects = SampleProject.Load(account, directory, RuntimeFixture.ObservedAt);
        var statuses = new HashSet<TaskDisplayStatus>();
        await Assert.That(projects.Count).IsGreaterThanOrEqualTo(4);
        foreach (var sample in projects)
        {
            var project = sample.Preview.Project;
            await Assert.That(project.Issues.FinishedAt).IsEqualTo(RuntimeFixture.ObservedAt);
            var unprepared = project.Registration.LastKnownFullName == "Sample/Notebook" ? 2 : 0;
            await Assert.That(project.Issues.Issues.Count).IsEqualTo(sample.Tasks.Tasks.Count + unprepared);
            await Assert.That(project.Issues.Issues.Any(item => item.Issue.Assignees.Contains(new NativeAccount(1, "alex")))).IsTrue();
            foreach (var row in sample.Tasks.Tasks)
            {
                statuses.Add(TaskStatusPresentation.Resolve(row));
                var source = row.Task.Current.Sources.Single().Source;
                var issue = project.Issues.Issues.Single(item => item.Reference == source);
                await Assert.That(row.Task.Current.Title).IsEqualTo(issue.Issue.Title);
                await Assert.That(row.Task.Current.Prerequisites.All(item => item.TaskId != row.Task.Id)).IsTrue();
            }
        }

        await Assert.That(statuses.Count).IsGreaterThanOrEqualTo(10);
    }
}