// -----------------------------------------------------------------------
// <copyright file="GitLabEndpointAndRemoteTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class GitLabEndpointAndRemoteTests
{
    [Test]
    [Arguments(RepositoryPlatform.GitHub, null, "https://api.github.com/")]
    [Arguments(RepositoryPlatform.GitHub, "", "https://api.github.com/")]
    [Arguments(RepositoryPlatform.GitHub, "https://api.github.com", "https://api.github.com/")]
    [Arguments(RepositoryPlatform.GitLab, null, "https://gitlab.com/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "", "https://gitlab.com/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "https://gitlab.com", "https://gitlab.com/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "https://gitlab.com/api/v4", "https://gitlab.com/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "https://git.company.com/gitlab/", "https://git.company.com/gitlab/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "http://192.168.1.10:8080", "http://192.168.1.10:8080/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "http://192.168.1.10:8080/team/api/v4", "http://192.168.1.10:8080/team/api/v4/")]
    public async Task NormalizesProviderApiBaseUrisAsync(RepositoryPlatform provider, string? input, string expected)
    {
        var actual = ProviderEndpoints.NormalizeApiBaseUri(provider, input);
        await Assert.That(actual).IsEqualTo(new Uri(expected));
        await Assert.That(ProviderEndpoints.IsValidApiBaseUri(provider, actual)).IsTrue();
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub, "http://api.github.com/")]
    [Arguments(RepositoryPlatform.GitHub, "https://github.enterprise.local/api/v3/")]
    [Arguments(RepositoryPlatform.GitLab, "http://user:pass@gitlab.local")]
    [Arguments(RepositoryPlatform.GitLab, "https://gitlab.com?a=1")]
    [Arguments(RepositoryPlatform.GitLab, "https://gitlab.com#fragment")]
    [Arguments(RepositoryPlatform.GitLab, "ftp://gitlab.local/api/v4/")]
    [Arguments(RepositoryPlatform.GitLab, "https://gitlab.local/../api/v4/")]
    public async Task RejectsInvalidProviderApiBaseUrisAsync(RepositoryPlatform provider, string input)
    {
        await Assert.That(() => ProviderEndpoints.NormalizeApiBaseUri(provider, input)).Throws<ArgumentException>();
    }

    [Test]
    public async Task ResolvesSubpathProjectPathAndMatchesCustomPortSshRemoteAsync()
    {
        var subpathEndpoint = new Uri("http://192.168.1.10:8080/gitlab/api/v4/");
        var httpRemote = new GitRemote("origin", "gitlab/group/sub/repo", null, "http://192.168.1.10:8080/gitlab/group/sub/repo.git");
        var sshRemote = new GitRemote("origin", "group/sub/repo", null, "ssh://git@gitlab.internal:2222/group/sub/repo.git");

        await Assert.That(ProviderEndpoints.ResolveRemoteProjectPath(httpRemote, RepositoryPlatform.GitLab, subpathEndpoint))
            .IsEqualTo("group/sub/repo");
        await Assert.That(ProviderEndpoints.ResolveRemoteProjectPath(sshRemote, RepositoryPlatform.GitLab, subpathEndpoint))
            .IsEqualTo("group/sub/repo");

        await Assert.That(ProviderEndpoints.MatchesRemoteHost(httpRemote, RepositoryPlatform.GitLab, subpathEndpoint)).IsTrue();
        await Assert.That(ProviderEndpoints.MatchesRemoteHost(
            sshRemote, RepositoryPlatform.GitLab, new Uri("http://gitlab.internal:8080/api/v4/"))).IsTrue();
        await Assert.That(ProviderEndpoints.MatchesRemoteHost(
            httpRemote, RepositoryPlatform.GitLab, new Uri("http://192.168.1.10:9090/gitlab/api/v4/"))).IsFalse();
        await Assert.That(ProviderEndpoints.MatchesRemoteHost(
            httpRemote, RepositoryPlatform.GitLab, new Uri("https://192.168.1.10:8080/gitlab/api/v4/"))).IsFalse();
        await Assert.That(ProviderEndpoints.MatchesRemoteHost(
            httpRemote, RepositoryPlatform.GitLab, new Uri("http://192.168.1.10:8080/other/api/v4/"))).IsFalse();
    }

    [Test]
    public async Task InspectsAndConfiguresIntranetAndCustomPortGitLabRemotesAsync()
    {
        using var temp = new TempGitRepo();
        var inspector = new GitCheckoutInspector();

        await inspector.ConfigureRemoteAsync(temp.Root, temp.Checkout, RepositoryPlatform.GitLab,
            "http://192.168.1.10:8080/group/sub/repo.git", CancellationToken.None).ConfigureAwait(false);
        var inspected = await inspector.InspectAsync(temp.Root, temp.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(inspected.Remotes.Count).IsEqualTo(1);
        await Assert.That(inspected.Remotes[0].FullName).IsEqualTo("group/sub/repo");
        await Assert.That(inspected.Remotes[0].Platform).IsNull();

        await Assert.That(() => inspector.ConfigureRemoteAsync(temp.Root, temp.Checkout, RepositoryPlatform.GitHub,
            "http://github.com/owner/repo.git", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(() => inspector.ConfigureRemoteAsync(temp.Root, temp.Checkout, RepositoryPlatform.GitLab,
            "http://token@192.168.1.10/group/repo.git", CancellationToken.None)).Throws<ArgumentException>();

        using var sshTemp = new TempGitRepo();
        await inspector.ConfigureRemoteAsync(sshTemp.Root, sshTemp.Checkout, RepositoryPlatform.GitLab,
            "ssh://git@gitlab.internal:2222/group/sub/repo.git", CancellationToken.None).ConfigureAwait(false);
        var sshInspected = await inspector.InspectAsync(sshTemp.Root, sshTemp.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(sshInspected.Remotes.Count).IsEqualTo(1);
        await Assert.That(sshInspected.Remotes[0].FullName).IsEqualTo("group/sub/repo");
    }

    [Test]
    public async Task GitCheckoutInspectorSkipsBuildDirectoriesAndReportsCheckoutsIncrementallyAsync()
    {
        using var temp = new TempGitRepo();
        var binDir = Path.Combine(temp.Root, "bin", "Debug", ".git");
        var artifactsDir = Path.Combine(temp.Root, "artifacts", "fake", ".git");
        Directory.CreateDirectory(binDir);
        Directory.CreateDirectory(artifactsDir);

        var inspector = new GitCheckoutInspector();
        var reported = new List<GitCheckout>();
        var progress = new Progress<GitCheckout>(item => reported.Add(item));
        var discovered = await inspector.DiscoverAsync(temp.Root, progress, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(discovered.Count).IsEqualTo(1);
        await Assert.That(discovered[0].RelativePath).IsEqualTo("repo");
    }

    [Test]
    public async Task RequireUntrackedProjectStorageInvalidatesCacheWhenStorageIsStagedAsync()
    {
        using var temp = new TempGitRepo();
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(temp.Checkout, CancellationToken.None).ConfigureAwait(false);
        var storageDir = Path.Combine(temp.Checkout, ".devagents");
        Directory.CreateDirectory(storageDir);
        await File.WriteAllTextAsync(Path.Combine(storageDir, "marker.txt"), "tracked").ConfigureAwait(false);
        using (var process = Process.Start(new ProcessStartInfo("git", ["-C", temp.Checkout, "add", "-f", ".devagents/marker.txt",])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }) ?? throw new InvalidOperationException("Failed to start git."))
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Assert.That(process.ExitCode).IsEqualTo(0);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitCheckoutInspector.RequireUntrackedProjectStorageAsync(temp.Checkout, CancellationToken.None));
    }

    private sealed class TempGitRepo : IDisposable
    {
        public TempGitRepo()
        {
            Directory.CreateDirectory(Checkout);
            using var process = Process.Start(new ProcessStartInfo("git", ["init", Checkout,])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }) ?? throw new InvalidOperationException("Failed to start git.");
            process.WaitForExit();
            if (process.ExitCode == 0)
            {
                return;
            }

            throw new InvalidOperationException("Failed to initialize test git repository.");
        }

        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"devagents-git-{Guid.NewGuid():N}");

        public string Checkout
        {
            get
            {
                return Path.Combine(Root, "repo");
            }
        }

        public void Dispose()
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
            }

            Directory.Delete(Root, true);
        }
    }
}