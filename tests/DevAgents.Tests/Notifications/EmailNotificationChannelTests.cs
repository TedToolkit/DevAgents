// -----------------------------------------------------------------------
// <copyright file="EmailNotificationChannelTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Text;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;
using DevAgents.Infrastructure.Notifications;

using MailKit.Security;

using MimeKit;

namespace DevAgents.Tests;

internal sealed class EmailNotificationChannelTests
{
    [Test]
    public async Task SmtpChannelBuildsThreadingHeadersAndMapsAuthFailureAsync()
    {
        var smtp = new FakeSmtpTransportClient();
        using var channel = new EmailNotificationChannel(smtp);
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var item = new NotificationDispatchItem(
            Guid.NewGuid(),
            NotificationDispatchKind.InstantAlert,
            "[DevAgents] Test",
            "Plain",
            "<p>Html</p>",
            new NotificationThreadHeaders("<msg-1@devagents.local>", "<task-1@devagents.local>", ["<task-1@devagents.local>",]),
            now);
        var settings = new NotificationSettings(
            Enabled: true,
            Email: new EmailNotificationSettings(
                Enabled: true,
                Preset: EmailProviderPreset.QQMail,
                SmtpHost: "smtp.qq.com",
                SmtpPort: 465,
                SecurityMode: EmailSmtpSecurityMode.SslOnConnect,
                Username: "me@qq.com",
                FromAddress: "me@qq.com",
                SendToSelf: true));

        var ok = await channel.SendAsync(item, settings, "auth-code", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(ok.Succeeded).IsTrue();
        await Assert.That(smtp.LastMessage).IsNotNull();
        await Assert.That(smtp.LastMessage!.InReplyTo).IsEqualTo("task-1@devagents.local");

        smtp.ThrowAuthException = true;
        var failed = await channel.SendAsync(item, settings, "bad-password", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failed.Succeeded).IsFalse();
        await Assert.That(failed.IsTransientFailure).IsFalse();
        await Assert.That(failed.Message).Contains("App Password");
    }

    [Test]
    public async Task ResendChannelSendsJsonPayloadAndMapsRateLimitAsTransientAsync()
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler);
        using var channel = new EmailNotificationChannel(new FakeSmtpTransportClient(), http);
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var item = NotificationEmailTemplateRenderer.RenderTestEmail(now);
        var settings = new NotificationSettings(
            Enabled: true,
            Email: new EmailNotificationSettings(
                Enabled: true,
                Preset: EmailProviderPreset.ResendApi,
                FromAddress: "noreply@example.com",
                SendToSelf: false,
                ToAddress: "me@example.com"));

        var ok = await channel.SendAsync(item, settings, "re_123", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(ok.Succeeded).IsTrue();
        await Assert.That(handler.LastAuthScheme).IsEqualTo("Bearer");
        await Assert.That(handler.LastBody).Contains("me@example.com");

        handler.NextStatus = HttpStatusCode.TooManyRequests;
        var rateLimited = await channel.SendAsync(item, settings, "re_123", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(rateLimited.Succeeded).IsFalse();
        await Assert.That(rateLimited.IsTransientFailure).IsTrue();
    }

    private sealed class FakeSmtpTransportClient : ISmtpTransportClient
    {
        public bool ThrowAuthException { get; set; }

        public MimeMessage? LastMessage { get; private set; }

        public Task SendAsync(
            string host,
            int port,
            EmailSmtpSecurityMode securityMode,
            string? username,
            string? password,
            MimeMessage message,
            CancellationToken cancellationToken)
        {
            if (ThrowAuthException)
            {
                throw new AuthenticationException("535 Error: authentication failed");
            }

            LastMessage = message;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        public HttpStatusCode NextStatus { get; set; } = HttpStatusCode.OK;

        public string? LastAuthScheme { get; private set; }

        public string LastBody { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAuthScheme = request.Headers.Authorization?.Scheme;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }

            return new HttpResponseMessage(NextStatus) { Content = new StringContent("{}", Encoding.UTF8, "application/json"), };
        }
    }
}