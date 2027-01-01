// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class TaskDeliveryArtifactTests
{
#if DEBUG
    [Test]
    public async Task TrialLinksAreIndependentAndExpireWithTheirOwnerAsync()
    {
        using var lifetime = new CancellationTokenSource();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var visits = new List<int>();
        var active = true;
        var a = DeliveryTrial.ListenAsync(first, () =>
        {
            visits.Add(1);
            return Task.FromResult(active);
        }, lifetime.Token);
        var b = DeliveryTrial.ListenAsync(second, () =>
        {
            visits.Add(2);
            return Task.FromResult(true);
        }, lifetime.Token);
        try
        {
            var wrong = Guid.ParseExact(first.ToString("N")[..12] + new string('0', 20), "N");
            await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(wrong).ConfigureAwait(false)).IsFalse();
            await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(second).ConfigureAwait(false)).IsTrue();
            await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(first).ConfigureAwait(false)).IsTrue();
            active = false;
            await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(first).ConfigureAwait(false)).IsFalse();
            await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(second).ConfigureAwait(false)).IsTrue();
            await Assert.That(string.Join(",", visits)).IsEqualTo("2,1,1,2");
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(a, b).ConfigureAwait(false);
        }

        await Assert.That(await Desktop.Views.MainWindow.ReturnToOwnerAsync(second).ConfigureAwait(false)).IsFalse();
    }
