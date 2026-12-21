using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Infrastructure.Appearance;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppearancePreference))]
internal sealed partial class AppearancePreferenceJsonContext : JsonSerializerContext;