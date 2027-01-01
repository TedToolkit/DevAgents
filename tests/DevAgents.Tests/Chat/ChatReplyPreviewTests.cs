// -----------------------------------------------------------------------
// <copyright file="ChatReplyPreviewTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class ChatReplyPreviewTests
{
    [Test]
    [Arguments("{\"reply\":\"中文", "中文")]
    [Arguments("{\"reply\":\"a\\nb\\\"c", "a\nb\"c")]
    [Arguments("{\"reply\":\"hello\",\"questions\":[", "hello")]
    public async Task ExtractsOnlyTheTopLevelReplyAsync(string fragment, string expected)
    {
        await Assert.That(ChatReplyPreview.ReadReply(fragment)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("{\"reply\":\"a\\")]
    [Arguments("{\"reply\":\"a\\uD83D")]
    [Arguments("{\"tool\":{\"reply\":\"private\"}}")]
    [Arguments("{\"questions\": [{\"body\": \"text\"}]")]
    [Arguments("plain output")]
    public async Task WithholdsUnsafeOrIncompleteInputAsync(string fragment)
    {
        await Assert.That(ChatReplyPreview.ReadReply(fragment)).IsNull();
    }

    [Test]
    public async Task ChecksCredentialAcrossSplitEventsAsync()
    {
        using var workspace = new WorkspaceFixture();
        var project = await workspace.RegisterAsync().ConfigureAwait(false);
        var context = new ChatContext(workspace.Service.State.Projects[0].Registration.ProjectStateId, project);
        var safe = await workspace.Service.ReadSafePreviewAsync(context, "hello test-to", CancellationToken.None).ConfigureAwait(false);
        await Assert.That(safe).IsEqualTo("hello ");
        await Assert.That(() => workspace.Service.ReadSafePreviewAsync(context, "hello test-token", CancellationToken.None))
            .Throws<InvalidDataException>();
        await Assert.That(() => workspace.Service.ReadSafePreviewAsync(null, "hello test-token", CancellationToken.None))
            .Throws<InvalidDataException>();
    }

    [Test]
    public async Task CoalescesRuntimeEventsAndValidatesBeforeReportingAsync()
    {
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Progress<string>(value => received.TrySetResult(value));
        var preview = new ChatReplyPreview(sink, text => Task.FromResult(text + "!"));
        await using var lifetime = preview.ConfigureAwait(false);
        preview.Report(new AgentRunEvent("{\"reply\":\"你"));
        preview.Report(new AgentRunEvent("好"));
        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(result).IsEqualTo("你好!");
    }
}