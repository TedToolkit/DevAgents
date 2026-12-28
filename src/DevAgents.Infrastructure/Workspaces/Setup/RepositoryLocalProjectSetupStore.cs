// -----------------------------------------------------------------------
// <copyright file="RepositoryLocalProjectSetupStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Other?.Prompt),
            ReadBranchOverrides(document.Branches),
            ReadDeliveryArtifacts(document.DeliveryArtifacts),
            document.Categories?.Issues?.Patterns ?? [],
            ProjectContextMapBuilder.NormalizePrompt(document.Categories?.Issues?.Prompt));
    }

    /// <inheritdoc/>
    public async Task WriteAsync(string checkout, ProjectSetupConfiguration configuration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var directory = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(directory, FILE_NAME);
        ProjectStoragePaths.RequireOrdinaryFile(path);

        var normalizedScript = NormalizeAndValidateScriptPath(configuration.VerificationScript, nameof(configuration));
        var branchesDoc = BuildBranchOverridesDocument(configuration.BranchOverrides, nameof(configuration));
        var document = new ProjectSetupDocument(
            CURRENT_SCHEMA_VERSION,
            normalizedScript,
            new(
                new(configuration.Product, ProjectContextMapBuilder.NormalizePrompt(configuration.ProductPrompt)),
                new(configuration.Principles, ProjectContextMapBuilder.NormalizePrompt(configuration.PrinciplesPrompt)),
                new(configuration.Architecture, ProjectContextMapBuilder.NormalizePrompt(configuration.ArchitecturePrompt)),
                new(configuration.Testing, ProjectContextMapBuilder.NormalizePrompt(configuration.TestingPrompt)),
                new(configuration.Delivery, ProjectContextMapBuilder.NormalizePrompt(configuration.DeliveryPrompt)),
                new(configuration.Other, ProjectContextMapBuilder.NormalizePrompt(configuration.OtherPrompt)),
                new(configuration.Issues ?? [], ProjectContextMapBuilder.NormalizePrompt(configuration.IssuesPrompt))),
            ProjectContextMapBuilder.NormalizePrompt(configuration.VerificationPrompt),
            branchesDoc,
            BuildDeliveryArtifactsDocument(configuration.DeliveryArtifacts, nameof(configuration)));
        await ProjectStoragePaths.WriteAtomicAsync(path,
            (stream, token) => JsonSerializer.SerializeAsync(stream, document, ProjectSetupJsonContext.Default.ProjectSetupDocument,
                token),
            true,
            cancellationToken).ConfigureAwait(false);
    }

    private static Dictionary<string, ProjectSetupBranchOverride>? ReadBranchOverrides(
        IReadOnlyDictionary<string, ProjectSetupBranchOverrideDocument>? branches)
    {
        if (branches is not { Count: > 0, })
        {
            return null;
        }

        var result = new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal);
        foreach (var (branchName, branchDoc) in branches)
        {
            if (string.IsNullOrWhiteSpace(branchName) || branchDoc is null)
            {
                continue;
            }

            var categoryOverrides = ReadCategoryOverrides(branchDoc.Categories);
            var deliveryArtifacts = ReadDeliveryArtifacts(branchDoc.DeliveryArtifacts);
            var entry = new ProjectSetupBranchOverride(
                branchDoc.Verification is not null,
                NormalizeScriptPath(branchDoc.Verification?.Script),
                ProjectContextMapBuilder.NormalizePrompt(branchDoc.Verification?.Prompt),
                categoryOverrides.Count > 0 ? categoryOverrides : null,
                branchDoc.DeliveryArtifacts is not null,
                deliveryArtifacts);
            if (!entry.IsEmpty)
            {
                result[branchName.Trim()] = entry;
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static Dictionary<string, ProjectSetupBranchOverrideDocument>? BuildBranchOverridesDocument(
        IReadOnlyDictionary<string, ProjectSetupBranchOverride>? branchOverrides, string paramName)
    {
        if (branchOverrides is not { Count: > 0, })
        {
            return null;
        }

        var result = new Dictionary<string, ProjectSetupBranchOverrideDocument>(StringComparer.Ordinal);
        foreach (var (branchName, branchOverride) in branchOverrides)
        {
            if (string.IsNullOrWhiteSpace(branchName) || branchOverride?.IsEmpty != false)
            {
                continue;
            }

            var verificationDoc = branchOverride.OverrideVerification
                ? new ProjectSetupVerificationOverrideDocument(
                    NormalizeAndValidateScriptPath(branchOverride.VerificationScript, paramName),
                    ProjectContextMapBuilder.NormalizePrompt(branchOverride.VerificationPrompt))
                : null;
            var categoriesDoc = BuildBranchCategoriesDocument(branchOverride.Categories);
            var deliveryArtifactsDoc = branchOverride.OverrideDeliveryArtifacts
                ? BuildDeliveryArtifactsDocument(branchOverride.DeliveryArtifacts, paramName) ?? new()
                : null;
            if (verificationDoc is not null || categoriesDoc is not null || deliveryArtifactsDoc is not null)
            {
                result[branchName.Trim()] = new(verificationDoc, categoriesDoc, deliveryArtifactsDoc);
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride> ReadCategoryOverrides(
        ProjectSetupCategoriesDocument? categories)
    {
        var result = new Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride>();
        if (categories is null)
        {
            return result;
        }

        AddCategoryOverride(result, ProjectContextCategory.Product, categories.Product);
        AddCategoryOverride(result, ProjectContextCategory.Principles, categories.Principles);
        AddCategoryOverride(result, ProjectContextCategory.Architecture, categories.Architecture);
        AddCategoryOverride(result, ProjectContextCategory.Testing, categories.Testing);
        AddCategoryOverride(result, ProjectContextCategory.Delivery, categories.Delivery);
        AddCategoryOverride(result, ProjectContextCategory.Other, categories.Other);
        AddCategoryOverride(result, ProjectContextCategory.Issues, categories.Issues);
        return result;
    }

    private static void AddCategoryOverride(
        Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride> target,
        ProjectContextCategory category,
        ProjectSetupCategoryEntryDocument? entry)
    {
        if (entry is null)
        {
            return;
        }

        target[category] = new(
            entry.Patterns ?? [],
            ProjectContextMapBuilder.NormalizePrompt(entry.Prompt));
    }

    private static ProjectSetupCategoriesDocument? BuildBranchCategoriesDocument(
        IReadOnlyDictionary<ProjectContextCategory, ProjectSetupCategoryOverride>? categories)
    {
        if (categories is null || categories.Count == 0)
        {
            return null;
        }

        static ProjectSetupCategoryEntryDocument? EntryFor(
            IReadOnlyDictionary<ProjectContextCategory, ProjectSetupCategoryOverride> map,
            ProjectContextCategory category)
        {
            return map.TryGetValue(category, out var value)
                ? new(value.Patterns ?? [], ProjectContextMapBuilder.NormalizePrompt(value.Prompt))
                : null;
        }

        var product = EntryFor(categories, ProjectContextCategory.Product);
        var principles = EntryFor(categories, ProjectContextCategory.Principles);
        var architecture = EntryFor(categories, ProjectContextCategory.Architecture);
        var testing = EntryFor(categories, ProjectContextCategory.Testing);
        var delivery = EntryFor(categories, ProjectContextCategory.Delivery);
        var other = EntryFor(categories, ProjectContextCategory.Other);
        var issues = EntryFor(categories, ProjectContextCategory.Issues);
        return product is null && principles is null && architecture is null
            && testing is null && delivery is null && other is null && issues is null
            ? null
            : new(product, principles, architecture, testing, delivery, other, issues);
    }

    private static string? NormalizeAndValidateScriptPath(string? value, string paramName)
    {
        var normalized = NormalizeScriptPath(value);
        if (normalized is not null && !GitIgnoreMatcher.IsSafeRelativePath(normalized))
        {
            throw new ArgumentException("Verification script must be a safe repository-relative path.", paramName);
        }

        return normalized;
    }

    private static string? NormalizeScriptPath(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim().Replace('\\', '/');
    }

    private static string FilePath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), FILE_NAME);
    }

    private static ProjectDeliveryArtifactOptions? ReadDeliveryArtifacts(ProjectSetupDeliveryArtifactsDocument? document)
    {
        if (document is null)
        {
            return null;
        }

        var patterns = NormalizePatterns(document.IncludePatterns);
        var command = string.IsNullOrWhiteSpace(document.PackagingCommand) ? null : document.PackagingCommand.Trim();
        var maxMb = document.MaxSizeMegabytes is >= 1 and <= 10240
            ? document.MaxSizeMegabytes
            : ProjectDeliveryArtifactOptions.DEFAULT_MAX_SIZE_MEGABYTES;
        return new(document.Enabled, patterns, command, maxMb);
    }

    private static ProjectSetupDeliveryArtifactsDocument? BuildDeliveryArtifactsDocument(
        ProjectDeliveryArtifactOptions? options,
        string paramName)
    {
        if (options is null)
        {
            return null;
        }

        if (options.MaxSizeMegabytes is < 1 or > 10240)
        {
            throw new ArgumentException("Delivery artifact max size must be between 1 and 10240 MB.", paramName);
        }

        var patterns = NormalizePatterns(options.IncludePatterns);
        var command = string.IsNullOrWhiteSpace(options.PackagingCommand) ? null : options.PackagingCommand.Trim();
        return new(options.Enabled, patterns.Length > 0 ? patterns : null, command, options.MaxSizeMegabytes);
    }

    private static string[] NormalizePatterns(IReadOnlyList<string>? patterns)
    {
        if (patterns is not { Count: > 0, })
        {
            return Array.Empty<string>();
        }

        return patterns
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item.Trim().Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}