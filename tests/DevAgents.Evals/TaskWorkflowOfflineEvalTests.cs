// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowOfflineEvalTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Planning;
using DevAgents.Agents.Review;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

namespace DevAgents.Evals;

internal sealed class TaskWorkflowOfflineEvalTests
{
    [Test]
    public async Task OfflineWorkflowGoldenSuitePassesAllEvaluatorsAsync()
    {
        var language = OutputLanguageResolver.Resolve(AppearanceLanguage.English, "en-US");
        var docDef = CreateDefinition("Documentation", ["docs/quickstart.md",]);
        var codeDef = CreateDefinition("Development", ["src/Calculator.cs", "tests/CalculatorTests.cs",]);
        var invDef = CreateDefinition("Investigation", ["src/Calculator.cs",]);
        var slice = new TaskImplementationSlice(
            1,
            "Author slice",
            "Implement slice",
            ["c1",],
            [new TaskWorkflowStage(2, "Implementation", TaskWorkflowStageKind.Implementation, []),]);

        var checks = new List<AgentEvalCheck>();

        // 1. Deterministic Profile & Branch Naming
        var docProfile = TaskWorkflowProfileClassifier.InferDefault(docDef);
        var codeProfile = TaskWorkflowProfileClassifier.InferDefault(codeDef);
        var invProfile = TaskWorkflowProfileClassifier.InferDefault(invDef);
        var branch = TaskBranchNamer.Generate(5, docProfile, "Add Quick Start Guide");
        checks.Add(new(
            "ProfileAndBranch",
            docProfile == TaskWorkflowProfile.Documentation
                && codeProfile == TaskWorkflowProfile.CodeTdd
                && invProfile == TaskWorkflowProfile.Investigation
                && branch == "docs/task-5-add-quick-start-guide",
            1.0,
            $"Profiles=({docProfile},{codeProfile},{invProfile}), Branch={branch}"));

        // 2. Role-Scoped Prompt Precision & Re-Plan Findings Propagation
        var planPrompt = TaskWorkflowPlanningPromptBuilder.Build(
            docDef,
            "## Repository Context Map\nBranch: `development`",
            language,
            TaskWorkflowProfile.Documentation,
            priorReviewFindings: "- [Blocking] `docs/quickstart.md`: Missing pause/resume section",
            diffStat: " 1 file changed, 12 insertions(+)");
        var redPrompt = CodeSlicePromptBuilder.BuildRed(
            codeDef, slice, ["tests/CalculatorTests.cs",], "## Repository Context Map", language);
        var greenPrompt = CodeSlicePromptBuilder.BuildGreen(
            codeDef, slice, ["src/Calculator.cs",], "## Repository Context Map", language, "Red failed as expected.");
        var invPrompt = InvestigationPromptBuilder.Build(invDef, "## Repository Context Map", language);
        var reviewPrompt = TaskReviewPromptBuilder.Build(
            docDef, "abc1234", "All checks passed.", "1 file changed", "+# Quickstart", "## Repository Context Map", language);

        checks.Add(new(
            "RoleScopedPrompts",
            planPrompt.Contains("Missing pause/resume section", StringComparison.Ordinal)
                && redPrompt.Contains("tests/CalculatorTests.cs", StringComparison.Ordinal)
                && greenPrompt.Contains("Red failed as expected.", StringComparison.Ordinal)
                && invPrompt.Contains("READ-ONLY", StringComparison.OrdinalIgnoreCase)
                && reviewPrompt.Contains("independent Reviewer agent", StringComparison.OrdinalIgnoreCase),
            1.0,
            "All role-scoped prompts contain required contract & boundary instructions."));

        // 3. Failure Digest Bounding & Timing Summary Markdown
        var noisyLog = string.Join('\n', Enumerable.Range(1, 50).Select(i => $"trace line {i}"))
            + "\nerror CS1002: ; expected\n";
        var digest = FailureDigestExtractor.Extract(noisyLog, null, maxLines: 5, maxChars: 400);
        var t0 = DateTimeOffset.UtcNow;
        var timingTask = new PreparedTask(
            5,
            [docDef,],
            1,
            WorkflowRevisions:
            [
                new TaskWorkflowRevision(
                    1,
                    1,
                    [
                        new TaskWorkflowStage(
                            1,
                            "Planning",
                            TaskWorkflowStageKind.Planning,
                            [
                            new TaskWorkflowAttempt(
                                1, TaskWorkflowAttemptState.Passed, TaskWorkflowActor.Agent, t0, t0.AddSeconds(15), "abc", "Planned", []),
                        ]),
                    ],
                    [],
                    TaskWorkflowProfile.Documentation),
            ]);
        var deliveryMarkdown = TaskWorkflowTimingSummary.BuildDeliveryBody(timingTask, timingTask.WorkflowRevisions![0]);
        checks.Add(new(
            "DigestAndTiming",
            digest.Contains("error CS1002", StringComparison.Ordinal)
                && !digest.Contains("trace line 1", StringComparison.Ordinal)
                && deliveryMarkdown.Contains("Workflow Timing & Stage Summary", StringComparison.Ordinal)
                && deliveryMarkdown.Contains("00:00:15", StringComparison.Ordinal),
            1.0,
            "Failure digest bounded and timing summary formatted cleanly."));

        // 4. Legacy Effort-Suffixed Model Normalization
        var model = new RuntimeModel("gemini-4-neon", "Gemini 4 Neon", ["low", "medium", "high",], "high", true);
        var snapshot = new RuntimeSnapshot(
            RuntimeKind.Gemini,
            RuntimeConnection.Connected,
            true,
            "eval@example.com",
            "Google AI",
            ObservationState.Current,
            t0,
            [model,],
            new RuntimeUsage(ObservationState.Current, t0, [], true, true),
            null);
        var evalDiag = RuntimeDispatchPolicy.Evaluate(
            snapshot, new RuntimePreference(RuntimeKind.Gemini, "gemini-4-neon-low"), isInteractive: true);
        checks.Add(new("LegacyModelNormalization", evalDiag is null, evalDiag is null ? 1.0 : 0.0, evalDiag ?? "Normalized cleanly."));

        var report = new AgentEvalReport(
            "task-workflow-offline-golden",
            checks.All(item => item.Passed),
            checks.Average(item => item.Score),
            checks);
        await Assert.That(report.Passed).IsTrue();
    }

    private static TaskDefinition CreateDefinition(string kind, IReadOnlyList<string> scope)
    {
        return new(
            1,
            kind,
            "Workflow Eval Task",
            "Verify deterministic workflow routing and prompt precision.",
            "Eval context",
            scope,
            ["Keep minimal",],
            [new TaskCriterion("c1", "Outcome met", "Deterministic proof", TaskCriterionKind.Outcome),],
            "development",
            "manual-draft",
            [],
            [],
            scope[0],
            IsManual: true);
    }
}