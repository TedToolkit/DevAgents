// -----------------------------------------------------------------------
// <copyright file="ProjectContextProgressiveDisclosureTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Logging.Abstractions;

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

        await Assert.That(obs1.ContextMapPreview.StartsWith("## ", StringComparison.Ordinal)).IsFalse();
        await Assert.That(obs1.ContextMapPreview).Contains("**Product** (1)");
        await Assert.That(obs1.ContextMapPreview).Contains("项目协作规范");

        var prompt = ProjectContextMapBuilder.BuildPromptContext(obs1, ProjectContextRole.TestEngineer);
        await Assert.That(prompt.StartsWith("## Repository Context Map", StringComparison.Ordinal)).IsTrue();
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

    [Test]
    public async Task StaleCachedSetupWithSameRevisionAndDigestIsReplacedOnRefreshAsync()
    {
        using var fixture = new WorkspaceFixture();
        using var cache = new WorkspaceCacheStore(Path.Combine(fixture.Root, "cache"));
        var setupStore = new RepositoryLocalProjectSetupStore();

        ProjectRegistration registration;
        Guid credentialId;
        ProjectSetupObservation freshSetup;
        using (var service = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache, setupStore: setupStore))
        {
            await service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
            await service.ConnectAsync("token", false, null, CancellationToken.None).ConfigureAwait(false);
            var connectionId = service.State.Connections.Single().Connection.Id;
            await service.RegisterAsync(fixture.Checkout, "origin", connectionId, false, CancellationToken.None)
                .ConfigureAwait(false);
            var project = service.State.Projects.Single();
            registration = project.Registration;
            freshSetup = project.Setup!;
            var catalog = await fixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            credentialId = catalog.Connections.Single().CredentialId;
            await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        var staleCategories = freshSetup.Categories
            .Select(category => category with
            {
                Matches = category.Matches
                    .Select(match => match with { Title = "ÕÀÑõ¢£", })
                    .ToArray(),
            })
            .ToArray();
        var staleSetup = freshSetup with
        {
            Categories = staleCategories,
            ContextMapPreview = "Repository Context Map (Branch: main)\n\n- `README.md` — ÕÀÑõ¢£",
        };
        var cachedBefore = await cache.ReadAsync(fixture.Checkout, registration, credentialId, CancellationToken.None)
            .ConfigureAwait(false);
        await cache.WriteAsync(fixture.Checkout, registration, credentialId,
            cachedBefore! with { Setup = staleSetup, }, CancellationToken.None).ConfigureAwait(false);

        using var serviceAfter = new WorkspaceService(fixture.Store, fixture, [fixture,], fixture, fixture,
            NullLogger<WorkspaceService>.Instance, fixture.CatalogStore, cache, setupStore: setupStore);
        await serviceAfter.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await serviceAfter.RefreshAsync(registration.Identity, CancellationToken.None).ConfigureAwait(false);

        var refreshedSetup = serviceAfter.State.Projects.Single().Setup!;
        await Assert.That(refreshedSetup.ContextDigest).IsEqualTo(staleSetup.ContextDigest);
        await Assert.That(refreshedSetup.ContextMapPreview).IsEqualTo(freshSetup.ContextMapPreview);
        await Assert.That(refreshedSetup.Categories.First(item => item.Matches.Count > 0).Matches[0].Title)
            .IsNotEqualTo("ÕÀÑõ¢£");

        await serviceAfter.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var cachedAfter = await cache.ReadAsync(fixture.Checkout, registration, credentialId, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(cachedAfter!.Setup!.ContextMapPreview).IsEqualTo(freshSetup.ContextMapPreview);
    }

    [Test]
    public async Task RendersPromptsInContextMapAndTracksPromptChangesInDigestAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Sample Product").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "build/verify.ps1", "Write-Host ok").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Initial commit").ConfigureAwait(false);
        var rev = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        var inspector = new GitCheckoutInspector();
        var config1 = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["README.md",],
            [],
            [],
            [],
            [],
            [],
            VerificationPrompt: "Pass `-Fast` during development.",
            ProductPrompt: "Prioritize **CLI** ergonomics.",
            DeliveryPrompt: "Use Conventional Commits.");

        var obs1 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev, config1, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs1.ContextMapPreview).Contains("> Pass `-Fast` during development.");
        await Assert.That(obs1.ContextMapPreview).Contains("> Prioritize **CLI** ergonomics.");
        await Assert.That(obs1.ContextMapPreview).Contains("**Delivery**");
        await Assert.That(obs1.ContextMapPreview).DoesNotContain("**Delivery** (0)");
        await Assert.That(obs1.ContextMapPreview).Contains("> Use Conventional Commits.");

        var prompt = ProjectContextMapBuilder.BuildPromptContext(obs1, ProjectContextRole.Delivery);
        await Assert.That(prompt).Contains("> Use Conventional Commits.");

        var config2 = config1 with { VerificationPrompt = "Always run full verify.", };
        var obs2 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev, config2, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs2.ContextDigest).IsNotEqualTo(obs1.ContextDigest);

        var config3 = config1 with { DeliveryPrompt = "Squash merge all PRs.", };
        var obs3 = await inspector.InspectProjectSetupAsync(fixture.Checkout, "main", rev, config3, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(obs3.ContextDigest).IsNotEqualTo(obs1.ContextDigest);
    }

    [Test]
    public async Task UnavailableTargetBranchReportsAccurateContextMapAndPreservesSavedSetupAsync()
    {
        var emptyCategories = Enum.GetValues<ProjectContextCategory>()
            .Select(category => new ProjectContextCategoryObservation(category, [], []))
            .ToArray();
        var unavailableMap = ProjectContextMapBuilder.BuildContextMap(
            "missing-branch", "", false, "build/verify.ps1", false, emptyCategories);
        await Assert.That(unavailableMap).Contains("(unverified; target revision unavailable)");
        await Assert.That(unavailableMap).DoesNotContain("(missing at target revision)");
        await Assert.That(unavailableMap).Contains("Target branch revision is unavailable in the local checkout");

        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var identity = fixture.Service.State.Projects.Single().Registration.Identity;
        var savedConfig = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["/README.md",],
            [],
            [],
            [],
            [],
            [],
            VerificationPrompt: "Keep `-Fast` for local checks.");
        await fixture.Service.SaveProjectSetupAsync(identity, savedConfig, CancellationToken.None).ConfigureAwait(false);

        fixture.Repository = fixture.Repository with { DefaultBranch = "renamed-main", };
        fixture.GuidanceRevisionAvailable = false;
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);

        var project = fixture.Service.State.Projects.Single();
        await Assert.That(project.Setup).IsNotNull();
        await Assert.That(project.Setup!.Branch).IsEqualTo("renamed-main");
        await Assert.That(project.Setup.RevisionAvailable).IsFalse();
        await Assert.That(project.Setup.Configuration.VerificationScript).IsEqualTo("build/verify.ps1");
        await Assert.That(project.Setup.Configuration.VerificationPrompt).IsEqualTo("Keep `-Fast` for local checks.");
        await Assert.That(project.Setup.Configuration.Product.SequenceEqual(["/README.md",])).IsTrue();
    }

    [Test]
    public async Task NonDefaultBranchInheritsDefaultSetupAndAppliesIndependentOverridesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init", "-b", "main").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Main Product").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "build/verify.ps1", "Write-Host main").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Main commit").ConfigureAwait(false);
        var mainRev = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        await GitAsync(fixture.Checkout, "checkout", "-b", "release").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "README.md", "# Release Product").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "docs/release.md", "# Release Notes").ConfigureAwait(false);
        await WriteRepoFileAsync(fixture.Checkout, "build/verify-release.ps1", "Write-Host release").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await CommitAsync(fixture.Checkout, "Release commit").ConfigureAwait(false);
        var releaseRev = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();

        var config = new ProjectSetupConfiguration(
            "build/verify.ps1",
            ["/README.md",],
            [],
            [],
            [],
            [],
            [],
            VerificationPrompt: "Run default checks.",
            BranchOverrides: new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal)
            {
                ["release"] = new(
                    OverrideVerification: true,
                    VerificationScript: "build/verify-release.ps1",
                    VerificationPrompt: "Run release checks.",
                    Categories: new Dictionary<ProjectContextCategory, ProjectSetupCategoryOverride>()
                    { { ProjectContextCategory.Delivery, new(["docs/release.md",], "Verify release notes.") }, }),
            });

        var inspector = new GitCheckoutInspector();
        var mainObs = await inspector.InspectProjectSetupAsync(
            fixture.Checkout, "main", mainRev, config, CancellationToken.None, "main").ConfigureAwait(false);
        var releaseObs = await inspector.InspectProjectSetupAsync(
            fixture.Checkout, "release", releaseRev, config, CancellationToken.None, "main").ConfigureAwait(false);

        await Assert.That(mainObs.AvailableBranches).IsNotNull();
        await Assert.That(mainObs.AvailableBranches!.Contains("main")).IsTrue();
        await Assert.That(mainObs.AvailableBranches.Contains("release")).IsTrue();
        await Assert.That(mainObs.VerificationScriptPath).IsEqualTo("build/verify.ps1");
        await Assert.That(mainObs.Categories.Single(item => item.Category == ProjectContextCategory.Product).Matches[0].Title)
            .IsEqualTo("Main Product");

        await Assert.That(releaseObs.VerificationScriptPath).IsEqualTo("build/verify-release.ps1");
        await Assert.That(releaseObs.VerificationScriptPresent).IsTrue();
        await Assert.That(releaseObs.Categories.Single(item => item.Category == ProjectContextCategory.Product).Matches[0].Title)
            .IsEqualTo("Release Product");
        await Assert.That(releaseObs.Categories.Single(item => item.Category == ProjectContextCategory.Delivery).Matches[0].Path)
            .IsEqualTo("docs/release.md");
        await Assert.That(releaseObs.ContextMapPreview).Contains("> Run release checks.");
        await Assert.That(releaseObs.ContextMapPreview).Contains("> Verify release notes.");

        var updatedReleaseConfig = config with
        {
            BranchOverrides = new Dictionary<string, ProjectSetupBranchOverride>(StringComparer.Ordinal)
            { { "release", config.BranchOverrides!["release"] with { VerificationPrompt = "Updated release checks.", } }, },
        };
        var mainObsAfter = await inspector.InspectProjectSetupAsync(
            fixture.Checkout, "main", mainRev, updatedReleaseConfig, CancellationToken.None, "main").ConfigureAwait(false);
        var releaseObsAfter = await inspector.InspectProjectSetupAsync(
            fixture.Checkout, "release", releaseRev, updatedReleaseConfig, CancellationToken.None, "main").ConfigureAwait(false);

        await Assert.That(mainObsAfter.ContextDigest).IsEqualTo(mainObs.ContextDigest);
        await Assert.That(releaseObsAfter.ContextDigest).IsNotEqualTo(releaseObs.ContextDigest);
    }

    [Test]
    public async Task DetectDefaultsRoutesIssueTemplatesByPlatformAndExtractsYamlSummariesAsync()
    {
        string[] treePaths =
        [
            "docs/development/commits.md",
            "docs/issues/authoring.md",
            ".github/ISSUE_TEMPLATE/bug_report.yml",
            ".github/ISSUE_TEMPLATE.md",
            ".github/PULL_REQUEST_TEMPLATE.md",
            ".gitlab/issue_templates/Bug.md",
            ".gitlab/merge_request_templates/Default.md",
        ];

        var github = ProjectContextMapBuilder.DetectDefaults(treePaths, RepositoryPlatform.GitHub);
        await Assert.That(github.Issues ?? []).Contains("docs/issues/**");
        await Assert.That(github.Issues ?? []).Contains(".github/ISSUE_TEMPLATE/**");
        await Assert.That(github.Issues ?? []).Contains(".github/ISSUE_TEMPLATE.md");
        await Assert.That(github.Issues ?? []).DoesNotContain(".gitlab/issue_templates/**");
        await Assert.That(github.Delivery).Contains(".github/PULL_REQUEST_TEMPLATE.md");
        await Assert.That(github.Delivery).DoesNotContain(".github/ISSUE_TEMPLATE/**");
        await Assert.That(github.Delivery).DoesNotContain(".gitlab/merge_request_templates/**");

        var gitlab = ProjectContextMapBuilder.DetectDefaults(treePaths, RepositoryPlatform.GitLab);
        await Assert.That(gitlab.Issues ?? []).Contains("docs/issues/**");
        await Assert.That(gitlab.Issues ?? []).Contains(".gitlab/issue_templates/**");
        await Assert.That(gitlab.Issues ?? []).DoesNotContain(".github/ISSUE_TEMPLATE/**");
        await Assert.That(gitlab.Delivery).Contains(".gitlab/merge_request_templates/**");
        await Assert.That(gitlab.Delivery).DoesNotContain(".github/PULL_REQUEST_TEMPLATE.md");

        const string yamlForm = """
            name: Bug Report
            description: File a bug report with reproduction steps
            title: "[Bug]: "
            body:
              - type: markdown
                attributes:
                  value: Thanks for reporting!
            """;
        await Assert.That(ProjectContextMapBuilder.ExtractSummary(".github/ISSUE_TEMPLATE/bug_report.yml", yamlForm))
            .IsEqualTo("Bug Report — File a bug report with reproduction steps");
        await Assert.That(ProjectContextMapBuilder.PrimaryCategoriesFor(ProjectContextRole.IssueAuthor))
            .Contains(ProjectContextCategory.Issues);
        await Assert.That(ProjectContextMapBuilder.RoleRoutingHint(ProjectContextRole.IssueAuthor))
            .Contains("`Issues`");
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