// -----------------------------------------------------------------------
// <copyright file="AcpJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Agents;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcRequest<AcpProtocolModels.InitializeParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcRequest<AcpProtocolModels.SessionNewParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcRequest<AcpProtocolModels.SessionLoadParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcRequest<AcpProtocolModels.SessionSetModelParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcRequest<AcpProtocolModels.SessionPromptParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcNotification<AcpProtocolModels.SessionCancelParams>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcResponse<AcpProtocolModels.PermissionResponse>))]
[JsonSerializable(typeof(AcpProtocolModels.JsonRpcResponse<AcpProtocolModels.EmptyObject>))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class AcpJsonContext : JsonSerializerContext;