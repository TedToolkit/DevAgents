// -----------------------------------------------------------------------
// <copyright file="PrepareOfflineEvalTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Prepare;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Evals;

internal sealed class PrepareOfflineEvalTests
{
    [Test]
    public async Task OfflinePrepareGoldenSuitePassesAllEvaluatorsAsync()
    {
        var reports = new List<AgentEvalReport>()
        {
            PrepareEvaluationRunner.Evaluate(
                "lang-zh-cn-single",
                [
                    PrepareEvalCases.MakeTask(
                        1,
                        "在项目设置中支持输出语言与 Agent 角色分配",
                        "允许用户按作用域配置 AI 输出语言以及默认与 Prepare Agent 的提供方、模型和思考深度。",
                        "当前界面已支持多语言，但 Prepare 生成的 Task 尚未与选定语言对齐。",
                        ["在作用域设置中新增输出语言继承选项", "新增默认与 Prepare Agent 角色分配控件",],
                        ["保留向后兼容的 JSON 序列化格式",],
                        [new("AC-1", "设置页可以保存并继承输出语言与 Agent 分配", "运行 ScopeAgentSettingsTests 验证通过"),],
                        "更新后的作用域设置存储、解析器与 Desktop Settings 页面",
                        [101,]),
                ],
                [101,],
                PrepareEvalCases.Chinese(),
                TaskPreparationGranularity.Auto,
                expectConfirmationItems: false,
                expectedTaskCount: 1),

            PrepareEvaluationRunner.Evaluate(
                "lang-en-us-one-per-issue",
                [
                    PrepareEvalCases.MakeTask(
                        2,
                        "Add non-blocking Prepare queue badge in status bar",
                        "Display running and waiting Prepare batch counts in the bottom status bar.",
                        "Users should be able to continue browsing Issues while preparation runs in the background.",
                        ["Expose PreparationQueueSnapshot from ITaskService", "Render progress pill in MainWindow footer",],
                        ["Do not block the UI thread",],
                        [new("AC-1", "Status bar reflects active and waiting Prepare counts", "Verify via Desktop tests"),],
                        "Status bar queue indicator and flyout cancellation",
                        [201,]),
                    PrepareEvalCases.MakeTask(
                        3,
                        "Add Task completeness validation stage",
                        "Validate edited or unconfirmed Tasks before entering planning execution.",
                        "Human edits or ambiguous Issues can leave definitions incomplete.",
                        ["Run deterministic Layer 1 checks", "Run read-only AI Layer 2 checks when needed",],
                        ["Reuse cached Prepare proof when Revision 1 is unchanged",],
                        [new("AC-2", "Incomplete Tasks bounce back to NeedsConfirmation", "Verify via TaskPreparationService tests"),],
                        "Validation stage implementation and evidence recording",
                        [202,]),
                ],
                [201, 202,],
                PrepareEvalCases.English(),
                TaskPreparationGranularity.OnePerIssue,
                expectConfirmationItems: false,
                expectedTaskCount: 2),

            PrepareEvaluationRunner.Evaluate(
                "lang-ja-jp-merge-into-one",
                [
                    PrepareEvalCases.MakeTask(
                        4,
                        "準備キューの表示とキャンセル機能を統合する",
                        "バックグラウンドの準備ジョブ数とキャンセル操作をひとつのタスクとして実装する。",
                        "複数の関連イシューをまとめて処理する必要がある。",
                        ["準備キューの状態スナップショットを公開する", "フッターに待機件数を表示する",],
                        ["既存のタスク状態を破壊しないこと",],
                        [new("AC-1", "待機中および実行中のジョブ件数が正しく表示される", "自動テストで確認する"),],
                        "統合された準備キュー UI とサービス実装",
                        [301, 302,]),
                ],
                [301, 302,],
                PrepareEvalCases.Japanese(),
                TaskPreparationGranularity.MergeIntoOne,
                expectConfirmationItems: false,
                expectedTaskCount: 1),

            PrepareEvaluationRunner.Evaluate(
                "imperfect-task-needs-confirmation",
                [
                    PrepareEvalCases.MakeTask(
                        5,
                        "支持按项目覆盖任务清理策略",
                        "允许项目设置中配置已完成任务的清理时机，具体保留天数待确认。",
                        "Issue 中未明确说明默认保留天数以及是否立即删除本地分支。",
                        ["增加清理策略配置字段", "在后台调度器中应用清理规则",],
                        ["不可误删未合并分支",],
                        [new("AC-1", "可配置项目级清理策略并安全执行", "通过单元测试验证保留规则"),],
                        "项目级清理策略配置与安全清理逻辑",
                        [401,],
                        confirmationItems:
                        [
                            new("未完成或已取消的任务默认保留多少天？",
                                "暂按 7 天作为默认保留周期",
                                "Scope / Cleanup Policy",
                                401),
                        ]),
                ],
                [401,],
                PrepareEvalCases.Chinese(),
                TaskPreparationGranularity.Auto,
                expectConfirmationItems: true,
                expectedTaskCount: 1),
        };

        await WriteScorecardAsync(reports).ConfigureAwait(false);

        foreach (var report in reports)
        {
            await Assert.That(report.Passed).IsTrue();
        }
    }

    [Test]
    public async Task OfflineEvaluatorsCatchLanguageAndGranularityViolationsAsync()
    {
        var englishTask = PrepareEvalCases.MakeTask(
            1,
            "English title",
            "Implement settings panel in English only.",
            "Context in English.",
            ["Add English setting row",],
            ["Preserve existing behavior",],
            [new("AC-1", "Settings save cleanly", "Unit test passes"),],
            "Updated settings UI",
            [10,]);
        var wrongLang = LanguageComplianceEvaluator.Evaluate(englishTask.Current, PrepareEvalCases.Chinese());
        await Assert.That(wrongLang.Passed).IsFalse();

        var wrongGranularity = GranularityComplianceEvaluator.Evaluate(
            [englishTask,],
            [10, 11,],
            TaskPreparationGranularity.OnePerIssue);
        await Assert.That(wrongGranularity.Passed).IsFalse();

        var prompt = PreparePromptBuilder.BuildBatchPrompt(
            "development",
            PrepareEvalCases.Chinese(),
            TaskPreparationGranularity.OnePerIssue,
            "{}");
        await Assert.That(prompt).Contains("Simplified Chinese (zh-CN)");
        await Assert.That(prompt).Contains("ONE_PER_ISSUE");
        await Assert.That(prompt).Contains("confirmationItems");
    }

    private static async Task WriteScorecardAsync(IReadOnlyList<AgentEvalReport> reports)
    {
        var root = FindRepositoryRoot();
        var dir = Path.Combine(root, "artifacts", "evals");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "prepare-offline-eval.md");
        var sb = new StringBuilder();
        sb.AppendLine("# Prepare Agent Offline Eval Scorecard")
            .AppendLine()
            .AppendLine("| Case | Passed | Score | Checks |")
            .AppendLine("| --- | --- | --- | --- |");
        foreach (var report in reports)
        {
            var summary = string.Join("; ", report.Checks.Select(c => $"{c.Name}: {(c.Passed ? "PASS" : "FAIL")}"));
            sb.AppendLine(CultureInfo.InvariantCulture, $"| `{report.CaseId}` | {report.Passed} | {report.OverallScore:P0} | {summary} |");
        }

        await File.WriteAllTextAsync(path, sb.ToString()).ConfigureAwait(false);
    }

    private static string FindRepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "DevAgents.slnx")))
        {
            root = root.Parent ?? throw new DirectoryNotFoundException("Repository root not found.");
        }

        return root.FullName;
    }
}