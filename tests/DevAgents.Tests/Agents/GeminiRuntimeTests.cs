// -----------------------------------------------------------------------
// <copyright file="GeminiRuntimeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

namespace DevAgents.Tests;

internal sealed class GeminiRuntimeTests
{
    [Test]
    public async Task UsageMappingParsesWindowsAndExhaustionAsync()
    {
        var observedAt = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
        using var document = JsonDocument.Parse("""
            {
              "_meta": {
                "quota": {
                  "ordinaryUsageAllowed": true,
                  "windows": [
                    { "bucket": "gemini", "name": "5-Hour Window", "usedPercent": 32.5, "windowDurationMins": 300, "resetsAt": 1798020000 },
                    { "bucket": "gemini", "name": "Weekly Cap", "remainingFraction": 0.4, "windowSeconds": 604800, "resetTime": "2026-12-30T00:00:00Z" }
                  ]
                }
              }
            }
            """);

        var usage = GeminiUsageMapping.MapUsage(document.RootElement, observedAt);
        await Assert.That(usage.State).IsEqualTo(ObservationState.Current);
        await Assert.That(usage.OrdinaryUsageAllowed).IsTrue();
        await Assert.That(usage.PaidFallbackExcluded).IsTrue();
        await Assert.That(usage.Windows.Count).IsEqualTo(2);
        await Assert.That(usage.Windows[0].UsedPercent).IsEqualTo(32.5);
        await Assert.That(usage.Windows[0].DurationMinutes).IsEqualTo(300);
        await Assert.That(usage.Windows[1].UsedPercent).IsEqualTo(60.0);
        await Assert.That(usage.Windows[1].DurationMinutes).IsEqualTo(10080);
    }

    [Test]
    [Arguments(100, 20, false, true)]
    [Arguments(10, 100, true, false)]
    [Arguments(100, 100, false, false)]
    public async Task GroupedUsageKeepsIndependentAllowancesAsync(int weekly, int shortLimit, bool gemini, bool claude)
    {
        var usage = GeminiUsageMapping.MapAgyUsage($$"""
            {
              "groups": [
                { "name": "Gemini Models", "buckets": [
                  { "name": "5h", "usedPercent": 10 }, { "name": "Weekly", "usedPercent": {{weekly}} }] },
                { "name": "Claude and GPT models", "buckets": [
                  { "name": "5h", "usedPercent": {{shortLimit}} }, { "name": "Weekly", "usedPercent": 30 }] }
              ]
            }
            """, RuntimeFixture.ObservedAt).Usage;
        await Assert.That(usage.OrdinaryUsageAllowed).IsEqualTo(gemini || claude);
        await Assert.That(usage.AllowsPool(RuntimeQuotaPool.Gemini)).IsEqualTo(gemini);
        await Assert.That(usage.AllowsPool(RuntimeQuotaPool.ClaudeAndGpt)).IsEqualTo(claude);
    }

