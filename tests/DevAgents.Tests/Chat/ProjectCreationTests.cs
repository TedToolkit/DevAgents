// -----------------------------------------------------------------------
// <copyright file="ProjectCreationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ProjectCreationTests
{
    [Test]
    public async Task GitVerifiesAndPublishesTheReviewedFilesOnlyOnceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var origin = Path.Combine(fixture.Root, "remote.git");
        var start = new ProcessStartInfo("git") { UseShellExecute = false, CreateNoWindow = true, };
        foreach (var argument in new[] { "init", "--bare", "--initial-branch=main", origin, })
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start) ?? throw new InvalidOperationException("Git is required.");
        await git.WaitForExitAsync().ConfigureAwait(false);
        await Assert.That(git.ExitCode).IsEqualTo(0);
        var plan = CreatePlan(fixture.Root) with { DefaultBranch = "development", RelativePath = "tools/demo", };
        Directory.CreateDirectory(Path.GetDirectoryName(plan.Checkout)!);
        await GitCheckoutInspector.PublishStarterAsync(plan, origin, null, CancellationToken.None).ConfigureAwait(false);
        var head = await File.ReadAllTextAsync(Path.Combine(plan.Checkout, ".git", "HEAD")).ConfigureAwait(false);
        await Assert.That(head.Trim()).IsEqualTo("ref: refs/heads/development");
        var revision = await File.ReadAllTextAsync(Path.Combine(origin, "refs", "heads", "development")).ConfigureAwait(false);
        await Assert.That(revision.Trim()).IsNotEmpty();
        var source = await File.ReadAllTextAsync(Path.Combine(plan.Checkout, "src", "main.py")).ConfigureAwait(false);
        await Assert.That(source).IsEqualTo(plan.Files["src/main.py"]);

        await GitCheckoutInspector.PublishStarterAsync(plan, origin, null, CancellationToken.None).ConfigureAwait(false);
        Directory.Move(plan.Checkout, Path.Combine(fixture.Root, "previous"));
        await GitCheckoutInspector.PublishStarterAsync(plan, origin, null, CancellationToken.None).ConfigureAwait(false);
        var changed = new Dictionary<string, string>(plan.Files) { ["README.md"] = "Different", };
        var modified = plan with { Name = "other", RelativePath = "other", Files = changed, };
        await Assert.That(() => GitCheckoutInspector.PublishStarterAsync(modified, origin, null, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(modified.Checkout)).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(origin, "refs", "heads", "development")).ConfigureAwait(false))
            .IsEqualTo(revision);
    }

    [Test]
    public async Task MalformedManifestFailsVerificationBeforePublicationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var plan = CreatePlan(fixture.Root);
        var files = new Dictionary<string, string>(plan.Files) { ["package.json"] = "{broken", };
        var invalid = plan with { Files = files, };
        await Assert.That(() => GitCheckoutInspector.PublishStarterAsync(invalid, "unused", null, CancellationToken.None))
            .Throws<InvalidOperationException>().WithMessageContaining("verify.ps1", StringComparison.Ordinal);
        await Assert.That(Directory.Exists(plan.Checkout)).IsFalse();
    }

    [Test]
    [Arguments("../evil")]
    [Arguments("src/.git/config")]
    [Arguments("src/../../test.cs")]
    [Arguments("D:/other")]
    [Arguments("CON.txt")]
    [Arguments("src/COM1.py")]
    [Arguments("a\\b")]
    public async Task DeniesUnsafeFilesBeforeCreationAsync(string path)
    {
        using var fixture = new WorkspaceFixture();
        var plan = CreatePlan(fixture.Root);
        var choices = new ProjectDestinations([plan.Account,], [fixture.Root,]);
        var files = new Dictionary<string, string>(plan.Files) { [path] = "unsafe", };
        await Assert.That(() => choices.Validate(plan with { Files = files, }, new(fixture.Root))).Throws<InvalidDataException>();
        await Assert.That(Directory.Exists(plan.Checkout)).IsFalse();
    }

    [Test]
    [Arguments("../escape", "main")]
    [Arguments("tools/../escape", "main")]
    [Arguments("tools/demo", "feature..x")]
    [Arguments("demo", "HEAD")]
    [Arguments("demo", "test.lock")]
    [Arguments("demo", "a//b")]
    public async Task RejectsInvalidCheckoutOrBranchBeforeWritingAsync(string folder, string branch)
    {
        using var fixture = new WorkspaceFixture();
        var plan = CreatePlan(fixture.Root);
        var options = new ProjectDestinations([plan.Account,], [fixture.Root,]);
        var destination = plan.Destination with { RelativePath = folder, DefaultBranch = branch, };
        await Assert.That(() => options.ValidateDestination(destination, new(fixture.Root))).Throws<InvalidOperationException>();
        await Assert.That(Directory.Exists(plan.Checkout)).IsFalse();
    }

    private static ProjectLaunchPlan CreatePlan(string root)
    {
        var account = new ProviderConnection(Guid.NewGuid(), RepositoryPlatform.GitHub, new("https://api.github.com/"), 1, "owner");
        return new(account, root, "owner", "example", true, "Example CLI", new Dictionary<string, string>()
        {
            [ProjectStarter.VERIFICATION_PATH] = ProjectStarter.VERIFICATION_SCRIPT,
            ["README.md"] = "Run python src/main.py\n",
            ["src/main.py"] = "print('hello')\n",
        }, Guid.NewGuid(), DateTimeOffset.UtcNow, 12);
    }
}