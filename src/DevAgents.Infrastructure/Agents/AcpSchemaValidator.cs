// -----------------------------------------------------------------------
// <copyright file="AcpSchemaValidator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Infrastructure.Agents;

internal static class AcpSchemaValidator
{
    public static string BuildPromptWithSchema(string prompt, in JsonElement schema)
    {
        var schemaJson = schema.GetRawText();
        return $"{prompt}\n\n"
            + "Respond ONLY with valid JSON matching the following JSON Schema (no surrounding commentary):\n"
            + schemaJson;
    }

    public static bool TryExtractAndValidateJson(
        string responseText, in JsonElement schema, out string normalizedJson, out string? error)
    {
        normalizedJson = "";
        error = null;
        if (string.IsNullOrWhiteSpace(responseText))
        {
            error = "ACP agent returned an empty response when structured JSON output was required.";
            return false;
        }

        var candidate = ExtractJsonCandidate(responseText);
        try
        {
            using var document = JsonDocument.Parse(candidate);
            var root = document.RootElement;
            if (!ValidateAgainstSchema(root, schema, out error))
            {
                return false;
            }

            normalizedJson = root.GetRawText();
            return true;
        }
        catch (JsonException exception)
        {
            error = $"ACP agent output was not valid JSON: {exception.Message}";
            return false;
        }
    }

    private static string ExtractJsonCandidate(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var firstNewline = trimmed.IndexOf('\n', StringComparison.Ordinal);
        var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return firstNewline >= 0 && lastFence > firstNewline
            ? trimmed[(firstNewline + 1)..lastFence].Trim()
            : trimmed;
    }

    private static bool ValidateAgainstSchema(in JsonElement root, in JsonElement schema, out string? error)
    {
        error = null;
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return true;
        }

        if (schema.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
        {
            var expectedType = typeProp.GetString();
            var matchesType = expectedType switch
            {
                "object" => root.ValueKind == JsonValueKind.Object,
                "array" => root.ValueKind == JsonValueKind.Array,
                "string" => root.ValueKind == JsonValueKind.String,
                "boolean" => root.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "integer" or "number" => root.ValueKind == JsonValueKind.Number,
                "null" => root.ValueKind == JsonValueKind.Null,
                _ => true,
            };
            if (!matchesType)
            {
                error = $"ACP agent JSON output expected type '{expectedType}' but got '{root.ValueKind}'.";
                return false;
            }
        }

        if (root.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("required", out var requiredProp)
            || requiredProp.ValueKind != JsonValueKind.Array)
        {
            return true;
        }

        foreach (var item in requiredProp.EnumerateArray())
        {
            var requiredName = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (!string.IsNullOrWhiteSpace(requiredName) && !root.TryGetProperty(requiredName, out _))
            {
                error = $"ACP agent JSON output is missing required property '{requiredName}'.";
                return false;
            }
        }

        return true;
    }
}