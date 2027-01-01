// -----------------------------------------------------------------------
// <copyright file="ChatReplyJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Agents.Chat;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ChatReplyResponse))]
[JsonSerializable(typeof(ChatReplyModeSwitchResponse))]
internal sealed partial class ChatReplyJsonContext : JsonSerializerContext;