    [Test]
    public async Task HeadlessResultDetectsCompletionAndUsageLimitAsync()
    {
        var preference = new RuntimePreference(RuntimeKind.Gemini, "gemini-2.5-pro");
        var ok = GeminiUsageMapping.ParseHeadlessResult(
            """{"session_id":"gem-1","model":"gemini-2.5-pro","response":"Analysis complete."}""",
            "", 0, preference);
        await Assert.That(ok.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(ok.FinalResponse).IsEqualTo("Analysis complete.");
        await Assert.That(ok.SessionId).IsEqualTo("gem-1");

        var limited = GeminiUsageMapping.ParseHeadlessResult(
            """{"error":{"message":"RESOURCE_EXHAUSTED: quota exceeded"}}""",
            "", 1, preference);
        await Assert.That(limited.Status).IsEqualTo(AgentRunStatus.UsageLimited);
        await Assert.That(limited.IsPartial).IsTrue();
    }

    [Test]
    public async Task AgyCreditsMappingHandlesBalanceZeroDisabledAndUnavailableAsync()
    {
        var active = GeminiUsageMapping.MapAgyCredits(
            """{"command":{"name":"credits","data":{"remaining_credits":42,"upgrade_uri":"https://antigravity.google/g1-upgrade"}}}""",
            overageEnabled: true);
        await Assert.That(active).IsNotNull();
        await Assert.That(active!.RemainingBalance).IsEqualTo(42m);
        await Assert.That(active.HasAvailableCredits).IsTrue();
        await Assert.That(active.CanUseForOverage).IsTrue();

        var zero = GeminiUsageMapping.MapAgyCredits(
            """{"command":{"name":"credits","data":{"remaining_credits":0}}}""",
            overageEnabled: true);
        await Assert.That(zero).IsNotNull();
        await Assert.That(zero!.RemainingBalance).IsEqualTo(0m);
        await Assert.That(zero.HasAvailableCredits).IsFalse();
        await Assert.That(zero.CanUseForOverage).IsFalse();

        var disabled = GeminiUsageMapping.MapAgyCredits(
            """{"command":{"name":"credits","data":{"remaining_credits":42}}}""",
            overageEnabled: false);
        await Assert.That(disabled).IsNotNull();
        await Assert.That(disabled!.HasAvailableCredits).IsTrue();
        await Assert.That(disabled.OverageEnabled).IsFalse();
        await Assert.That(disabled.CanUseForOverage).IsFalse();

        var unsupported = GeminiUsageMapping.MapAgyCredits(
            """{"command":{"name":"credits","data":{"workspace_tier":"team_standard"}}}""",
            overageEnabled: true);
        await Assert.That(unsupported).IsNull();

        var root = Path.Combine(Path.GetTempPath(), $"devagents-agy-credits-{Guid.NewGuid():N}");
        var agyDir = Path.Combine(root, "antigravity-cli");
        Directory.CreateDirectory(agyDir);
        try
        {
            await Assert.That(GeminiUsageMapping.IsAgyG1CreditsEnabled(root)).IsFalse();
            await File.WriteAllTextAsync(Path.Combine(agyDir, "settings.json"), """{"useG1Credits":true}""").ConfigureAwait(false);
            await Assert.That(GeminiUsageMapping.IsAgyG1CreditsEnabled(root)).IsTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task MissingExecutableReportsMissingRuntimeAsync()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-gemini-{Guid.NewGuid():N}", "gemini.exe");
        var runtime = new GeminiAgentRuntime(
            new GeminiRuntimeOptions(missingPath),
            new RuntimeTestClock(RuntimeFixture.ObservedAt));

        var snapshot = await runtime.InspectAsync(Environment.CurrentDirectory, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(snapshot.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(snapshot.Connection).IsEqualTo(RuntimeConnection.MissingRuntime);
    }

    [Test]
    public async Task MeteredAuthAndMissingOAuthSessionAreDistinguishedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-gemini-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var scriptPath = CreateFakeGeminiExecutable(root);
            var configDir = Path.Combine(root, ".gemini");
            Directory.CreateDirectory(configDir);

            var runtime = new GeminiAgentRuntime(
                new GeminiRuntimeOptions(scriptPath) { ConfigDirectoryOverride = configDir, },
                new RuntimeTestClock(RuntimeFixture.ObservedAt));

            // No credentials yet -> SignInRequired.
            var signInSnapshot = await runtime.InspectAsync(root, null, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(signInSnapshot.Connection).IsEqualTo(RuntimeConnection.SignInRequired);

            // Metered API key selected -> UnsupportedAuthentication.
            await File.WriteAllTextAsync(Path.Combine(configDir, "settings.json"), """{"selectedAuthType":"gemini-api-key"}""")
                .ConfigureAwait(false);
            var meteredSnapshot = await runtime.InspectAsync(root, null, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(meteredSnapshot.Connection).IsEqualTo(RuntimeConnection.UnsupportedAuthentication);

            // Google OAuth selected with oauth_creds + account -> Connected.
            await File.WriteAllTextAsync(Path.Combine(configDir, "settings.json"), """{"selectedAuthType":"oauth-personal"}""")
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(configDir, "google_accounts.json"), """{"active":"dev@example.com"}""")
                .ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(configDir, "oauth_creds.json"), """{"access_token":"opaque"}""")
                .ConfigureAwait(false);

            var connected = await runtime.InspectAsync(root, null, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(connected.Connection).IsEqualTo(RuntimeConnection.Connected);
            await Assert.That(connected.AccountName).IsEqualTo("dev@example.com");
            await Assert.That(connected.Plan).IsEqualTo("Google OAuth");
            await Assert.That(connected.Models.Count).IsGreaterThan(0);
            await Assert.That(connected.Usage.State).IsEqualTo(ObservationState.Unknown);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task ParseAgyJsonMatchesTheSavedGeminiModelAndEffortAsync()
    {
        var models = GeminiUsageMapping.ParseAgyModels(
            """{"models":[{"id":"gemini-helium-medium","isDefault":true},{"id":"gemini-helium-high"}]}""");
        await Assert.That(models.Single().Id).IsEqualTo("gemini-helium");
        await Assert.That(models.Single().IsDefault).IsTrue();
        await Assert.That(models.Single().ReasoningEfforts).IsEquivalentTo(["medium", "high",]);
    }

    [Test]
    public async Task ParseAgyModelsGroupsEffortSuffixesIntoSingleModelsAsync()
    {
        var sampleOutput = string.Join(Environment.NewLine,
        [
            "Fetching available models...",
            "gemini-4-neon-high\tGemini Neon (High)",
            "gemini-4-neon-xhigh\tGemini Neon (XHigh)",
            "gemini-4-neon-medium\tGemini Neon (Medium)",
            "gemini-4-neon-low\tGemini Neon (Low)",
            "gemini-pro-orchestrator-neon\tOrchestrator (Neon)",
            "claude-opus-5-5-low\tClaude Opus 5.5 (Low)",
            "claude-opus-5-5-medium\tClaude Opus 5.5 (Medium)",
            "claude-opus-5-5-high\tClaude Opus 5.5 (High)",
        ]);

        var models = GeminiUsageMapping.ParseAgyModels(sampleOutput);
        await Assert.That(models.Count).IsEqualTo(3);

        var neon = models[0];
        await Assert.That(neon.Id).IsEqualTo("gemini-4-neon");
        await Assert.That(neon.DisplayName).IsEqualTo("Gemini Neon");
        await Assert.That(neon.ReasoningEfforts.SequenceEqual(["low", "medium", "high", "xhigh",])).IsTrue();
        await Assert.That(neon.DefaultReasoningEffort).IsEqualTo("high");

        var orchestrator = models[1];
        await Assert.That(orchestrator.Id).IsEqualTo("gemini-pro-orchestrator-neon");
        await Assert.That(orchestrator.DisplayName).IsEqualTo("Orchestrator (Neon)");
        await Assert.That(orchestrator.ReasoningEfforts.Count).IsEqualTo(0);

        var opus = models[2];
        await Assert.That(opus.Id).IsEqualTo("claude-opus-5-5");
        await Assert.That(opus.DisplayName).IsEqualTo("Claude Opus 5.5");
        await Assert.That(opus.ReasoningEfforts.SequenceEqual(["low", "medium", "high",])).IsTrue();
    }

    private static string CreateFakeGeminiExecutable(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            var path = Path.Combine(directory, "gemini.cmd");
            File.WriteAllText(path, "@echo off\r\necho 0.1.0\r\n");
            return path;
        }
        else
        {
            var path = Path.Combine(directory, "gemini");
            File.WriteAllText(path, "#!/bin/sh\necho 0.1.0\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return path;
        }
    }

    [Test]
    public async Task ParseHeadlessResultPrefersStructuredOutputOverConcatenatedOrEmptyResponseAsync()
    {
        var preference = new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon", "low");
        const string concatenated = """
            {
              "status": "SUCCESS",
              "conversation_id": "conv-1",
              "response": "{\"isComplete\":true}{\"isComplete\":true}\n",
              "structured_output": {"isComplete":true,"summary":"ok"}
            }
            """;
        var fromConcatenated = GeminiUsageMapping.ParseHeadlessResult(concatenated, "", 0, preference);
        await Assert.That(fromConcatenated.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(fromConcatenated.FinalResponse).IsEqualTo("""{"isComplete":true,"summary":"ok"}""");

        const string emptyResponseWithStructured = """
            {
              "status": "SUCCESS",
              "conversation_id": "conv-2",
              "response": "",
              "structured_output": {"isComplete":false,"summary":"Missing scope"}
            }
            """;
        var fromStructured = GeminiUsageMapping.ParseHeadlessResult(emptyResponseWithStructured, "", 0, preference);
        await Assert.That(fromStructured.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(fromStructured.FinalResponse).IsEqualTo("""{"isComplete":false,"summary":"Missing scope"}""");

        const string trulyEmpty = """{"status":"SUCCESS","conversation_id":"conv-3","response":""}""";
        var failed = GeminiUsageMapping.ParseHeadlessResult(trulyEmpty, "", 0, preference);
        await Assert.That(failed.Status).IsEqualTo(AgentRunStatus.Failed);
        await Assert.That(failed.Diagnostic).IsNotNull();

        const string deniedActions = """
            {
              "status": "SUCCESS",
              "conversation_id": "conv-4",
              "response": "",
              "denied_actions": [{"action":"command","display_name":"Bash"}]
            }
            """;
        var denied = GeminiUsageMapping.ParseHeadlessResult(deniedActions, "", 0, preference);
        await Assert.That(denied.Status).IsEqualTo(AgentRunStatus.Failed);
        await Assert.That(denied.Diagnostic!).Contains("Bash");
    }

    [Test]
    public async Task LongPromptsUseOneStdinTurnAndOnlyConsumeTheFinalEnvelopeAsync()
    {
        var prompt = new string('x', 76807) + "\n\"second line\"";
        var args = new List<string>() { "-p", prompt, "--output-format", "json", "--mode", "plan", };
        var input = GeminiAgentRuntime.RedirectLongPrompt(args, true)!;
        await Assert.That(args.Contains(prompt)).IsFalse();
        await Assert.That(args.Contains("plan")).IsTrue();
        await Assert.That(args.Contains("--input-format")).IsTrue();
        await Assert.That(input.Trim().Contains('\n', StringComparison.Ordinal)).IsFalse();
        using var message = JsonDocument.Parse(input);
        await Assert.That(message.RootElement.GetProperty("message").GetProperty("content").GetString()).IsEqualTo(prompt);
        const string output = """
            {"event":"step_update","step_update":{"text_delta":"partial"}}
            {"event":"result","result":{"status":"SUCCESS","response":"complete"}}
            """;
        var result = GeminiAgentRuntime.ReadStreamResult(output);
        using var payload = JsonDocument.Parse(result);
        await Assert.That(payload.RootElement.GetProperty("response").GetString()).IsEqualTo("complete");
        await Assert.That(GeminiAgentRuntime.ReadStreamResult("""{"event":"init"}""")).IsEqualTo("");
        var gemini = new List<string>() { "-p", prompt, };
        await Assert.That(GeminiAgentRuntime.RedirectLongPrompt(gemini, false)).IsEqualTo(prompt);
        await Assert.That(gemini.Contains(prompt)).IsFalse();
    }

    [Test]
    public async Task BuildRunArgumentsUsesAgyModeAndHeadlessPermissionsAsync()
    {
        var runtime = new GeminiAgentRuntime(
            new GeminiRuntimeOptions("agy"),
            new RuntimeTestClock(RuntimeFixture.ObservedAt));
        using var schemaDoc = JsonDocument.Parse("""{"type":"object"}""");
        var readOnlyRequest = new AgentRunRequest(
            Environment.CurrentDirectory,
            "Check",
            new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon", "low"),
            "acc",
            IsInteractive: false,
            OutputSchema: schemaDoc.RootElement.Clone());
        string? schemaPath = null;
        var readOnlyArgs = runtime.BuildRunArguments(isAntigravityCli: true, readOnlyRequest, writable: false, ref schemaPath);
        await Assert.That(readOnlyArgs).Contains("plan");
        await Assert.That(readOnlyArgs[readOnlyArgs.IndexOf("-p") + 1]).StartsWith("[DevAgents] Analysis");
        var gemini = runtime.BuildRunArguments(false, readOnlyRequest, false, ref schemaPath);
        await Assert.That(gemini[gemini.IndexOf("-p") + 1]).StartsWith("[DevAgents] Analysis");
        await Assert.That(gemini[gemini.IndexOf("-p") + 1]).Contains(schemaDoc.RootElement.GetRawText());
        var readOnlySettings = readOnlyArgs[readOnlyArgs.IndexOf("--settings") + 1];
        await Assert.That(readOnlySettings).Contains("\"deny\":[\"command(*)\"]");

        var writableCodeRequest = readOnlyRequest with
        {
            AllowedEffects = AgentEffect.WriteWorktreeCode | AgentEffect.RunVerificationScript,
        };
        var writableArgs = runtime.BuildRunArguments(isAntigravityCli: true, writableCodeRequest, writable: true, ref schemaPath);
        await Assert.That(writableArgs).Contains("accept-edits");
        var writableSettings = writableArgs[writableArgs.IndexOf("--settings") + 1];
        await Assert.That(writableSettings).Contains("\"allow\":[\"command(*)\"]");
    }
}