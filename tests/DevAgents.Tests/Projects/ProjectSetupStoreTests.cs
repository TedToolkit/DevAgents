// -----------------------------------------------------------------------
// <copyright file="ProjectSetupStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ProjectSetupStoreTests
{
    [Test]
    public async Task RoundTripsConfigurationWithCommentsAndCreatesGitIgnoreAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new RepositoryLocalProjectSetupStore();

        var missing = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(missing).IsNull();

        var config = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["# Product docs", "README.md", "docs/product/**",],
            ["AGENTS.md",],
            ["docs/adr/**", "!docs/adr/archive/**",],
            ["docs/development/verification.md",],
            ["docs/development/commits.md",],
            ["docs/glossary.md",],
            "Run `-Fast` for inner loop; full verify before PR.",
            "Focus on **v2** requirements.",
            null,
            "Higher ADR numbers supersede older ADRs.",
            "Use **TUnit** for unit tests.",
            "Use Conventional Commits.",
            null);

        await store.WriteAsync(fixture.Checkout, config, CancellationToken.None).ConfigureAwait(false);
        var loaded = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(loaded).IsNotNull();
        await Assert.That(loaded!.VerificationScript).IsEqualTo("build/verify.ps1");
        await Assert.That(loaded.VerificationPrompt).IsEqualTo("Run `-Fast` for inner loop; full verify before PR.");
        await Assert.That(loaded.DeliveryArtifacts).IsNull();

        var withArtifacts = config with
        {
            DeliveryArtifacts = new(true, ["artifacts/publish/**",], "dotnet publish", 256),
            BranchOverrides = new Dictionary<string, ProjectSetupBranchOverride>()
            {
                ["release"] = new(
                    OverrideDeliveryArtifacts: true,
                    DeliveryArtifacts: new(true, ["dist/**",], null, 1024)),
            },
        };
        await store.WriteAsync(fixture.Checkout, withArtifacts, CancellationToken.None).ConfigureAwait(false);
        var loadedWithArtifacts = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(loadedWithArtifacts!.DeliveryArtifacts).IsNotNull();
        await Assert.That(loadedWithArtifacts.DeliveryArtifacts!.Enabled).IsTrue();
        await Assert.That(loadedWithArtifacts.DeliveryArtifacts.MaxSizeMegabytes).IsEqualTo(256);
        var releaseResolved = loadedWithArtifacts.ResolveForBranch("release", "development");
        await Assert.That(releaseResolved.DeliveryArtifacts!.MaxSizeMegabytes).IsEqualTo(1024);
        await Assert.That(loaded.Product.SequenceEqual(config.Product)).IsTrue();
        await Assert.That(loaded.ProductPrompt).IsEqualTo("Focus on **v2** requirements.");
        await Assert.That(loaded.Principles.SequenceEqual(config.Principles)).IsTrue();
        await Assert.That(loaded.PrinciplesPrompt).IsNull();
        await Assert.That(loaded.Architecture.SequenceEqual(config.Architecture)).IsTrue();
        await Assert.That(loaded.ArchitecturePrompt).IsEqualTo("Higher ADR numbers supersede older ADRs.");
        await Assert.That(loaded.Testing.SequenceEqual(config.Testing)).IsTrue();
        await Assert.That(loaded.TestingPrompt).IsEqualTo("Use **TUnit** for unit tests.");
        await Assert.That(loaded.Delivery.SequenceEqual(config.Delivery)).IsTrue();
        await Assert.That(loaded.DeliveryPrompt).IsEqualTo("Use Conventional Commits.");
        await Assert.That(loaded.Other.SequenceEqual(config.Other)).IsTrue();
        await Assert.That(loaded.OtherPrompt).IsNull();

        var ignorePath = Path.Combine(fixture.Checkout, ".devagents", ".gitignore");
        await Assert.That(File.Exists(ignorePath)).IsTrue();
        await Assert.That((await File.ReadAllTextAsync(ignorePath).ConfigureAwait(false)).Trim()).IsEqualTo("*");
    }

    [Test]
    public async Task ReadsLegacySchemaVersion1ConfigurationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new RepositoryLocalProjectSetupStore();
        var devAgentsDir = Path.Combine(fixture.Checkout, ".devagents");
        Directory.CreateDirectory(devAgentsDir);
        await File.WriteAllTextAsync(Path.Combine(devAgentsDir, ".gitignore"), "*\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(devAgentsDir, "setup.json"), """
            {
              "schemaVersion": 1,
              "verificationScript": "build/verify.ps1",
              "categories": {
                "product": ["README.md"],
                "principles": ["AGENTS.md"],
                "architecture": [],
                "testing": [],
                "delivery": [],
                "other": []
              }
            }
            """).ConfigureAwait(false);

        var loaded = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(loaded).IsNotNull();
        await Assert.That(loaded!.VerificationScript).IsEqualTo("build/verify.ps1");
        await Assert.That(loaded.VerificationPrompt).IsNull();
        await Assert.That(loaded.Product.SequenceEqual(["README.md",])).IsTrue();
        await Assert.That(loaded.Principles.SequenceEqual(["AGENTS.md",])).IsTrue();
        await Assert.That(loaded.ProductPrompt).IsNull();
    }

    [Test]
    public async Task RejectsUnsafeVerificationScriptPathAndUnsupportedSchemaVersionAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new RepositoryLocalProjectSetupStore();

        var unsafeConfig = ProjectSetupConfiguration.Empty with { VerificationScript = "../outside.ps1", };
        await Assert.That(() => store.WriteAsync(fixture.Checkout, unsafeConfig, CancellationToken.None))
            .Throws<ArgumentException>();

        var devAgentsDir = Path.Combine(fixture.Checkout, ".devagents");
        Directory.CreateDirectory(devAgentsDir);
        await File.WriteAllTextAsync(Path.Combine(devAgentsDir, ".gitignore"), "*\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(devAgentsDir, "setup.json"), """{"schemaVersion": 99}""")
            .ConfigureAwait(false);

        await Assert.That(() => store.ReadAsync(fixture.Checkout, CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task RoundTripsPerBranchOverridesAndPrunesEmptyEntriesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new RepositoryLocalProjectSetupStore();

        var branches = new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal)
        {
            ["release"] = new(
                OverrideVerification: true,
                VerificationScript: "build/verify-release.ps1",
                VerificationPrompt: "Run full release suite.",
                Categories: new Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride>()
                { { ProjectContextCategory.Delivery, new(["docs/release/**",], "Tag signed releases only.") }, }),
            ["empty-branch"] = new(),
        };

        var config = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["/README.md",],
            ["AGENTS.md",],
            [],
            [],
            ["docs/commits.md",],
            [],
            BranchOverrides: branches);

        await store.WriteAsync(fixture.Checkout, config, CancellationToken.None).ConfigureAwait(false);
        var loaded = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(loaded).IsNotNull();
        await Assert.That(loaded!.BranchOverrides).IsNotNull();
        await Assert.That(loaded.BranchOverrides!.ContainsKey("empty-branch")).IsFalse();
        await Assert.That(loaded.BranchOverrides.TryGetValue("release", out var release)).IsTrue();
        await Assert.That(release!.OverrideVerification).IsTrue();
        await Assert.That(release.VerificationScript).IsEqualTo("build/verify-release.ps1");
        await Assert.That(release.VerificationPrompt).IsEqualTo("Run full release suite.");
        await Assert.That(release.Categories!.ContainsKey(ProjectContextCategory.Delivery)).IsTrue();
        await Assert.That(release.Categories![ProjectContextCategory.Delivery].Patterns.SequenceEqual(["docs/release/**",])).IsTrue();
        await Assert.That(release.Categories[ProjectContextCategory.Delivery].Prompt).IsEqualTo("Tag signed releases only.");

        var resolvedMain = loaded.ResolveForBranch("main", "main");
        await Assert.That(resolvedMain.VerificationScript).IsEqualTo("build/verify.ps1");
        await Assert.That(resolvedMain.Delivery.SequenceEqual(["docs/commits.md",])).IsTrue();

        var resolvedRelease = loaded.ResolveForBranch("release", "main");
        await Assert.That(resolvedRelease.VerificationScript).IsEqualTo("build/verify-release.ps1");
        await Assert.That(resolvedRelease.VerificationPrompt).IsEqualTo("Run full release suite.");
        await Assert.That(resolvedRelease.Product.SequenceEqual(["/README.md",])).IsTrue();
        await Assert.That(resolvedRelease.Delivery.SequenceEqual(["docs/release/**",])).IsTrue();
        await Assert.That(resolvedRelease.DeliveryPrompt).IsEqualTo("Tag signed releases only.");

        var unsafeBranch = config with
        {
            BranchOverrides = new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal)
            { { "release", new(OverrideVerification: true, VerificationScript: "../outside.ps1") }, },
        };
        await Assert.That(() => store.WriteAsync(fixture.Checkout, unsafeBranch, CancellationToken.None))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RoundTripsIssuesCategoryAndLoadsLegacyV2WithoutIssuesFieldAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new RepositoryLocalProjectSetupStore();

        var branches = new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal)
        {
            ["release"] = new(
                Categories: new Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride>()
                { { ProjectContextCategory.Issues, new([".github/ISSUE_TEMPLATE/release.yml",], "Use release template.") }, }),
        };

        var config = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["/README.md",],
            [],
            [],
            [],
            ["docs/commits.md",],
            [],
            BranchOverrides: branches,
            Issues: [".github/ISSUE_TEMPLATE/**", "docs/issues/**",],
            IssuesPrompt: "Follow the bug report template.");

        await store.WriteAsync(fixture.Checkout, config, CancellationToken.None).ConfigureAwait(false);
        var loaded = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(loaded).IsNotNull();
        await Assert.That((loaded!.Issues ?? []).SequenceEqual([".github/ISSUE_TEMPLATE/**", "docs/issues/**",])).IsTrue();
        await Assert.That(loaded.IssuesPrompt).IsEqualTo("Follow the bug report template.");

        var resolvedRelease = loaded.ResolveForBranch("release", "main");
        await Assert.That((resolvedRelease.Issues ?? []).SequenceEqual([".github/ISSUE_TEMPLATE/release.yml",])).IsTrue();
        await Assert.That(resolvedRelease.IssuesPrompt).IsEqualTo("Use release template.");

        var setupPath = Path.Combine(fixture.Checkout, ".devagents", "setup.json");
        await File.WriteAllTextAsync(setupPath, """
            {
              "schemaVersion": 2,
              "verificationScript": "build/verify.ps1",
              "categories": {
                "product": { "patterns": ["/README.md"] },
                "principles": { "patterns": [] },
                "architecture": { "patterns": [] },
                "testing": { "patterns": [] },
                "delivery": { "patterns": ["docs/commits.md"] },
                "other": { "patterns": [] }
              }
            }
            """).ConfigureAwait(false);

        var legacyLoaded = await store.ReadAsync(fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(legacyLoaded).IsNotNull();
        await Assert.That(legacyLoaded!.Issues ?? []).IsEmpty();
        await Assert.That(legacyLoaded.IssuesPrompt).IsNull();
    }
}