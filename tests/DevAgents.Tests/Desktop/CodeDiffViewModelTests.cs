// -----------------------------------------------------------------------
// <copyright file="CodeDiffViewModelTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Tests;

internal sealed class CodeDiffViewModelTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task BothViewersNavigateFilteredFilesAndKeepRenameRulesAsync(bool task)
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            CodeDiffViewModel viewer = task
                ? CreateTaskViewer()
                : new ReviewDetailViewModel(null, _ => { });
            var renamed = new CodeDiffFileItem(new("src/new.cs", TaskDeliveryDiffFileStatus.Renamed, 1, 1,
                PreviousPath: "src/old.cs"))
            { IsLoaded = true, };
            var added = new CodeDiffFileItem(new("src/added.cs", TaskDeliveryDiffFileStatus.Added, 1, 0))
            { IsLoaded = true, };
            viewer.DiffFiles = [renamed, added,];
            viewer.DiffFilterText = "src/";
            await Assert.That(viewer.SelectedDiffFile).IsSameReferenceAs(renamed);
            viewer.SelectNextDiffFileCommand.Execute(null);
            await Assert.That(viewer.SelectedTreeFilePath).IsEqualTo(added.Path);
            viewer.SelectNextDiffFileCommand.Execute(null);
            await Assert.That(viewer.SelectedDiffFile).IsSameReferenceAs(added);
            viewer.SelectPreviousDiffFileCommand.Execute(null);
            await Assert.That(viewer.SelectedDiffFile).IsSameReferenceAs(renamed);

            viewer.DiffFilterText = "old.cs";
            await Assert.That(viewer.FilteredDiffFiles.Count).IsEqualTo(task ? 1 : 0);
            viewer.DiffFilterText = "missing";
            await Assert.That(viewer.FileTreeItems).IsEmpty();
            await Assert.That(viewer.SelectedDiffFile).IsNull();
            viewer.SelectTreeFileCommand.Execute(new CodeDiffFileTreeItem("added.cs", added.Path, false));
            await Assert.That(viewer.DiffFilterText).IsEmpty();
            await Assert.That(viewer.SelectedDiffFile).IsSameReferenceAs(added);
            await Assert.That(viewer.FileTreeItems.Single().Children.Count).IsEqualTo(2);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task ChangingTaskFilterBeforeTheNextBatchDiscardsPendingFilesAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var viewer = CreateTaskViewer();
            viewer.DiffFiles = Enumerable.Range(1, 21)
                .Select(i => new CodeDiffFileItem(new($"src/File{i}.cs", TaskDeliveryDiffFileStatus.Added, 1, 0)) { IsLoaded = true, })
                .ToArray();

            viewer.DiffFilterText = "src/";
            var firstBatchCount = viewer.FilteredDiffFiles.Count;
            viewer.DiffFilterText = "File1.cs";

            // Let the pending batch resume on the dispatcher after the filter changes.
            await Task.Delay(40).ConfigureAwait(true);
            await Assert.That(firstBatchCount).IsEqualTo(20);
            await Assert.That(viewer.FilteredDiffFiles.Single()).IsSameReferenceAs(viewer.DiffFiles[0]);
            await Assert.That(viewer.SelectedTreeFilePath).IsEqualTo("src/File1.cs");
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static TaskDeliveryViewModel CreateTaskViewer()
    {
        return new(null, TimeProvider.System, () => null, () => null, () => null, () => null, () => Task.CompletedTask);
    }
}