using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ObservedIssue(NativeIssue Issue, string Revision, bool IsCandidate)
{
    [JsonIgnore]
    public TaskIssueSelection Reference
    {
        get
        {
            return new(Issue.Id, Revision);
        }
    }
}