// -----------------------------------------------------------------------
// <copyright file="CodexProtocolFixture.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Infrastructure.Agents;

namespace DevAgents.Tests;

internal sealed class CodexProtocolFixture : IDisposable
{
    private const string SERVER = """
        $ErrorActionPreference = 'Stop'
        $scenario = $args[0]
        $summary = $scenario -like 'summary-*'
        $log = $args[1]
        $secretName = $args[2]
        $signedIn = $scenario -notin @('login-success', 'login-cancel', 'login-failure', 'logged-out')
        $accountReads = 0
        function Write-Message($message) {
            [Console]::WriteLine(($message | ConvertTo-Json -Compress -Depth 30))
        }
        function Log($message) {
            [IO.File]::AppendAllText($log, ($message | ConvertTo-Json -Compress -Depth 30) + [Environment]::NewLine)
        }
        function Reply($id, $result) {
            Write-Message @{id=$id; result=$result}
        }
        function Notify($method, $params) {
            Write-Message @{method=$method; params=$params}
        }
        Log @{
            method='fixture/environment'
            originator=$env:CODEX_INTERNAL_ORIGINATOR_OVERRIDE
            inheritsDesktop=(@($env:CODEX_WINDOWS_REGISTERED_CORE,$env:CODEX_APP_RUNTIME_CLI_PATH,$env:CODEX_APP_TOOLS_PIPE_PATH,
                $env:CODEX_MCP_PARENT_BINDING,$env:CODEX_MCP_PARENT_PID) -join '' -ne '')
            credentialPresent=(-not [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable($secretName)))
            temp=$env:TEMP
            tmp=$env:TMP
            tmpdir=$env:TMPDIR
            excludeSystemTemp=($args -contains 'sandbox_workspace_write.exclude_slash_tmp=true')
        }
        $resumeCount = 0
        while ($null -ne ($line = [Console]::ReadLine())) {
            $message = $line | ConvertFrom-Json -AsHashtable
            $method = $message.method
            Log $message
            if (-not $message.ContainsKey('id')) { continue }
            $id = $message.id
            switch ($method) {
                'initialize' {
                    Reply $id @{userAgent='codex-test'; codexHome=(Get-Location).Path; platformFamily='unix'; platformOs='linux'}
                }
                'account/read' {
                    $accountReads++
                    $email = if ($scenario -eq 'account-change' -and $accountReads -gt 1) {'changed@example.invalid'} else {'fixture@example.invalid'}
                    $account = if ($scenario -eq 'api-key') {@{type='apiKey'}} elseif ($signedIn) {@{type='chatgpt'; email=$email; planType='plus'}} else {$null}
                    Reply $id @{account=$account; requiresOpenaiAuth=$true}
                }
                'config/read' {
                    $provider = if ($scenario -eq 'custom-provider') {'custom'} else {'openai'}
                    Reply $id @{config=@{model_provider=$provider}; origins=@{}; layers=@()}
                }
                'model/list' {
                    $model = @{id='model-a'; model='model-a'; displayName='Actual model A'; description='Fixture';
                        hidden=$false; isDefault=$true; defaultReasoningEffort='low';
                        supportedReasoningEfforts=@(@{reasoningEffort='low';description='Low'},@{reasoningEffort='high';description='High'});
                        inputModalities=@('text'); supportsPersonality=$false}
                    if ($scenario -eq 'safe') { $model.inputModalities=@('text','image') }
                    if ($message.params.cursor -eq 'next') {
                        Reply $id @{data=@(@{id='model-b';model='model-b';displayName='Actual model B';description='Fixture';hidden=$false;
                            isDefault=$false;defaultReasoningEffort='medium';supportedReasoningEfforts=@(@{reasoningEffort='medium';description='Medium'});
                            inputModalities=@('text');supportsPersonality=$false});nextCursor=$null}
                    } else {
                        $hidden = $model.Clone(); $hidden.id='hidden'; $hidden.model='hidden'; $hidden.hidden=$true
                        Reply $id @{data=@($model,$hidden); nextCursor='next'}
                    }
                }
                'account/rateLimits/read' {
                    $bucket=@{limitId='codex';limitName='Codex';primary=@{usedPercent=25;windowDurationMins=300;resetsAt=1797778800};
                        secondary=@{usedPercent=40;windowDurationMins=10080;resetsAt=1798383600};
                        credits=@{hasCredits=$true;unlimited=$false;balance='100'};
                        individualLimit=$null;spendControlReached=$false;rateLimitReachedType=$null}
                    if ($scenario -eq 'paid-exhausted') {
                        $bucket.primary=@{usedPercent=100;windowDurationMins=300;resetsAt=1797778800}
                        $bucket.rateLimitReachedType='rate_limit_reached'
                    }
                    if ($summary -or $scenario -in @('safe','account-change','contradictory-cap','contradictory-map','usage-limit','billing-change','account-auth-downgrade')) {
                        $bucket.individualLimit=@{unit='credit';limit='0';used='0';remainingPercent=0;resetsAt=1798383600}
                        $bucket.spendControlReached=$true
                        if ($scenario -ne 'contradictory-cap') { $bucket.credits=@{hasCredits=$false;unlimited=$false;balance='0'} }
                    }
                    $other=@{limitId='other';limitName='Additional bucket';primary=@{usedPercent=3;windowDurationMins=60;resetsAt=1797778800}}
                    $mapped=$bucket.Clone()
                    if ($scenario -eq 'contradictory-map') { $mapped.credits=@{hasCredits=$true;unlimited=$false;balance='100'} }
                    $ordinaryAllowed = if ($scenario -eq 'paid-exhausted') { $false } elseif ($scenario -in @('contradictory-cap','contradictory-map')) { $null } else { $true }
                    Reply $id @{accountId='fixture-account';ordinaryUsageAllowed=$ordinaryAllowed;rateLimits=$bucket;rateLimitsByLimitId=@{codex=$mapped;other=$other}}
                }
                'account/login/start' {
                    Reply $id @{type='chatgpt';loginId='fixture-login';authUrl='https://auth.openai.com/devagents-test'}
                    if ($scenario -ne 'login-cancel') {
                        Notify 'account/login/completed' @{loginId='different-login';success=$true;error=$null}
                        if ($scenario -eq 'login-success') {
                            $signedIn=$true
                            Notify 'account/login/completed' @{loginId='fixture-login';success=$true;error=$null}
                        } else {
                            Notify 'account/login/completed' @{loginId='fixture-login';success=$false;error='fixture failure'}
                        }
                    }
                }
                'account/login/cancel' { Reply $id @{status='canceled'} }
                { $_ -in @('thread/start', 'thread/resume') } {
                    if ($method -eq 'thread/resume' -and $scenario -like 'writer-*') {
                        $resumeCount++
                        if ($scenario -eq 'writer-busy' -or $resumeCount -eq 1) {
                            $thread = $message.params.threadId
                            Write-Message @{id=$id;error=@{code=-32600;message="thread $thread already has an active writer"}}
                            continue
                        }
                    }
                    if ($method -eq 'thread/resume' -and $message.params.threadId -like 'resume-error-*') {
                        $thread = $message.params.threadId
                        $code = if ($thread -eq 'resume-error-code') { -32000 } else { -32600 }
                        if ($thread -eq 'resume-error-mismatch') { $thread = 'other' }
                        Write-Message @{id=$id;error=@{code=$code;message="session $thread is archived. Run codex unarchive."}}
                        continue
                    }
                    $resumed = $method -eq 'thread/resume'
                    $idForTurn = 'thread-fixture'
                    if ($scenario -eq 'replace-disconnected' -and !(Test-Path "$log.started")) {
                        [IO.File]::WriteAllText("$log.started", 'started')
                        $idForTurn = 'resume-error-archived'
                    }
                    Reply $id @{thread=@{id=$idForTurn;preview='';ephemeral=$false;modelProvider='openai';createdAt=1797770000;
                        updatedAt=1797770000;cwd=$message.params.cwd;cliVersion='0.160.0';source='cli';status=@{type='idle'};turns=@()};
                        model='model-a';modelProvider='openai';cwd=$message.params.cwd;approvalPolicy='never';sandbox=@{type='readOnly'};
                        reasoningEffort='high'}
                }
                'thread/name/set' { Reply $id @{} }
                'thread/archive' { Reply $id @{} }
                'thread/turns/list' {
                    if ($scenario -eq 'summary-account-downgrade') {
                        Notify 'account/updated' @{authMode='apiKey';planType=$null}
                        continue
                    }
                    if ($scenario -eq 'summary-read-unavailable') {
                        Write-Message @{id=$id;error=@{code=-32601;message='Turn history unavailable'}}
                        continue
                    }
                    $turnId = if ($scenario -eq 'summary-other-turn') {'previous-turn'} else {'turn-fixture'}
                    $pending = $tool.Clone()
                    $pending.id = 'mcp-pending'
                    $pending.status = 'inProgress'
                    $pending.result = $null
                    Reply $id @{data=@(@{id=$turnId;status='completed';items=@($pending,$tool,$agent);itemsView='full';error=$null})}
                }
                'turn/start' {
                    $turn=@{id='turn-fixture';items=@();status='inProgress';error=$null}
                    Reply $id @{turn=$turn}
                    if (($scenario -eq 'replace-disconnected' -and $idForTurn -eq 'resume-error-archived') -or
                        ($scenario -eq 'reconnect-quota' -and !$resumed)) {
                        $failure = @{message='stream disconnected'}
                        Notify 'turn/completed' @{threadId=$idForTurn;turn=@{id='turn-fixture';status='failed';items=@();error=$failure}}
                        continue
                    }
                    if ($scenario -in @('usage-limit', 'reconnect-quota')) {
                        $errorData=@{message='Fixture exhausted';codexErrorInfo='usageLimitExceeded'}
                        Notify 'error' @{threadId='thread-fixture';turnId='turn-fixture';error=$errorData;willRetry=$false}
                        Notify 'turn/completed' @{threadId='thread-fixture';turn=@{id='turn-fixture';status='failed';items=@();error=$errorData}}
                        continue
                    }
                    if ($scenario -eq 'billing-change') {
                        Notify 'account/rateLimits/updated' @{rateLimits=@{limitId='codex';credits=@{hasCredits=$true;unlimited=$false;balance='100'}}}
                        continue
                    }
                    if ($scenario -eq 'billing-change-healthy') {
                        Notify 'account/rateLimits/updated' @{rateLimits=@{limitId='codex';primary=@{usedPercent=30;windowDurationMins=300;resetsAt=1797778800};credits=@{hasCredits=$true;unlimited=$false;balance='100'}}}
                    }
                    if ($scenario -eq 'account-auth-downgrade') {
                        Notify 'account/updated' @{authMode='apiKey';planType=$null}
                        continue
                    }
                    if ($scenario -eq 'summary-and-routing-ready') {
                        Notify 'account/updated' @{authMode='chatgpt';planType='plus';reason='workspaceRoutingReady'}
                    }
                    Notify 'item/agentMessage/delta' @{threadId='thread-fixture';turnId='turn-fixture';itemId='agent-1';delta='Fixture response'}
                    $tool=@{id='mcp-1';type='mcpToolCall';server='fixture';tool='workspace';status='completed';arguments=@{};
                        result=@{content=@()};error=$null;durationMs=1}
                    $agent=@{id='agent-1';type='agentMessage';text='Fixture response'}
                    if ($scenario -notin @('summary-missing-item','summary-other-turn','summary-read-unavailable')) {
                        Notify 'item/completed' @{threadId='thread-fixture';turnId='turn-fixture';item=$tool}
                    }
                    Notify 'item/completed' @{threadId='thread-fixture';turnId='turn-fixture';item=$agent}
                    if ($summary) {
                        Notify 'turn/completed' @{threadId='thread-fixture';turn=@{id='turn-fixture';status='completed';items=@($agent);itemsView='summary';error=$null}}
                    } else {
                        Notify 'turn/completed' @{threadId='thread-fixture';turn=@{id='turn-fixture';status='completed';items=@($tool,$agent);error=$null}}
                    }
                }
                default { Reply $id @{} }
            }
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"devagents protocol {Guid.NewGuid():N}");

    public CodexProtocolFixture(string scenario)
    {
        Directory.CreateDirectory(_root);
        Workspace = _root;
        Script = Path.Combine(_root, "server.ps1");
        Log = Path.Combine(_root, "requests.jsonl");
        File.WriteAllText(Script, SERVER);
        File.WriteAllText(Path.Combine(_root, "DevAgents.slnx"), "<Solution />");
        SecretName = $"DEVAGENTS_TEST_SECRET_{Guid.NewGuid():N}";
        string[] arguments = ["-NoProfile", "-NonInteractive", "-File", Script, scenario, Log, SecretName,];
        Runtime = new(new CodexRuntimeOptions("pwsh") { PrefixArguments = arguments, }, TimeProvider.System);
    }

    public CodexAgentRuntime Runtime { get; }

    public string SecretName { get; }

    public string Workspace { get; }

    private string Script { get; }

    private string Log { get; }

    public JsonElement[] ReadRequests()
    {
        return File.ReadAllLines(Log).Select(line =>
        {
            using var json = JsonDocument.Parse(line);
            return json.RootElement.Clone();
        }).ToArray();
    }

    public void Dispose()
    {
        Directory.Delete(_root, true);
    }
}