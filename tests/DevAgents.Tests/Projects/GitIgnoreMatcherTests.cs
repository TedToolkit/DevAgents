// -----------------------------------------------------------------------
// <copyright file="GitIgnoreMatcherTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Projects;

namespace DevAgents.Tests;

internal sealed class GitIgnoreMatcherTests
{
    private static readonly string[] _sampleTree =
    [
        "README.md",
        "AGENTS.md",
        "docs/product/README.md",
        "docs/adr/ADR-001.md",
        "docs/adr/archive/ADR-000.md",
        "docs/testing/unit.md",
        "docs/testing/acceptance.md",
        "src/nested/README.md",
        "notes/file?.txt",
    ];

    [Test]
    public async Task EvaluatesCommentsBlankLinesNegationAndGlobbingAsync()
    {
        string[] rules =
        [
            "",
            "# Comment line",
            "/README.md",
            "docs/adr/**",
            "!docs/adr/archive/**",
            "docs/testing/*.md",
        ];

        var result = GitIgnoreMatcher.Match(_sampleTree, rules);

        await Assert.That(result.MatchedPaths).Contains("README.md");
        await Assert.That(result.MatchedPaths).DoesNotContain("src/nested/README.md");
        await Assert.That(result.MatchedPaths).Contains("docs/adr/ADR-001.md");
        await Assert.That(result.MatchedPaths).DoesNotContain("docs/adr/archive/ADR-000.md");
        await Assert.That(result.MatchedPaths).Contains("docs/testing/unit.md");
        await Assert.That(result.MatchedPaths).Contains("docs/testing/acceptance.md");
        await Assert.That(result.Warnings).IsEmpty();
    }

    [Test]
    public async Task SupportsUnanchoredBasenameTrailingSlashAndReIncludeNegationAsync()
    {
        string[] rules =
        [
            "AGENTS.md",
            "docs/adr/",
            "!docs/adr/archive/ADR-000.md",
            "docs/adr/archive/ADR-000.md",
        ];

        var result = GitIgnoreMatcher.Match(_sampleTree, rules);

        await Assert.That(result.MatchedPaths).Contains("AGENTS.md");
        await Assert.That(result.MatchedPaths).Contains("docs/adr/ADR-001.md");
        await Assert.That(result.MatchedPaths).Contains("docs/adr/archive/ADR-000.md");
    }

    [Test]
    public async Task RejectsUnsafePatternsAndWarnsOnMissingLiteralsAsync()
    {
        string[] rules =
        [
            "../secret.txt",
            "C:\\Windows\\win.ini",
            "docs/missing.md",
        ];

        var result = GitIgnoreMatcher.Match(_sampleTree, rules);

        await Assert.That(result.MatchedPaths).IsEmpty();
        await Assert.That(result.Warnings.Count).IsEqualTo(3);
    }

    [Test]
    public async Task WarnsWhenMatchedFilesExceedLayer0CapAsync()
    {
        var largeTree = Enumerable.Range(1, GitIgnoreMatcher.LAYER0_ENTRY_CAP + 5)
            .Select(i => $"docs/item-{i:D3}.md")
            .ToArray();

        var result = GitIgnoreMatcher.Match(largeTree, ["docs/**",]);

        await Assert.That(result.MatchedPaths.Count).IsEqualTo(GitIgnoreMatcher.LAYER0_ENTRY_CAP + 5);
        await Assert.That(result.Warnings.Count).IsEqualTo(1);
    }
}