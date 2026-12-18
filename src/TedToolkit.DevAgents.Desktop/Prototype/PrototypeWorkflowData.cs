namespace TedToolkit.DevAgents.Desktop.Prototype;

internal static class PrototypeWorkflowData
{
    public static IReadOnlyList<PrototypeWorkflowStep> ForTask(PrototypeTask task)
    {
        if (task.Agent == "Discovery agent")
        {
            return
            [
                new("Discover", "Discovery agent", "Running", "Inspecting the backlog and repository evidence.",
                    "The discovery run checks existing reports and relevant code for reproducible maintenance opportunities.",
                    [new("Candidate", "Intermittent mesh report", "Reproduction and issue deduplication are needed before publication."),]),
                new("Triage", "Planner", "Waiting", "Prepare findings as repository issues.", "Discovery evidence is required first.", []),
            ];
        }

        if (task.State is "Review" or "Completed")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Established the scope and acceptance criteria.", task.Objective, []),
                new("Implement", "Developer", "Completed", "Prepared a focused change and supporting regression tests.", task.Changes, []),
                new("Verify", "Verifier", "Completed", "Release build and targeted regression checks passed.",
                    "The candidate passed the configured build and focused test suite. Results are attached to the delivery.", []),
                new("Review", "Reviewer", task.State == "Completed" ? "Completed" : "Needs review",
                    "Reviewed the candidate and recorded actionable findings.",
                    "The review evaluated the implementation scope, boundary conditions, and the supporting regression coverage.",
                    [
                        new("Resolved", "Boundary condition lacked coverage",
                            "A targeted regression case was added for the equality boundary."),
                        new("Observation", "Clarify the tolerance explanation",
                            "A short rationale would help future maintenance of the comparison."),
                        new("Passed", "Candidate verification", "No remaining blocking findings were reported by this example review."),
                    ]),
            ];
        }

        if (task.State == "Running")
        {
            return
            [
                new("Plan", "Planner", "Completed", "Confirmed the task scope and reproduction criteria.", task.Objective, []),
                new("Implement", "Developer", "Running", "Reproducing the failure and inspecting the relevant code.", task.Changes, []),
                new("Verify", "Verifier", "Waiting", "Awaiting a candidate for verification.",
                    "Build and focused tests follow implementation.", []),
                new("Review", "Reviewer", "Waiting", "Awaiting verified changes.", "Review results will appear after verification.", []),
            ];
        }

        var waiting = task.State == "Blocked" ? "Blocked" : "Waiting";
        return
        [
            new("Plan", "Planner", waiting, "Awaiting authorization and prerequisites.", task.Objective, []),
            new("Implement", "Developer", "Waiting", "Implementation is queued after planning.",
                "The agent will begin when the task is ready.", []),
            new("Verify", "Verifier", "Waiting", "Awaiting a candidate.", "Verification follows implementation.", []),
            new("Review", "Reviewer", "Waiting", "Awaiting verification.", "Review findings will appear here.", []),
        ];
    }
}