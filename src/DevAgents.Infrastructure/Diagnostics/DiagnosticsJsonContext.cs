// -----------------------------------------------------------------------
// <copyright file="DiagnosticsJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Diagnostics;

namespace DevAgents.Infrastructure.Diagnostics;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(AiRunDiagnosticRecord))]
[JsonSerializable(typeof(DiagnosticSnapshotPayload))]
internal sealed partial class DiagnosticsJsonContext : JsonSerializerContext;