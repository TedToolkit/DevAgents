// -----------------------------------------------------------------------
// <copyright file="RepositoryLocalProjectSetupStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IProjectSetupStore>]
public sealed class RepositoryLocalProjectSetupStore : IProjectSetupStore
{
    internal const int CURRENT_SCHEMA_VERSION = 1;

    internal const string FILE_NAME = "setup.json";

    /// <inheritdoc/>
    public async Task<ProjectSetupConfiguration?> ReadAsync(string checkout, CancellationToken cancellationToken)
    {
        var path = FilePath(checkout);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return null;
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous);
        await using (stream.ConfigureAwait(false))
        {
            var document = await JsonSerializer.DeserializeAsync(stream, ProjectSetupJsonContext.Default.ProjectSetupDocument,
                cancellationToken).ConfigureAwait(false);
            if (document is null || document.SchemaVersion != CURRENT_SCHEMA_VERSION)
            {
                throw new InvalidDataException("The repository .devagents/setup.json schema version is unsupported.");
            }

            return new(
                string.IsNullOrWhiteSpace(document.VerificationScript) ? null : document.VerificationScript.Trim().Replace('\\', '/'),
                document.Categories?.Product ?? [],
                document.Categories?.Principles ?? [],
                document.Categories?.Architecture ?? [],
                document.Categories?.Testing ?? [],
                document.Categories?.Delivery ?? [],
                document.Categories?.Other ?? []);
        }
    }

    /// <inheritdoc/>
    public async Task WriteAsync(string checkout, ProjectSetupConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var directory = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(directory, FILE_NAME);
        ProjectStoragePaths.RequireOrdinaryFile(path);

        var normalizedScript = string.IsNullOrWhiteSpace(configuration.VerificationScript)
            ? null
            : configuration.VerificationScript.Trim().Replace('\\', '/');
        if (normalizedScript is not null && !GitIgnoreMatcher.IsSafeRelativePath(normalizedScript))
        {
            throw new ArgumentException("Verification script must be a safe repository-relative path.", nameof(configuration));
        }

        var document = new ProjectSetupDocument(
            CURRENT_SCHEMA_VERSION,
            normalizedScript,
            new(
                configuration.Product,
                configuration.Principles,
                configuration.Architecture,
                configuration.Testing,
                configuration.Delivery,
                configuration.Other));
        await ProjectStoragePaths.WriteAtomicAsync(path,
            (stream, token) => JsonSerializer.SerializeAsync(stream, document, ProjectSetupJsonContext.Default.ProjectSetupDocument,
                token),
            true,
            cancellationToken).ConfigureAwait(false);
    }

    private static string FilePath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), FILE_NAME);
    }
}