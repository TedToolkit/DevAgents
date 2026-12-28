// -----------------------------------------------------------------------
// <copyright file="InvocationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

namespace DevAgents.Tests.VerificationScriptTests;

/// <summary>Runs nested PowerShell process tests serially to limit native process contention.</summary>
[NotInParallel]
internal sealed class InvocationTests
{
    /// <summary>Verifies the default mode, repository-relative paths and native command sequence.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task FullUsesRepositoryRootAsync()
    {
        using var fixture = new VerificationFixture();
        var output = Path.Combine("relative evidence", "run");
        var result = await fixture.InvokeAsync(["-OutputDirectory", output,]).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        var calls = fixture.ReadInvocations();
        await Assert.That(calls.Select(call => call.Arguments[0]).SequenceEqual(["restore", "build", "run",])).IsTrue();
        await Assert.That(calls.All(call => fixture.IsRepositoryDirectory(call.Directory))).IsTrue();
        await Assert.That(calls[0].Arguments[1]).IsEqualTo("DevAgents.slnx");
        await Assert.That(calls[1].Arguments.Contains("--no-restore")).IsTrue();
        await Assert.That(calls[1].Arguments.Contains("Release")).IsTrue();
        await Assert.That(calls[2].Arguments.Contains("--no-build")).IsTrue();
        var testArguments = calls[2].Arguments.ToArray();
        var expectedParallel = Math.Clamp(Environment.ProcessorCount, 4, 8).ToString(CultureInfo.InvariantCulture);
        await Assert.That(testArguments[Array.IndexOf(testArguments, "--maximum-parallel-tests") + 1]).IsEqualTo(expectedParallel);
        await Assert.That(calls[2].Arguments.Contains("--treenode-filter")).IsFalse();
        var directory = Path.Combine(fixture.Repository, output);
        using var summary = VerificationFixture.ReadSummary(directory);
        var root = summary.RootElement;
        await Assert.That(root.GetProperty("schemaVersion").GetInt32()).IsEqualTo(1);
        await Assert.That(root.GetProperty("mode").GetString()).IsEqualTo("Full");
        await Assert.That(root.GetProperty("filter").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(root.GetProperty("status").GetString()).IsEqualTo("passed");
        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(0);
        var steps = root.GetProperty("steps").EnumerateArray().ToArray();
        var expectedNames = new string[] { "restore", "build", "test", };
        await Assert.That(steps.Select(step => step.GetProperty("name").GetString()).SequenceEqual(expectedNames)).IsTrue();
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            await Assert.That(step.GetProperty("status").GetString()).IsEqualTo("passed");
            await Assert.That(step.GetProperty("exitCode").GetInt32()).IsEqualTo(0);
            var command = step.GetProperty("command").EnumerateArray().Select(argument => argument.GetString());
            await Assert.That(command.SequenceEqual(calls[index].Arguments.Prepend("dotnet"))).IsTrue();
        }

        var reports = root.GetProperty("reports");
        await Assert.That(reports.GetArrayLength()).IsEqualTo(1);
        var report = reports[0];
        await Assert.That(report.GetProperty("path").GetString()).IsEqualTo("tests.trx");
        await Assert.That(report.GetProperty("format").GetString()).IsEqualTo("trx");
        await Assert.That(report.GetProperty("kind").GetString()).IsEqualTo("test-results");
        await Assert.That(report.GetProperty("valid").GetBoolean()).IsTrue();
        await Assert.That(File.Exists(Path.Combine(directory, "tests.trx"))).IsTrue();
    }

