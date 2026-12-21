using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record PreparedTask(Guid Id, int Number, IReadOnlyList<TaskDefinition> Revisions, long? QueueOrder)
{
    [JsonIgnore]
    public TaskDefinition Current
    {
        get
        {
            return Revisions[^1];
        }
    }

    [JsonIgnore]
    public string Reference
    {
        get
        {
            return $"T-{Number}";
        }
    }
}