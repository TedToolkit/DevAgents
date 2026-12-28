// -----------------------------------------------------------------------
// <copyright file="AppearancePreferenceJsonContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Appearance;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppearancePreference))]
[JsonSerializable(typeof(CustomThemePalette))]
internal sealed partial class AppearancePreferenceJsonContext : JsonSerializerContext;