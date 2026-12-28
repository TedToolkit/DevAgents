// -----------------------------------------------------------------------
// <copyright file="ChatReplySchema.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevAgents.Agents.Chat;

public static class ChatReplySchema
{
    public static JsonElement CreateProjectSchema()
    {
        var schema = JsonNode.Parse(CreateSchema().GetRawText())!;
        schema["required"]!.AsArray().Add("project");
        schema["properties"]!["project"] = JsonNode.Parse("""
            {
              "type": ["object", "null"],
              "additionalProperties": false,
              "required": ["account", "workspace", "owner", "name", "isPrivate", "brief", "files"],
              "properties": {
                "account": { "type": "integer" },
                "workspace": { "type": "integer" },
                "owner": { "type": "string" },
                "name": { "type": "string" },
                "isPrivate": { "type": "boolean" },
                "brief": { "type": "string" },
                "files": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["path", "content"],
                    "properties": { "path": { "type": "string" }, "content": { "type": "string" } }
                  }
                }
              }
            }
            """);
        using var document = JsonDocument.Parse(schema.ToJsonString());
        return document.RootElement.Clone();
    }

    public static JsonElement CreateSchema()
    {
        const string schema = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["reply", "questions", "suggestedModeSwitch"],
              "properties": {
                "reply": { "type": "string" },
                "questions": {
                  "type": "array",
                  "maxItems": 4,
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["id", "prompt", "allowMultiple", "options"],
                    "properties": {
                      "id": { "type": "string" },
                      "prompt": { "type": "string" },
                      "allowMultiple": { "type": "boolean" },
                      "options": {
                        "type": "array",
                        "minItems": 2,
                        "maxItems": 6,
                        "items": {
                          "type": "object",
                          "additionalProperties": false,
                          "required": ["label", "description", "isRecommended"],
                          "properties": {
                            "label": { "type": "string" },
                            "description": { "type": ["string", "null"] },
                            "isRecommended": { "type": "boolean" }
                          }
                        }
                      }
                    }
                  }
                },
                "suggestedModeSwitch": {
                  "type": ["object", "null"],
                  "additionalProperties": false,
                  "required": ["targetMode", "reason", "suggestedPrompt"],
                  "properties": {
                    "targetMode": { "type": "string" },
                    "reason": { "type": "string" },
                    "suggestedPrompt": { "type": ["string", "null"] }
                  }
                }
              }
            }
            """;
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }
}