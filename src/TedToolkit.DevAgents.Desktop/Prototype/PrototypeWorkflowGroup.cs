namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeWorkflowGroup(string Title, IReadOnlyList<PrototypeWorkflowCard> Cards)
{
    public string Overview
    {
        get
        {
            var count = Cards.Count == 1 ? "1 stage" : $"{Cards.Count} stages";
            var state = Cards.Select(card => card.Step.State).FirstOrDefault(value =>
                value is "Failed" or "Blocked" or "Changes requested" or "Waiting for merge"
                    or "Running" or "Waiting" or "Paused" or "Canceled");
            return $"{count} · {state ?? "Complete"}";
        }
    }

    public static IReadOnlyList<PrototypeWorkflowGroup> Create(
        IReadOnlyList<PrototypeWorkflowStep> steps, Action<PrototypeWorkflowStep> select)
    {
        var groups = new List<PrototypeWorkflowGroup>();
        var currentTitle = "";
        var current = new List<PrototypeWorkflowCard>();
        foreach (var step in steps)
        {
            var title = GetTitle(step);
            if (title != currentTitle && current.Count > 0)
            {
                groups.Add(new(currentTitle, current));
                current = [];
            }

            currentTitle = title;
            current.Add(new(step, select));
        }

        if (current.Count > 0)
        {
            groups.Add(new(currentTitle, current));
        }

        return groups;
    }

    private static string GetTitle(PrototypeWorkflowStep step)
    {
        if (step.Slice > 0)
        {
            return $"{step.IterationLabel} · TDD";
        }

        return step.Stage switch
        {
            "Plan" or "Design" or "Acceptance · Red" => "Plan & acceptance",
            "Issue proposal" or "Issue link" or "Wait" => "Issue coordination",
            "Discover" or "Investigate" or "Triage" => "Investigation",
            "Cancel" or "Pause" or "Resume" => "Task control",
            "Merge" or "Deliver" => "Delivery & integration",
            _ => "Verification & review",
        };
    }
}