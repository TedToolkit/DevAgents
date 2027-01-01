// -----------------------------------------------------------------------
// <copyright file="CodexProtocolTests.cs" company="TedToolkit">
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

/// <summary>Exercises isolated PowerShell protocol subprocesses on constrained CI runners.</summary>
[NotInParallel]
internal sealed class CodexProtocolTests
{
    [Test]
    [Arguments("safe", true)]
    [Arguments("summary-and-routing-ready", false)]
    public async Task NamesAndArchivesEvenWhenTurnValidationFailsAsync(string scenario, bool canStart)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Private prompt", new RuntimePreference(),
            state.AccountKey!, true, ArchiveSessionAfterCompletion: true, Images: [new ChatImage("image/png", new byte[] { 1, }),]);
        await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        var requests = fixture.ReadRequests();
        var methods = requests.Select(item => item.GetProperty("method").GetString()).ToList();
        await Assert.That(methods.Contains("turn/start")).IsEqualTo(canStart);
        await Assert.That(methods.Count(method => method == "thread/archive")).IsEqualTo(1);
        var name = requests.Single(item => item.GetProperty("method").GetString() == "thread/name/set").GetProperty("params");
        await Assert.That(name.GetProperty("name").GetString()).IsEqualTo("[DevAgents] Analysis");
        await Assert.That(name.GetProperty("threadId").GetString()).IsEqualTo("thread-fixture");
        await Assert.That(methods.IndexOf("thread/name/set")).IsLessThan(methods.IndexOf("thread/archive"));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task QuotaFallbackReleasesOnlyNewChatThreadsAsync(bool persisted)
    {
        using var fixture = new CodexProtocolFixture("reconnect-quota");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Ask", new RuntimePreference(), state.AccountKey!, true,
            ResumeSessionId: persisted ? "thread-fixture" : null, ArchiveSessionAfterCompletion: false);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.UsageLimited);
        var requests = fixture.ReadRequests();
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "thread/resume")).IsEqualTo(1);
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "thread/archive"))
            .IsEqualTo(persisted ? 0 : 1);
    }

    [Test]
    public async Task ReplacingDisconnectedThreadSettlesBothSessionsAsync()
    {
        using var fixture = new CodexProtocolFixture("replace-disconnected");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Implement", new RuntimePreference(),
            state.AccountKey!, false, AllowedEffects: AgentEffect.WriteWorktreeCode);
        var result = await fixture.Runtime.RunWritableAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        var requests = fixture.ReadRequests();
        var archived = requests.Where(item => item.GetProperty("method").GetString() == "thread/archive")
            .Select(item => item.GetProperty("params").GetProperty("threadId").GetString() ?? "").ToArray();
        await Assert.That(archived).IsEquivalentTo(["thread-fixture", "resume-error-archived",]);
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "thread/name/set")).IsEqualTo(2);
    }

    [Test]
    public async Task ArchivedTaskThreadStartsFreshInTheSameWorktreeAsync()
    {
        using var fixture = new CodexProtocolFixture("safe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Implement the tested change", new RuntimePreference(),
            state.AccountKey!, false, AllowedEffects: AgentEffect.WriteWorktreeCode, ResumeSessionId: "resume-error-archived");
        var result = await fixture.Runtime.RunWritableAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        var requests = fixture.ReadRequests();
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "thread/resume")).IsEqualTo(1);
        var start = requests.Single(item => item.GetProperty("method").GetString() == "thread/start").GetProperty("params");
        await Assert.That(start.GetProperty("cwd").GetString()).IsEqualTo(fixture.Workspace);
        await Assert.That(start.GetProperty("sandbox").GetString()).IsEqualTo("workspace-write");
        await Assert.That(start.GetProperty("approvalPolicy").GetString()).IsEqualTo("never");
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "turn/start")).IsEqualTo(1);
    }

    [Test]
    [Arguments("writer-released", 2, AgentRunStatus.Completed)]
    [Arguments("writer-busy", 4, AgentRunStatus.Failed)]
    public async Task BusyTaskWriterOnlyRetriesResumeAsync(string scenario, int attempts, AgentRunStatus expected)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Refactor", new RuntimePreference(), state.AccountKey!, false,
            AllowedEffects: AgentEffect.WriteWorktreeCode, ResumeSessionId: "thread-fixture", ArchiveSessionAfterCompletion: false);
        var result = await fixture.Runtime.RunWritableAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(expected);
        var requests = fixture.ReadRequests();
        var resumes = requests.Where(item => item.GetProperty("method").GetString() == "thread/resume").ToArray();
        await Assert.That(resumes.Length).IsEqualTo(attempts);
        await Assert.That(resumes.All(item => item.GetProperty("params").GetProperty("threadId").GetString() == "thread-fixture"))
            .IsTrue();
        await Assert.That(requests.Any(item => item.GetProperty("method").GetString() is "thread/start" or "thread/archive")).IsFalse();
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "turn/start"))
            .IsEqualTo(expected == AgentRunStatus.Completed ? 1 : 0);
        if (expected != AgentRunStatus.Failed)
        {
            return;
        }

        await Assert.That(result.Diagnostic).Contains("already has an active writer");
    }

    [Test]
    [Arguments("resume-error-archived", true, true)]
    [Arguments("resume-error-archived", false, false)]
    [Arguments("resume-error-mismatch", false, true)]
    [Arguments("resume-error-code", false, true)]
    public async Task OtherResumeFailuresDoNotStartAnotherThreadAsync(string thread, bool interactive, bool writable)
    {
        using var fixture = new CodexProtocolFixture("safe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Continue", new RuntimePreference(), state.AccountKey!, interactive,
            AllowedEffects: writable ? AgentEffect.WriteWorktreeCode : AgentEffect.ReadRepositoryRevision, ResumeSessionId: thread);
        await Assert.That(() => writable
            ? fixture.Runtime.RunWritableAsync(request, null, timeout.Token)
            : fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token)).ThrowsException();
        var requests = fixture.ReadRequests();
        await Assert.That(requests.Count(item => item.GetProperty("method").GetString() == "thread/resume")).IsEqualTo(1);
        await Assert.That(requests.Any(item => item.GetProperty("method").GetString() is "thread/start" or "turn/start")).IsFalse();
    }

    [Test]
    [Arguments("safe", true)]
    [Arguments("summary-and-routing-ready", false)]
    public async Task ChatInputSendsOrderedImagesOnlyToAVisionModelAsync(string scenario, bool supportsImages)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var image = new ChatImage("image/png", new byte[] { 1, 2, 3, });
        var request = new AgentRunRequest(fixture.Workspace, "Explain this", new RuntimePreference(),
            state.AccountKey!, true, Images: [image, new ChatImage("image/jpeg", new byte[] { 4, 5, 6, }),]);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        var turns = fixture.ReadRequests().Where(item => item.GetProperty("method").GetString() == "turn/start").ToArray();
        if (!supportsImages)
        {
            await Assert.That(turns.Length).IsEqualTo(0);
            await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Failed);
            return;
        }

        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        var input = turns.Single().GetProperty("params").GetProperty("input");
        await Assert.That(input.GetArrayLength()).IsEqualTo(3);
        await Assert.That(input[0].GetProperty("text").GetString()).IsEqualTo("Explain this");
        await Assert.That(input[1].GetProperty("type").GetString()).IsEqualTo("image");
        await Assert.That(input[1].GetProperty("url").GetString()).IsEqualTo("data:image/png;base64,AQID");
        await Assert.That(input[2].GetProperty("url").GetString()).IsEqualTo("data:image/jpeg;base64,BAUG");
    }

    [Test]
    public async Task WindowsPackagedCodexDiscoveryUsesNativeExportsAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var executable = WindowsCodexInstallation.Find();
        await Assert.That(executable is null || File.Exists(executable)).IsTrue();
    }

    /// <summary>Discovers all visible models and quota buckets via real SDK requests while denying unsupported paid fallback.</summary>
    [Test]
    public async Task NativeCatalogAndUsageAreMappedAsync()
    {
        using var fixture = new CodexProtocolFixture("paid");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var result = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Connection).IsEqualTo(RuntimeConnection.Connected);
        await Assert.That(result.Models.Select(model => model.Id).SequenceEqual(["model-a", "model-b",])).IsTrue();
        await Assert.That(result.Models[0].ReasoningEfforts.SequenceEqual(["low", "high",])).IsTrue();
        await Assert.That(result.Usage.Windows.Count).IsEqualTo(3);
        await Assert.That(result.Usage.PaidFallbackExcluded).IsFalse();
        await Assert.That(result.Usage.OrdinaryUsageAllowed).IsTrue();
        await Assert.That(result.Usage.Credits).IsNotNull();
        await Assert.That(result.Usage.Credits!.HasAvailableCredits).IsTrue();
        await Assert.That(result.Usage.Credits!.RemainingBalance).IsEqualTo(100m);
        await Assert.That(result.Usage.Credits!.CanUseForOverage).IsTrue();
        await Assert.That(fixture.ReadRequests().Count(request => request.GetProperty("method").GetString() == "model/list")).IsEqualTo(2);
    }

    [Test]
    public async Task CodexCreditsMappingHandlesZeroBalanceUnlimitedAndSpendControlAsync()
    {
        using var zeroDoc = JsonDocument.Parse("""{"credits":{"hasCredits":false,"unlimited":false,"balance":"0"}}""");
        var zeroCredits = CodexUsageMapping.ReadCredits(zeroDoc.RootElement);
        await Assert.That(zeroCredits).IsNotNull();
        await Assert.That(zeroCredits!.HasAvailableCredits).IsFalse();
        await Assert.That(zeroCredits.CanUseForOverage).IsFalse();

        using var unlimitedDoc = JsonDocument.Parse("""{"credits":{"hasCredits":false,"unlimited":true,"balance":null}}""");
        var unlimitedCredits = CodexUsageMapping.ReadCredits(unlimitedDoc.RootElement);
        await Assert.That(unlimitedCredits).IsNotNull();
        await Assert.That(unlimitedCredits!.IsUnlimited).IsTrue();
        await Assert.That(unlimitedCredits.HasAvailableCredits).IsTrue();
        await Assert.That(unlimitedCredits.CanUseForOverage).IsTrue();

        using var spendBlockedDoc = JsonDocument.Parse(
            """{"spendControlReached":true,"credits":{"hasCredits":true,"unlimited":false,"balance":"50"}}""");
        var spendBlocked = CodexUsageMapping.ReadCredits(spendBlockedDoc.RootElement);
        await Assert.That(spendBlocked).IsNotNull();
        await Assert.That(spendBlocked!.HasAvailableCredits).IsTrue();
        await Assert.That(spendBlocked.OverageEnabled).IsFalse();
        await Assert.That(spendBlocked.CanUseForOverage).IsFalse();
    }

    /// <summary>Missing Codex installations are reported consistently before account discovery or browser sign-in.</summary>
    [Test]
    public async Task MissingExecutableIsReportedBeforeLoginAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"missing-codex-{Guid.NewGuid():N}", "codex");
        var runtime = new CodexAgentRuntime(new CodexRuntimeOptions(path), TimeProvider.System);
        var browser = new LoginBrowser();
        var state = await runtime.InspectAsync(Environment.CurrentDirectory, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Connection).IsEqualTo(RuntimeConnection.MissingRuntime);
        var login = await runtime.SignInAsync(browser, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(login.Connection).IsEqualTo(RuntimeConnection.MissingRuntime);
        await Assert.That(browser.Url).IsNull();
    }

    /// <summary>Only a completed matching native login attempt causes actual account and catalog refresh.</summary>
    [Test]
    [Arguments("login-success", RuntimeConnection.Connected)]
    [Arguments("login-failure", RuntimeConnection.Failed)]
    public async Task NativeSignInUsesCorrelatedCompletionAsync(string scenario, RuntimeConnection expected)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var browser = new LoginBrowser();
        var result = await fixture.Runtime.SignInAsync(browser, timeout.Token).ConfigureAwait(false);
        await Assert.That(browser.Url?.Host).IsEqualTo("auth.openai.com");
        await Assert.That(result.Connection).IsEqualTo(expected);
        await Assert.That(result.Models.Count).IsEqualTo(expected == RuntimeConnection.Connected ? 2 : 0);
    }

    /// <summary>Cancellation of a browser sign-in cancels the corresponding native login and does not claim a successful session.</summary>
    [Test]
    public async Task NativeSignInCancellationIsDeliveredAsync()
    {
        using var fixture = new CodexProtocolFixture("login-cancel");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var browser = new LoginBrowser(cancel.Cancel);
        await Assert.That(() => fixture.Runtime.SignInAsync(browser, cancel.Token)).Throws<OperationCanceledException>();
        var canceled = fixture.ReadRequests().Any(request => request.GetProperty("method").GetString() == "account/login/cancel");
        await Assert.That(canceled).IsTrue();
    }

    /// <summary>Non-subscription accounts and custom model providers cannot authorize a connection.</summary>
    [Test]
    [Arguments("api-key", RuntimeConnection.UnsupportedAuthentication)]
    [Arguments("custom-provider", RuntimeConnection.UnsupportedAuthentication)]
    [Arguments("logged-out", RuntimeConnection.SignInRequired)]
    public async Task UnsupportedAuthenticationIsRejectedAsync(string scenario, RuntimeConnection expected)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        var result = await fixture.Runtime.InspectAsync(fixture.Workspace, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Connection).IsEqualTo(expected);
    }

    /// <summary>Rejects an exhausted route without overage opt-in, unknown paid routes, or an account change before a model turn.</summary>
    [Test]
    [Arguments("paid-exhausted")]
    [Arguments("contradictory-cap")]
    [Arguments("contradictory-map")]
    [Arguments("account-change")]
    public async Task UnsafeRouteCannotDispatchAsync(string scenario)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), state.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Failed);
        await Assert.That(fixture.ReadRequests().Any(item => item.GetProperty("method").GetString() == "turn/start")).IsFalse();
    }

    /// <summary>Allows included-quota execution even when credits exist and allows exhausted quota when Credits overage is enabled.</summary>
    [Test]
    [Arguments("paid", false)]
    [Arguments("paid-exhausted", true)]
    public async Task PaidSubscriptionRunsWhenIncludedOrOptedInAsync(string scenario, bool allowCreditsOverage)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(
            fixture.Workspace,
            "Read",
            new RuntimePreference(AllowCreditsOverage: allowCreditsOverage),
            state.AccountKey!,
            true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(result.ToolCalls.Any(call => call.Server == "fixture" && call.Status == AgentRunStatus.Completed)).IsTrue();
    }

    /// <summary>Uses scoped native thread/turn requests, passes the selected profile and preserves completed MCP result evidence.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ControlledIncludedOnlyRunUsesProfileAndRecordsMcpTelemetryAsync(bool resume)
    {
        using var fixture = new CodexProtocolFixture("safe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var state = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(state.Usage.PaidFallbackExcluded).IsTrue();
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(RuntimeKind.Codex, "model-a", "high"),
            state.AccountKey!, true, CredentialVariable: fixture.SecretName, ResumeSessionId: resume ? "thread-fixture" : null,
            ArchiveSessionAfterCompletion: false);
        Environment.SetEnvironmentVariable(fixture.SecretName, "controlled-test-secret");
        try
        {
            var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
            await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
            await Assert.That(result.ModelId).IsEqualTo("model-a");
            await Assert.That(result.ReasoningEffort).IsEqualTo("high");
            await Assert.That(result.ToolCalls.Any(call => call.Server == "fixture" && call.Status == AgentRunStatus.Completed)).IsTrue();
            var requests = fixture.ReadRequests();
            var threadRequest = requests.Single(item => item.GetProperty("method").GetString() is "thread/start" or "thread/resume");
            await Assert.That(threadRequest.GetProperty("method").GetString()).IsEqualTo(resume ? "thread/resume" : "thread/start");
            var naming = requests.Single(item => item.GetProperty("method").GetString() == "thread/name/set");
            await Assert.That(naming.GetProperty("params").GetProperty("name").GetString()).IsEqualTo("[DevAgents] Analysis");
            await Assert.That(requests.Any(item => item.GetProperty("method").GetString() == "thread/archive")).IsFalse();
            var thread = threadRequest.GetProperty("params");
            await Assert.That(thread.GetProperty("sandbox").GetString()).IsEqualTo("read-only");
            await Assert.That(thread.GetRawText()).DoesNotContain("mcp_servers");
            await Assert.That(requests.Any(item => item.GetProperty("method").GetString() == "thread/turns/list")).IsFalse();
            var turn = requests.Single(item => item.GetProperty("method").GetString() == "turn/start").GetProperty("params");
            await Assert.That(turn.GetProperty("model").GetString()).IsEqualTo("model-a");
            await Assert.That(turn.GetProperty("effort").GetString()).IsEqualTo("high");
            await Assert.That(requests.Where(item => item.GetProperty("method").GetString() == "fixture/environment")
                .All(item => item.GetProperty("credentialPresent").ValueKind == JsonValueKind.False)).IsTrue();
        }
        finally
        {
            Environment.SetEnvironmentVariable(fixture.SecretName, null);
        }
    }

    /// <summary>Normalizes the documented native usage-limit error independently of the generic failed status.</summary>
    [Test]
    public async Task NativeUsageLimitIsNormalizedAsync()
    {
        using var fixture = new CodexProtocolFixture("usage-limit");
        var snapshot = await fixture.Runtime.InspectAsync(fixture.Workspace, null, CancellationToken.None).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), snapshot.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.UsageLimited);
        await Assert.That(fixture.ReadRequests().Count(item => item.GetProperty("method").GetString() == "thread/archive"))
            .IsEqualTo(1);
    }

    /// <summary>A native update invalidating the paid-credit guard interrupts the controlled execution, while healthy included-quota updates do not.</summary>
    [Test]
    public async Task PaidPolicyUpdateInterruptsExecutionAsync()
    {
        using var fixture = new CodexProtocolFixture("billing-change");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var snapshot = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), snapshot.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Interrupted);

        var archive = fixture.ReadRequests().Single(item => item.GetProperty("method").GetString() == "thread/archive");
        await Assert.That(archive.GetProperty("params").GetProperty("threadId").GetString()).IsEqualTo("thread-fixture");

        using var healthyFixture = new CodexProtocolFixture("billing-change-healthy");
        var healthySnapshot = await healthyFixture.Runtime.InspectAsync(
            healthyFixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var healthyRequest = new AgentRunRequest(
            healthyFixture.Workspace, "Read", new RuntimePreference(), healthySnapshot.AccountKey!, true);
        var healthyResult = await healthyFixture.Runtime.RunReadOnlyAsync(
            healthyRequest, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(healthyResult.Status).IsEqualTo(AgentRunStatus.Completed);
    }

    /// <summary>Preserves MCP tool call evidence from item/completed notifications and tolerates same-account routing updates.</summary>
    [Test]
    public async Task SummaryTurnViewAndRoutingReadyAccountUpdateStillCompleteAsync()
    {
        using var fixture = new CodexProtocolFixture("summary-and-routing-ready");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var snapshot = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), snapshot.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(result.ToolCalls.Single()).IsEqualTo(new AgentToolCall("fixture", "workspace", AgentRunStatus.Completed));
    }

    /// <summary>Recovers a tool call when the SDK delivers a summary before its item notification.</summary>
    [Test]
    [Arguments("summary-missing-item", 1)]
    [Arguments("summary-other-turn", 0)]
    [Arguments("summary-read-unavailable", 0)]
    public async Task SummaryTurnRecoversMissingToolCallOnlyForMatchingTurnAsync(string scenario, int expectedCalls)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var snapshot = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), snapshot.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(result.ToolCalls.Count).IsEqualTo(expectedCalls);
        var read = fixture.ReadRequests()
            .Single(item => item.GetProperty("method").GetString() == "thread/turns/list").GetProperty("params");
        await Assert.That(read.GetProperty("threadId").GetString()).IsEqualTo("thread-fixture");
        await Assert.That(read.GetProperty("itemsView").GetString()).IsEqualTo("full");
        await Assert.That(read.GetProperty("limit").GetInt32()).IsEqualTo(1);
    }

    /// <summary>Downgrading authentication mode mid-turn interrupts execution.</summary>
    [Test]
    [Arguments("account-auth-downgrade")]
    [Arguments("summary-account-downgrade")]
    public async Task AccountAuthDowngradeInterruptsExecutionAsync(string scenario)
    {
        using var fixture = new CodexProtocolFixture(scenario);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var snapshot = await fixture.Runtime.InspectAsync(fixture.Workspace, null, timeout.Token).ConfigureAwait(false);
        var request = new AgentRunRequest(fixture.Workspace, "Read", new RuntimePreference(), snapshot.AccountKey!, true);
        var result = await fixture.Runtime.RunReadOnlyAsync(request, null, timeout.Token).ConfigureAwait(false);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Interrupted);
        await Assert.That(fixture.ReadRequests().Count(item => item.GetProperty("method").GetString() == "turn/start")).IsEqualTo(1);
    }

    /// <summary>The caller credential is scrubbed on the actual native preflight subprocess as well as execution.</summary>
    [Test]
    [NotInParallel]
    public async Task CredentialIsAbsentFromNativeInspectionAsync()
    {
        using var fixture = new CodexProtocolFixture("paid");
        string[] keys = ["CODEX_INTERNAL_ORIGINATOR_OVERRIDE", "CODEX_WINDOWS_REGISTERED_CORE", "CODEX_APP_RUNTIME_CLI_PATH",
            "CODEX_APP_TOOLS_PIPE_PATH", "CODEX_MCP_PARENT_BINDING", "CODEX_MCP_PARENT_PID",];
        var inherited = keys.ToDictionary(key => key, Environment.GetEnvironmentVariable);
        Environment.SetEnvironmentVariable(fixture.SecretName, "controlled-test-secret");
        try
        {
            foreach (var key in keys)
            {
                Environment.SetEnvironmentVariable(key, "parent-session");
            }

            await fixture.Runtime.InspectAsync(fixture.Workspace, fixture.SecretName, CancellationToken.None).ConfigureAwait(false);
            var environment = fixture.ReadRequests().Single(item => item.GetProperty("method").GetString() == "fixture/environment");
            await Assert.That(environment.GetProperty("credentialPresent").GetBoolean()).IsFalse();
            await Assert.That(environment.GetProperty("originator").GetString()).IsEqualTo("devagents");
            await Assert.That(environment.GetProperty("inheritsDesktop").GetBoolean()).IsFalse();
            await Assert.That(environment.GetProperty("excludeSystemTemp").GetBoolean()).IsEqualTo(OperatingSystem.IsWindows());
            if (OperatingSystem.IsWindows())
            {
                var temp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "Temp");
                foreach (var key in new[] { "temp", "tmp", "tmpdir", })
                {
                    await Assert.That(environment.GetProperty(key).GetString()).IsEqualTo(temp);
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(fixture.SecretName, null);
            foreach (var (key, value) in inherited)
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    private sealed class LoginBrowser(Action? onReport = null) : IProgress<Uri>
    {
        public Uri? Url { get; private set; }

        public void Report(Uri value)
        {
            Url = value;
            onReport?.Invoke();
        }
    }
}