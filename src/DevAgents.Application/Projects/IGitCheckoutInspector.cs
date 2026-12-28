// -----------------------------------------------------------------------
// <copyright file="IGitCheckoutInspector.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IGitCheckoutInspector
{
#pragma warning disable RCS1231 // Asynchronous implementations cannot use in parameters.
    Task InitializeProjectAsync(ProjectLaunchPlan plan, Uri remote, string token, Func<string, Task> saveRevision,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Git initialization is unavailable.");
    }
#pragma warning restore RCS1231

    Task<string> ResolveWorkspaceRootAsync(string root, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, CancellationToken cancellationToken);

    Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, CancellationToken cancellationToken);

    async Task<IReadOnlyList<GitCheckout>> PreviewAsync(string root, IProgress<GitCheckout> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var checkouts = await PreviewAsync(root, cancellationToken).ConfigureAwait(false);
        foreach (var checkout in checkouts)
        {
            progress.Report(checkout);
        }

        return checkouts;
    }

    async Task<IReadOnlyList<GitCheckout>> DiscoverAsync(string root, IProgress<GitCheckout>? progress,
        CancellationToken cancellationToken)
    {
        var discovered = await DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        if (progress is not null)
        {
            foreach (var item in discovered)
            {
                progress.Report(item);
            }
        }

        return discovered;
    }

    Task<GitCheckout> InspectAsync(string root, string checkout, CancellationToken cancellationToken);

    Task<GitCheckout> ConfigureRemoteAsync(string root, string checkout, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, string>> ReadGuidanceAsync(string checkout, string branch, string revision,
        CancellationToken cancellationToken);

    Task<GuidanceObservation> InspectGuidanceAsync(string checkout, string branch, string revision, CancellationToken cancellationToken);

    Task<ProjectSetupObservation> InspectProjectSetupAsync(string checkout, string branch, string revision,
        ProjectSetupConfiguration? savedConfiguration, CancellationToken cancellationToken,
        string? defaultBranch = null, string? remoteName = null, RepositoryPlatform? platform = null);

    Task<string?> ResolveLocalBranchRevisionAsync(string checkout, string branch, string? remoteName,
        in CancellationToken cancellationToken)
    {
        return Task.FromResult<string?>(null);
    }

    Task<ProjectSetupConfiguration> DetectProjectSetupAsync(string checkout, string revision, CancellationToken cancellationToken,
        RepositoryPlatform? platform = null);

    Task<IReadOnlyDictionary<string, string>> ReadProjectContextFilesAsync(string checkout, string revision,
        IReadOnlyList<string> paths, int maxTotalBytes, CancellationToken cancellationToken);

    Task<bool> FetchRevisionAsync(string checkout, Uri repository, string revision, RepositoryPlatform provider, string token,
        CancellationToken cancellationToken);

    Task<PlanningCheckout> OpenPlanningCheckoutAsync(string checkout, string revision, CancellationToken cancellationToken);

#pragma warning disable RCS1231 // Interface implementation is async and cannot take an in parameter.
    Task<IReadOnlyList<string>> ListBranchesAsync(string checkout, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}