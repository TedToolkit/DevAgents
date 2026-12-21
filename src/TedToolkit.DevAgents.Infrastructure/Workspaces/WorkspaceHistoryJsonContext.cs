using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[JsonSerializable(typeof(string[]))]
internal sealed partial class WorkspaceHistoryJsonContext : JsonSerializerContext;