// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowExecutionTests.Pause.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Tests;

internal sealed partial class TaskWorkflowExecutionTests
{
    private static readonly byte[] _binaryPayload = [0, 1, 255, 4, 128, 0,];

    private static async Task PrepareMixedChangesAsync(string tree)
    {
        await File.WriteAllTextAsync(Path.Combine(tree, "delete.md"), "remove me\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, "old.md"), "rename me\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, ".gitignore"), "credentials.local\n").ConfigureAwait(false);
        await RunGitAsync(tree, ["add", "old.md", "delete.md", ".gitignore",]).ConfigureAwait(false);
        await RunGitAsync(tree, ["commit", "-m", "test: seed tracked files",]).ConfigureAwait(false);

        await RunGitAsync(tree, ["mv", "old.md", "new.md",]).ConfigureAwait(false);
        File.Delete(Path.Combine(tree, "delete.md"));
        var readme = Path.Combine(tree, "README.md");
        await File.WriteAllTextAsync(readme, "staged\n").ConfigureAwait(false);
        await RunGitAsync(tree, ["add", "README.md",]).ConfigureAwait(false);
        await File.WriteAllTextAsync(readme, "unstaged\n").ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(tree, "image.bin"), _binaryPayload).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tree, "credentials.local"), "ignored secret").ConfigureAwait(false);
    }

    private static async Task AssertMixedChangesAsync(string tree)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(tree, "image.bin")).ConfigureAwait(false);
        await Assert.That(bytes.SequenceEqual(_binaryPayload)).IsTrue();
        await Assert.That(await RunGitAsync(tree, ["show", ":README.md",]).ConfigureAwait(false)).IsEqualTo("staged\n");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "README.md")).ConfigureAwait(false)).IsEqualTo("unstaged\n");
        await Assert.That(File.Exists(Path.Combine(tree, "delete.md"))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(tree, "old.md"))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(tree, "new.md")).ConfigureAwait(false)).IsEqualTo("rename me\n");
        var ignored = await File.ReadAllTextAsync(Path.Combine(tree, "credentials.local")).ConfigureAwait(false);
        await Assert.That(ignored).IsEqualTo("ignored secret");
    }
}