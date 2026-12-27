// -----------------------------------------------------------------------
// <copyright file="GitHubDeviceAuthTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Sockets;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class GitHubDeviceAuthTests
{
    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task DeviceFlowRequestsCodeHandlesPendingAndSlowDownAndReturnsTokenAsync()
    {
        var (address, listener) = StartListener();
        using var listenerLifetime = listener;
        var time = new RecordingTimeProvider(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero));
        using var client = new GitHubDeviceAuthClient(
            new GitHubDeviceAuthOptions("test-client-id") { OAuthBaseUri = address, }, time);

        var challenges = new List<GitHubDeviceSignInChallenge>();
        var progress = new ImmediateProgress<GitHubDeviceSignInChallenge>(challenges.Add);
        var operation = client.SignInAsync(progress, CancellationToken.None);

        var codeContext = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(codeContext.Request.HttpMethod).IsEqualTo("POST");
        await Assert.That(codeContext.Request.Url!.AbsolutePath).IsEqualTo("/login/device/code");
        var codeBody = await ReadBodyAsync(codeContext.Request).ConfigureAwait(false);
        await Assert.That(codeBody).Contains("client_id=test-client-id");
        await Assert.That(codeBody).Contains("scope=repo+read%3Aorg+offline_access");
        await RespondAsync(codeContext,
            $$"""{"device_code":"secret-device-code","user_code":"WXYZ-1234","verification_uri":"{{address}}login/device","expires_in":900,"interval":5}""")
            .ConfigureAwait(false);

        var poll1 = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await Assert.That(poll1.Request.Url!.AbsolutePath).IsEqualTo("/login/oauth/access_token");
        var poll1Body = await ReadBodyAsync(poll1.Request).ConfigureAwait(false);
        await Assert.That(poll1Body).Contains("device_code=secret-device-code");
        await Assert.That(poll1Body).Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code");
        await RespondAsync(poll1, """{"error":"authorization_pending"}""").ConfigureAwait(false);

        var poll2 = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(poll2, """{"error":"slow_down","interval":10}""").ConfigureAwait(false);

        var poll3 = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(poll3,
            """
            {"access_token":"gho_test_token","token_type":"bearer","scope":"repo read:org",
             "refresh_token":"refresh-one","expires_in":28800,"refresh_token_expires_in":15768000}
            """)
            .ConfigureAwait(false);

        var token = await operation.ConfigureAwait(false);
        await Assert.That(token.Token).IsEqualTo("gho_test_token");
        await Assert.That(token.RefreshToken).IsEqualTo("refresh-one");
        await Assert.That(token.ExpiresAt).IsNotNull();
        await Assert.That(challenges.Count).IsEqualTo(1);
        await Assert.That(challenges[0].UserCode).IsEqualTo("WXYZ-1234");
        await Assert.That(challenges[0].VerificationUri).IsEqualTo(new Uri(address, "login/device"));
        await Assert.That(challenges[0].ExpiresAt).IsEqualTo(new DateTimeOffset(2026, 12, 21, 8, 15, 0, TimeSpan.Zero));
        await Assert.That(time.RecordedDelays.Count).IsEqualTo(3);
        await Assert.That(time.RecordedDelays[0]).IsEqualTo(TimeSpan.FromSeconds(5));
        await Assert.That(time.RecordedDelays[1]).IsEqualTo(TimeSpan.FromSeconds(5));
        await Assert.That(time.RecordedDelays[2]).IsEqualTo(TimeSpan.FromSeconds(10));
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task RefreshesAndRotatesDeviceAuthorizationWithoutUserInteractionAsync()
    {
        var (address, listener) = StartListener();
        using var listenerLifetime = listener;
        using var client = new GitHubDeviceAuthClient(new GitHubDeviceAuthOptions("test-client-id") { OAuthBaseUri = address, },
            TimeProvider.System);

        var operation = client.RefreshAsync("refresh-one", CancellationToken.None);
        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        var body = await ReadBodyAsync(context.Request).ConfigureAwait(false);
        await Assert.That(body).Contains("grant_type=refresh_token");
        await Assert.That(body).Contains("refresh_token=refresh-one");
        await RespondAsync(context,
            """{"access_token":"access-two","token_type":"bearer","refresh_token":"refresh-two","expires_in":28800}""")
            .ConfigureAwait(false);
        var credential = await operation.ConfigureAwait(false);
        await Assert.That(credential?.Token).IsEqualTo("access-two");
        await Assert.That(credential?.RefreshToken).IsEqualTo("refresh-two");

        var denied = client.RefreshAsync("refresh-two", CancellationToken.None);
        context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(context, """{"error":"bad_refresh_token"}""").ConfigureAwait(false);
        await Assert.That(await denied.ConfigureAwait(false)).IsNull();
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    public async Task DeviceFlowRejectsUnconfiguredClientIdAndUntrustedVerificationUriAsync()
    {
        using var unconfigured = new GitHubDeviceAuthClient(new GitHubDeviceAuthOptions(""), TimeProvider.System);
        await Assert.That(unconfigured.IsConfigured).IsFalse();
        var reported = false;
        await Assert.That(() => unconfigured.SignInAsync(new ImmediateProgress<GitHubDeviceSignInChallenge>(_ => reported = true),
                CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(reported).IsFalse();

        var (address, listener) = StartListener();
        using var listenerLifetime = listener;
        using var client = new GitHubDeviceAuthClient(
            new GitHubDeviceAuthOptions("test-client-id") { OAuthBaseUri = address, }, TimeProvider.System);
        var operation = client.SignInAsync(
            new ImmediateProgress<GitHubDeviceSignInChallenge>(_ => reported = true), CancellationToken.None);
        var context = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(context, """
            {"device_code":"secret-device-code","user_code":"WXYZ-1234",
             "verification_uri":"https://evil.example/login","expires_in":900,"interval":5}
            """).ConfigureAwait(false);

        await Assert.That(() => operation).Throws<InvalidOperationException>();
        await Assert.That(reported).IsFalse();
    }

    [Test]
    [NotInParallel("LoopbackHttp")]
    [Arguments("access_denied", "canceled or denied")]
    [Arguments("expired_token", "expired")]
    [Arguments("device_flow_disabled", "not enabled")]
    public async Task DeviceFlowMapsDeniedExpiredAndDisabledErrorsWithoutLeakingDeviceCodeAsync(string error, string expectedMessage)
    {
        var (address, listener) = StartListener();
        using var listenerLifetime = listener;
        var time = new RecordingTimeProvider(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero));
        using var client = new GitHubDeviceAuthClient(
            new GitHubDeviceAuthOptions("test-client-id") { OAuthBaseUri = address, }, time);

        var operation = client.SignInAsync(new ImmediateProgress<GitHubDeviceSignInChallenge>(_ => { }), CancellationToken.None);
        var codeContext = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(codeContext,
            $$"""{"device_code":"secret-device-code","user_code":"WXYZ-1234","verification_uri":"{{address}}login/device","expires_in":900,"interval":5}""")
            .ConfigureAwait(false);

        var pollContext = await listener.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        await RespondAsync(pollContext, $$"""{"error":"{{error}}"}""").ConfigureAwait(false);

        try
        {
            await operation.ConfigureAwait(false);
            throw new InvalidOperationException("Expected device sign-in failure.");
        }
        catch (InvalidOperationException exception)
        {
            await Assert.That(exception.Message).Contains(expectedMessage);
            await Assert.That(exception.Message.Contains("secret-device-code", StringComparison.Ordinal)).IsFalse();
        }
    }

    private static (Uri Address, HttpListener Listener) StartListener()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        var address = new Uri($"http://127.0.0.1:{port}/");
        var listener = new HttpListener();
        listener.Prefixes.Add(address.AbsoluteUri);
        listener.Start();
        return (address, listener);
    }

    private static async Task<string> ReadBodyAsync(HttpListenerRequest request)
    {
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private static async Task RespondAsync(HttpListenerContext context, string json)
    {
        using var response = context.Response;
        var bytes = Encoding.UTF8.GetBytes(json);
        response.ContentType = "application/json";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
    }

    private sealed class ImmediateProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value)
        {
            handler(value);
        }
    }

    private sealed class RecordingTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _utcNow = start;

        public List<TimeSpan> RecordedDelays { get; } = [];

        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan)
            {
                RecordedDelays.Add(dueTime);
                if (dueTime > TimeSpan.Zero)
                {
                    _utcNow = _utcNow.Add(dueTime);
                }

                _ = Task.Run(() => callback(state));
            }

            return new NoOpTimer();
        }

        private sealed class NoOpTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                return true;
            }

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }
}