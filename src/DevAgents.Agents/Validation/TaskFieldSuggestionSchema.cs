// -----------------------------------------------------------------------
// <copyright file="TaskFieldSuggestionSchema.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Agents.Validation;

public static class TaskFieldSuggestionSchema
{
    public static JsonElement CreateSchema()
    {
        const string schema = """
            {
              "type": "object",
              "additionalProperties": false,
              "required": ["explanation", "options"],
              "properties": {
                "explanation": { "type": "string" },
                "options": {
                  "type": "array",
                  "minItems": 2,
                  "maxItems": 3,
                  "items": {
                    "type": "object",
                    "additionalProperties": false,
                    "required": ["label", "rationale", "suggestedText", "suggestedList", "suggestedCriteria"],
                    "properties": {
                      "label": { "type": "string" },
                      "rationale": { "type": "string" },
                      "suggestedText": { "type": ["string", "null"] },
                      "suggestedList": {
                        "type": ["array", "null"],
                        "items": { "type": "string" }
                      },
                      "suggestedCriteria": {
                        "type": ["array", "null"],
                        "items": {
                          "type": "object",
                          "additionalProperties": false,
                          "required": ["id", "outcome", "proof", "kind"],
                          "properties": {
                            "id": { "type": "string" },
                            "outcome": { "type": "string" },
                            "proof": { "type": "string" },
                            "kind": { "type": "string", "enum": ["Outcome", "Frame"] }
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
}