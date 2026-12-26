// -----------------------------------------------------------------------
// <copyright file="TaskProjectJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Tasks;

namespace DevAgents.Infrastructure.Tasks;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, UseStringEnumConverter = true)]
[JsonSerializable(typeof(TaskProjectData))]
[JsonSerializable(typeof(TaskIndexDocument))]
[JsonSerializable(typeof(FileTaskRepository.PreviewDocument))]
internal sealed partial class TaskProjectJsonContext : JsonSerializerContext;