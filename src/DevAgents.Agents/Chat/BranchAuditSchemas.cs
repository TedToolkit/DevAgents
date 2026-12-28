// -----------------------------------------------------------------------
// <copyright file="BranchAuditSchemas.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Agents.Chat;

public static class BranchAuditSchemas
{
    public static JsonElement CreatePlanSchema()
    {
        const string schema = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["action", "summary", "candidates", "selectedKeys", "followUpQuestion", "clarifyingQuestions"],
              "properties": {
                "action": {
                  "type": "string",
                  "enum": ["present_plan", "materialize_issues"]
                },
                "summary": { "type": "string" },
                "candidates": {
                  "type": "array",
                  "maxItems": 6,
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["key", "category", "severity", "title", "problem", "evidence", "proposedScope", "existingIssueNumber", "recommended"],
                    "properties": {
                      "key": { "type": "string" },
                      "category": {
                        "type": "string",
                        "enum": ["Architecture", "Contradiction", "CodeSmell", "VerificationGap"]
                      },
                      "severity": {
                        "type": "string",
                        "enum": ["High", "Medium"]
                      },
                      "title": { "type": "string" },
                      "problem": { "type": "string" },
                      "evidence": {
                        "type": "array",
                        "minItems": 1,
                        "maxItems": 6,
                        "items": { "type": "string" }
                      },
                      "proposedScope": { "type": "string" },
                      "existingIssueNumber": { "type": ["integer", "null"] },
                      "recommended": { "type": "boolean" }
                    }
                  }
                },
                "selectedKeys": {
                  "type": "array",
                  "maxItems": 6,
                  "items": { "type": "string" }
                },
                "followUpQuestion": { "type": ["string", "null"] },
                "clarifyingQuestions": {
                  "type": "array",
                  "maxItems": 3,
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
                }
              }
            }
            """;
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    public static JsonElement CreateDraftsSchema()
    {
        return IssueAuthoringSchemas.CreateBatchDraftsSchema();
    }
}