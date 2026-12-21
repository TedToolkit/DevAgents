using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Tasks;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(PlannerProposal))]
[JsonSerializable(typeof(PlannerInput))]
[JsonSerializable(typeof(TaskProjectData))]
internal sealed partial class PlannerJsonContext : JsonSerializerContext;