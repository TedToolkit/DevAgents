// -----------------------------------------------------------------------
// <copyright file="UnifiedDiffHunkMapTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Reviews;

namespace DevAgents.Tests;

internal sealed class UnifiedDiffHunkMapTests
{
    [Test]
    public async Task ResolvesInHunkRightAndLeftLinesAndRejectsOutOfHunkOrBinaryFilesAsync()
    {
        const string patch = """
            @@ -10,4 +10,5 @@
             context10
            -removed11
            +added11
            +added12
             context13
            """;

        var codeFile = new ReviewDiffFile(
            "src/Example.cs",
            TaskDeliveryDiffFileStatus.Modified,
            Insertions: 2,
            Deletions: 1,
            IsBinary: false,
            IsTruncated: false,
            UnifiedDiff: patch);
        var binaryFile = new ReviewDiffFile(
            "assets/logo.png",
            TaskDeliveryDiffFileStatus.Binary,
            0,
            0,
            IsBinary: true,
            IsTruncated: false,
            UnifiedDiff: "");

        var map = UnifiedDiffHunkMap.Parse([codeFile, binaryFile,]);

        await Assert.That(map.ContainsLine("src/Example.cs", ReviewDiffSide.Right, 11)).IsTrue();
        await Assert.That(map.ContainsLine("src/Example.cs", ReviewDiffSide.Right, 12)).IsTrue();
        await Assert.That(map.ContainsLine("src/Example.cs", ReviewDiffSide.Left, 11)).IsTrue();
        await Assert.That(map.ContainsLine("src/Example.cs", ReviewDiffSide.Right, 999)).IsFalse();

        var inHunk = map.TryResolveAnchor(codeFile, ReviewDiffSide.Right, 11, 12, out var resolvedLine, out var resolvedStart);
        await Assert.That(inHunk).IsTrue();
        await Assert.That(resolvedLine).IsEqualTo(12);
        await Assert.That(resolvedStart).IsEqualTo(11);

        var outOfHunk = map.TryResolveAnchor(codeFile, ReviewDiffSide.Right, 200, 200, out _, out _);
        await Assert.That(outOfHunk).IsFalse();

        var binaryAnchor = map.TryResolveAnchor(binaryFile, ReviewDiffSide.Right, 1, 1, out _, out _);
        await Assert.That(binaryAnchor).IsFalse();

        var generalAnchor = map.TryResolveAnchor(codeFile, ReviewDiffSide.General, 11, 11, out _, out _);
        await Assert.That(generalAnchor).IsFalse();
    }
}