// -----------------------------------------------------------------------
// <copyright file="IssueAuthoringSchemas.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Agents.Chat;

public static class IssueAuthoringSchemas
{
    public static JsonElement CreateInteractiveSchema()
    {
        const string schema = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["action", "reply", "questions", "draft"],
              "properties": {
                "action": {
                  "type": "string",
                  "enum": ["clarify", "draft_issue"]
                },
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
                "draft": {
                  "type": ["object", "null"],
                  "additionalProperties": false,
                  "required": ["title", "body", "existingIssueNumber", "labels", "milestone"],
                  "properties": {
                    "title": { "type": "string" },
                    "body": { "type": "string" },
                    "existingIssueNumber": { "type": ["integer", "null"] },
                    "labels": {
                      "type": "array",
                      "maxItems": 5,
                      "items": { "type": "string" }
                    },
                    "milestone": { "type": ["string", "null"] }
                  }
                }
              }
            }
            """;
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    public static JsonElement CreateBatchDraftsSchema()
    {
        const string schema = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["drafts"],
              "properties": {
                "drafts": {
                  "type": "array",
                  "minItems": 1,
                  "maxItems": 6,
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["key", "title", "body", "existingIssueNumber", "labels", "milestone"],
                    "properties": {
                      "key": { "type": "string" },
                      "title": { "type": "string" },
                      "body": { "type": "string" },
                      "existingIssueNumber": { "type": ["integer", "null"] },
                      "labels": {
                        "type": "array",
                        "maxItems": 5,
                        "items": { "type": "string" }
                      },
                      "milestone": { "type": ["string", "null"] }
                    }
                  }
                }
              }
            }
            """;
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }
}