// -----------------------------------------------------------------------
// <copyright file="GitCheckoutInspector.Creation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Infrastructure.Workspaces;

public sealed partial class GitCheckoutInspector
{
    public async Task InitializeProjectAsync(ProjectLaunchPlan plan, Uri remote, string token, Func<string, Task> saveRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(remote);
        if (remote.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(remote.UserInfo))
        {
            throw new InvalidOperationException("Project publication requires a verified HTTPS destination.");
        }

        var username = plan.Account.Provider == RepositoryPlatform.GitHub ? "x-access-token" : "oauth2";
        var authorization = Convert.ToBase64String(Encoding.UTF8.GetBytes(username + ":" + token));
        await PublishStarterAsync(plan, remote.AbsoluteUri, authorization, cancellationToken, saveRevision).ConfigureAwait(false);
    }

    internal static async Task PublishStarterAsync(ProjectLaunchPlan plan, string remote, string? authorization,
        CancellationToken cancellationToken, Func<string, Task>? saveRevision = null)
    {
        var stage = Directory.CreateDirectory(Path.Combine(plan.Root, ".devagents-stage-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var environment = StarterEnvironment(plan);
            var revision = await CommitStarterAsync(stage, plan, remote, environment, cancellationToken).ConfigureAwait(false);
            if (plan.ApprovedRevision is { } approved && approved != revision)
            {
                throw new InvalidOperationException("The approved revision changed. Inspect the existing checkout before continuing.");
            }

            if (saveRevision is not null)
            {
                await saveRevision(revision).ConfigureAwait(false);
            }

            if (authorization is not null)
            {
                environment["GIT_CONFIG_COUNT"] = "1";
                environment["GIT_CONFIG_KEY_0"] = $"http.{remote}.extraHeader";
                environment["GIT_CONFIG_VALUE_0"] = "Authorization: Basic " + authorization;
            }

            var recovering = Directory.Exists(plan.Checkout);
            if (recovering)
            {
                await VerifyExistingCheckoutAsync(plan.Checkout, revision, remote, cancellationToken).ConfigureAwait(false);
            }

            await PushStarterAsync(stage, revision, plan.DefaultBranch, environment, cancellationToken).ConfigureAwait(false);
            if (recovering)
            {
                return;
            }

            Directory.Move(stage, plan.Checkout);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                var options = new EnumerationOptions() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, };
                foreach (var file in Directory.EnumerateFiles(stage, "*", options))
                {
                    File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
                }

                Directory.Delete(stage, true);
            }
        }
    }

    private static async Task VerifyExistingCheckoutAsync(string checkout, string revision, string remote,
        CancellationToken cancellationToken)
    {
        var metadata = new DirectoryInfo(Path.Combine(checkout, ".git"));
        if (!metadata.Exists || metadata.LinkTarget is not null || new DirectoryInfo(checkout).LinkTarget is not null)
        {
            throw new InvalidOperationException("The destination is not the original checkout.");
        }

        var environment = new Dictionary<string, string>()
        {
            ["GIT_OPTIONAL_LOCKS"] = "0",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null",
        };
        var actual = await RequireGitAsync(checkout, ["rev-parse", "HEAD",], environment, cancellationToken).ConfigureAwait(false);
        var origin = await RequireGitAsync(checkout, ["remote", "get-url", "origin",], environment, cancellationToken)
            .ConfigureAwait(false);
        if (actual == revision && origin == remote)
        {
            return;
        }

        throw new InvalidOperationException("The checkout revision or origin changed. Inspect the existing directory.");
    }

    private static Dictionary<string, string> StarterEnvironment(ProjectLaunchPlan plan)
    {
        var date = plan.ApprovedAt!.Value.ToString("O", CultureInfo.InvariantCulture);
        return new()
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null",
            ["GIT_AUTHOR_NAME"] = "DevAgents",
            ["GIT_AUTHOR_EMAIL"] = "devagents@example.invalid",
            ["GIT_COMMITTER_NAME"] = "DevAgents",
            ["GIT_COMMITTER_EMAIL"] = "devagents@example.invalid",
            ["GIT_AUTHOR_DATE"] = date,
            ["GIT_COMMITTER_DATE"] = date,
        };
    }

    private static async Task<string> CommitStarterAsync(string stage, ProjectLaunchPlan plan, string remote,
        Dictionary<string, string> environment, CancellationToken cancellationToken)
    {
        await RequireGitAsync(stage, ["init", "--template=", "--initial-branch=" + plan.DefaultBranch,], environment, cancellationToken)
            .ConfigureAwait(false);
        await RequireGitAsync(stage, ["remote", "add", "origin", remote,], environment, cancellationToken).ConfigureAwait(false);
        foreach (var (path, content) in plan.Files)
        {
            var target = Path.Combine(stage, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var stream = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using var lifetime = stream.ConfigureAwait(false);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(content), cancellationToken).ConfigureAwait(false);
        }

        await RequireGitAsync(stage, ["add", "--", ".",], environment, cancellationToken).ConfigureAwait(false);
        var tracked = await RequireGitAsync(stage, ["ls-files", "-z",], environment, cancellationToken).ConfigureAwait(false);
        if (!plan.Files.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(tracked.Split('\0', StringSplitOptions.RemoveEmptyEntries)))
        {
            throw new InvalidOperationException("The staged file list differs from the plan.");
        }

        await RequireGitAsync(stage, ["diff", "--cached", "--check",], environment, cancellationToken).ConfigureAwait(false);
        await RequireGitAsync(stage, ["commit", "-m", "Initialize project",], environment, cancellationToken).ConfigureAwait(false);
        var revision = await RequireGitAsync(stage, ["rev-parse", "HEAD",], environment, cancellationToken).ConfigureAwait(false);
        await VerifyStarterAsync(stage, revision, cancellationToken).ConfigureAwait(false);
        return revision;
    }

    private static async Task VerifyStarterAsync(string stage, string revision, CancellationToken cancellationToken)
    {
        var path = Path.Combine(stage, ProjectStarter.VERIFICATION_PATH);
        var content = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        if (content != ProjectStarter.VERIFICATION_SCRIPT)
        {
            throw new InvalidOperationException("The built-in verification script changed.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        var request = new TaskVerificationRequest(Guid.NewGuid(), stage, revision, revision, TaskWorkflowProfile.CodeTdd,
            null, ProjectStarter.VERIFICATION_PATH, null, true);
        var result = await new DeterministicTaskVerificationRunner().VerifyAsync(request, timeout.Token).ConfigureAwait(false);
        if (result.Passed)
        {
            return;
        }

        throw new InvalidOperationException(result.Summary + " Check tracked JSON, Git integrity and whitespace.");
    }

    private static async Task PushStarterAsync(string stage, string revision, string branch,
        Dictionary<string, string> environment,
        CancellationToken cancellationToken)
    {
        var query = new[] { "ls-remote", "--heads", "origin", };
        var expected = revision + "\trefs/heads/" + branch;
        var existing = await RequireGitAsync(stage, query, environment, cancellationToken).ConfigureAwait(false);
        if (existing.Length == 0)
        {
            var lease = "--force-with-lease=refs/heads/" + branch + ":";
            await RequireGitAsync(stage, ["push", "--set-upstream", lease, "origin", branch,], environment, cancellationToken)
                .ConfigureAwait(false);
            existing = await RequireGitAsync(stage, query, environment, cancellationToken).ConfigureAwait(false);
        }

        if (existing == expected)
        {
            return;
        }

        throw new InvalidOperationException("Remote branches differ from the approved initial commit. Inspect the repository.");
    }

    private static async Task<string> RequireGitAsync(string stage, string[] arguments,
        Dictionary<string, string> environment, CancellationToken cancellationToken)
    {
        var output = await RunWithInputAsync(stage, ["-c", "credential.helper=", "-c", "http.followRedirects=false",
            "-c", "core.autocrlf=false", .. arguments,], null, cancellationToken, environment).ConfigureAwait(false);
        return output?.Trim() ?? throw new InvalidOperationException("Git " + arguments[0]
            + " failed. Check starter whitespace, Git availability and repository write access.");
    }
}