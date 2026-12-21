// -----------------------------------------------------------------------
// <copyright file="PrototypeData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Services;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal static class PrototypeData
{
    public static IReadOnlyList<PrototypeGroup> CreateGroups()
    {
        var geometry = new PrototypeProject("Geometry", "TedToolkit/Geometry", "GitHub", "development");
        geometry.Reviews.Add(new("PR #162", "Improve surface intersection diagnostics", "alex-dev", "alex/diagnostics", "development")
        {
            CandidateRevision = "Sample head · 7bc1e28",
            Description = "Improve the diagnostic output when surface intersection fails near a boundary.",
            ChangedFiles = "IntersectionDiagnostics.cs · +24 / −8\nIntersectionDiagnosticsTests.cs · +18 / −0",
        });
        geometry.Reviews.Add(new("PR #164", "Add mesh export validation", "contributor-42", "mesh-validation", "development")
        {
            State = "Review published",
            Verdict = "Changes requested",
            Runtime = "Codex",
            Model = "Provider default",
            CandidateRevision = "Sample head · 94da21c",
            Summary = "The review was published with one blocking finding.",
            Description = "Add validation before mesh export produces an output file.",
            ChangedFiles = "MeshExport.cs · +28 / −4\nMeshExportTests.cs · +12 / −0",
            Findings = { new("Blocking", "Missing empty mesh regression", "Add evidence for the empty mesh case."), },
            Conversation = { new("PR/MR Reviewer", "Sample: published a request for additional regression coverage."), },
        });
        geometry.Tasks.Add(new PrototypeTask(148, "Verify boolean intersection edge cases",
            "Investigate the failing intersection cases, establish the cause, and implement a verified fix.")
        {
            State = "Running",
            Agent = "Developer",
            BranchName = "devagents/issue-148",
            AcceptanceCriteria = "• Reproduce the reported intersection failures.\n• Fix the verified cause.\n"
                                 + "• Pass the focused regression checks.",
            Delivery = "Candidate branch in progress",
            Changes = "The developer is reproducing two failures before preparing a candidate.",
            Activity = "09:42 · Planner confirmed the acceptance criteria.\n09:45 · Test Engineer reproduced two failing assertions.\n"
                       + "09:48 · Developer started in an isolated worktree.",
        });
        geometry.Tasks.Add(new PrototypeTask(151, "Add regression cases for degenerate faces",
            "Add regression coverage once the intersection behaviour is established.")
        {
            State = "Blocked",
            Dependency = "T-148 · Intersection verification",
        });
        geometry.Tasks.Add(new PrototypeTask(147, "Fix tolerance in surface comparison",
            "Correct the tolerance comparison and verify the previous failing boundary cases.")
        {
            State = "Awaiting merge",
            Agent = "Unassigned",
            NativeProposal = "PR #154",
            BranchName = "devagents/issue-147",
            AcceptanceCriteria = "• Preserve the equality boundary behavior.\n• Add targeted regression coverage.\n"
                                 + "• Pass Release verification and review.",
            Delivery = "PR #154 · Open, awaiting merge",
            Changes = "SurfaceComparison.cs  +18 / −5\nSurfaceComparisonTests.cs  +34 / −0\nRelease build passed · 24 focused tests passed",
            Activity = "09:20 · Developer submitted a candidate.\n09:30 · Release verification passed.\n"
                       + "09:34 · Reviewer completed the assessment.",
        });
        geometry.Tasks.Add(new PrototypeTask(153, "Investigate an intermittent mesh failure",
            "Establish reproducible evidence and propose the smallest actionable correction.")
        {
            State = "Backlog",
            IsInvestigation = true,
        });
        geometry.Tasks.Add(new PrototypeTask(155, "Review Passenger diagnostic compatibility",
            "Track a matching issue in Passenger before progressing the Geometry integration.")
        {
            State = "Blocked",
            Dependency = "Passenger #82 · External issue",
        });
        geometry.Tasks[0].Conversation.Add(new PrototypeMessage("Developer",
            "The Test Engineer reproduced two failing assertions. I am implementing the correction against those tests."));
        geometry.Tasks[2].Conversation.Add(new PrototypeMessage("Reviewer",
            "The focused tests and review passed. The proposal is published and waiting to be merged."));
        geometry.Issues.Add(new PrototypeIssue(156, "Unexpected null result from solid intersection",
            "Intersecting two adjacent solids sometimes returns null. I observed the issue after updating to the latest build.")
        {
            Author = "alex-dev",
            Label = "bug",
            PreparationGroup = "Correct adjacent solid intersection results",
            PreparedDefinition = new("Development", "Reproduce and correct the unexpected null result for adjacent solids.",
                "Identify the affected intersection path and add a focused regression test. Preserve other intersection behavior.",
                "Keep the public SolidCore contracts and use an isolated worktree.",
                ["A minimal regression case reproduces the reported null result.", "The corrected operation returns the documented result.",
                    "Focused and full verification pass.",],
                "Reviewed implementation and regression tests in a single delivery commit.", "Issue #156 · revision 1"),
        });
        geometry.Issues.Add(new PrototypeIssue(157, "Document the SolidCore verification workflow",
            "Could the project provide a short example for running a targeted verification batch?")
        {
            Author = "contributor-42",
            Label = "documentation",
            PreparedDefinition = new("Documentation", "Document how to run a targeted SolidCore verification batch.",
                "Update the existing verification guide with a reproducible command and expected evidence.",
                "Follow repository documentation conventions and preserve existing verification behavior.",
                ["The example command is verified against the repository tooling.",
                    "The guide identifies the expected output and evidence.",],
                "Reviewed documentation change through the configured delivery method.", "Issue #157 · revision 1"),
            SplitDefinitions =
            [
                new("Documentation", "Document the targeted verification command",
                    "Add a reproducible, tested command example to the existing guide.", "Follow the repository documentation conventions.",
                    ["The example command is verified against the repository tooling.",],
                    "Reviewed documentation change.", "Issue #157 · revision 1"),
                new("Documentation", "Document how to interpret verification evidence",
                    "Explain the outputs and evidence produced by the documented command.", "Preserve existing verification behavior.",
                    ["The guide identifies the expected output and evidence.",],
                    "Reviewed documentation change.", "Issue #157 · revision 1"),
            ],
        });
        geometry.Issues.Add(new PrototypeIssue(160, "Correct adjacent-solid result classification",
            "The solid intersection response should correctly classify touching faces in the same operation.")
        {
            Label = "bug",
            PreparationGroup = "Correct adjacent solid intersection results",
            PreparedDefinition = new("Development", "Correct adjacent-solid result classification.",
                "Preserve the documented touching-face behavior.", "Use the existing SolidCore contracts.",
                ["Touching faces are classified as documented.", "Existing intersection checks pass.",],
                "Reviewed candidate with targeted evidence.", "Issue #160 · revision 1"),
        });
        geometry.Issues.Add(new PrototypeIssue(161, "Clarify supported geometry import formats",
            "Document the supported input extensions in the import troubleshooting guide.")
        {
            Author = "contributor-42",
            Label = "documentation",
            PreparedDefinition = new("Documentation", "Clarify the supported input formats.",
                "Update the existing import troubleshooting guide.", "Preserve the current supported import behavior.",
                ["The guide lists the supported extensions based on the existing importer.",],
                "A reviewed documentation change.", "Issue #161 · revision 1"),
        });
        geometry.Issues.Add(new PrototypeIssue(158, "Investigate slower mesh generation",
            "Mesh generation feels slower in my workspace. I have not identified a reproducer.")
        {
            Author = "engineer",
            Label = "performance",
            Assignee = "",
        });
        geometry.Issues.Add(new PrototypeIssue(159, "Investigate an unexpected geometry import failure",
            "Import sometimes fails, but the input model and error output are missing.")
        { Author = "engineer", Label = "bug", });
        geometry.Guidance.Architecture = "Preserve the geometry library's documented SolidCore boundaries and public contracts.";
        geometry.Guidance.Verification = "Use the repository's focused geometry verification and release batch evidence.";
        geometry.Conversation.Add(new PrototypeMessage("You",
            "Review the active Geometry tasks. Prioritize work that unblocks other issues."));
        geometry.Conversation.Add(new PrototypeMessage("DevAgents",
            "The intersection investigation (T-148) blocks the regression task (T-151). The tolerance fix (T-147) awaits merge. "
            + "I suggest leaving T-153 in the backlog until its evidence is clearer."));
        geometry.Conversation.Add(new PrototypeMessage("Developer",
            "The Red tests for T-148 reproduced both intersection failures. I am implementing the Green phase."));
        geometry.Conversation.Add(new PrototypeMessage("Reviewer",
            "The candidate for T-147 passed the focused tests. My findings are available in its workflow."));

        var passenger = new PrototypeProject("Passenger", "Zaneris/Passenger", "GitHub", "main");
        passenger.Reviews.Add(new("PR #96", "Improve navigation result ordering", "contributor", "navigation-order", "main"));
        passenger.Tasks.Add(new PrototypeTask(82, "Expose a stable diagnostics result",
            "Investigate the diagnostic contract reported by Geometry.")
        { State = "Ready", });
        passenger.Tasks.Add(new PrototypeTask(86, "Improve semantic navigation error details",
            "Review the failure messages returned by semantic tools."));
        passenger.Tasks.Add(new PrototypeTask(87, "Improve workspace load progress", "Show the current solution-loading stage."));
        passenger.Conversation.Add(new PrototypeMessage("DevAgents",
            "Passenger has two tracked tasks. Issue #82 is ready for an agent and links to a reported Geometry dependency."));

        var devAgents = new PrototypeProject("DevAgents", "TedToolkit/DevAgents", "GitHub", "development");
        devAgents.Tasks.Add(new PrototypeTask(1, "Enable repository issue creation",
            "Create and reuse repository issues through the configured provider.")
        {
            State = "Completed",
            Delivery = "PR #3 · Merged",
            BranchName = "devagents/issue-1",
            Changes = "Issue creation, deduplication, and typed repository providers.",
        });
        devAgents.Tasks.Add(new PrototypeTask(2, "Implement isolated issue-to-draft delivery",
            "Plan the execution and draft delivery workflow after product review."));
        devAgents.Tasks.Add(new PrototypeTask(4, "Improve project task navigation",
            "Design and implement clearer task controls and keyboard navigation.")
        { RequiresUxDesign = true, });
        devAgents.Conversation.Add(new PrototypeMessage("DevAgents",
            "The product design review is the current priority. The implementation task remains in the backlog."));

        var manufacturing = new PrototypeProject("Factory", "gitlab.example.com/engineering/manufacturing/automation/factory",
            "GitLab", "main");
        manufacturing.Reviews.Add(new("MR !12", "Validate assembly output metadata", "engineer", "assembly-validation", "main"));
        manufacturing.Tasks.Add(new PrototypeTask(34, "Validate assembly export results",
            "Check the exported assembly against the acceptance cases.")
        { State = "Ready", });
        manufacturing.Tasks.Add(new PrototypeTask(35, "Clarify export error reporting",
            "The export dialog needs actionable error details when conversion fails.")
        { IssueAuthor = "engineer", });
        manufacturing.Tasks.Add(new PrototypeTask(36, "Verify the exported assembly metadata",
            "Check the metadata from the sample assembly export against the expected format.")
        {
            State = "Failed",
            BranchName = "devagents/issue-36",
            Activity = "Verification stopped when an expected fixture could not be loaded. The sample candidate remains available.",
        });
        passenger.Tasks.Add(new PrototypeTask(88, "Explore an alternative indexing strategy",
            "Compare the current indexing approach with a proposed alternative.")
        {
            State = "Canceled",
            IsInvestigation = true,
            Activity = "The maintainer stopped the investigation after reprioritization.",
        });
        manufacturing.Conversation.Add(new PrototypeMessage("DevAgents", "The example self-managed GitLab project has one queued task."));

        var tedToolkit = new PrototypeGroup("TedToolkit", "GitHub", "github.com", "TedToolkit", [geometry, devAgents,], []);
        tedToolkit.Conversation.Add(new PrototypeMessage("Planner",
            "Geometry has the active implementation and review work. DevAgents has one follow-up in its backlog."));
        var zaneris = new PrototypeGroup("Zaneris", "GitHub", "github.com", "Zaneris", [passenger,], []);
        var automation = new PrototypeGroup("Automation", "GitLab", "gitlab.example.com", "engineering/manufacturing/automation",
            [manufacturing,], []);
        var subgroup = new PrototypeGroup("Manufacturing", "GitLab", "gitlab.example.com", "engineering/manufacturing", [], [automation,]);
        var engineering = new PrototypeGroup("Engineering", "GitLab", "gitlab.example.com", "engineering", [], [subgroup,]);
        engineering.Conversation.Add(new PrototypeMessage("Planner",
            "The nested Manufacturing subgroup contains a queued Factory task."));
        var groups = new PrototypeGroup[] { tedToolkit, zaneris, engineering, };
        foreach (var project in groups.SelectMany(group => group.AllProjects))
        {
            foreach (var task in project.Tasks)
            {
                task.ProjectName = project.Name;
                task.ProjectRemote = project.Remote;
                AddIssueForTask(project, task);
            }

            foreach (var review in project.Reviews)
            {
                review.ProjectName = project.Name;
                review.ProjectRemote = project.Remote;
            }
        }

        return groups;
    }

    public static IReadOnlyList<PrototypeGroup> CreateLabGroups()
    {
        var project = new PrototypeProject("Experiments", "Research/Experiments", "GitHub", "main");
        project.Tasks.Add(new PrototypeTask(12, "Compare indexing strategies", "Prepare evidence for the proposed indexing approach.")
        {
            ProjectName = project.Name,
            ProjectRemote = project.Remote,
            IsInvestigation = true,
        });
        AddIssueForTask(project, project.Tasks[0]);
        project.Issues.Add(new PrototypeIssue(13, "Document indexing benchmark results",
            "Record the setup and findings for the current benchmark.")
        {
            PreparedDefinition = new("Documentation", "Document reproducible indexing benchmark setup and results.",
                "Use the existing benchmark fixture.",
                "Keep experimental results within the research repository.", ["Record commands, environment, and observed outcomes.",],
                "Reviewed benchmark report.", "Issue #13 · revision 1"),
        });
        var starter = new PrototypeProject("Starter", "Research/Starter", "GitHub", "main");
        starter.Setup.State = "Not started";
        return [new("Research", "GitHub", "github.com", "Research", [project, starter,], []),];
    }

    private static void AddIssueForTask(PrototypeProject project, PrototypeTask task)
    {
        if (task.IsInvestigation)
        {
            task.Definition = task.Definition with { Kind = "Investigation", ExpectedDelivery = "A verified investigation report.", };
        }

        var issue = new PrototypeIssue(task.Number, task.Title, task.Description)
        {
            Author = task.IssueAuthor,
            Assignee = task.IssueAssignee,
            Label = task.IssueLabel,
            Milestone = task.IssueMilestone,
            IntakeState = "Converted",
        };
        issue.Link(task, task.Description);
        project.Issues.Add(issue);
    }
}