#endif

    [Test]
    public async Task TrialRequiresMatchingRevisionPlatformAndCompletePublishAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new FileTaskDeliveryArtifactStore();
        var output = store.PrepareVerificationDirectory(fixture.Checkout, 7);
        var paths = new string[]
        {
            Path.GetFileName(DeliveryTrial.Executable), "DevAgents.dll", "DevAgents.runtimeconfig.json", "DevAgents.deps.json",
            "samples/desktop/notebook.json", "samples/workspace/Notebook/example.txt", "helper.exe",
        };
        var inventory = new List<string>() { "revision", RuntimeInformation.RuntimeIdentifier, };
        foreach (var name in paths)
        {
            var file = Path.Combine(output, DeliveryTrial.PREFIX, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var bytes = "MZ00"u8.ToArray();
            await File.WriteAllBytesAsync(file, bytes).ConfigureAwait(false);
            inventory.Add($"{Convert.ToHexString(SHA256.HashData(bytes))} {name}");
        }

        var marker = Path.Combine(output, DeliveryTrial.INVENTORY);
        await File.WriteAllLinesAsync(marker, inventory).ConfigureAwait(false);
        var bundle = (await store.StageAsync(fixture.Checkout, 7, null, fixture.Checkout, output, null, "revision", 24,
            CancellationToken.None).ConfigureAwait(false))!;
        var previews = await store.ReadPreviewsAsync(fixture.Checkout, 7, bundle, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(previews.Single().RelativePath).IsEqualTo(DeliveryTrial.Executable);
        await Assert.That(previews.Single().Caption!).Contains("revision");
        await Assert.That(() => DeliveryTrial.Validate(bundle, [.. inventory.Skip(1),])).Throws<InvalidOperationException>();
        await Assert.That(() => DeliveryTrial.Validate(bundle, ["revision", "unsupported", "test",])).Throws<InvalidOperationException>();
        await Assert.That(() => DeliveryTrial.Validate(bundle, [.. inventory.SkipLast(1),])).Throws<InvalidOperationException>();
        await Assert.That(() => FileTaskDeliveryArtifactStore.PrepareIsolatedLaunchAsync(
            fixture.Checkout, 7, bundle, DeliveryTrial.PREFIX + "helper.exe", CancellationToken.None)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task LaunchUsesTheSelectedTargetAndTaskBundleAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new FileTaskDeliveryArtifactStore();
        var bundles = new List<TaskDeliveryArtifactSummary>();
        var app = OperatingSystem.IsWindows() ? "app.exe" : "app";
        for (var id = 1; id <= 2; id++)
        {
            var output = store.PrepareVerificationDirectory(fixture.Checkout, id);
            foreach (var target in new[] { "first", "second", })
            {
                var file = Path.Combine(Directory.CreateDirectory(Path.Combine(output, target)).FullName, app);
                byte[] header = OperatingSystem.IsMacOS() ? [0xcf, 0xfa, 0xed, 0xfe,] : [0x7f, 69, 76, 70,];
                if (OperatingSystem.IsWindows())
                {
                    header = new byte[] { 77, 90, 0, 0, };
                }

                await File.WriteAllBytesAsync(file, header).ConfigureAwait(false);
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                }
            }

            await File.WriteAllTextAsync(Path.Combine(output, "runtime.txt"), $"build-{id}").ConfigureAwait(false);
            var bundle = await store.StageAsync(fixture.Checkout, id, null, fixture.Checkout, output, null, $"v{id}", 24,
                CancellationToken.None).ConfigureAwait(false);
            bundles.Add(bundle!);
        }

        foreach (var id in new[] { 2, 1, })
        {
            var bundle = bundles[id - 1];
            var previews = await store.ReadPreviewsAsync(fixture.Checkout, id, bundle, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(previews.Count(item => item.CanRun)).IsEqualTo(2);
            var selected = id == 1 ? "first" : "second";
            await Assert.That(() => FileTaskDeliveryArtifactStore.PrepareIsolatedLaunchAsync(fixture.Checkout, 3 - id, bundle,
                $"{selected}/{app}", CancellationToken.None)).Throws<InvalidOperationException>();

            var (launch, copy) = await FileTaskDeliveryArtifactStore.PrepareIsolatedLaunchAsync(
                fixture.Checkout, id, bundle, $"{selected}/{app}", CancellationToken.None).ConfigureAwait(false);
            try
            {
                await Assert.That(launch.FileName).IsEqualTo(Path.Combine(copy.FullName, selected, app));
                await Assert.That(launch.WorkingDirectory).IsEqualTo(Path.GetDirectoryName(launch.FileName));
                await Assert.That(launch.UseShellExecute).IsFalse();
                var next = Directory.CreateDirectory(store.PrepareVerificationDirectory(fixture.Checkout, id));
                await File.WriteAllTextAsync(Path.Combine(next.FullName, "runtime.txt"), "replacement").ConfigureAwait(false);
                _ = await store.StageAsync(fixture.Checkout, id, null, fixture.Checkout, next.FullName, null, "replacement", 24,
                    CancellationToken.None).ConfigureAwait(false);
                await Assert.That(File.Exists(launch.FileName)).IsTrue();
                var content = await File.ReadAllTextAsync(Path.Combine(copy.FullName, "runtime.txt")).ConfigureAwait(false);
                await Assert.That(content).IsEqualTo($"build-{id}");
                await Assert.That(() => FileTaskDeliveryArtifactStore.PrepareIsolatedLaunchAsync(
                    fixture.Checkout, id, bundle, $"{selected}/{app}", CancellationToken.None)).Throws<InvalidOperationException>();
            }
            finally
            {
                copy.Delete(recursive: true);
            }
        }
    }

    [Test]
    public async Task PreviewRejectsStaleOrModifiedArtifactsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new FileTaskDeliveryArtifactStore();
        var stale = store.PrepareVerificationDirectory(fixture.Checkout, 1);
        Directory.CreateDirectory(stale);
        await File.WriteAllTextAsync(Path.Combine(stale, "failed.exe"), "old").ConfigureAwait(false);
        var output = store.PrepareVerificationDirectory(fixture.Checkout, 1);
        Directory.CreateDirectory(output);
        await Assert.That(File.Exists(Path.Combine(output, "failed.exe"))).IsFalse();
        var sample = Path.Combine(output, "example.http");
        await File.WriteAllTextAsync(sample, "GET /v1").ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(output, "after.png"), new byte[] { 1, 2, 3, }).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(output, "after.png.txt"), "Focus stays on Save.").ConfigureAwait(false);
        var first = await store.StageAsync(fixture.Checkout, 1, null, fixture.Checkout, output, null, "abc", 24, CancellationToken.None)
            .ConfigureAwait(false);
        var preview = await store.ReadPreviewsAsync(fixture.Checkout, 1, first!, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(preview.Single(item => item.Image.IsEmpty).Example).IsEqualTo("GET /v1");
        await Assert.That(preview.Single(item => !item.Image.IsEmpty).Caption).IsEqualTo("Focus stays on Save.");

        await File.WriteAllTextAsync(sample, "GET /v2").ConfigureAwait(false);
        var second = await store.StageAsync(fixture.Checkout, 1, null, fixture.Checkout, output, null, "def", 24, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(() => store.ReadPreviewsAsync(fixture.Checkout, 1, first!, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await File.WriteAllTextAsync(Path.Combine(second!.StorageDirectory, "example.http"), "GET /v3").ConfigureAwait(false);
        await Assert.That(() => store.ReadPreviewsAsync(fixture.Checkout, 1, second, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(() => store.RunBuildAsync(fixture.Checkout, 1, second, "../app.exe", "", null, CancellationToken.None))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task StageCollectsVerificationOutputsAndGlobsAndReplacesOnReworkAsync()
    {
        using var fixture = new WorkspaceFixture();
        var clock = new MutableTimeProvider(new(2026, 12, 28, 8, 0, 0, TimeSpan.Zero));
        var store = new FileTaskDeliveryArtifactStore(clock);

        var worktree = Path.Combine(fixture.Checkout, ".devagents", "worktrees", "wt-task-1");
        var publishDir = Path.Combine(worktree, "artifacts", "publish");
        var verifyTempDir = Path.Combine(fixture.Checkout, ".devagents", "deliveries", "tmp-task-1");
        Directory.CreateDirectory(publishDir);
        Directory.CreateDirectory(verifyTempDir);

        await File.WriteAllBytesAsync(Path.Combine(publishDir, "app.exe"), new byte[1024]).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(verifyTempDir, "tests.trx"), "<TestRun />").ConfigureAwait(false);

        var options = new ProjectDeliveryArtifactOptions(
            Enabled: true,
            IncludePatterns: ["artifacts/publish/**",],
            MaxSizeMegabytes: 10);

        var staged = await store.StageAsync(
            fixture.Checkout,
            taskId: 1,
            options,
            worktree,
            verifyTempDir,
            baseCommitSha: null,
            candidateCommitSha: null,
            retentionHours: 24,
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(staged).IsNotNull();
        await Assert.That(staged!.FileCount).IsEqualTo(2);
        await Assert.That(staged.TotalSizeBytes).IsGreaterThan(1024L);
        await Assert.That(staged.IsCleaned).IsFalse();
        await Assert.That(staged.ExpiresAt).IsEqualTo(clock.GetUtcNow().AddHours(24));
        await Assert.That(staged.Entries!.Any(e => e.Category == TaskDeliveryArtifactCategory.CompiledOutput)).IsTrue();
        await Assert.That(staged.Entries!.Any(e => e.Category == TaskDeliveryArtifactCategory.VerificationReport)).IsTrue();

        // Simulate rework: old file removed from worktree, new file produced; TTL resets.
        File.Delete(Path.Combine(publishDir, "app.exe"));
        await File.WriteAllBytesAsync(Path.Combine(publishDir, "app-v2.zip"), new byte[2048]).ConfigureAwait(false);
        clock.Advance(TimeSpan.FromHours(10));

        var restaged = await store.StageAsync(
            fixture.Checkout,
            taskId: 1,
            options,
            worktree,
            verificationArtifactsDir: null,
            baseCommitSha: null,
            candidateCommitSha: null,
            retentionHours: 24,
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(restaged).IsNotNull();
        await Assert.That(restaged!.FileCount).IsEqualTo(1);
        await Assert.That(restaged.TotalSizeBytes).IsEqualTo(2048L);
        await Assert.That(restaged.ExpiresAt).IsEqualTo(clock.GetUtcNow().AddHours(24));
        await Assert.That(File.Exists(Path.Combine(restaged.StorageDirectory, "artifacts", "publish", "app.exe"))).IsFalse();
    }

    [Test]
    public async Task EnforcesPerTaskSizeCapWithDiagnosticWarningAsync()
    {
        using var fixture = new WorkspaceFixture();
        var store = new FileTaskDeliveryArtifactStore(TimeProvider.System);
        var worktree = Path.Combine(fixture.Checkout, "wt");
        var outDir = Path.Combine(worktree, "out");
        Directory.CreateDirectory(outDir);

        // 2 MB > 1 MB cap
        await File.WriteAllBytesAsync(Path.Combine(outDir, "large.zip"), new byte[2 * 1024 * 1024]).ConfigureAwait(false);

        var staged = await store.StageAsync(
            fixture.Checkout,
            taskId: 2,
            new ProjectDeliveryArtifactOptions(Enabled: true, IncludePatterns: ["out/**",], MaxSizeMegabytes: 1),
            worktree,
            verificationArtifactsDir: null,
            baseCommitSha: null,
            candidateCommitSha: null,
            retentionHours: 24,
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(staged).IsNotNull();
        await Assert.That(staged!.FileCount).IsEqualTo(0);
        await Assert.That(staged.StagingWarning).IsNotNull();
        await Assert.That(staged.StagingWarning!).Contains("size cap");
    }

    [Test]
    public async Task SweepEnforcesReviewedTtlPinnedAndLruQuotaWithLockedFileResilienceAsync()
    {
        using var fixture = new WorkspaceFixture();
        var clock = new MutableTimeProvider(new(2026, 12, 28, 0, 0, 0, TimeSpan.Zero));
        var store = new FileTaskDeliveryArtifactStore(clock);

        static PreparedTask MakeTask(int id, TaskDeliveryArtifactSummary summary)
        {
            var def = new TaskDefinition(1, "Title", "Development", "Obj", "Ctx", [], [], [], "development", "", [], [], "");
            var del = new TaskDeliveryRecord($"b-{id}", $"wt-{id}", TaskDeliveryMode.DirectCommit, Artifacts: summary);
            return new(id, [def,], Delivery: del);
        }

        async Task<TaskDeliveryArtifactSummary> StageOneAsync(int id, int sizeBytes, DateTimeOffset? reviewedAt = null, bool pinned = false)
        {
            var src = Path.Combine(fixture.Checkout, $"src-{id}");
            Directory.CreateDirectory(src);
            await File.WriteAllBytesAsync(Path.Combine(src, $"pkg-{id}.zip"), new byte[sizeBytes]).ConfigureAwait(false);
            var summary = await store.StageAsync(
                fixture.Checkout, id, null, src, src, null, null, retentionHours: 24, CancellationToken.None)
                .ConfigureAwait(false);
            return summary! with { ReviewedAt = reviewedAt, IsPinned = pinned, };
        }

        // Task 10: reviewed, should clean immediately when CleanImmediately is set
        var s10 = await StageOneAsync(10, 600_000, reviewedAt: clock.GetUtcNow()).ConfigureAwait(false);

        // Task 11: pinned, must survive both TTL and LRU quota
        var s11 = await StageOneAsync(11, 800_000, pinned: true).ConfigureAwait(false);

        // Task 12: unreviewed, 700 KB
        var s12 = await StageOneAsync(12, 700_000).ConfigureAwait(false);

        // Task 13: unreviewed, 700 KB (staged slightly later -> newer than 12)
        clock.Advance(TimeSpan.FromMinutes(10));
        var s13 = await StageOneAsync(13, 700_000).ConfigureAwait(false);

        // Lock Task 10's file to verify Windows-like locked file resilience
        TaskDeliveryArtifactSummary task10AfterFirstSweep;
        var lockedPath = Path.Combine(s10.StorageDirectory, "pkg-10.zip");
        var lockStream = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None);
        await using (lockStream.ConfigureAwait(false))
        {
            var firstSweep = await store.SweepAsync(
                fixture.Checkout,
                [MakeTask(10, s10), MakeTask(11, s11), MakeTask(12, s12), MakeTask(13, s13),],
                retentionHours: 24,
                DeliveryReviewCleanupAction.CleanImmediately,
                quotaMegabytes: 1, // 1 MB quota -> 12 (700KB) + 13 (700KB) = 1.4MB > 1MB -> 12 evicted
                CancellationToken.None).ConfigureAwait(false);

            task10AfterFirstSweep = firstSweep[10];
            if (OperatingSystem.IsWindows())
            {
                await Assert.That(task10AfterFirstSweep.IsCleaned).IsFalse();
                await Assert.That(task10AfterFirstSweep.StagingWarning).IsNotNull();
            }
            else
            {
                await Assert.That(task10AfterFirstSweep.IsCleaned).IsTrue();
                await Assert.That(task10AfterFirstSweep.CleanupReason).IsEqualTo(TaskDeliveryArtifactCleanupReason.Reviewed);
            }

            await Assert.That(firstSweep.ContainsKey(11)).IsFalse();
            await Assert.That(firstSweep[12].IsCleaned).IsTrue();
            await Assert.That(firstSweep[12].CleanupReason).IsEqualTo(TaskDeliveryArtifactCleanupReason.QuotaExceeded);
            await Assert.That(firstSweep.ContainsKey(13)).IsFalse();
        }

        // Release lock and advance past 24h -> Task 10 (on Windows) and 13 clean, Task 11 remains pinned
        clock.Advance(TimeSpan.FromHours(25));
        var secondSweep = await store.SweepAsync(
            fixture.Checkout,
            [MakeTask(10, task10AfterFirstSweep), MakeTask(11, s11), MakeTask(13, s13),],
            retentionHours: 24,
            DeliveryReviewCleanupAction.CleanImmediately,
            quotaMegabytes: 1,
            CancellationToken.None).ConfigureAwait(false);

        if (OperatingSystem.IsWindows())
        {
            await Assert.That(secondSweep[10].IsCleaned).IsTrue();
            await Assert.That(secondSweep[10].CleanupReason).IsEqualTo(TaskDeliveryArtifactCleanupReason.Reviewed);
        }

        await Assert.That(secondSweep[13].IsCleaned).IsTrue();
        await Assert.That(secondSweep[13].CleanupReason).IsEqualTo(TaskDeliveryArtifactCleanupReason.Expired);
        await Assert.That(secondSweep.ContainsKey(11)).IsFalse();
    }

    [Test]
    public async Task LegacyTaskDeliveryRecordWithoutNewFieldsDeserializesCleanlyAsync()
    {
        const string legacyJson = """
            {
              "schemaVersion": 3,
              "workspaceId": "00000000-0000-0000-0000-000000000001",
              "project": {
                "provider": "GitHub",
                "apiBaseUri": "https://github.com/",
                "repositoryId": 1
              },
              "revision": 1,
              "preparations": [],
              "inventories": [],
              "issueSnapshots": [],
              "tasks": [
                {
                  "id": 1,
                  "revisions": [
                    {
                      "revision": 1,
                      "title": "Legacy",
                      "kind": "Development",
                      "objective": "Obj",
                      "context": "Ctx",
                      "scope": [],
                      "constraints": [],
                      "acceptanceCriteria": [],
                      "targetBranch": "development",
                      "deliverable": "",
                      "sources": [],
                      "prerequisites": [],
                      "planningRevision": ""
                    }
                  ],
                  "delivery": {
                    "branchName": "feat/legacy",
                    "worktreePath": "C:/wt",
                    "mode": "PullRequest",
                    "isDraft": false,
                    "state": "merged",
                    "lastCommitSha": "abc1234",
                    "totalDurationSeconds": 12.5
                  }
                }
              ]
            }
            """;

        var data = JsonSerializer.Deserialize(legacyJson, TaskProjectJsonContext.Default.TaskProjectData);
        await Assert.That(data).IsNotNull();
        await Assert.That(data!.Tasks[0].Delivery).IsNotNull();
        await Assert.That(data.Tasks[0].Delivery!.Artifacts).IsNull();
        await Assert.That(data.Tasks[0].Delivery!.DiffFilesChanged).IsNull();
    }

    [Test]
    public async Task DeliveryScopeSettingsInheritAndValidateAsync()
    {
        using var fixture = new WorkspaceFixture();
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var projectStateId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;

        var workspaceScope = new WorkspaceSettingsScope(fixture.Root);
        await fixture.Service.UpdateScopeSettingsAsync(
            workspaceScope,
            new WorkspaceScopeOverrides(
                DefaultDeliveryDetailLevel: DeliveryDetailLevel.Details,
                DeliveryArtifactRetentionHours: 48,
                DeliveryReviewCleanupAction: DeliveryReviewCleanupAction.CleanAfterDelay,
                DeliveryArtifactQuotaMegabytes: 4096),
            CancellationToken.None).ConfigureAwait(false);

        var projectScope = new WorkspaceSettingsScope(
            fixture.Root,
            project.Provider,
            RepositoryIdentity.ServerLabel(project.Provider, project.ApiBaseUri),
            "TedToolkit",
            projectStateId,
            project);
        var inherited = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false);

        await Assert.That(inherited.Effective.DefaultDeliveryDetailLevel).IsEqualTo(DeliveryDetailLevel.Details);
        await Assert.That(inherited.Effective.DeliveryArtifactRetentionHours).IsEqualTo(48);
        await Assert.That(inherited.Effective.DeliveryReviewCleanupAction).IsEqualTo(DeliveryReviewCleanupAction.CleanAfterDelay);
        await Assert.That(inherited.Effective.DeliveryArtifactQuotaMegabytes).IsEqualTo(4096);

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.UpdateScopeSettingsAsync(
            workspaceScope,
            new WorkspaceScopeOverrides(DeliveryArtifactRetentionHours: -1),
            CancellationToken.None));

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.UpdateScopeSettingsAsync(
            workspaceScope,
            new WorkspaceScopeOverrides(DeliveryArtifactQuotaMegabytes: -5),
            CancellationToken.None));
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public override DateTimeOffset GetUtcNow()
        {
            return _now;
        }

        public void Advance(in TimeSpan delta)
        {
            _now += delta;
        }
    }
}