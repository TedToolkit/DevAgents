// -----------------------------------------------------------------------
// <copyright file="AgentReviewJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevAgents.Agents.Review;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(TaskReviewPayload))]
[JsonSerializable(typeof(TaskReviewFindingPayload))]
[JsonSerializable(typeof(ReviewThreadEvaluationPayload))]
public sealed partial class AgentReviewJsonContext : JsonSerializerContext;