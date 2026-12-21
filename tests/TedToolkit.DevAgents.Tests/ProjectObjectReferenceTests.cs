// -----------------------------------------------------------------------
// <copyright file="ProjectObjectReferenceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Tests;

internal sealed class ProjectObjectReferenceTests
{
    [Test]
    [Arguments(ProjectObjectKind.Issue, 1, "#1")]
    [Arguments(ProjectObjectKind.Task, 1, "&1")]
    [Arguments(ProjectObjectKind.Review, 1, "!1")]
    [Arguments(ProjectObjectKind.Task, int.MaxValue, "&2147483647")]
    public async Task RoundTripsCanonicalReferenceAsync(ProjectObjectKind kind, int number, string expected)
    {
        var reference = new ProjectObjectReference(kind, number);
        await Assert.That(reference.ToString()).IsEqualTo(expected);
        await Assert.That(ProjectObjectReference.TryParse(expected, out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(reference);
    }

    [Test]
    [Arguments((string?)null)]
    [Arguments("")]
    [Arguments("#")]
    [Arguments("&0")]
    [Arguments("&-1")]
    [Arguments("#01")]
    [Arguments("!2147483648")]
    [Arguments("@1")]
    [Arguments("T-1")]
    [Arguments(" &1")]
    [Arguments("&1 ")]
    [Arguments("&1\0")]
    [Arguments("Geometry/&1")]
    public async Task RejectsInvalidOrQualifiedProjectReferenceAsync(string? value)
    {
        await Assert.That(ProjectObjectReference.TryParse(value, out _)).IsFalse();
    }

    [Test]
    public async Task ObjectKindsDistinguishTheSameNumberAsync()
    {
        var issue = new ProjectObjectReference(ProjectObjectKind.Issue, 1);
        var task = new ProjectObjectReference(ProjectObjectKind.Task, 1);
        var review = new ProjectObjectReference(ProjectObjectKind.Review, 1);
        await Assert.That(new[] { issue, task, review, }.Distinct().Count()).IsEqualTo(3);
    }
}