    /// <summary>Verifies targeted build scope and the exact literal runner filter.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task TargetedForwardsFilterAsync()
    {
        using var fixture = new VerificationFixture();
        const string filter = "/*/*/Agent Workflow/Selected Test*";
        var result = await fixture.InvokeAsync(
            ["-Mode", "Targeted", "-Filter", filter, "-OutputDirectory", fixture.OutputDirectory,]).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsEqualTo(0);
        var calls = fixture.ReadInvocations();
        await Assert.That(calls.Length).IsEqualTo(3);
        await Assert.That(calls[0].Arguments[1]).IsEqualTo("tests/DevAgents.Tests/DevAgents.Tests.csproj");
        await Assert.That(calls[1].Arguments[1]).IsEqualTo(calls[0].Arguments[1]);
        var arguments = calls[2].Arguments.ToArray();
        await Assert.That(arguments[Array.IndexOf(arguments, "--treenode-filter") + 1]).IsEqualTo(filter);
        await Assert.That(arguments[Array.IndexOf(arguments, "--minimum-expected-tests") + 1]).IsEqualTo("1");
        await Assert.That(arguments[Array.IndexOf(arguments, "--zero-tests-policy") + 1]).IsEqualTo("strict");
        using var summary = VerificationFixture.ReadSummary(fixture.OutputDirectory);
        await Assert.That(summary.RootElement.GetProperty("filter").GetString()).IsEqualTo(filter);
        await Assert.That(summary.RootElement.GetProperty("mode").GetString()).IsEqualTo("Targeted");
    }

    /// <summary>Rejects unsupported mode and filter combinations before invoking native commands.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("Targeted", null)]
    [Arguments("Targeted", " ")]
    [Arguments("Full", "/*")]
    [Arguments("Full", "")]
    [Arguments("Unknown", null)]
    public async Task InvalidArgumentsPreventExecutionAsync(string mode, string? filter)
    {
        using var fixture = new VerificationFixture();
        var arguments = new List<string>() { "-Mode", mode, "-OutputDirectory", fixture.OutputDirectory, };
        if (filter is not null)
        {
            arguments.AddRange(["-Filter", filter,]);
        }

        var result = await fixture.InvokeAsync(arguments).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(fixture.ReadInvocations().Length).IsEqualTo(0);
    }

    /// <summary>Preserves each native failure and leaves subsequent steps unexecuted.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("restore", 0, 23)]
    [Arguments("build", 1, 31)]
    [Arguments("run", 2, 9)]
    public async Task NativeFailurePreservesExitCodeAsync(string nativeStep, int index, int code)
    {
        using var fixture = new VerificationFixture();
        var result = await fixture.InvokeAsync(
            ["-OutputDirectory", fixture.OutputDirectory,], nativeStep, code).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsEqualTo(code);
        await Assert.That(fixture.ReadInvocations().Length).IsEqualTo(index + 1);
        using var summary = VerificationFixture.ReadSummary(fixture.OutputDirectory);
        var root = summary.RootElement;
        await Assert.That(root.GetProperty("status").GetString()).IsEqualTo("failed");
        await Assert.That(root.GetProperty("exitCode").GetInt32()).IsEqualTo(code);
        var steps = root.GetProperty("steps");
        await Assert.That(steps[index].GetProperty("exitCode").GetInt32()).IsEqualTo(code);
        await Assert.That(steps[index].GetProperty("status").GetString()).IsEqualTo("failed");
        foreach (var step in steps.EnumerateArray().Skip(index + 1))
        {
            await Assert.That(step.GetProperty("status").GetString()).IsEqualTo("notRun");
            await Assert.That(step.GetProperty("exitCode").ValueKind).IsEqualTo(JsonValueKind.Null);
        }
    }

    /// <summary>Rejects insufficient test evidence even when the native runner returns success.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments("zero", true, true)]
    [Arguments("failed", true, true)]
    [Arguments("contradictory-counters", true, true)]
    [Arguments("contradictory-result", true, true)]
    [Arguments("malformed", true, false)]
    [Arguments("wrong-root", true, false)]
    [Arguments("missing-counters", true, false)]
    [Arguments("missing", false, false)]
    public async Task UnusableReportFailsAsync(string report, bool available, bool valid)
    {
        using var fixture = new VerificationFixture();
        var result = await fixture.InvokeAsync(
            ["-OutputDirectory", fixture.OutputDirectory,], report: report).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        using var summary = VerificationFixture.ReadSummary(fixture.OutputDirectory);
        var root = summary.RootElement;
        var test = root.GetProperty("steps")[2];
        await Assert.That(test.GetProperty("status").GetString()).IsEqualTo("failed");
        await Assert.That(test.GetProperty("exitCode").GetInt32()).IsEqualTo(0);
        var reports = root.GetProperty("reports");
        await Assert.That(reports.GetArrayLength()).IsEqualTo(available ? 1 : 0);
        if (!available)
        {
            return;
        }

        await Assert.That(reports[0].GetProperty("valid").GetBoolean()).IsEqualTo(valid);
        await Assert.That(File.Exists(Path.Combine(fixture.OutputDirectory, "tests.trx"))).IsTrue();
    }

