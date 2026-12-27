// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, UseStringEnumConverter = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(IssueDefinitionDraft))]
[JsonSerializable(typeof(IssueDefinition))]
[JsonSerializable(typeof(IssueAnnotation))]
[JsonSerializable(typeof(ObservedIssue))]
[JsonSerializable(typeof(NativeIssueDiscussion))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class IssueDefinitionJsonContext : JsonSerializerContext;