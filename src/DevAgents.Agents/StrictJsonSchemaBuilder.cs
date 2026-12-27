// -----------------------------------------------------------------------
// <copyright file="StrictJsonSchemaBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;

namespace DevAgents.Agents;

/// <summary>Builds strict JSON Schemas compatible with OpenAI/Codex structured output and Gemini CLI.</summary>
public static class StrictJsonSchemaBuilder
{
    public static JsonElement Build(JsonTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        var node = typeInfo.GetJsonSchemaAsNode(new JsonSchemaExporterOptions()
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = TransformNode,
        });
        using var document = JsonDocument.Parse(node.ToJsonString());
        return document.RootElement.Clone();
    }

    private static JsonNode TransformNode(JsonSchemaExporterContext context, JsonNode schema)
    {
        if (schema is not JsonObject obj)
        {
            return schema;
        }

        if (obj.TryGetPropertyValue("properties", out var propsNode) && propsNode is JsonObject propsObj)
        {
            obj["additionalProperties"] = false;
            var required = new JsonArray();
            foreach (var property in propsObj)
            {
                required.Add(JsonValue.Create(property.Key));
            }

            obj["required"] = required;
            return obj;
        }

        if (IsObjectSchema(obj) && !obj.ContainsKey("additionalProperties"))
        {
            obj["additionalProperties"] = false;
        }

        return obj;
    }

    private static bool IsObjectSchema(JsonObject obj)
    {
        if (!obj.TryGetPropertyValue("type", out var typeNode) || typeNode is null)
        {
            return false;
        }

        if (typeNode is JsonValue value && value.TryGetValue<string>(out var single))
        {
            return string.Equals(single, "object", StringComparison.Ordinal);
        }

        if (typeNode is not JsonArray array)
        {
            return false;
        }

        foreach (var item in array)
        {
            if (item is JsonValue elem && elem.TryGetValue<string>(out var name)
                && string.Equals(name, "object", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}