    /// <summary>Records an unavailable native executable with no invented native exit code.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task MissingExecutableFailsAsync()
    {
        using var fixture = new VerificationFixture();
        var result = await fixture.InvokeAsync(
            ["-OutputDirectory", fixture.OutputDirectory,], noDotnet: true).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        using var summary = VerificationFixture.ReadSummary(fixture.OutputDirectory);
        var steps = summary.RootElement.GetProperty("steps");
        await Assert.That(steps[0].GetProperty("status").GetString()).IsEqualTo("failed");
        await Assert.That(steps[0].GetProperty("exitCode").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(steps[1].GetProperty("status").GetString()).IsEqualTo("notRun");
    }

    /// <summary>Fails when a completed summary cannot be published.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task SummaryPublicationFailureFailsAsync()
    {
        using var fixture = new VerificationFixture();
        var result = await fixture.InvokeAsync(
            ["-OutputDirectory", fixture.OutputDirectory,], report: "summary-blocked").ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(File.Exists(Path.Combine(fixture.OutputDirectory, "tests.trx"))).IsTrue();
    }

    /// <summary>Preserves existing evidence without invoking the native runner.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task OccupiedDirectoryIsRejectedAsync()
    {
        using var fixture = new VerificationFixture();
        Directory.CreateDirectory(fixture.OutputDirectory);
        var sentinel = Path.Combine(fixture.OutputDirectory, "verification.json");
        await File.WriteAllTextAsync(sentinel, "previous evidence").ConfigureAwait(false);
        var result = await fixture.InvokeAsync(["-OutputDirectory", fixture.OutputDirectory,]).ConfigureAwait(false);
        await Assert.That(result.ExitCode).IsNotEqualTo(0);
        await Assert.That(fixture.ReadInvocations().Length).IsEqualTo(0);
        var contents = await File.ReadAllTextAsync(sentinel).ConfigureAwait(false);
        await Assert.That(contents).IsEqualTo("previous evidence");
    }

    /// <summary>Allocates a distinct output directory for repeated default runs.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task DefaultDirectoriesAreUniqueAsync()
    {
        using var fixture = new VerificationFixture();
        var first = await fixture.InvokeAsync([]).ConfigureAwait(false);
        var second = await fixture.InvokeAsync([]).ConfigureAwait(false);
        await Assert.That(first.ExitCode).IsEqualTo(0);
        await Assert.That(second.ExitCode).IsEqualTo(0);
        var directories = Directory.GetDirectories(Path.Combine(fixture.Repository, "artifacts", "verification"));
        await Assert.That(directories.Length).IsEqualTo(2);
        await Assert.That(directories.All(directory => File.Exists(Path.Combine(directory, "verification.json")))).IsTrue();
    }

    /// <summary>Allows only one simultaneous caller to claim a fresh evidence directory.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    public async Task ConcurrentClaimIsExclusiveAsync()
    {
        using var fixture = new VerificationFixture();
        var arguments = new string[] { "-OutputDirectory", fixture.OutputDirectory, };
        var results = await Task.WhenAll(fixture.InvokeAsync(arguments, delay: true),
            fixture.InvokeAsync(arguments, delay: true)).ConfigureAwait(false);
        await Assert.That(results.Count(result => result.ExitCode == 0)).IsEqualTo(1);
        await Assert.That(fixture.ReadInvocations().Length).IsEqualTo(3);
        using var summary = VerificationFixture.ReadSummary(fixture.OutputDirectory);
        await Assert.That(summary.RootElement.GetProperty("status").GetString()).IsEqualTo("passed");
    }
}