// -----------------------------------------------------------------------
// <copyright file="ProjectObjectResolverTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.EntryPoints;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Tasks;
using TedToolkit.DevAgents.Infrastructure.Issues;
using TedToolkit.DevAgents.Infrastructure.Tasks;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ProjectObjectResolverTests
{
    [Test]
    public async Task QualifiedProjectRequiresNamespaceOrServerWhenNamesOverlapAsync()
    {
        var first = Registration(RepositoryPlatform.GitHub, "https://api.github.com/", "TedToolkit/Geometry", 42);
        var second = Registration(RepositoryPlatform.GitLab, "https://gitlab.example:8443/instance/api/v4/", "TedToolkit/Geometry", 42);
        var third = Registration(RepositoryPlatform.GitLab, "https://gitlab.example:8443/instance/api/v4/", "Other/Geometry", 43);
        var manifest = new WorkspaceManifest(1, Guid.NewGuid(), [], [first, second, third,]);

        await Assert.That(() => ProjectObjectResolver.SelectProject(manifest, "Geometry")).Throws<InvalidOperationException>();
        await Assert.That(() => ProjectObjectResolver.SelectProject(manifest, "TedToolkit/Geometry"))
            .Throws<InvalidOperationException>();
        await Assert.That(ProjectObjectResolver.SelectProject(manifest, "Other/Geometry").Identity).IsEqualTo(third.Identity);
        await Assert.That(ProjectObjectResolver.SelectProject(manifest, "github.com/TedToolkit/Geometry").Identity)
            .IsEqualTo(first.Identity);
        await Assert.That(ProjectObjectResolver.SelectProject(manifest,
            "https://gitlab.example:8443/instance/TedToolkit/Geometry").Identity)
            .IsEqualTo(second.Identity);
        await Assert.That(ProjectObjectResolver.SelectProject(manifest, "gitlab.example:8443/instance/api/v4/TedToolkit/Geometry")
            .Identity).IsEqualTo(second.Identity);
        await Assert.That(() => ProjectObjectResolver.SelectProject(manifest, "another.example/TedToolkit/Geometry"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ResolvesPersistedObjectsAndCliWithoutDispatchAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var source = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var runtimeFixture = TaskPreparationServiceTests.PrepareAsyncTests.CreateRuntime(source);
        using var runtime = runtimeFixture.CreateService();
        var agents = runtimeFixture.CreateWorkflow(runtime);
        var taskStore = new TaskProjectStore(Path.Combine(fixture.Root, "task-state"));
        var tasks = new TaskPreparationService(fixture.Service, taskStore, agents, TimeProvider.System);
        var prepared = await tasks.PrepareAsync(project, [source.Reference,], false, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(prepared.Status).IsEqualTo(PreparationStatus.Prepared);
        var issues = new ManagedIssueService(fixture.Service, new ManagedProjectStore(), taskStore, agents, TimeProvider.System);
        var nativeReview = new Uri("https://github.com/owner/repo/pull/21");
        await issues.ObserveReviewAsync(project, 200, 21, nativeReview, "candidate", CancellationToken.None).ConfigureAwait(false);
        var resolver = new ProjectObjectResolver(fixture.Service, tasks, issues);
        var runsBeforeResolution = runtimeFixture.RunCalls;

        var issue = await resolver.ResolveAsync("repo/#1", null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(issue.Reference).IsEqualTo(new ProjectObjectReference(ProjectObjectKind.Issue, 1));
        await Assert.That(issue.NativeUrl).IsEqualTo(source.Issue.Url);
        await Assert.That(issue.Project).IsEqualTo(project);
        await Assert.That(issue.ProjectStateId).IsEqualTo(fixture.Service.State.Projects.Single().Registration.ProjectStateId);
        var task = await resolver.ResolveAsync("&1", project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(task.Reference).IsEqualTo(new ProjectObjectReference(ProjectObjectKind.Task, 1));
        await Assert.That(task.NativeUrl).IsNull();
        var review = await resolver.ResolveAsync("https://github.com/owner/repo/!1", null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(review.Title).IsEqualTo("PR #21");
        await Assert.That(review.NativeUrl).IsEqualTo(nativeReview);

        await Assert.That(() => resolver.ResolveAsync("#1", null, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => resolver.ResolveAsync("&2", project, CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => resolver.ResolveAsync("#01", project, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(() => resolver.ResolveAsync("elsewhere/#1", project, CancellationToken.None))
            .Throws<InvalidOperationException>();

        var chat = new DesktopChatFixture();
        var cli = new CommandLineApplication(runtime, agents, fixture.Service, chat, resolver);
        var output = new StringWriter();
        await using var outputLifetime = output.ConfigureAwait(false);
        var error = new StringWriter();
        await using var errorLifetime = error.ConfigureAwait(false);
        var qualified = await cli.RunAsync(["--resolve-reference", fixture.Root, "owner/repo/!1",], output, error,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(qualified).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("owner/repo/!1: PR #21");
        await Assert.That(output.ToString()).Contains(nativeReview.ToString());
        var scoped = await cli.RunAsync(["--resolve-reference", fixture.Root, "repo", "&1",], output, error,
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(scoped).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("owner/repo/&1:");
        var invalid = await cli.RunAsync(["--resolve-reference", fixture.Root, "#1",], output, error, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(invalid).IsEqualTo(1);
        await Assert.That(error.ToString()).Contains("Project context");
        await Assert.That(runtimeFixture.RunCalls).IsEqualTo(runsBeforeResolution);
        await Assert.That(chat.SentContext).IsNull();
    }

    private static ProjectRegistration Registration(RepositoryPlatform provider, string apiBase, string fullName, long repositoryId)
    {
        return new(new(provider, new Uri(apiBase), repositoryId), Guid.NewGuid(), 1, fullName, "main", fullName, "origin", null,
            IssueIntakeRule.Default, 60)
        { ProjectStateId = Guid.NewGuid(), };
    }
}