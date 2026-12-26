// -----------------------------------------------------------------------
// <copyright file="AgentActivityStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Activity;

namespace DevAgents.Tests;

internal sealed class AgentActivityStoreTests
{
    [Test]
    public async Task ActivityMessagesRoundTripAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-activity-store-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "activity.json");
        try
        {
            var store = new AgentActivityStore(new AgentActivityStoreOptions(path));
            await Assert.That(store.Read()).IsEmpty();

            var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
            var target = new AgentActivityTarget("C:/repo", Guid.NewGuid(), project, "TedToolkit/Geometry",
                ProjectObjectKind.Task, 5, OpenChat: true);
            var messages = new[]
            {
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    new DateTimeOffset(2026, 12, 25, 10, 0, 0, TimeSpan.Zero),
                    AgentActivityRole.Planner,
                    AgentActivityEventKind.TasksPrepared,
                    AgentActivityAttention.Informational,
                    target,
                    Count: 2),
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    new DateTimeOffset(2026, 12, 25, 10, 5, 0, TimeSpan.Zero),
                    AgentActivityRole.Architect,
                    AgentActivityEventKind.ProposalPendingApproval,
                    AgentActivityAttention.ActionRequired,
                    target with { ProposalId = Guid.NewGuid(), ProposalRevision = 1, },
                    ReplacementKey: "proposal:test",
                    SubjectTitle: "Publish issue"),
            };

            store.Write(messages);
            var reloaded = new AgentActivityStore(new AgentActivityStoreOptions(path)).Read();
            await Assert.That(reloaded.Count).IsEqualTo(2);
            await Assert.That(reloaded[0]).IsEqualTo(messages[0]);
            await Assert.That(reloaded[1]).IsEqualTo(messages[1]);
            await Assert.That(Directory.GetFiles(root).Length).IsEqualTo(1);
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
    [Arguments("{")]
    [Arguments("{}")]
    [Arguments("{\"schemaVersion\":99,\"messages\":[]}")]
    [Arguments("{\"schemaVersion\":1,\"messages\":\"bad\"}")]
    public async Task InvalidActivityLogIsRejectedAsync(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, content).ConfigureAwait(false);
            var store = new AgentActivityStore(new AgentActivityStoreOptions(path));
            await Assert.That(() => store.Read()).Throws<JsonException>();
        }
        finally
        {
            File.Delete(path);
        }
    }
}