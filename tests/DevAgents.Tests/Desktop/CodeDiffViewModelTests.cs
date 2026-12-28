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
                ? new TaskDeliveryViewModel(null, TimeProvider.System, () => null, () => null, () => null, () => null,
                    () => Task.CompletedTask)
                : new ReviewDetailViewModel(null, _ => { });
            var renamed = new TaskDeliveryDiffFileItem(new("src/new.cs", TaskDeliveryDiffFileStatus.Renamed, 1, 1,
                PreviousPath: "src/old.cs"))
            { IsLoaded = true, };
            var added = new TaskDeliveryDiffFileItem(new("src/added.cs", TaskDeliveryDiffFileStatus.Added, 1, 0))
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
}