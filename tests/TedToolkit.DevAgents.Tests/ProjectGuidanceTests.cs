using System.Diagnostics;

using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ProjectGuidanceTests
{
    [Test]
    public async Task InspectCommittedTreeInsteadOfWorkingFilesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await GitAsync(fixture.Checkout, "init").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "remote", "add", "origin", "https://github.com/owner/repo.git").ConfigureAwait(false);
        var guidancePath = Path.Combine(fixture.Checkout, "docs", "product", "README.md");
        Directory.CreateDirectory(Path.GetDirectoryName(guidancePath)!);
        await File.WriteAllTextAsync(guidancePath, "Committed product guidance").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "add", ".").ConfigureAwait(false);
        await GitAsync(fixture.Checkout, "-c", "user.name=Test", "-c", "user.email=test@example.test", "-c", "commit.gpgsign=false",
            "commit", "-m", "Test guidance").ConfigureAwait(false);
        var revision = (await GitAsync(fixture.Checkout, "rev-parse", "HEAD").ConfigureAwait(false)).Trim();
        File.Delete(guidancePath);
        var uncommitted = Path.Combine(fixture.Checkout, "build", "verify.ps1");
        Directory.CreateDirectory(Path.GetDirectoryName(uncommitted)!);
        await File.WriteAllTextAsync(uncommitted, "throw 'must not execute'").ConfigureAwait(false);

        var inspector = new GitCheckoutInspector();
        var checkout = await inspector.InspectAsync(fixture.Root, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkout.Remotes[0].FullName).IsEqualTo("owner/repo");
        var result = await inspector.InspectGuidanceAsync(fixture.Checkout, "main", revision, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.RevisionAvailable).IsTrue();
        await Assert.That(result.Files.Single(item => item.Path == "docs/product/README.md").Present).IsTrue();
        await Assert.That(result.Files.Single(item => item.Path == "build/verify.ps1").Present).IsFalse();
        var missing = await inspector.InspectGuidanceAsync(fixture.Checkout, "main", new string('f', 40), CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(missing.RevisionAvailable).IsFalse();
        await Assert.That(File.Exists(uncommitted)).IsTrue();
        await Assert.That(File.Exists(guidancePath)).IsFalse();
    }

    private static async Task<string> GitAsync(string checkout, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = checkout,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git unavailable.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(await error.ConfigureAwait(false));
        }

        return await output.ConfigureAwait(false);
    }
}