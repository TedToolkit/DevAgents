// -----------------------------------------------------------------------
// <copyright file="GitHubDeviceAuthJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Connections;

namespace DevAgents.Infrastructure.Workspaces;

[JsonSerializable(typeof(GitHubDeviceCodePayload))]
[JsonSerializable(typeof(GitHubAccessTokenPayload))]
[JsonSerializable(typeof(HostCredential))]
internal sealed partial class GitHubDeviceAuthJsonContext : JsonSerializerContext;