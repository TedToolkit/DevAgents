// -----------------------------------------------------------------------
// <copyright file="LegacyTaskState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Buffers;
using System.Text.Json;
using System.Text.Json.Nodes;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Tasks;

/// <summary>Preserves the GUID representation used in historical Task receipts while task identities are integers.</summary>
public static class LegacyTaskState
{
    public static IReadOnlyDictionary<int, Guid> LegacyIds(TaskProjectData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Tasks.Where(task => task.LegacyId.HasValue).ToDictionary(task => task.Id, task => task.LegacyId!.Value);
    }

    public static JsonObject UpgradeTaskState(in JsonElement source)
    {
        var document = JsonNode.Parse(source.GetRawText())?.AsObject() ?? throw new InvalidDataException("Task state is empty.");
        if (document["tasks"] is not JsonArray tasks)
        {
            throw new InvalidDataException("Legacy Task records are missing.");
        }

        var mapping = new Dictionary<Guid, int>();
        foreach (var node in tasks)
        {
            if (node is not JsonObject task || !TryReadGuid(task["id"], out var legacy) || legacy == Guid.Empty
                || task["number"] is not JsonValue value || !value.TryGetValue<int>(out var number) || number <= 0
                || !mapping.TryAdd(legacy, number))
            {
                throw new InvalidDataException("Legacy Task identities are invalid.");
            }

            task["legacyId"] = legacy.ToString();
            task["id"] = number;
            _ = task.Remove("number");
        }

        if (mapping.Values.Distinct().Count() != mapping.Count)
        {
            throw new InvalidDataException("Legacy Task numbers are duplicated.");
        }

        ReplaceReferences(document, node => Numeric(node, mapping));
        if (document["revisionReceipts"] is JsonArray receipts)
        {
            foreach (var receipt in receipts)
            {
                if (receipt is not JsonObject value)
                {
                    throw new InvalidDataException("Legacy Task revision receipt is invalid.");
                }

                value["legacyIdentity"] = true;
            }
        }

        document["schemaVersion"] = TaskProjectData.CURRENT_SCHEMA_VERSION;
        document["taskHighWater"] = mapping.Values.DefaultIfEmpty().Max();
        return document;
    }

    /// <summary>Upgrades references in a previously persisted Chat document using the migrated Task mapping.</summary>
    public static JsonObject UpgradeChatState(in JsonElement source, IReadOnlyDictionary<int, Guid> legacyIds)
    {
        var document = JsonNode.Parse(source.GetRawText())?.AsObject() ?? throw new InvalidDataException("Chat state is empty.");
        ArgumentNullException.ThrowIfNull(legacyIds);
        var mapping = legacyIds.ToDictionary(pair => pair.Value, pair => pair.Key);
        if (document["proposals"] is JsonArray proposals)
        {
            foreach (var proposal in proposals.OfType<JsonObject>())
            {
                if (proposal["taskRevision"] is JsonObject draft && draft["scope"] is JsonObject scope
                    && TryReadGuid(scope["taskId"], out _))
                {
                    var map = new JsonObject();
                    foreach (var pair in legacyIds)
                    {
                        map.Add(pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), pair.Value.ToString());
                    }

                    draft["legacyTaskIds"] = map;
                }
            }
        }

        ReplaceReferences(document, node => Numeric(node, mapping));
        return document;
    }

    internal static byte[] SerializeDefinition(TaskDefinition definition, IReadOnlyDictionary<int, Guid>? legacyIds)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(definition, PlannerJsonContext.Default.TaskDefinition);
        return legacyIds is null ? bytes : Restore(bytes, legacyIds);
    }

    internal static byte[] SerializeDraft(TaskRevisionDraft draft)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(draft with { LegacyTaskIds = null, }, PlannerJsonContext.Default.TaskRevisionDraft);
        return draft.LegacyTaskIds is null ? bytes : Restore(bytes, draft.LegacyTaskIds);
    }

    private static byte[] Restore(byte[] bytes, IReadOnlyDictionary<int, Guid> legacyIds)
    {
        using var document = JsonDocument.Parse(bytes);
        var output = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(output);
        WriteLegacy(writer, document.RootElement, legacyIds);
        writer.Flush();
        return output.WrittenSpan.ToArray();
    }

    private static bool TryReadGuid(JsonNode? node, out Guid value)
    {
        value = Guid.Empty;
        return node is JsonValue scalar && scalar.TryGetValue<string>(out var text) && Guid.TryParse(text, out value);
    }

    private static JsonNode? Numeric(JsonNode? node, Dictionary<Guid, int> mapping)
    {
        if (node is null || (node is JsonValue number && number.TryGetValue<int>(out _)))
        {
            return node?.DeepClone();
        }

        if (TryReadGuid(node, out var legacy) && mapping.TryGetValue(legacy, out var id))
        {
            return JsonValue.Create(id);
        }

        throw new InvalidDataException("A legacy Task reference has no known numeric identity.");
    }

    private static void WriteLegacy(Utf8JsonWriter writer, in JsonElement element, IReadOnlyDictionary<int, Guid> mapping)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in element.EnumerateObject())
            {
                writer.WritePropertyName(property.Name);
                if (property.Name is "taskId" or "existingTaskId")
                {
                    WriteLegacyReference(writer, property.Value, mapping);
                }
                else
                {
                    WriteLegacy(writer, property.Value, mapping);
                }
            }

            writer.WriteEndObject();
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray();
            foreach (var child in element.EnumerateArray())
            {
                WriteLegacy(writer, child, mapping);
            }

            writer.WriteEndArray();
        }
        else
        {
            // Keep exact DateTimeOffset and nested serialized attempt escaping from the proof serializer.
            writer.WriteRawValue(element.GetRawText());
        }
    }

    private static void WriteLegacyReference(Utf8JsonWriter writer, in JsonElement element, IReadOnlyDictionary<int, Guid> mapping)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            writer.WriteNullValue();
        }
        else if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var id) && mapping.TryGetValue(id, out var legacy))
        {
            writer.WriteStringValue(legacy);
        }
        else
        {
            throw new InvalidDataException("A legacy proof refers to a Task without a historical identity.");
        }
    }

    private static void ReplaceReferences(JsonNode node, Func<JsonNode?, JsonNode?> convert)
    {
        if (node is JsonObject value)
        {
            foreach (var (key, child) in value.ToArray())
            {
                if (key is "taskId" or "existingTaskId")
                {
                    value[key] = convert(child);
                }
                else if (key == "taskIds" && child is JsonArray references)
                {
                    for (var index = 0; index < references.Count; index++)
                    {
                        references[index] = convert(references[index]);
                    }
                }
                else if (child is not null)
                {
                    ReplaceReferences(child, convert);
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                if (child is not null)
                {
                    ReplaceReferences(child, convert);
                }
            }
        }
    }
}