// -----------------------------------------------------------------------
// <copyright file="ProjectContextProgressiveDisclosureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ProjectContextProgressiveDisclosureTests
{
    [Test]
    public async Task InspectsCommittedTreeExtractsSummariesAndDetectsContextDigestChangesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Sample Product\n\nIntent.").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "AGENTS.md", "\uFEFF# 项目协作规范\n\nRule.").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "docs/testing/unit.md",
            "---\ndescription: Unit test conventions with TUnit\n---\n# Ignored").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "docs/unrelated.md", "# Unrelated").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "build/verify.ps1", "Write-Host ok").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Initial commit").ConfigureAwait(false);
        var rev1 = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        // Dirty working tree changes must not affect committed inspection.
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Dirty Working Copy").ConfigureAwait(false);

        var inspector = new GitCheckoutInspector();
        var config = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["README.md",],
            ["AGENTS.md",],
            [],
            ["docs/testing/**",],
            [],
            []);

        var obs1 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev1, config, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs1.RevisionAvailable).IsTrue();
        await Assert.That(obs1.VerificationScriptPresent).IsTrue();
        await Assert.That(obs1.Categories.Single(c => c.Category == ProjectContextCategory.Product).Matches[0].Title)
            .IsEqualTo("Sample Product");
        await Assert.That(obs1.Categories.Single(c => c.Category == ProjectContextCategory.Principles).Matches[0].Title)
            .IsEqualTo("项目协作规范");
        await Assert.That(obs1.Categories.Single(c => c.Category == ProjectContextCategory.Testing).Matches[0].Title)
            .IsEqualTo("Unit test conventions with TUnit");

        var prompt = ProjectContextMapBuilder.BuildPromptContext(obs1, ProjectContextRole.TestEngineer);
        await Assert.That(prompt).Contains("Sample Product");
        await Assert.That(prompt).Contains("Unit test conventions with TUnit");
        await Assert.That(prompt).Contains("Testing");

        // Changing an unmatched file keeps ContextDigest stable; changing a matched file updates ContextDigest.
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Sample Product\n\nIntent.").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "docs/unrelated.md", "# Changed Unrelated").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Update unrelated").ConfigureAwait(false);
        var rev2 = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        var obs2 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev2, config, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs2.Categories.Single(c => c.Category == ProjectContextCategory.Product).Matches[0].BlobSha)
            .IsEqualTo(obs1.Categories.Single(c => c.Category == ProjectContextCategory.Product).Matches[0].BlobSha);
        await Assert.That(obs2.ContextDigest).IsEqualTo(obs1.ContextDigest);

        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Updated Sample Product\n\nIntent.").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Update matched").ConfigureAwait(false);
        var rev3 = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        var obs3 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev3, config, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs3.ContextDigest).IsNotEqualTo(obs1.ContextDigest);

        // Layer 2 fallback respects byte budget.
        var files = await inspector.ReadProjectContextFilesAsync(fixture.Checkout, rev3,
            ["README.md", "docs/testing/unit.md",], 1024, CancellationToken.None).ConfigureAwait(false);
        var fallback = ProjectContextMapBuilder.BuildPromptContext(obs3, ProjectContextRole.TestEngineer,
            hasReadTools: false, fallbackInlinedFiles: files);
        await Assert.That(fallback).Contains("--- docs/testing/unit.md ---");
    }

    [Test]
    public async Task EmptyRepositorySetupIsNonBlockingAndDetectsOnlyPresentDefaultsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Only Readme").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Init").ConfigureAwait(false);
        var rev = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        var inspector = new GitCheckoutInspector();
        var detected = await inspector.DetectProjectSetupAsync(fixture.Checkout, rev, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(detected.VerificationScript).IsNull();
        await Assert.That(detected.Product.SequenceEqual(["/README.md",])).IsTrue();
        await Assert.That(detected.Principles).IsEmpty();

        var obs = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev, null, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs.RevisionAvailable).IsTrue();
        await Assert.That(obs.HasSavedConfiguration).IsFalse();
        await Assert.That(obs.VerificationScriptPresent).IsFalse();
    }

    private static async Task WriteRepoFileAsync(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
    }

    private static Task<string> CommitAsync(string repo, string message)
    {
        return GitAsync(repo, "-c", "user.name=Test", "-c", "user.email=test@example.test",
            "-c", "commit.gpgsign=false", "commit", "-m", message);
    }

    private static async Task<string> GitAsync(string workingDirectory, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start git.");
        var stdout = await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
        var stderr = await process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        }

        return stdout;
    }
}