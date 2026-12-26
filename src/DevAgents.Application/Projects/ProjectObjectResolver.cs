// -----------------------------------------------------------------------
// <copyright file="ProjectObjectResolver.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Projects;

[Singleton<IProjectObjectResolver>]
public sealed class ProjectObjectResolver(IWorkspaceService workspaces, ITaskService tasks, IManagedIssueService issues)
    : IProjectObjectResolver
{
    public RepositoryIdentity ResolveProject(string qualifier)
    {
        return SelectProject(RequireManifest(workspaces.State), qualifier).Identity;
    }

    public async Task<ProjectObjectResolution> ResolveAsync(string reference, RepositoryIdentity? contextProject,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        var state = workspaces.State;
        var manifest = RequireManifest(state);
        var separator = reference.LastIndexOf('/', StringComparison.Ordinal);
        if (!ProjectObjectReference.TryParse(reference[(separator + 1)..], out var parsed))
        {
            throw new ArgumentException("Use a local #, & or ! reference with a positive integer identifier.", nameof(reference));
        }

        var project = separator < 0 ? SelectContextProject(manifest, contextProject) : SelectProject(manifest, reference[..separator]);
        var resolved = parsed.Kind switch
        {
            ProjectObjectKind.Issue => await ResolveIssueAsync(project, parsed, cancellationToken).ConfigureAwait(false),
            ProjectObjectKind.Task => await ResolveTaskAsync(project, parsed, cancellationToken).ConfigureAwait(false),
            ProjectObjectKind.Review => await ResolveReviewAsync(project, parsed, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException("Select a supported Project object kind."),
        };

        var current = workspaces.State;
        if (current.Root != state.Root || current.Manifest?.WorkspaceId != manifest.WorkspaceId
            || current.Manifest.Projects.All(item => item.Identity != project.Identity || item.ProjectStateId != project.ProjectStateId
                || item.CheckoutPath != project.CheckoutPath))
        {
            throw new InvalidOperationException("The registered Project changed during reference resolution. Try again.");
        }

        return resolved;
    }

    internal static ProjectRegistration SelectProject(WorkspaceManifest manifest, string qualifier)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifier);
        var matches = manifest.Projects.Where(project => MatchesProject(project, qualifier)).Take(2).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException("The qualified reference does not identify a registered Project."),
            _ => throw new InvalidOperationException("The Project reference is ambiguous. Use its namespace and server address."),
        };
    }

    private static ProjectRegistration SelectContextProject(WorkspaceManifest manifest, RepositoryIdentity? contextProject)
    {
        if (contextProject is null)
        {
            throw new InvalidOperationException("Select a Project context or use a qualified Project reference.");
        }

        return manifest.Projects.SingleOrDefault(item => item.Identity == contextProject)
            ?? throw new InvalidOperationException("The reference context is no longer a registered Project.");
    }

    private static bool MatchesProject(ProjectRegistration project, string qualifier)
    {
        var fullName = project.LastKnownFullName;
        var repositoryName = fullName[(fullName.LastIndexOf('/', StringComparison.Ordinal) + 1)..];
        if (SameName(qualifier, fullName) || SameName(qualifier, repositoryName))
        {
            return true;
        }

        var endpoint = project.Identity.ApiBaseUri;
        var apiPath = endpoint.AbsolutePath.TrimEnd('/');
        if (MatchesServer(qualifier, endpoint.GetLeftPart(UriPartial.Authority), endpoint.Authority, apiPath, fullName))
        {
            return true;
        }

        if (project.Identity.Provider == RepositoryPlatform.GitHub && endpoint == new Uri("https://api.github.com/"))
        {
            return MatchesServer(qualifier, "https://github.com", "github.com", "", fullName);
        }

        var apiSuffix = project.Identity.Provider == RepositoryPlatform.GitLab ? "/api/v4" : "/api/v3";
        return apiPath.EndsWith(apiSuffix, StringComparison.OrdinalIgnoreCase)
            && MatchesServer(qualifier, endpoint.GetLeftPart(UriPartial.Authority), endpoint.Authority,
                apiPath[..^apiSuffix.Length], fullName);
    }

    private static bool MatchesServer(string qualifier, string origin, string authority, string basePath, string fullName)
    {
        var path = $"{basePath}/{fullName}";
        return SameName(qualifier, origin + path) || SameName(qualifier, authority + path);
    }

    private static bool SameName(string left, string right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static WorkspaceManifest RequireManifest(WorkspaceState state)
    {
        return state.Manifest ?? throw new InvalidOperationException("Open a registered Workspace first.");
    }

    private async Task<ProjectObjectResolution> ResolveIssueAsync(ProjectRegistration project, ProjectObjectReference reference,
        CancellationToken cancellationToken)
    {
        var items = await issues.ReadAsync(project.Identity, cancellationToken).ConfigureAwait(false);
        var issue = items.SingleOrDefault(item => item.Id == reference.Number) ?? throw UnknownReference();
        return new(project.Identity, project.ProjectStateId, project.LastKnownFullName, reference, issue.Source.Issue.Title,
            issue.Source.Issue.Url);
    }

    private async Task<ProjectObjectResolution> ResolveTaskAsync(ProjectRegistration project, ProjectObjectReference reference,
        CancellationToken cancellationToken)
    {
        var view = await tasks.ReadAsync(project.Identity, cancellationToken).ConfigureAwait(false);
        var task = view.Tasks.SingleOrDefault(item => item.Task.Id == reference.Number)
            ?? view.Tasks.SingleOrDefault(item => item.IsSample && item.Task.PreviewNumber == reference.Number)
            ?? throw UnknownReference();
        return new(project.Identity, project.ProjectStateId, project.LastKnownFullName,
            reference, task.Task.Current.Title, PreviewTaskId: task.IsSample ? task.Task.Id : null);
    }

    private async Task<ProjectObjectResolution> ResolveReviewAsync(ProjectRegistration project, ProjectObjectReference reference,
        CancellationToken cancellationToken)
    {
        var items = await issues.ReadReviewsAsync(project.Identity, cancellationToken).ConfigureAwait(false);
        var review = items.SingleOrDefault(item => item.Id == reference.Number) ?? throw UnknownReference();
        var nativeKind = project.Identity.Provider == RepositoryPlatform.GitLab ? "MR !" : "PR #";
        var title = string.Create(CultureInfo.InvariantCulture, $"{nativeKind}{review.NativeNumber}");
        return new(project.Identity, project.ProjectStateId, project.LastKnownFullName, reference, title, review.NativeUrl);
    }

    private static InvalidOperationException UnknownReference()
    {
        return new("The local reference does not identify a managed object in the selected Project.");
    }
}