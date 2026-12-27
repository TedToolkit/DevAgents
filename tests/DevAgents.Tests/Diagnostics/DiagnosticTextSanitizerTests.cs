// -----------------------------------------------------------------------
// <copyright file="DiagnosticTextSanitizerTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Diagnostics;

namespace DevAgents.Tests;

internal sealed class DiagnosticTextSanitizerTests
{
    [Test]
    public async Task SanitizeRedactsTokensAndPreservesNonSecretTextAsync()
    {
        const string raw = "Using Bearer super-secret-jwt.token.123 and "
            + "ghp_AbCdEfGhIjKlMnOpQrStUvWxYz012345 with glpat-abc1234567890 on task &5";

        var sanitized = DiagnosticTextSanitizer.Sanitize(raw);

        await Assert.That(sanitized).DoesNotContain("super-secret-jwt");
        await Assert.That(sanitized).DoesNotContain("ghp_AbCdEfGhIjKlMnOpQrStUvWxYz012345");
        await Assert.That(sanitized).DoesNotContain("glpat-abc1234567890");
        await Assert.That(sanitized).Contains("on task &5");
        await Assert.That(sanitized).Contains("[REDACTED]");
    }

    [Test]
    public async Task SanitizeTruncatesOverlongContentWithMarkerAsync()
    {
        var raw = new string('x', 500);

        var sanitized = DiagnosticTextSanitizer.Sanitize(raw, maxLength: 100);

        await Assert.That(sanitized).Contains("[truncated: original 500 chars]");
        await Assert.That(sanitized.StartsWith(new string('x', 100), StringComparison.Ordinal)).IsTrue();
    }
}