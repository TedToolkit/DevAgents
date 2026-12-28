// -----------------------------------------------------------------------
// <copyright file="IWorkspaceManifestStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public interface IWorkspaceManifestStore
{
    Task<WorkspaceDocument> OpenAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument?> PreviewAsync(string root, CancellationToken cancellationToken);

    Task<bool> MatchesProjectBindingAsync(string checkout, ProjectRegistration project, CancellationToken cancellationToken);

    async Task<WorkspaceDocument?> PreviewAsync(string root, IProgress<GitCheckout> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var document = await PreviewAsync(root, cancellationToken).ConfigureAwait(false);
        foreach (var checkout in document?.Checkouts ?? [])
        {
            progress.Report(checkout);
        }

        return document;
    }

    async Task<WorkspaceDocument> OpenAsync(string root, IProgress<GitCheckout> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var document = await OpenAsync(root, cancellationToken).ConfigureAwait(false);
        foreach (var checkout in document.Checkouts)
        {
            progress.Report(checkout);
        }

        return document;
    }

    Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken);
}