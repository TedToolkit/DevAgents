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
    internal const int CURRENT_SCHEMA_VERSION = 2;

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

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        using var parsed = JsonDocument.Parse(bytes);
        if (!parsed.RootElement.TryGetProperty("schemaVersion", out var versionProp)
            || !versionProp.TryGetInt32(out var version))
        {
            throw new InvalidDataException("The repository .devagents/setup.json schema version is unsupported.");
        }

        if (version == 1)
        {
            var documentV1 = JsonSerializer.Deserialize(bytes, ProjectSetupJsonContext.Default.ProjectSetupDocumentV1)
                ?? throw new InvalidDataException("The repository .devagents/setup.json schema version is unsupported.");
            return new(
                NormalizeScriptPath(documentV1.VerificationScript),
                documentV1.Categories?.Product ?? [],
                documentV1.Categories?.Principles ?? [],
                documentV1.Categories?.Architecture ?? [],
                documentV1.Categories?.Testing ?? [],
                documentV1.Categories?.Delivery ?? [],
                documentV1.Categories?.Other ?? []);
        }

        if (version != CURRENT_SCHEMA_VERSION)
        {
            throw new InvalidDataException("The repository .devagents/setup.json schema version is unsupported.");
        }

        var document = JsonSerializer.Deserialize(bytes, ProjectSetupJsonContext.Default.ProjectSetupDocument)
            ?? throw new InvalidDataException("The repository .devagents/setup.json schema version is unsupported.");
        return new(
            NormalizeScriptPath(document.VerificationScript),
            document.Categories?.Product?.Patterns ?? [],
            document.Categories?.Principles?.Patterns ?? [],
            document.Categories?.Architecture?.Patterns ?? [],
            document.Categories?.Testing?.Patterns ?? [],
            document.Categories?.Delivery?.Patterns ?? [],
            document.Categories?.Other?.Patterns ?? [],
            ProjectContextMapBuilder.NormalizePrompt(document.VerificationPrompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Product?.Prompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Principles?.Prompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Architecture?.Prompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Testing?.Prompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Delivery?.Prompt),
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Other?.Prompt));
    }

    /// <inheritdoc/>
    public async Task WriteAsync(string checkout, ProjectSetupConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var directory = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(directory, FILE_NAME);
        ProjectStoragePaths.RequireOrdinaryFile(path);

        var normalizedScript = NormalizeScriptPath(configuration.VerificationScript);
        if (normalizedScript is not null && !GitIgnoreMatcher.IsSafeRelativePath(normalizedScript))
        {
            throw new ArgumentException("Verification script must be a safe repository-relative path.", nameof(configuration));
        }

        var document = new ProjectSetupDocument(
            CURRENT_SCHEMA_VERSION,
            normalizedScript,
            new(
                new(configuration.Product, ProjectContextMapBuilder.NormalizePrompt(configuration.ProductPrompt)),
                new(configuration.Principles, ProjectContextMapBuilder.NormalizePrompt(configuration.PrinciplesPrompt)),
                new(configuration.Architecture, ProjectContextMapBuilder.NormalizePrompt(configuration.ArchitecturePrompt)),
                new(configuration.Testing, ProjectContextMapBuilder.NormalizePrompt(configuration.TestingPrompt)),
                new(configuration.Delivery, ProjectContextMapBuilder.NormalizePrompt(configuration.DeliveryPrompt)),
                new(configuration.Other, ProjectContextMapBuilder.NormalizePrompt(configuration.OtherPrompt))),
            ProjectContextMapBuilder.NormalizePrompt(configuration.VerificationPrompt));
        await ProjectStoragePaths.WriteAtomicAsync(path,
            (stream, token) => JsonSerializer.SerializeAsync(stream, document, ProjectSetupJsonContext.Default.ProjectSetupDocument,
                token),
            true,
            cancellationToken).ConfigureAwait(false);
    }

    private static string? NormalizeScriptPath(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim().Replace('\\', '/');
    }

    private static string FilePath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), FILE_NAME);
    }
}