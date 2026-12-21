// -----------------------------------------------------------------------
// <copyright file="LegacyTaskStateTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Tasks;

namespace TedToolkit.DevAgents.Tests.TaskProjectStoreTests;

internal sealed class LegacyTaskStateTests
{
    [Test]
    public async Task LegacyPrerequisiteAndChatProofRetainCanonicalGuidsAsync()
    {
        var legacyTask = Guid.Parse("4801da83-f0df-49a2-9233-9bf4243441f7");
        var legacyPrerequisite = Guid.Parse("4801da83-f0df-49a2-9233-9bf4243441f8");
        var map = new Dictionary<int, Guid>() { [1] = legacyTask, [2] = legacyPrerequisite, };
        var definition = new TaskDefinition(2, "implementation", "A title", "New objective", "Context: <required>",
            ["Scope",], ["Constraint",], [new("criterion", "Outcome", "Proof"),], "main", new('a', 40),
            [new(new(91, "revision"), [new("requirement", ["criterion",]),]),], [new(2, null, "Ready", "main"),], "Delivery");
        var numericDefinition = JsonSerializer.Serialize(definition, PlannerJsonContext.Default.TaskDefinition);
        var legacyDefinition = numericDefinition.Replace("\"taskId\":2", $"\"taskId\":\"{legacyPrerequisite}\"",
            StringComparison.Ordinal);
        var definitionDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyDefinition)));
        await Assert.That(VerifiedTaskAdmission.DefinitionDigest(definition, map)).IsEqualTo(definitionDigest);

        var project = new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42);
        var scope = new ChatContext(Guid.NewGuid(), project, 1);
        var attempt = new PreparationAttempt(DateTimeOffset.UnixEpoch, RuntimeKind.Codex, "model", "session", "run", null,
            StructuredProposal: legacyDefinition);
        var draft = new TaskRevisionDraft(scope, 1, definition, "", "context-proof", attempt);
        var numericDraft = JsonSerializer.Serialize(draft, PlannerJsonContext.Default.TaskRevisionDraft);
        var legacyDraft = numericDraft.Replace("\"taskId\":1", $"\"taskId\":\"{legacyTask}\"", StringComparison.Ordinal)
            .Replace("\"taskId\":2", $"\"taskId\":\"{legacyPrerequisite}\"", StringComparison.Ordinal);
        var payloadDigest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacyDraft)));
        using var oldChat = JsonDocument.Parse($$"""
            {"proposals":[{"taskRevision":{{legacyDraft}}}],"messages":[]}
            """);
        var converted = LegacyTaskState.UpgradeChatState(oldChat.RootElement, map);
        var restored = converted["proposals"]![0]!["taskRevision"]!.Deserialize(PlannerJsonContext.Default.TaskRevisionDraft)!;
        await Assert.That(restored.Scope.TaskId).IsEqualTo(1);
        await Assert.That(restored.Definition.Prerequisites.Single().TaskId).IsEqualTo(2);
        await Assert.That(Encoding.UTF8.GetString(LegacyTaskState.SerializeDraft(restored))).IsEqualTo(legacyDraft);
        await Assert.That(TaskRevisionProof.PayloadDigest(restored)).IsEqualTo(payloadDigest);
        await Assert.That(restored.Attempt.StructuredProposal).IsEqualTo(legacyDefinition);
    }

    [Test]
    public async Task LegacyTaskReferencesUsePersistedDisplayNumbersAsync()
    {
        using var original = JsonDocument.Parse("""
            {"schemaVersion":2,"tasks":[
              {"id":"4801da83-f0df-49a2-9233-9bf4243441f7","number":5,
               "revisions":[{"prerequisites":[{"taskId":"4801da83-f0df-49a2-9233-9bf4243441f8"}]}]},
              {"id":"4801da83-f0df-49a2-9233-9bf4243441f8","number":9,"revisions":[]}],
              "preparations":[{"taskIds":["4801da83-f0df-49a2-9233-9bf4243441f7"]}],"revisionReceipts":[]}
            """);
        var migrated = LegacyTaskState.UpgradeTaskState(original.RootElement);
        await Assert.That(migrated["taskHighWater"]!.GetValue<int>()).IsEqualTo(9);
        await Assert.That(migrated["tasks"]![0]!["id"]!.GetValue<int>()).IsEqualTo(5);
        await Assert.That(migrated["tasks"]![0]!["revisions"]![0]!["prerequisites"]![0]!["taskId"]!.GetValue<int>())
            .IsEqualTo(9);
        await Assert.That(migrated["preparations"]![0]!["taskIds"]![0]!.GetValue<int>()).IsEqualTo(5);
    }
}