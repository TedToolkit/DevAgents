// -----------------------------------------------------------------------
// <copyright file="SampleWorkspace.Git.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

namespace DevAgents.Samples;

internal sealed partial class SampleWorkspace
{
    public Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken)
    {
        return WorkspacePaths.SamePath(root, _root) ? Task.FromResult(_root) : throw ReadOnly();
    }

    public Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken)
    {
        return WorkspacePaths.SamePath(root, _root) ? Task.FromResult(_checkouts) : throw ReadOnly();
    }

    public Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken)
    {
        return DiscoverAsync(root, cancellationToken);
    }

    public Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken)
    {
        var item = _checkouts.FirstOrDefault(candidate =>
            WorkspacePaths.SamePath(Path.Combine(_root, candidate.RelativePath), checkout));
        return Task.FromResult(item ?? throw ReadOnly());
    }

    public Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken)
    {
        throw ReadOnly();
    }

    public Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());
    }

    public Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(new GuidanceObservation(branch, revision, true, []));
    }

    public Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
        ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
        string? defaultBranch = null, string? remoteName = null, RepositoryPlatform? platform = null)
    {
        var configuration = savedConfiguration ?? ProjectContextMapBuilder.DetectDefaults([], platform);
        return Task.FromResult(new ProjectSetupObservation(branch, SampleProject.REVISION, true, savedConfiguration is not null,
            configuration, null, false, null, [], "Sample project", SampleProject.REVISION, "main", ["main",]));
    }

    public Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision, CancellationToken cancellationToken,
        RepositoryPlatform? platform = null)
    {
        return Task.FromResult(ProjectContextMapBuilder.DetectDefaults([], platform));
    }

    public Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
        IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken)
    {
        return ReadGuidanceAsync(checkout, "main", revision, cancellationToken);
    }

    public Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider, string token,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(false);
    }

    public Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, CancellationToken cancellationToken)
    {
        return Task.FromResult(new PlanningCheckout(checkout, () => ValueTask.CompletedTask));
    }
}