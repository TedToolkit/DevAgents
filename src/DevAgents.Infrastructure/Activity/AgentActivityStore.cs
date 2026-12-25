// -----------------------------------------------------------------------
// <copyright file="AgentActivityStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Activity;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Persistence;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Activity;

[Singleton<IAgentActivityStore>]
public sealed class AgentActivityStore(AgentActivityStoreOptions options) : IAgentActivityStore
{
    internal const int CURRENT_SCHEMA_VERSION = 1;

    public IReadOnlyList<AgentActivityMessage> Read()
    {
        try
        {
            using var stream = File.OpenRead(options.Path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("schemaVersion", out var version)
                || version.ValueKind != JsonValueKind.Number
                || version.GetInt32() != CURRENT_SCHEMA_VERSION
                || !root.TryGetProperty("messages", out var messagesElement)
                || messagesElement.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("The agent activity log is incomplete or unsupported.");
            }

            var payload = root.Deserialize(AgentActivityJsonContext.Default.AgentActivityLogPayload)
                ?? throw new JsonException("The agent activity log is empty.");
            return payload.Messages;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    public void Write(IReadOnlyList<AgentActivityMessage> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);
        AtomicJsonFile.Write(
            options.Path,
            new AgentActivityLogPayload(CURRENT_SCHEMA_VERSION, messages),
            AgentActivityJsonContext.Default.AgentActivityLogPayload);
    }
}