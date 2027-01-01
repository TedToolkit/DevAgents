// -----------------------------------------------------------------------
// <copyright file="ObservableRowsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Specialized;

using Avalonia.Collections;

using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class ObservableRowsTests
{
    [Test]
    public async Task UpdatesKeepUnchangedInstancesAndOnlyNotifyChangedRowsAsync()
    {
        var first = new Row(1, "first");
        var second = new Row(2, "second");
        var rows = new AvaloniaList<Row>() { first, second, };
        var events = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, args) => events.Add(args.Action);
        bool Apply(params Row[] next)
        {
            return ObservableRows.Reconcile(rows, next, item => item.Id, static (left, right) => left == right);
        }

        await Assert.That(Apply(first with { }, second with { })).IsFalse();
        await Assert.That(events.Count).IsEqualTo(0);
        var updated = second with { Text = "partial answer", };
        await Assert.That(Apply(first with { }, updated)).IsTrue();
        await Assert.That(events.Single()).IsEqualTo(NotifyCollectionChangedAction.Replace);
        await Assert.That(rows[0]).IsSameReferenceAs(first);
        await Assert.That(rows[1]).IsSameReferenceAs(updated);
        var third = new Row(3, "third");
        Apply(first, updated, third);
        await Assert.That(events[^1]).IsEqualTo(NotifyCollectionChangedAction.Add);
        Apply(third, first with { }, updated);
        await Assert.That(events[^1]).IsEqualTo(NotifyCollectionChangedAction.Move);
        Apply(third, first);
        await Assert.That(events[^1]).IsEqualTo(NotifyCollectionChangedAction.Remove);
        Apply(third, second, first);
        await Assert.That(rows[2]).IsSameReferenceAs(first);
        await Assert.That(rows[1]).IsSameReferenceAs(second);
        await Assert.That(events.Contains(NotifyCollectionChangedAction.Reset)).IsFalse();
        await Assert.That(Apply()).IsTrue();
        await Assert.That(rows.Count).IsEqualTo(0);
        await Assert.That(Apply()).IsFalse();
    }

    [Test]
    public async Task ReorderingAndRemovingOneOfTwoMatchingKeysDoesNotLeaveAnExtraRowAsync()
    {
        var first = new Row(1, "first");
        var second = new Row(2, "second");
        var rows = new AvaloniaList<Row>() { first, first with { Text = "duplicate", }, second, };

        var changed = ObservableRows.Reconcile(rows, [second, first,], item => item.Id, static (left, right) => left == right);

        await Assert.That(changed).IsTrue();
        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert.That(rows[0]).IsSameReferenceAs(second);
        await Assert.That(rows[1]).IsSameReferenceAs(first);
    }

    private sealed record Row(int Id, string Text);
}