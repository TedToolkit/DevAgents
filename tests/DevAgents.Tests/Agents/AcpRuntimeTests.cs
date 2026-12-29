// -----------------------------------------------------------------------
// <copyright file="AcpRuntimeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;

namespace DevAgents.Tests;

internal sealed class AcpRuntimeTests
{
    [Test]
    public async Task PermissionEvaluatorEnforcesReadOnlyAndWorktreeConfinementAsync()
    {
        var worktree = Path.Combine(Path.GetTempPath(), $"acp-wt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(worktree);
        try
        {
            using var readDoc = JsonDocument.Parse(BuildPermissionJson(
                "read", "Read README", Path.Combine(worktree, "README.md")));
            var readDecision = AcpPermissionEvaluator.Evaluate(
                writable: false,
                AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode,
                worktree,
                readDoc.RootElement);
            await Assert.That(readDecision.Allowed).IsTrue();
            await Assert.That(readDecision.Response.Outcome.OptionId).IsEqualTo("allow");

            using var editDoc = JsonDocument.Parse(BuildPermissionJson(
                "edit", "Edit file", Path.Combine(worktree, "Program.cs")));
            var readOnlyEdit = AcpPermissionEvaluator.Evaluate(
                writable: false,
                AgentEffect.ReadRepositoryRevision,
                worktree,
                editDoc.RootElement);
            await Assert.That(readOnlyEdit.Allowed).IsFalse();
            await Assert.That(readOnlyEdit.Response.Outcome.OptionId).IsEqualTo("deny");

            var writableEdit = AcpPermissionEvaluator.Evaluate(
                writable: true,
                AgentEffect.WriteWorktreeCode | AgentEffect.RunVerificationScript,
                worktree,
                editDoc.RootElement);
            await Assert.That(writableEdit.Allowed).IsTrue();
            await Assert.That(writableEdit.Response.Outcome.OptionId).IsEqualTo("allow");

            using var escapeDoc = JsonDocument.Parse(BuildPermissionJson(
                "edit", "Escape worktree", Path.GetFullPath(Path.Combine(worktree, "..", "outside.txt"))));
            var escapeDecision = AcpPermissionEvaluator.Evaluate(
                writable: true,
                AgentEffect.WriteWorktreeCode,
                worktree,
                escapeDoc.RootElement);
            await Assert.That(escapeDecision.Allowed).IsFalse();
            await Assert.That(escapeDecision.Response.Outcome.OptionId).IsEqualTo("deny");
        }
        finally
        {
            if (Directory.Exists(worktree))
            {
                Directory.Delete(worktree, true);
            }
        }
    }

    private static string BuildPermissionJson(string kind, string title, string path)
    {
        var encodedPath = JsonEncodedText.Encode(path).Value;
        return $$"""
            {
              "toolCall": {
                "kind": "{{kind}}",
                "title": "{{title}}",
                "locations": [{ "path": "{{encodedPath}}" }]
              },
              "options": [
                { "optionId": "allow", "kind": "allow_once" },
                { "optionId": "deny", "kind": "reject_once" }
              ]
            }
            """;
    }

    [Test]
    public async Task SchemaValidatorParsesFencedAndRejectsMissingRequiredFieldsAsync()
    {
        using var schemaDoc = JsonDocument.Parse("""
            {
              "type": "object",
              "required": ["summary", "approved"]
            }
            """);

        const string fenced = "```json\n{\"summary\":\"Ready\",\"approved\":true}\n```";
        var valid = AcpSchemaValidator.TryExtractAndValidateJson(
            fenced, schemaDoc.RootElement, out var normalized, out var validError);
        await Assert.That(valid).IsTrue();
        await Assert.That(validError).IsNull();
        await Assert.That(normalized).Contains("\"summary\":\"Ready\"");

        const string missingField = "{\"summary\":\"Incomplete\"}";
        var invalid = AcpSchemaValidator.TryExtractAndValidateJson(
            missingField, schemaDoc.RootElement, out _, out var missingError);
        await Assert.That(invalid).IsFalse();
        await Assert.That(missingError!).Contains("approved");
    }

    /// <summary>Discovers models, starts a scoped session and resumes it without relying on an echoed session ID.</summary>
    [Test]
    public async Task AcpRuntimeInspectsAndRunsScopedStagesOverStdioAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"acp-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var scriptPath = Path.Combine(tempDir, "fake-acp.ps1");
        await File.WriteAllTextAsync(scriptPath, """
            $ErrorActionPreference = 'Stop'
            $hasToken = -not [string]::IsNullOrEmpty($env:GITHUB_TOKEN)
            while ($null -ne ($line = [Console]::In.ReadLine())) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                $msg = $line | ConvertFrom-Json
                switch ($msg.method) {
                    'initialize' {
                        $resp = @{
                            jsonrpc = '2.0'
                            id = $msg.id
                            result = @{
                                protocolVersion = 1
                                agentInfo = @{ name = 'pi-acp-fixture'; version = '0.1.0' }
                                agentCapabilities = @{
                                    loadSession = $true
                                    sessionCapabilities = @{ close = @{}; title = @{} }
                                    mcpCapabilities = @{ stdio = $true }
                                }
                            }
                        } | ConvertTo-Json -Depth 8 -Compress
                        [Console]::Out.WriteLine($resp)
                        [Console]::Out.Flush()
                    }
                    { $_ -in @('session/new', 'session/load') } {
                        if ($msg.params.mcpServers -isnot [array] -or $msg.params.mcpServers.Count -ne 0) {
                            throw 'Expected an empty MCP server list'
                        }
                        $loaded = $msg.method -eq 'session/load'
                        if (-not $loaded -and $msg.params.PSObject.Properties['sessionId']) { throw 'Unexpected sessionId' }
                        if (-not [IO.Path]::IsPathFullyQualified($msg.params.cwd)) { throw 'Expected absolute cwd' }
                        if ($loaded -and $msg.params.sessionId -ne 'acp-session-1') { throw 'Unexpected session' }
                        $result = @{}
                        if (-not $loaded) {
                            $result.sessionId = 'acp-session-1'
                            $result.models = @{
                                currentModelId = 'pi-default'
                                availableModels = @(@{ modelId = 'pi-default'; name = 'Pi Default' })
                            }
                        }
                        $resp = @{ jsonrpc = '2.0'; id = $msg.id; result = $result } | ConvertTo-Json -Depth 8 -Compress
                        [Console]::Out.WriteLine($resp)
                        [Console]::Out.Flush()
                    }
                    'session/set_title' {
                        Add-Content -LiteralPath (Join-Path $PSScriptRoot titles.txt) -Value $msg.params.title
                        $reply = @{jsonrpc='2.0';id=$msg.id;result=@{title=$msg.params.title}}
                        [Console]::Out.WriteLine(($reply | ConvertTo-Json -Compress))
                        [Console]::Out.Flush()
                    }
                    'session/close' {
                        Add-Content -LiteralPath (Join-Path $PSScriptRoot closed.txt) -Value $msg.params.sessionId
                        [Console]::Out.WriteLine((@{jsonrpc='2.0';id=$msg.id;result=@{}} | ConvertTo-Json -Compress))
                        [Console]::Out.Flush()
                    }
                    'session/set_model' {
                        $resp = @{
                            jsonrpc = '2.0'
                            id = $msg.id
                            result = @{}
                        } | ConvertTo-Json -Depth 4 -Compress
                        [Console]::Out.WriteLine($resp)
                        [Console]::Out.Flush()
                    }
                    'session/prompt' {
                        $promptText = $msg.params.prompt[0].text
                        $isWrite = $promptText -like '*WRITE*'
                        if ($isWrite -ne $loaded) { throw 'Expected the second turn to resume' }
                        if ($msg.params.sessionId -ne 'acp-session-1') { throw 'Lost session ID' }
                        $permReq = @{
                            jsonrpc = '2.0'
                            id = 9001
                            method = 'session/request_permission'
                            params = @{
                                sessionId = 'acp-session-1'
                                toolCall = @{
                                    kind = 'edit'
                                    title = 'Modify source'
                                    locations = @(@{ path = 'src/App.cs' })
                                }
                                options = @(
                                    @{ optionId = 'allow_once'; kind = 'allow_once' }
                                    @{ optionId = 'reject_once'; kind = 'reject_once' }
                                )
                            }
                        } | ConvertTo-Json -Depth 8 -Compress
                        [Console]::Out.WriteLine($permReq)
                        [Console]::Out.Flush()
                        $permReplyLine = [Console]::In.ReadLine()
                        $permReply = $permReplyLine | ConvertFrom-Json
                        $outcomeId = $permReply.result.outcome.optionId
                        $payload = ('{"hasToken":' + $hasToken.ToString().ToLowerInvariant() + ',"permission":"' + $outcomeId + '"}')
                        $updateMsg = @{
                            jsonrpc = '2.0'
                            method = 'session/update'
                            params = @{
                                sessionId = 'acp-session-1'
                                update = @{
                                    sessionUpdate = 'agent_message_chunk'
                                    content = @{ type = 'text'; text = $payload }
                                }
                            }
                        } | ConvertTo-Json -Depth 8 -Compress
                        [Console]::Out.WriteLine($updateMsg)
                        $promptResp = @{
                            jsonrpc = '2.0'
                            id = $msg.id
                            result = @{ stopReason = 'end_turn' }
                        } | ConvertTo-Json -Depth 6 -Compress
                        [Console]::Out.WriteLine($promptResp)
                        [Console]::Out.Flush()
                    }
                    default {
                        if ($null -ne $msg.id) {
                            $errResp = @{
                                jsonrpc = '2.0'
                                id = $msg.id
                                error = @{ code = -32601; message = "Method not found" }
                            } | ConvertTo-Json -Depth 4 -Compress
                            [Console]::Out.WriteLine($errResp)
                            [Console]::Out.Flush()
                        }
                    }
                }
            }
            """).ConfigureAwait(false);

        var previousToken = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        Environment.SetEnvironmentVariable("GITHUB_TOKEN", "ghp_secret_must_be_scrubbed");
        try
        {
            var profile = new RuntimeAccountProfile(
                Guid.NewGuid(),
                RuntimeKind.Acp,
                BillingMode: RuntimeBillingMode.UserManaged,
                DisplayName: "Pi",
                Executable: "pwsh",
                Arguments: ["-NoProfile", "-NonInteractive", "-File", scriptPath,],
                UserManagedBillingAcknowledged: true);
            var runtime = new AcpAgentRuntime(
                new RuntimeTestClock(RuntimeFixture.ObservedAt));

            // Each stage launches its own PowerShell process. Keep the startup budget independent.
            var stageTimeout = TimeSpan.FromSeconds(10);
            using var inspectTimeout = new CancellationTokenSource(stageTimeout);
            var snapshot = await runtime.InspectAsync(profile, tempDir, null, inspectTimeout.Token)
                .ConfigureAwait(false);
            await Assert.That(snapshot.Connection).IsEqualTo(RuntimeConnection.Connected);
            await Assert.That(snapshot.AccountName).IsEqualTo("Pi");
            await Assert.That(snapshot.Plan).IsEqualTo("pi-acp-fixture 0.1.0");
            await Assert.That(snapshot.Models.Count).IsEqualTo(1);
            await Assert.That(snapshot.Models[0].Id).IsEqualTo("pi-default");
            await Assert.That(snapshot.EffectiveCapabilities.SupportsQuotaTelemetry).IsFalse();
            await Assert.That(snapshot.EffectiveCapabilities.SupportsNativeMcp).IsTrue();

            using var schemaDoc = JsonDocument.Parse("""{"type":"object","required":["hasToken","permission"]}""");
            var events = new List<AgentRunEvent>();
            var progress = new SynchronousProgress<AgentRunEvent>(events.Add);

            var readOnlyRequest = new AgentRunRequest(
                tempDir,
                "Analyze repo",
                new RuntimePreference(RuntimeKind.Acp, "pi-default", SelectedProfileId: profile.Id),
                $"acp:{profile.Id:N}",
                IsInteractive: false,
                OutputSchema: schemaDoc.RootElement.Clone(),
                AllowedEffects: AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode,
                Profile: profile);
            using var readTimeout = new CancellationTokenSource(stageTimeout);
            var readOnlyResult = await runtime.RunReadOnlyAsync(readOnlyRequest, progress, readTimeout.Token)
                .ConfigureAwait(false);
            await Assert.That(readOnlyResult.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(readOnlyResult.FinalResponse).IsEqualTo("{\"hasToken\":false,\"permission\":\"reject_once\"}");
            await Assert.That(events.Any(evt => evt.Text is not null)).IsTrue();

            var writableRequest = readOnlyRequest with
            {
                Prompt = "WRITE change",
                ResumeSessionId = readOnlyResult.SessionId,
                AllowedEffects = AgentEffect.WriteWorktreeCode | AgentEffect.RunVerificationScript,
            };
            using var writeTimeout = new CancellationTokenSource(stageTimeout);
            var writableResult = await runtime.RunWritableAsync(writableRequest, null, writeTimeout.Token)
                .ConfigureAwait(false);
            await Assert.That(writableResult.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(writableResult.SessionId).IsEqualTo("acp-session-1");
            await Assert.That(writableResult.FinalResponse).IsEqualTo("{\"hasToken\":false,\"permission\":\"allow_once\"}");

            var closed = await File.ReadAllLinesAsync(Path.Combine(tempDir, "closed.txt")).ConfigureAwait(false);
            await Assert.That(closed.Length).IsEqualTo(3);
            var titles = await File.ReadAllLinesAsync(Path.Combine(tempDir, "titles.txt")).ConfigureAwait(false);
            await Assert.That(titles).IsEquivalentTo(["[DevAgents] Model discovery", "[DevAgents] Analysis", "[DevAgents] Analysis",]);
            await Assert.That(closed.All(id => id == "acp-session-1")).IsTrue();

            var missingSnapshot = await runtime.InspectAsync(
                profile with { Executable = "nonexistent-acp-binary-xyz", },
                tempDir,
                null,
                CancellationToken.None).ConfigureAwait(false);
            await Assert.That(missingSnapshot.Connection).IsEqualTo(RuntimeConnection.MissingRuntime);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUB_TOKEN", previousToken);
            if (Directory.Exists(tempDir))
            {
                try
                {
                    Directory.Delete(tempDir, true);
                }
                catch (IOException)
                {
                    // Best-effort temp directory cleanup if Windows AV/process handle lingers briefly.
                }
            }
        }
    }

    [Test]
    public async Task ResolveExecutableFindsShimOnSearchPathAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"acp-path-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var shimName = OperatingSystem.IsWindows() ? "pi-acp.cmd" : "pi-acp";
            var shimPath = Path.Combine(tempDir, shimName);
            await File.WriteAllTextAsync(shimPath, "@echo off\r\n").ConfigureAwait(false);

            var resolved = AcpAgentRuntime.ResolveExecutable("pi-acp", tempDir);
            await Assert.That(resolved).IsEqualTo(shimPath);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}