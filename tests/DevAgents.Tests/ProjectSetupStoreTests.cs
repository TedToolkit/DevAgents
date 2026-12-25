// -----------------------------------------------------------------------
// <copyright file="ProjectSetupStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
}