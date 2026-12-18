namespace TedToolkit.DevAgents.Desktop.Prototype;

internal static class PrototypeData
{
    public static IReadOnlyList<PrototypeGroup> CreateGroups()
    {
        var geometry = new PrototypeProject("Geometry", "TedToolkit/Geometry", "GitHub", "development");
        geometry.Tasks.Add(new PrototypeTask(148, "Verify boolean intersection edge cases",
            "Investigate the failing intersection cases, establish the cause, and implement a verified fix.")
        {
            State = "Running", Eligibility = "Allowed", Agent = "Developer",
            AcceptanceCriteria = "• Reproduce the reported intersection failures.\n• Fix the verified cause.\n"
                                 + "• Pass the focused regression checks.",
            Delivery = "Candidate branch in progress", Changes = "The developer is reproducing two failures before preparing a candidate.",
            Activity = "09:42 · Planner confirmed the acceptance criteria.\n09:45 · Developer started in an isolated worktree.",
        });
        geometry.Tasks.Add(new PrototypeTask(151, "Add regression cases for degenerate faces",
            "Add regression coverage once the intersection behaviour is established.")
        {
            State = "Blocked", Eligibility = "Allowed", Dependency = "#148 · Intersection verification",
        });
        geometry.Tasks.Add(new PrototypeTask(147, "Fix tolerance in surface comparison",
            "Correct the tolerance comparison and verify the previous failing boundary cases.")
        {
            State = "Review", Eligibility = "Allowed", Agent = "Reviewer",
            AcceptanceCriteria = "• Preserve the equality boundary behavior.\n• Add targeted regression coverage.\n"
                                 + "• Pass Release verification and review.",
            Delivery = "PR #154 · Ready for review",
            Changes = "SurfaceComparison.cs  +18 / −5\nSurfaceComparisonTests.cs  +34 / −0\nRelease build passed · 24 focused tests passed",
            Activity = "09:20 · Developer submitted a candidate.\n09:30 · Release verification passed.\n"
                       + "09:34 · Reviewer completed the assessment.",
        });
        geometry.Tasks.Add(new PrototypeTask(153, "Investigate an intermittent mesh failure",
            "Establish reproducible evidence and propose the smallest actionable correction.")
        {
            State = "Backlog", Eligibility = "Needs approval",
        });
        geometry.Tasks.Add(new PrototypeTask(155, "Review Passenger diagnostic compatibility",
            "Track a matching issue in Passenger before progressing the Geometry integration.")
        {
            State = "Blocked", Eligibility = "Allowed", Dependency = "Passenger #82 · External issue",
        });
        geometry.Tasks[0].Conversation.Add(new PrototypeMessage("Developer",
            "I reproduced the failing intersection case. I am checking the tolerance path before changing the implementation."));
        geometry.Tasks[2].Conversation.Add(new PrototypeMessage("Reviewer",
            "The focused tests passed. The ready candidate contains a narrowly scoped tolerance fix and regression coverage."));
        geometry.Tasks.Add(new PrototypeTask(156, "Unexpected null result from solid intersection",
            "Intersecting two adjacent solids sometimes returns null. I observed the issue after updating to the latest build.")
            { IssueAuthor = "alex-dev", });
        geometry.Tasks.Add(new PrototypeTask(157, "Document the SolidCore verification workflow",
            "Could the project provide a short example for running a targeted verification batch?") { IssueAuthor = "contributor-42", });
        geometry.Guidance.Architecture = "Preserve the geometry library's documented SolidCore boundaries and public contracts.";
        geometry.Guidance.Verification = "Use the repository's focused geometry verification and release batch evidence.";
        geometry.Conversation.Add(new PrototypeMessage("You",
            "Review the active Geometry tasks. Prioritize work that unblocks other issues."));
        geometry.Conversation.Add(new PrototypeMessage("DevAgents",
            "The intersection investigation (#148) blocks the regression task (#151). The tolerance fix (#147) is ready for review. "
            + "I suggest leaving #153 in the backlog until its evidence is clearer."));
        geometry.Conversation.Add(new PrototypeMessage("Developer",
            "I am reproducing the intersection cases in #148 before changing the implementation."));
        geometry.Conversation.Add(new PrototypeMessage("Reviewer",
            "The candidate for #147 passed the focused tests. My findings are available in its workflow."));

        var passenger = new PrototypeProject("Passenger", "Zaneris/Passenger", "GitHub", "main");
        passenger.Tasks.Add(new PrototypeTask(82, "Expose a stable diagnostics result",
            "Investigate the diagnostic contract reported by Geometry.")
        {
            State = "Ready", Eligibility = "Allowed",
        });
        passenger.Tasks.Add(new PrototypeTask(86, "Improve semantic navigation error details",
            "Review the failure messages returned by semantic tools."));
        passenger.Tasks.Add(new PrototypeTask(87, "Improve workspace load progress", "Show the current solution-loading stage."));
        passenger.Conversation.Add(new PrototypeMessage("DevAgents",
            "Passenger has two tracked tasks. Issue #82 is ready for an agent and links to a reported Geometry dependency."));

        var devAgents = new PrototypeProject("DevAgents", "TedToolkit/TedToolkit.DevAgents", "GitHub", "development");
        devAgents.Tasks.Add(new PrototypeTask(1, "Enable repository issue creation",
            "Create and reuse repository issues through the configured provider.")
        {
            State = "Completed", Eligibility = "Allowed", Delivery = "PR #3 · Merged",
            Changes = "Issue creation, deduplication, and typed repository providers.",
        });
        devAgents.Tasks.Add(new PrototypeTask(2, "Implement isolated issue-to-draft delivery",
            "Plan the execution and draft delivery workflow after product review."));
        devAgents.Tasks.Add(new PrototypeTask(4, "Review project task navigation",
            "Evaluate the proposed task and conversation workspace."));
        devAgents.Conversation.Add(new PrototypeMessage("DevAgents",
            "The product design review is the current priority. The implementation task remains in the backlog."));

        var manufacturing = new PrototypeProject("Factory", "gitlab.example.com/engineering/manufacturing/automation/factory",
            "GitLab", "main");
        manufacturing.Tasks.Add(new PrototypeTask(34, "Validate assembly export results",
            "Check the exported assembly against the acceptance cases.")
        {
            State = "Ready", Eligibility = "Allowed",
        });
        manufacturing.Tasks.Add(new PrototypeTask(35, "Clarify export error reporting",
            "The export dialog needs actionable error details when conversion fails.") { IssueAuthor = "engineer", });
        manufacturing.Tasks.Add(new PrototypeTask(36, "Verify the exported assembly metadata",
            "Check the metadata from the sample assembly export against the expected format.")
        {
            State = "Failed", Eligibility = "Allowed",
            Activity = "Verification stopped when an expected fixture could not be loaded. The sample candidate remains available.",
        });
        passenger.Tasks.Add(new PrototypeTask(88, "Explore an alternative indexing strategy",
            "Compare the current indexing approach with a proposed alternative.")
        {
            State = "Canceled", Eligibility = "Needs approval",
            Activity = "The maintainer stopped the investigation after reprioritization.",
        });
        manufacturing.Conversation.Add(new PrototypeMessage("DevAgents", "The example self-managed GitLab project has one eligible task."));

        var tedToolkit = new PrototypeGroup("TedToolkit", "GitHub", "github.com", "TedToolkit", [geometry, devAgents,], []);
        tedToolkit.Guidance.Coding = "Follow the shared TedToolkit development conventions and reuse suitable packages.";
        tedToolkit.Conversation.Add(new PrototypeMessage("Planner",
            "Geometry has the active implementation and review work. DevAgents has one follow-up in its backlog."));
        var zaneris = new PrototypeGroup("Zaneris", "GitHub", "github.com", "Zaneris", [passenger,], []);
        var automation = new PrototypeGroup("Automation", "GitLab", "gitlab.example.com", "engineering/manufacturing/automation",
            [manufacturing,], []);
        var subgroup = new PrototypeGroup("Manufacturing", "GitLab", "gitlab.example.com", "engineering/manufacturing", [], [automation,]);
        var engineering = new PrototypeGroup("Engineering", "GitLab", "gitlab.example.com", "engineering", [], [subgroup,]);
        engineering.Conversation.Add(new PrototypeMessage("Planner",
            "The nested Manufacturing subgroup contains an eligible Factory task."));
        engineering.Guidance.Architecture = "Maintain the engineering group's documented integration contracts.";
        var groups = new PrototypeGroup[] { tedToolkit, zaneris, engineering, };
        foreach (var project in groups.SelectMany(group => group.AllProjects))
        {
            foreach (var task in project.Tasks)
            {
                task.ProjectName = project.Name;
                task.ProjectRemote = project.Remote;
            }
        }

        return groups;
    }
}