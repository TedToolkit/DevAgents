// -----------------------------------------------------------------------
// <copyright file="IssueDesktopTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Projects;
using DevAgents.Desktop;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class IssueDesktopTests
{
    private static readonly int[] _referenceWidths = [470, 355, 600,];

    [Test]
    public async Task RecycledTitlesRefreshTextWithoutLeakingInlineFormattingAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var title = new MarkdownTitle() { Markdown = "**Old** with `code` and [one](https://example.org)", };
            var window = new Window() { Content = title, };
            window.Show();
            try
            {
                var first = (Span)title.Inlines![0];
                var run = (Run)first.Inlines[0];
                title.Markdown = "**New** with `value` and [two](https://example.org)";
                await Assert.That(title.Inlines[0]).IsSameReferenceAs(first);
                await Assert.That(first.Inlines[0]).IsSameReferenceAs(run);
                await Assert.That(run.Text).IsEqualTo("New");
                await Assert.That(title.Inlines.Text).IsEqualTo("New with value and two");
                title.Markdown = "*Italic* &amp; ~~removed~~";
                await Assert.That(title.Inlines[0].FontStyle).IsEqualTo(FontStyle.Italic);
                await Assert.That(title.Inlines[0].FontWeight).IsEqualTo(FontWeight.Normal);
                await Assert.That(title.Inlines.Text).IsEqualTo("Italic & removed");
                await Assert.That(title.Inlines[^1].TextDecorations).IsSameReferenceAs(TextDecorations.Strikethrough);
                title.Markdown = "[link](https://example.org)";
                await Assert.That(title.Inlines[0].FontStyle).IsEqualTo(FontStyle.Normal);
                await Assert.That(title.Inlines[0].TextDecorations).IsSameReferenceAs(TextDecorations.Underline);
                title.Markdown = "**bold**";
                await Assert.That(title.Inlines[0].TextDecorations).IsNull();
                title.Markdown = "`code`";
                await Assert.That(title.Inlines[0].IsSet(Run.FontFamilyProperty)).IsTrue();
                var code = new Typeface(title.Inlines[0].FontFamily);
                await Assert.That(code.GlyphTypeface.FamilyName).IsEqualTo("Maple Mono Normal NL CN");
                title.Markdown = "<https://example.org>";
                await Assert.That(title.Inlines[0].IsSet(Run.FontFamilyProperty)).IsFalse();
                await Assert.That(title.Inlines[0].TextDecorations).IsSameReferenceAs(TextDecorations.Underline);
                title.Markdown = "plain";
                await Assert.That(title.Inlines[0].IsSet(Run.TextDecorationsProperty)).IsFalse();
                await Assert.That(title.Inlines.Count).IsEqualTo(1);
                await Assert.That(((Run)title.Inlines[0]).Text).IsEqualTo("plain");
                title.Markdown = null;
                await Assert.That(title.Inlines.Text).IsEqualTo("");
                return true;
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task IssueReferenceNearAdjacentChineseLinesOnlyReservesSpaceOnMarkedRowsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var text = new string('文', 43) + "甲乙丙丁" + new string('字', 56) + "末尾" + new string('文', 56);
            var document = new MarkdownDocumentView() { Markdown = text, IsVirtualizationEnabled = false, };
            var layer = new IssueAnnotationHighlightLayer();
            layer.Attach(document);
            var window = new Window()
            {
                Width = 420,
                Height = 450,
                Content = new Grid() { Children = { document, layer, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var block = document.GetVisualDescendants().OfType<TextBlock>().Single(b => b.TextLayout.TextLines.Count > 4);
                var firstLine = block.TranslatePoint(default, layer);
                var height = block.TextLayout.TextLines[0].Height;
                var count = block.TextLayout.TextLines.Count;

                string SelectParagraph()
                {
                    var from = block.TranslatePoint(new Point(0, 2), window)!.Value;
                    var to = block.TranslatePoint(new Point(block.Bounds.Width - 1, block.Bounds.Height - 3), window)!.Value;
                    window.MouseDown(from, MouseButton.Left);
                    window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(to, MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    var selected = document.GetSelectedText();
                    document.ClearSelection();
                    return selected;
                }

                var original = SelectParagraph();
                await Assert.That(original.TrimEnd()).IsEqualTo(text);
                layer.Annotations =
                [
                    new(new(Guid.NewGuid(), "r1", "甲乙", "")) { Number = 1, },
                    new(new(Guid.NewGuid(), "r1", "丙丁", "")) { Number = 2, },
                    new(new(Guid.NewGuid(), "r1", "末尾", "")) { Number = 3, },
                ];
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var lines = block.TextLayout.TextLines;
                await Assert.That(lines.Count).IsEqualTo(count);
                await Assert.That(block.TranslatePoint(default, layer)).IsEqualTo(firstLine);
                await Assert.That(lines.Count(line => line.Height > height + 1)).IsEqualTo(2);
                await Assert.That(layer.CaptureOffset("末尾", null, null)).IsEqualTo(103);
                await Assert.That(layer.HighlightCount).IsEqualTo(3);
                foreach (var item in layer.Annotations)
                {
                    var badge = layer.Children.Single(child => child.Classes.Contains("issueReference") && child.DataContext == item);
                    var bounds = layer.AnnotationBounds(item.Id)!.Value;
                    await Assert.That(bounds.Height).IsLessThan(height + 1);
                    await Assert.That(badge.Bounds.Bottom <= bounds.Top).IsTrue();
                }

                await Assert.That(SelectParagraph()).IsEqualTo(original);
                layer.Annotations = [];
                window.UpdateLayout();
                await Assert.That(block.Inlines!.Text).IsEqualTo(text);
                await Assert.That(block.TextLayout.TextLines.All(line => line.Height == height)).IsTrue();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task IssueReferenceNearQuotedWordsSurvivesDenseTextAndWrappingAsync(bool list)
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            const string line = "Background and objectives for this requirement and its verification steps. ";
            var quoteText = list ? "确认和可验" : "confirmation";
            var text = list
                ? "- 来源：本轮迭代规划，结合文档和验收标准安排开发任务。\n"
                  + "- 背景与目标：需求文档缺乏充分的需求方确认和可验证依据，研发可能基于未确认的业务规则开展工作。"
                : string.Concat(Enumerable.Repeat(line, 3)) + quoteText + " " + line + line;
            var document = new MarkdownDocumentView() { Markdown = text, IsVirtualizationEnabled = false, };
            var layer = new IssueAnnotationHighlightLayer();
            layer.Attach(document);
            var note = new IssueAnnotationCommentViewModel(new(Guid.NewGuid(), "r1", quoteText, "")) { Number = 1, };
            var window = new Window()
            {
                Width = 470,
                Height = 520,
                Content = new Grid() { Children = { document, layer, }, },
            };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var offset = layer.CaptureOffset(quoteText, null, null);
                await Assert.That(offset).IsNotNull();
                layer.Annotations = [note,];
                foreach (var width in _referenceWidths)
                {
                    window.Width = width;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var badge = layer.Children.Single(child => child.Classes.Contains("issueReference")).Bounds;
                    var quote = layer.Children.First(child => child.Classes.Contains("issueRegion")).Bounds;
                    await Assert.That(badge.Bottom <= quote.Top).IsTrue();
                    await Assert.That(Math.Abs(badge.Right - quote.Right)).IsLessThan(3d);
                    await Assert.That(quote.Inflate(4).Intersects(badge)).IsTrue();
                    await Assert.That(new Rect(layer.Bounds.Size).Contains(badge)).IsTrue();
                    await Assert.That(layer.CaptureOffset(quoteText, null, null)).IsEqualTo(offset);
                    if (!list)
                    {
                        var paragraph = document.GetVisualDescendants().OfType<TextBlock>().Single(b => b.TextLayout.TextLines.Count > 4);
                        var lines = paragraph.TextLayout.TextLines;
                        await Assert.That(lines.Count(line => line.Height > lines[0].Height + 1)).IsLessThanOrEqualTo(1);
                        await Assert.That(paragraph.LineSpacing).IsEqualTo(0d);
                        await Assert.That(quote.Height).IsLessThan(lines[0].Height + 2);
                    }
                }

                layer.Annotations = [];
                window.UpdateLayout();
                await Assert.That(document.GetVisualDescendants().OfType<TextBlock>().Any(block => block.LineSpacing > 0)).IsFalse();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task SearchPlaceholderMovesToFullWidthLineWhenChipsFillTheRowAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var first = new Button() { Width = 115, Content = "assignee: @me", };
            var second = new Button() { Width = 115, Content = "milestone: release", };
            var editor = new TextBox()
            {
                TextWrapping = TextWrapping.Wrap,
                MinWidth = 105,
                FontSize = 14,
                PlaceholderText = "Search issues or add filters",
            };
            var panel = new QueryFlowPanel() { Children = { first, second, editor, }, };
            panel.Measure(new Size(350, 200));
            panel.Arrange(new Rect(0, 0, 350, panel.DesiredSize.Height));
            await Assert.That(editor.Bounds.Y).IsGreaterThan(second.Bounds.Y);
            await Assert.That(editor.Bounds.X).IsEqualTo(0);
            await Assert.That(editor.Bounds.Width).IsEqualTo(350);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task IssueListKeepsScrollBarVisibleWhileParentsPinAsync()
    {
        using var fixture = new WorkspaceFixture();
        var source = fixture.Issues.Single();
        fixture.Issues = Enumerable.Range(1, 80).Select(number => source with
        {
            Id = number,
            Number = number,
            Url = new($"https://github.com/owner/repo/issues/{number}"),
            Title = number == 79 ? "Track reliable task execution and recovery" : $"Verify delivery for milestone {number}",
            IssueType = "Feature",
            Fields = [new(1, "Priority", "single_select", "High", "red"), new(2, "Effort", "single_select", "Medium", "yellow"),],
            Relationships = number switch
            {
                >= 60 and <= 69 => new(new("owner/repo", 70, "Child", "open", new("https://github.com/owner/repo/issues/70")),
                    [], [], [], true),
                52 => new(new("owner/repo", 62, "Nested", "open", new("https://github.com/owner/repo/issues/62")),
                    [], [], [], true),
                >= 53 and <= 58 => new(new("owner/repo", 59, "Sibling", "open", new("https://github.com/owner/repo/issues/59")),
                    [], [], [], true),
                59 or 80 or (>= 70 and <= 78) => new(new("owner/repo", 79, "Root", "open", new("https://github.com/owner/repo/issues/79")),
                    [], [], [], true),
                _ => null,
            },
        }).ToArray();
        await fixture.RegisterAsync().ConfigureAwait(false);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var model = new WorkspaceBrowserViewModel(fixture.Service);
            using var cancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(cancellation.Token);
            var view = new WorkspaceBrowserView() { DataContext = model, };
            var window = new Window() { Content = view, Width = 900, Height = 480, };
            window.Show();
            try
            {
                model.ShowApplicationHomeCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var scroll = view.FindControl<ScrollViewer>("IssuesScrollViewer")!;
                var bar = scroll.GetVisualDescendants().OfType<ScrollBar>()
                    .Single(item => item.Orientation == Avalonia.Layout.Orientation.Vertical);
                var chip = view.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("queryChip"));
                await Assert.That(((QueryChip)chip.DataContext!).Token.Value).IsEqualTo("@me");
                await Assert.That(model.VisibleIssues.Count).IsEqualTo(80);
                await Assert.That(model.VisibleIssues[0].Issue.Number).IsEqualTo(79);
                await Assert.That(model.VisibleIssues[1].Issue.Number).IsEqualTo(80);
                var titles = view.GetVisualDescendants().OfType<Button>().Where(button => button.Name == "IssueTitleButton")
                    .ToDictionary(button => ((ObservedIssue)button.DataContext!).Issue.Number);
                var parent = titles[79].TranslatePoint(default, window);
                var child = titles[80].TranslatePoint(default, window);
                await Assert.That(child!.Value.X - parent!.Value.X).IsEqualTo(14);
                var markers = scroll.GetVisualDescendants().OfType<ItemsControl>().Where(item => item.Name == "IssueDepthMarker")
                    .ToDictionary(item => ((ObservedIssue)item.DataContext!).Issue.Number);
                await Assert.That(markers[79].ItemCount).IsEqualTo(0);
                await Assert.That(markers[80].ItemCount).IsEqualTo(1);
                await Assert.That(markers[80].Bounds.Width).IsEqualTo(14);
                var parentHeight = child.Value.Y - parent.Value.Y;
                var normalCheck = scroll.GetVisualDescendants().OfType<CheckBox>()
                    .Single(check => check.DataContext is ObservedIssue { Issue.Number: 79, });
                var normalCheckX = normalCheck.TranslatePoint(default, window)!.Value.X;
                await Assert.That(scroll.Extent.Height > scroll.Viewport.Height).IsTrue();
                await Assert.That(bar.IsVisible).IsTrue();
                await Assert.That(bar.Maximum > 0).IsTrue();
                await Assert.That(bar.Opacity).IsEqualTo(1);
                var viewport = view.FindControl<Grid>("IssueViewport")!;
                var barLeft = bar.TranslatePoint(default, viewport)!.Value.X;
                await Assert.That(barLeft + bar.Bounds.Width).IsLessThanOrEqualTo(viewport.Bounds.Width);
                var sticky = view.FindControl<ProjectRowList>("StickyIssueRows")!;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.ReservedCount).IsGreaterThan(0);
                await Assert.That(sticky.ItemCount).IsEqualTo(0);
                var point = scroll.TranslatePoint(new Point(20, 20), window)!.Value;
                window.MouseMove(point);
                window.MouseWheel(point, new Vector(0, -4), RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(scroll.Offset.Y > 0).IsTrue();
                await Assert.That(bar.Opacity).IsEqualTo(1);
                await Assert.That(bar.IsHitTestVisible).IsTrue();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.Items.OfType<ObservedIssue>().Single().Issue.Number).IsEqualTo(79);
                window.UpdateLayout();
                var list = view.FindControl<ItemsControl>("IssueList")!;
                await Assert.That(ReferenceEquals(sticky.ItemTemplate, list.ItemTemplate)).IsTrue();
                var compactHeight = sticky.Bounds.Height;
                await Assert.That(sticky.Bounds.Right).IsLessThanOrEqualTo(barLeft);
                await Assert.That(compactHeight).IsLessThan(parentHeight);
                var details = sticky.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Name == "IssueDetails");
                await Assert.That(details.IsVisible).IsFalse();
                var link = sticky.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PinnedIssueLink");
                await Assert.That(link.IsEffectivelyVisible).IsTrue();
                await Assert.That(link.Opacity).IsEqualTo(1);
                await Assert.That(link.Bounds.Height).IsGreaterThan(0);
                var pinnedCheck = sticky.GetVisualDescendants().OfType<CheckBox>().Single();
                await Assert.That(pinnedCheck.TranslatePoint(default, window)!.Value.X).IsEqualTo(normalCheckX);
                var pinnedTitle = sticky.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "IssueTitleButton");
                await Assert.That(pinnedTitle.TranslatePoint(default, window)!.Value.X).IsEqualTo(parent.Value.X);
                await Assert.That(pinnedTitle.TranslatePoint(default, window)!.Value.Y).IsEqualTo(parent.Value.Y);
                var offset = scroll.Offset;
                var halfway = Math.Floor((parentHeight - compactHeight) / 2);
                foreach (var distance in new[] { halfway, 1, halfway, parentHeight, })
                {
                    scroll.Offset = new(0, distance);
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    await Assert.That(sticky.Bounds.Height).IsEqualTo(Math.Max(compactHeight, parentHeight - distance));
                    await Assert.That(details.IsVisible).IsEqualTo(distance < parentHeight);
                    await Assert.That(link.IsEffectivelyVisible).IsTrue();
                    var progress = Math.Min(1, distance / (parentHeight - compactHeight));
                    await Assert.That(Math.Abs(link.Opacity - progress)).IsLessThan(0.001);
                    if (distance == halfway)
                    {
                        await Assert.That(details.Opacity).IsEqualTo(1);
                        await Assert.That(details.ClipToBounds).IsTrue();
                        var metadata = details.Children[0];
                        var top = metadata.TranslatePoint(default, details)!.Value.Y;
                        var bottom = metadata.TranslatePoint(new Point(0, metadata.Bounds.Height), details)!.Value.Y;
                        await Assert.That(top).IsLessThan(0);
                        await Assert.That(bottom - top).IsEqualTo(metadata.Bounds.Height);
                        await Assert.That(Math.Abs(bottom - details.Bounds.Height)).IsLessThan(1);
                        var childTop = list.ContainerFromIndex(1)!.TranslatePoint(default, sticky)!.Value.Y;
                        await Assert.That(childTop).IsEqualTo(sticky.Bounds.Height);
                    }
                }

                scroll.Offset = offset;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.GetVisualDescendants().OfType<Border>().Count(border => border.Name == "IssueFieldBadge"))
                    .IsEqualTo(2);
                await Assert.That(sticky.GetVisualDescendants().OfType<Border>().Any(border => border.Name == "IssueLabelBadge")).IsTrue();
                pinnedCheck.Command!.Execute(pinnedCheck.CommandParameter);
                await Assert.That(model.PreparationSelection.Single().Issue.Number).IsEqualTo(79);
                var pinnedHost = sticky.ContainerFromIndex(0)!;
                var badge = sticky.GetVisualDescendants().OfType<Button>().First(button => button.Tag is "label");
                var label = badge.CommandParameter;
                var detached = false;
                pinnedTitle.DetachedFromLogicalTree += (_, _) => detached = true;
                scroll.ScrollToHome();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.ItemCount).IsEqualTo(0);
                await Assert.That(pinnedHost.DataContext).IsNull();
                await Assert.That(badge.DataContext).IsNull();
                await Assert.That(sticky.GetVisualDescendants().Contains(badge)).IsFalse();
                await Assert.That(pinnedTitle.DataContext).IsNull();
                await Assert.That(sticky.GetVisualDescendants().Contains(pinnedTitle)).IsFalse();
                await Assert.That(detached).IsFalse();

                scroll.Offset = offset;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(sticky.GetVisualDescendants().Contains(pinnedTitle)).IsTrue();
                await Assert.That(sticky.GetVisualDescendants().Contains(badge)).IsTrue();
                await Assert.That(badge.CommandParameter).IsEqualTo(label);
                await Assert.That(pinnedTitle.DataContext is ObservedIssue { Issue.Number: 79, }).IsTrue();
                await Assert.That(pinnedCheck.IsChecked).IsTrue();

                // Reserve enough room for two compact parents and one full child at the current font metrics.
                window.Height += Math.Max(0, parentHeight + (3 * compactHeight) - scroll.Bounds.Height);
                window.UpdateLayout();
                scroll.Offset = new(0, parentHeight * 14);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.Items.OfType<ObservedIssue>().Select(item => item.Issue.Number).ToArray() is [79, 70]).IsTrue();
                window.UpdateLayout();
                var pinnedMarker = sticky.GetVisualDescendants().OfType<ItemsControl>()
                    .Single(item => item.Name == "IssueDepthMarker" && item.DataContext is ObservedIssue { Issue.Number: 70, });
                var firstDot = pinnedMarker.GetVisualDescendants().OfType<Border>().Single(item => item.Name == "IssueDepthDot");
                var nested = scroll.GetVisualDescendants().OfType<ItemsControl>()
                    .First(item => item.Name == "IssueDepthMarker" && item.ItemCount == 2);
                var dots = nested.GetVisualDescendants().OfType<Border>().Where(item => item.Name == "IssueDepthDot").ToArray();
                var left = firstDot.TranslatePoint(default, window)!.Value.X;
                await Assert.That(firstDot.TranslatePoint(default, pinnedMarker)!.Value.X).IsEqualTo(9);
                await Assert.That(dots[0].TranslatePoint(default, window)!.Value.X).IsEqualTo(left);
                await Assert.That(dots[0].Bounds.Width).IsEqualTo(4);
                await Assert.That(dots[0].Bounds.Height).IsEqualTo(4);
                await Assert.That(dots[0].CornerRadius.TopLeft).IsEqualTo(2);
                await Assert.That(dots[0].Opacity).IsEqualTo(0.25);
                var childCheck = sticky.GetVisualDescendants().OfType<CheckBox>()
                    .Single(check => check.DataContext is ObservedIssue { Issue.Number: 70, });
                var gap = childCheck.TranslatePoint(default, window)!.Value.X - left - firstDot.Bounds.Width;
                await Assert.That(gap).IsGreaterThanOrEqualTo(10);
                await Assert.That(dots[1].TranslatePoint(default, window)!.Value.X - left).IsEqualTo(14);
                window.Height = 680;
                window.UpdateLayout();
                var nestedIndex = model.VisibleIssues.TakeWhile(item => item.Issue.Number != 62).Count();
                scroll.Offset = new(0, (parentHeight * nestedIndex) - (2 * compactHeight) + halfway);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var nestedTitle = sticky.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.Name == "IssueTitleButton" && button.DataContext is ObservedIssue { Issue.Number: 62, });
                await Assert.That(nestedTitle.TranslatePoint(default, window)!.Value.Y).IsEqualTo(parent.Value.Y + (2 * compactHeight));
                await Assert.That(sticky.Bounds.Height).IsEqualTo((2 * compactHeight) + parentHeight - halfway);
                var nextIndex = model.VisibleIssues.TakeWhile(item => item.Issue.Number != 59).Count();
                scroll.Offset = new(0, (parentHeight * nextIndex) - compactHeight + 1);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(sticky.Items.OfType<ObservedIssue>().Select(item => item.Issue.Number).ToArray() is [79, 59]).IsTrue();
                var siblingTitle = sticky.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.Name == "IssueTitleButton" && button.DataContext is ObservedIssue { Issue.Number: 59, });
                await Assert.That(siblingTitle.TranslatePoint(default, window)!.Value.Y).IsEqualTo(parent.Value.Y + compactHeight);
                scroll.Offset = new(0, parentHeight * 14);

                // Leave room for one compact parent and one full child.
                window.Height -= scroll.Bounds.Height - (parentHeight + (1.5 * compactHeight));
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.Items.OfType<ObservedIssue>().Single().Issue.Number).IsEqualTo(70);
                scroll.Offset = new(0, scroll.Extent.Height);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(sticky.ItemCount).IsEqualTo(0);
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(bar.Opacity).IsEqualTo(1);
                await Assert.That(bar.IsHitTestVisible).IsTrue();
            }
            finally
            {
                window.Close();
                await cancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TimeFilterOffersQuickDatesAndCustomInclusiveRangesAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var view = new IssueTimeFilterView();
            view.Initialize("created: >= 2026-01-10");
            var window = new Window() { Content = view, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var field = view.FindControl<ComboBox>("TimeFieldSelector")!;
                var comparison = view.FindControl<ComboBox>("ComparisonSelector")!;
                var start = view.FindControl<CalendarDatePicker>("StartDatePicker")!;
                var end = view.FindControl<CalendarDatePicker>("EndDatePicker")!;
                var apply = view.FindControl<Button>("ApplyTimeFilterButton")!;
                await Assert.That(field.SelectedIndex).IsEqualTo(0);
                await Assert.That(comparison.SelectedIndex).IsEqualTo(1);
                await Assert.That(start.SelectedDate).IsEqualTo(new DateTime(2026, 1, 10));
                field.SelectedIndex = 1;
                comparison.SelectedIndex = 5;
                start.SelectedDate = new DateTime(2026, 1, 12);
                end.SelectedDate = new DateTime(2026, 1, 10);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(apply.IsEnabled).IsFalse();
                end.SelectedDate = new DateTime(2026, 1, 20);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(apply.IsEnabled).IsTrue();
                QueryOption? applied = null;
                view.Applied += (_, option) => applied = option;
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(applied?.Term).IsEqualTo("updated:2026-01-12..2026-01-20");
                var quickDate = view.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "6"));
                quickDate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var expected = QueryDateFilter.Format(DateOnly.FromDateTime(DateTime.Today.AddDays(-6)));
                await Assert.That(applied?.Term).IsEqualTo("updated:>=" + expected);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MoreTimeFilterReplacesMenuWithDedicatedCalendarPopupAsync()
    {
        using var fixture = new WorkspaceFixture();
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var editor = new IssueQueryEditor() { DataContext = new WorkspaceBrowserViewModel(fixture.Service), };
            var window = new Window() { Content = editor, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var more = editor.FindControl<Button>("IssueMoreFilters")!;
                var overflow = (MenuFlyout)more.Flyout!;
                overflow.ShowAt(more);
                Dispatcher.UIThread.RunJobs();
                overflow.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "time"))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(overflow.IsOpen).IsFalse();
                await Assert.That(PopupCoordinator.Active is Flyout { Content: Border { Child: IssueTimeFilterView, }, }).IsTrue();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task FlyoutClosesOnOutsideClickAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var content = new TextBlock() { Text = "Filter", };
            var flyout = new WorkspaceFlyout() { Content = content, };
            var anchor = new Button()
            {
                Content = "Open",
                Flyout = flyout,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            };
            var outside = new Border()
            {
                Width = 180,
                Background = Brushes.Transparent,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            };
            var panel = new Grid();
            panel.Children.Add(anchor);
            panel.Children.Add(outside);
            var window = new Window() { Width = 520, Height = 250, Content = panel, };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                flyout.ShowAt(anchor);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(flyout.IsOpen).IsTrue();
                var presenter = content.GetVisualAncestors().OfType<ContentControl>()
                    .Single(item => item.Classes.Contains("workspacePopup"));
                var surface = content.GetVisualAncestors().OfType<Border>().First();
                await Assert.That(presenter.IsVisualAncestorOf(surface)).IsTrue();
                await Assert.That(surface.Background is ISolidColorBrush { Color.A: 255, }).IsTrue();
                var point = outside.TranslatePoint(new Point(outside.Bounds.Width / 2, outside.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(flyout.IsOpen).IsFalse();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task OpeningAnotherFlyoutDismissesTheCurrentOneAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var first = new Flyout() { Content = new TextBlock() { Text = "First filter", }, };
            var second = new MenuFlyout();
            second.Items.Add(new MenuItem() { Header = "Second filter", });
            PopupCoordinator.Register(first);
            PopupCoordinator.Register(second);
            var firstButton = new Button() { Content = "First", Flyout = first, };
            var secondButton = new Button() { Content = "Second", Flyout = second, };
            var panel = new StackPanel();
            panel.Children.Add(firstButton);
            panel.Children.Add(secondButton);
            var window = new Window() { Content = panel, };
            window.Show();
            try
            {
                first.ShowAt(firstButton);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(first.IsOpen).IsTrue();
                second.ShowAt(secondButton);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(first.IsOpen).IsFalse();
                await Assert.That(second.IsOpen).IsTrue();
                await Assert.That(second.OverlayDismissEventPassThrough).IsTrue();
            }
            finally
            {
                PopupCoordinator.CloseActive();
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task IssueDetailUsesLocalIdentityAndRoutesGuidanceThroughScopedChatAsync()
    {
        using var fixture = new WorkspaceFixture();
        var avatarUrl = new Uri("https://avatars.githubusercontent.com/u/45?v=4");
        fixture.AccountAvatar = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jVxkAAAAASUVORK5CYII=");
        const string markdownTitle = "Repair **bold requirement** and `code` while preserving the current workspace navigation, "
            + "maintaining preparation choices, correcting the detail page layout "
            + "and retaining all related project context and selected account information";
        const string markdownBody = "# Requirement\n\nKeep **existing behavior**.\n\n- [ ] Verify the result\n\n```cs\nvar value = 1;\n```"
            + "\n\nRequirement";
        static NativeIssueLink Related(int number)
        {
            var repository = number == 1 ? "owner/other" : "owner/repo";
            var title = number == 3 ? "Bind workflow completion to the exact persisted stage and validate the result before delivery"
                : $"Related issue {number}";
            return new(repository, number, title, number == 4 ? "closed" : "open", new($"https://github.com/{repository}/issues/{number}"));
        }

        var native = fixture.Issues.Single() with
        {
            Number = 83,
            Title = markdownTitle,
            Body = markdownBody,
            Relationships = new(Related(1), [Related(2),], [Related(3),], [Related(4),], true),
            IssueType = "Feature",
            IssueTypeColor = "blue",
            Fields = [new(21, "Priority", "single_select", "Medium", "yellow"),],
            CreatedAt = DateTimeOffset.UnixEpoch,
            Author = new(45, "issue-author") { AvatarUrl = avatarUrl, DisplayName = "Issue Author", },
        };
        fixture.Issues = [native,];
        var project = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var earlier = observation with { Revision = "earlier-native-revision", };
        var prior = CreateDefinition(earlier.Reference, 1, "Earlier definition", null);
        var discussion = new NativeIssueDiscussion(observation.Reference,
            [new(19, new(46, "comment-author"), "Native discussion evidence", DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch),],
            new string('a', 64), null);
        var managed = new ManagedIssue(1, [earlier, observation,], [prior,], Discussion: discussion);
        var issues = new ManagedIssues(managed);
        var chat = new DesktopChatFixture();
        var task = new PreparedTask(1,
            [new(1, "development", "Implement requirement", "Deliver", "Context", [], [],
                [new("criterion", "Verify linked outcome", "Run test"),], "main", "commit",
                [new(observation.Reference, [new("r1", ["criterion",]),]),], [], "Delivery"),], null);
        var tasks = new LinkedTaskFixture(new([new(task, PreparedTaskStatus.Backlog, null),], [], [observation,], []));
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(chat, runtime,
                fixture.Service, appearance, tasks, managedIssues: issues, dictation: new ChatImageAnnotationTests.NoteSpeech());
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single());
                await model.Browser.RefreshManagedIssueDataAsync().ConfigureAwait(true);
                await Assert.That(model.Browser.IssueQueryChips.Single().Token.Value).IsEqualTo("@me");
                model.Browser.ClearIssueQuery();
                Dispatcher.UIThread.RunJobs();
                var view = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
                var list = view.FindControl<ItemsControl>("IssueList")!;
                var issueScroll = view.FindControl<ScrollViewer>("IssuesScrollViewer")!;
                await Assert.That(issueScroll.AllowAutoHide).IsFalse();
                await Assert.That(issueScroll.Margin.Right).IsEqualTo(0);
                var queryButtons = view.GetVisualDescendants().OfType<Button>().ToArray();
                await Assert.That(queryButtons.Any(button => button.Name == "IssueSearchButton")).IsFalse();
                var clearIssue = queryButtons.Single(button => button.Name == "ClearIssueSearchButton");
                await Assert.That(clearIssue.Classes.Contains("clearAction")).IsTrue();
                await Assert.That(window.FindControl<Button>("CloseChatSessionButton") is not null).IsTrue();
                await Assert.That(list is ListBox).IsFalse();
                await Assert.That(model.Browser.SelectedIssue).IsNull();
                await model.StartChatSessionCommand.ExecuteAsync(ChatModeId.Ask).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var prepare = view.FindControl<SplitButton>("PrepareMenuButton")!;
                var granularity = view.FindControl<ComboBox>("PrepareGranularitySelector")!;
                var granularityBorder = granularity.GetVisualDescendants().OfType<Border>()
                    .First(border => border.Name is "PART_BorderElement" or "Background");
                var chatComposer = window.FindControl<Border>("ChatPanel")!.GetVisualDescendants()
                    .OfType<Border>().Single(border => border.Classes.Contains("composer"));
                var prepareTop = prepare.TranslatePoint(new Point(0, 0), window);
                var prepareBottom = prepare.TranslatePoint(new Point(0, prepare.Bounds.Height), window);
                var granularityTop = granularityBorder.TranslatePoint(new Point(0, 0), window);
                var granularityBottom = granularityBorder.TranslatePoint(new Point(0, granularityBorder.Bounds.Height), window);
                var chatBottom = chatComposer.TranslatePoint(new Point(0, chatComposer.Bounds.Height), window);
                await Assert.That(prepareTop).IsNotNull();
                await Assert.That(prepareBottom).IsNotNull();
                await Assert.That(granularityTop).IsNotNull();
                await Assert.That(granularityBottom).IsNotNull();
                await Assert.That(chatBottom).IsNotNull();
                await Assert.That(prepare.Bounds.Height).IsEqualTo(34d);
                var preparePrimary = prepare.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "PART_PrimaryButton");
                await Assert.That(preparePrimary.FontWeight).IsEqualTo(FontWeight.Normal);
                await Assert.That(Math.Abs(granularityBorder.Bounds.Height - prepare.Bounds.Height) <= 1).IsTrue();
                await Assert.That(Math.Abs(granularityTop!.Value.Y - prepareTop!.Value.Y) <= 1).IsTrue();
                await Assert.That(Math.Abs(granularityBottom!.Value.Y - prepareBottom!.Value.Y) <= 1).IsTrue();
                await Assert.That(Math.Abs(prepareBottom.Value.Y - chatBottom!.Value.Y) <= 1).IsTrue();

                var localReference = list.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "LocalIssueReference");
                await Assert.That(localReference.Text).IsEqualTo("#1");
                await Assert.That(localReference.IsVisible).IsTrue();
                var typeBadge = list.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "IssueTypeBadge");
                var labelBadge = list.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "IssueLabelBadge");
                var fieldBadge = list.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "IssueFieldBadge");
                var valueBorder = fieldBadge.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "IssueFieldValue");
                var fieldColor = ((ISolidColorBrush)valueBorder.Background!).Color;
                await Assert.That(fieldBadge.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Any()).IsFalse();
                await Assert.That(((ISolidColorBrush)((TextBlock)valueBorder.Child!).Foreground!).Color).IsEqualTo(Colors.Black);
                await Assert.That(valueBorder.Bounds.Height).IsEqualTo(fieldBadge.Bounds.Height - 2);
                var labelText = (TextBlock)labelBadge.Child!;
                var labelCenter = labelText.TranslatePoint(new Point(0, labelText.Bounds.Height / 2), labelBadge)!.Value.Y;
                await Assert.That(Math.Abs(labelCenter - (labelBadge.Bounds.Height / 2))).IsLessThan(1);
                await Assert.That(fieldColor.G > Color.Parse("#FFDA70").G).IsTrue();
                await Assert.That(fieldBadge.CornerRadius.TopLeft < labelBadge.CornerRadius.TopLeft).IsTrue();
                await Assert.That(fieldBadge.GetVisualDescendants().OfType<TextBlock>()
                    .All(text => text.FontSize == 12)).IsTrue();
                var labelPosition = labelBadge.TranslatePoint(new Point(0, labelBadge.Bounds.Height / 2), list);
                var fieldPosition = fieldBadge.TranslatePoint(new Point(0, fieldBadge.Bounds.Height / 2), list);
                await Assert.That(labelPosition).IsNotNull();
                await Assert.That(fieldPosition).IsNotNull();
                await Assert.That(Math.Abs(labelPosition!.Value.Y - fieldPosition!.Value.Y) < labelBadge.Bounds.Height / 2).IsTrue();
                await Assert.That(fieldPosition.Value.X).IsGreaterThan(labelPosition.Value.X);
                var filterButtons = view.GetVisualDescendants().OfType<Button>().ToArray();
                await Assert.That(filterButtons.Single(button => button.Name == "IssueFieldsFilter").IsVisible).IsTrue();
                var more = filterButtons.Single(button => button.Name == "IssueMoreFilters");
                await Assert.That(more.IsVisible).IsTrue();
                var overflow = (MenuFlyout)more.Flyout!;
                await Assert.That(overflow.Items.OfType<MenuItem>().Select(item => item.Tag).OfType<string>().ToArray())
                    .IsEquivalentTo(["author", "milestone", "time",]);

                var typeColor = ((ISolidColorBrush)typeBadge.Background!).Color;
                await Assert.That(typeColor.B > typeColor.R).IsTrue();
                await Assert.That(typeBadge.GetVisualDescendants().OfType<TextBlock>().Single().FontSize).IsEqualTo(12);
                await Assert.That(((ISolidColorBrush)labelBadge.Background!).Color).IsEqualTo(Color.Parse("#123456"));
                await Assert.That(typeBadge.BorderThickness.Left).IsEqualTo(1);
                await Assert.That(labelBadge.BorderThickness.Left).IsEqualTo(1);
                var providerLink = list.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "IssueProviderLink");
                await Assert.That(providerLink.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "#83")).IsTrue();
                await Assert.That(providerLink.Cursor?.ToString()).IsEqualTo("Hand");
                await Assert.That(((ObservedIssue)providerLink.DataContext!).Issue.Url).IsEqualTo(native.Url);
                await Assert.That(model.Browser.PreparationSelection.Count).IsEqualTo(0);
                var avatarDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Browser.SelectedProject?.Issues.AccountAvatars?.ContainsKey(avatarUrl.OriginalString) != true
                    && DateTimeOffset.UtcNow < avatarDeadline)
                {
                    await Task.Delay(10).ConfigureAwait(true);
                }

                Dispatcher.UIThread.RunJobs();
                var authorAvatar = list.GetVisualDescendants().OfType<Image>().Single(image => image.Name == "IssueAuthorAvatar");
                await Assert.That(authorAvatar.Source).IsNotNull();
                var queryInput = view.GetVisualDescendants().OfType<TextBox>().Single(box => box.Name == "IssueSearchBox");
                var suggestions = view.GetVisualDescendants().OfType<ListBox>().Single(box => box.Name == "QuerySuggestions");
                queryInput.Focus();
                window.KeyTextInput("created: >= ");
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.IssueQueryChips).IsEmpty();
                var createdDate = QueryDateFilter.Format(DateOnly.FromDateTime(native.CreatedAt!.Value.LocalDateTime));
                window.KeyTextInput(createdDate + " ");
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.IssueQueryChips.Count).IsEqualTo(1);
                await Assert.That(queryInput.Text).IsNullOrEmpty();
                window.KeyTextInput("unmatched draft");
                Dispatcher.UIThread.RunJobs();
                view.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "ClearIssueSearchButton")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.Search).IsEqualTo("");
                await Assert.That(model.Browser.IssueQueryChips).IsEmpty();
                await Assert.That(queryInput.Text).IsNullOrEmpty();
                queryInput.Focus();
                window.KeyTextInput("author:");
                Dispatcher.UIThread.RunJobs();
                await Assert.That(suggestions.ItemsSource!.OfType<QuerySuggestion>()
                    .Any(item => item.Option.Value == "issue-author")).IsTrue();
                var completion = suggestions.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.DataContext is QuerySuggestion { Option.Value: "issue-author", });
                completion.Command!.Execute(completion.CommandParameter);
                await Assert.That(model.Browser.Search).IsEqualTo("author:issue-author ");
                await Assert.That(model.Browser.IssueQueryChips.Count).IsEqualTo(1);
                await Assert.That(queryInput.Text).IsNullOrEmpty();
                await Assert.That(suggestions.IsVisible).IsFalse();
                Dispatcher.UIThread.RunJobs();
                var chip = view.GetVisualDescendants().OfType<Button>().Single(button => button.DataContext is QueryChip);
                chip.Command!.Execute(chip.CommandParameter);
                await Assert.That(model.Browser.IssueQueryChips).IsEmpty();
                model.Browser.Search = "nonexistent-query";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.VisibleIssues).IsEmpty();
                model.Browser.Search = "";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.VisibleIssues.Count).IsEqualTo(1);
                var reads = fixture.Reads;
                var fieldButton = list.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "field.Priority"));
                fieldButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(model.Browser.Search).IsEqualTo("field.Priority:Medium ");
                await Assert.That(model.Browser.IssueQueryChips.Single().Color).IsEqualTo("yellow");
                await Assert.That(model.Browser.VisibleIssues.Count).IsEqualTo(1);
                model.Browser.Search = "";
                Dispatcher.UIThread.RunJobs();
                var timeButton = list.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "updated"));
                timeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(model.Browser.Search).StartsWith("updated:");
                await Assert.That(model.Browser.VisibleIssues.Count).IsEqualTo(1);
                model.Browser.Search = "";
                Dispatcher.UIThread.RunJobs();
                var author = list.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Tag, "author"));
                author.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(model.Browser.Search).IsEqualTo("author:issue-author ");
                await Assert.That(fixture.Reads).IsEqualTo(reads);
                model.Browser.Search = "";
                Dispatcher.UIThread.RunJobs();
                var title = list.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "IssueTitleButton");
                window.UpdateLayout();
                var listTitle = (MarkdownTitle)title.Content!;
                await Assert.That(listTitle.FontWeight).IsEqualTo(FontWeight.Bold);
                await Assert.That(listTitle.Inlines!.OfType<Run>().All(run => run.FontWeight == FontWeight.Bold)).IsTrue();
                await Assert.That(listTitle.Inlines!.OfType<Span>().Any(span => span.FontWeight == FontWeight.Bold)).IsTrue();
                await Assert.That(listTitle.TextLayout.TextLines.Count).IsEqualTo(1);
                await Assert.That(listTitle.TextLayout.TextLines[0].HasCollapsed).IsTrue();
                var opening = new CancelRoutedEventArgs(ToolTip.ToolTipOpeningEvent, title);
                title.RaiseEvent(opening);
                await Assert.That(opening.Cancel).IsFalse();
                var originalTitle = listTitle.Markdown;
                listTitle.SetCurrentValue(MarkdownTitle.MarkdownProperty, "Short title");
                window.UpdateLayout();
                opening = new(ToolTip.ToolTipOpeningEvent, title);
                title.RaiseEvent(opening);
                await Assert.That(opening.Cancel).IsTrue();
                listTitle.SetCurrentValue(MarkdownTitle.MarkdownProperty, originalTitle);
                title.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                var detailPage = view.FindControl<Grid>("IssueDetailPage")!;
                await Assert.That(detailPage.IsVisible).IsTrue();
                await Assert.That(view.FindControl<Grid>("ProjectOverview")!.IsVisible).IsFalse();
                await Assert.That(model.Browser.IssueDetailReference).IsEqualTo("#1");
                await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo("#1");
                await Assert.That(model.HeaderBreadcrumbs[^2].Label).IsEqualTo("Issues");
                await Assert.That(model.HeaderBreadcrumbs[^2].IsLink).IsTrue();
                var repositoryLink = view.FindControl<Button>("OpenIssueRepositoryButton")!;
                await Assert.That(repositoryLink.IsVisible).IsTrue();
                await Assert.That(detailPage.GetVisualDescendants().OfType<TabControl>().Any()).IsFalse();
                var documentPane = view.FindControl<Grid>("IssueDocumentPane")!;
                var annotationPane = view.FindControl<Grid>("IssueAnnotationsPane")!;
                var detailHeader = view.FindControl<Grid>("IssueDetailHeader")!;
                var toggleAnnotations = view.FindControl<Button>("ToggleIssueAnnotationsButton")!;
                window.UpdateLayout();
                var relationships = view.FindControl<ItemsControl>("IssueRelationshipsList")!;
                var links = relationships.GetVisualDescendants().OfType<Button>()
                    .Select(button => (IssueRelationshipRow)button.DataContext!).ToArray();
                await Assert.That(links.Length).IsEqualTo(4);
                await Assert.That(links[0].Reference).IsEqualTo("owner/other#1");
                await Assert.That(links[1].Direction).IsEqualTo("Sub-issues");
                await Assert.That(links[1].Reference).IsEqualTo("#2");
                await Assert.That(links[3].IsOpen).IsFalse();
                await Assert.That(links[2].Direction).IsEqualTo("Blocked by");
                await Assert.That(links[3].Direction).IsEqualTo("Blocking");
                var linkRight = repositoryLink.TranslatePoint(new Point(repositoryLink.Bounds.Width, 0), detailHeader);
                var toggleLeft = toggleAnnotations.TranslatePoint(new Point(0, 0), detailHeader);
                var toggleRight = toggleAnnotations.TranslatePoint(new Point(toggleAnnotations.Bounds.Width, 0), detailHeader);
                await Assert.That(linkRight).IsNotNull();
                await Assert.That(linkRight!.Value.X <= toggleLeft!.Value.X).IsTrue();
                await Assert.That(Math.Abs(toggleRight!.Value.X - detailHeader.Bounds.Width) <= 1).IsTrue();
                await Assert.That(Math.Abs(detailHeader.Bounds.Width - detailPage.Bounds.Width) <= 1).IsTrue();
                await Assert.That(annotationPane.IsEffectivelyVisible).IsFalse();
                await Assert.That(Math.Abs(documentPane.Bounds.Width - detailPage.Bounds.Width) <= 1).IsTrue();
                await Assert.That(view.FindControl<TextBlock>("IssueAnnotationsTitle")!.Text).IsEqualTo("Annotations");
                await Assert.That(window.FindControl<TextBox>("ChatPromptBox")!.VerticalContentAlignment)
                    .IsEqualTo(Avalonia.Layout.VerticalAlignment.Top);
                var detailTitle = view.FindControl<MarkdownTitle>("IssueDetailTitle")!;
                await Assert.That(detailTitle.FontWeight).IsEqualTo(FontWeight.Bold);
                await Assert.That(detailTitle.Inlines!.OfType<Span>().Any(span => span.FontWeight == FontWeight.Bold)).IsTrue();
                var body = view.FindControl<MarkdownDocumentView>("IssueBodyMarkdown")!;
                await Assert.That(body.IsEffectivelyVisible).IsTrue();
                await Assert.That(body.Markdown).IsEqualTo(markdownBody);
                await Assert.That(body.GetVisualDescendants().OfType<TextBlock>()
                    .Any(text => text.Classes.Contains("markdown-h1"))).IsTrue();
                await Assert.That(detailPage.GetVisualDescendants().OfType<MarkdownDocumentView>().Count()).IsEqualTo(1);
                await Assert.That(issues.DetailReads).IsEqualTo(0);
                await Assert.That(detailPage.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "issue-author"))
                    .IsFalse();
                await Assert.That(model.Browser.IssueDetailNativeReference).IsEqualTo("#83");
                await Assert.That(model.Browser.IssueDetailSource!.Issue.Body).IsEqualTo(markdownBody);
                await Assert.That(model.Browser.IssueLinkedTasks.Single().Task.Reference).IsEqualTo("&1");
                await Assert.That(model.Browser.IssueLinkedTaskText.Contains("r1 → criterion", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.IssueLinkedTaskText.Contains("Verify linked outcome", StringComparison.Ordinal)).IsTrue();
                await Assert.That(model.Browser.DetailIssue?.IsStale).IsTrue();

                var registration = fixture.Service.State.Projects.Single().Registration;
                var expected = new ChatContext(registration.ProjectStateId, project, IssueId: 1);
                await Assert.That(model.ChatScope).IsEqualTo(expected);
                await Assert.That(model.ChatScopeTitle).IsEqualTo("Issue 1 Chat");
                var popup = view.FindControl<Canvas>("AnnotationSelectionPopup")!;
                var highlights = view.FindControl<IssueAnnotationHighlightLayer>("IssueHighlights")!;
                await Assert.That(popup.IsVisible).IsFalse();
                var passage = body.GetVisualDescendants().OfType<TextBlock>().First(text => text.Classes.Contains("markdown-h1"));
                var left = passage.TranslatePoint(new Point(1, passage.Bounds.Height / 2), window)!.Value;
                var right = passage.TranslatePoint(new Point(passage.Bounds.Width - 1, passage.Bounds.Height / 2), window)!.Value;
                window.MouseDown(left, MouseButton.Left);
                window.MouseMove(right, RawInputModifiers.LeftMouseButton);
                window.MouseUp(right, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(body.GetSelectedText()).Contains("Requirement");
                await Assert.That(popup.IsVisible).IsTrue();
                var addAnnotation = view.FindControl<Button>("AddIssueAnnotationButton")!;
                window.UpdateLayout();
                var addPoint = addAnnotation.TranslatePoint(
                    new Point(addAnnotation.Bounds.Width / 2, addAnnotation.Bounds.Height / 2), window)!.Value;
                window.MouseDown(addPoint, MouseButton.Left);
                window.MouseUp(addPoint, MouseButton.Left);
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(annotationPane.IsEffectivelyVisible).IsTrue();
                await Assert.That(detailTitle.Bounds.Width > documentPane.Bounds.Width).IsTrue();
                var commentItem = model.Browser.IssueAnnotationComments.Single();
                await Assert.That(commentItem.Quote).Contains("Requirement");
                await Assert.That(commentItem.SourceRevision).IsEqualTo(model.Browser.IssueDetailSource.Revision);
                await Assert.That(commentItem.TextOffset).IsEqualTo(0);
                var field = annotationPane.GetVisualDescendants().OfType<MarkdownEditableField>()
                    .Single(item => item.DataContext == commentItem);
                var commentEditor = field.FindControl<TextBox>("EditorBox")!;
                await Assert.That(commentEditor.Classes.Contains("voiceEditor")).IsTrue();
                await Assert.That(commentEditor.MinHeight).IsEqualTo(36d);
                await Assert.That(commentEditor.AcceptsReturn).IsTrue();
                await Assert.That(commentEditor.Bounds.Height).IsLessThan(50d);
                var removeComment = annotationPane.GetVisualDescendants().OfType<Button>()
                    .Single(item => item.Name == "RemoveIssueAnnotationButton");
                await Assert.That(removeComment.Classes.Contains("annotationRemove")).IsTrue();
                var card = field.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("annotationCard"));
                await Assert.That(card.Classes.Contains("selected")).IsTrue();
                await Assert.That(commentItem.Number).IsEqualTo(1);
                var microphone = field.FindControl<Button>("DictateNoteButton")!;
                await Assert.That(field.FindControl<Button>("FinishNoteButton")).IsNull();
                await Assert.That(microphone.IsEffectivelyVisible).IsTrue();
                var micPoint = microphone.TranslatePoint(new Rect(microphone.Bounds.Size).Center, window)!.Value;
                var prompt = model.Prompt;
                window.MouseDown(micPoint, MouseButton.Left);
                window.MouseUp(micPoint, MouseButton.Left);
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(commentItem.Markdown).IsEqualTo("this button");
                await Assert.That(model.Prompt).IsEqualTo(prompt);
                var selectedSize = card.Bounds.Size;
                var blank = annotationPane.TranslatePoint(new Point(10, annotationPane.Bounds.Height - 8), window)!.Value;
                window.MouseDown(blank, MouseButton.Left);
                window.MouseUp(blank, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(commentItem.IsSelected).IsFalse();
                await Assert.That(microphone.IsEffectivelyVisible).IsFalse();
                await Assert.That(card.Bounds.Size).IsEqualTo(selectedSize);
                await Assert.That(removeComment.IsVisible).IsFalse();
                model.Browser.RemoveIssueAnnotationCommentCommand.Execute(commentItem);
                await Assert.That(model.Browser.IssueAnnotationComments.Single()).IsSameReferenceAs(commentItem);
                var firstBadge = highlights.Children.OfType<Border>().Single(border => border.Classes.Contains("issueReference"));
                var firstFrame = highlights.Children.OfType<Border>().First(border => border.Classes.Contains("issueRegion"));
                await Assert.That(firstFrame.IsHitTestVisible).IsFalse();
                await Assert.That(ReferenceEquals(((TextBlock)firstBadge.Child!).Foreground, firstFrame.BorderBrush)).IsTrue();
                var inactiveBrush = firstFrame.BorderBrush;
                await Assert.That(firstBadge.Classes.Contains("issueReference")).IsTrue();
                await Assert.That(firstBadge.Classes.Contains("selected")).IsFalse();
                await Assert.That(((TextBlock)firstBadge.Child!).Text).IsEqualTo("[1]");
                await Assert.That(firstBadge.BorderThickness.Left).IsEqualTo(0d);
                await Assert.That(firstBadge.Bounds.Height).IsLessThan(16d);
                await Assert.That(firstBadge.Bounds.Intersects(highlights.AnnotationBounds(commentItem.Id)!.Value)).IsFalse();
                var badgePoint = firstBadge.TranslatePoint(new Rect(firstBadge.Bounds.Size).Center, window)!.Value;
                window.MouseDown(badgePoint, MouseButton.Left);
                window.MouseUp(badgePoint, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(commentItem.IsSelected).IsTrue();
                await Assert.That(firstBadge.Classes.Contains("selected")).IsTrue();
                await Assert.That(ReferenceEquals(firstFrame.BorderBrush, inactiveBrush)).IsFalse();
                await Assert.That(ReferenceEquals(firstFrame.BorderBrush, card.BorderBrush)).IsTrue();
                await Assert.That(removeComment.IsEffectivelyVisible).IsTrue();
                await Assert.That(card.Bounds.Size).IsEqualTo(selectedSize);
                window.MouseDown(blank, MouseButton.Left);
                window.MouseUp(blank, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();

                // Dictation and the later edits may straddle the autosave delay on a busy machine.
                await Assert.That(await model.Browser.FlushIssueAnnotationsAsync().ConfigureAwait(true)).IsTrue();
                await Assert.That(model.Browser.DetailIssue?.CurrentAnnotation?.Revision).IsEqualTo(1);
                await Assert.That(model.Browser.DetailIssue?.CurrentAnnotation?.Comments?.Single().Markdown).IsEqualTo("this button");
                commentEditor.Focus();
                await Assert.That(commentItem.IsSelected).IsTrue();
                commentEditor.Text = "Clarify the selected requirement.";
                var secondOffset = highlights.CaptureOffset("existing behavior", null, null);
                var second = model.Browser.AddIssueAnnotationComment("existing behavior", secondOffset)!;
                second.Markdown = "Keep the original behavior.";
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(highlights.HighlightCount).IsEqualTo(2);
                await Assert.That(highlights.Children.Count(control => control.Classes.Contains("issueReference"))).IsEqualTo(2);
                var secondCard = annotationPane.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.DataContext == second && border.Classes.Contains("annotationCard"));
                second.IsEarlierRevision = true;
                Dispatcher.UIThread.RunJobs();
                var revision = secondCard.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Text == Localization.Issues.AnnotationEarlierRevision);
                var messagePoint = revision.TranslatePoint(new Point(5, 5), window)!.Value;
                window.MouseDown(messagePoint, MouseButton.Left);
                window.MouseUp(messagePoint, MouseButton.Left);
                second.IsEarlierRevision = false;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(second.IsSelected).IsTrue();
                await Assert.That(commentItem.IsSelected).IsFalse();
                toggleAnnotations.Command!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(annotationPane.IsVisible).IsFalse();
                await Assert.That(highlights.HighlightCount).IsEqualTo(2);
                toggleAnnotations.Command.Execute(null);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(annotationPane.IsVisible).IsTrue();
                view.FindControl<Button>("NextAnnotationButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(second.IsSelected || commentItem.IsSelected).IsTrue();
                await Assert.That(view.FindControl<Button>("SaveIssueAnnotationButton")).IsNull();
                await Assert.That(annotationPane.GetVisualDescendants().OfType<Expander>().Any()).IsFalse();
                await Assert.That(view.FindControl<SplitButton>("IssueDetailPrepareMenuButton")).IsNull();
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (model.Browser.HasUnsavedIssueAnnotation && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(20).ConfigureAwait(true);
                }

                await Assert.That(model.Browser.DetailIssue?.AnnotationHistory?.Count).IsEqualTo(2);
                await Assert.That(model.Browser.DetailIssue?.CurrentAnnotation?.Revision).IsEqualTo(2);
                await Assert.That(model.Browser.DetailIssue?.CurrentAnnotation?.Comments?[1].Markdown)
                    .IsEqualTo("Keep the original behavior.");
                await Assert.That(model.Browser.DetailIssue?.CurrentAnnotation?.Comments?[0].Markdown)
                    .IsEqualTo("Clarify the selected requirement.");
                await Assert.That(model.Browser.DetailIssue?.IsStale).IsTrue();
                await Assert.That(model.Browser.HasUnsavedIssueAnnotation).IsFalse();
                await Assert.That(model.Browser.IssueHistoryText.Contains("earlier-native-revision", StringComparison.Ordinal)).IsTrue();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var highlight = highlights.AnnotationBounds(second.Id)!.Value;
                var highlightPoint = highlights.TranslatePoint(highlight.Center, window)!.Value;
                window.MouseDown(highlightPoint, MouseButton.Left);
                window.MouseUp(highlightPoint, MouseButton.Left);
                window.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(second.IsSelected).IsTrue();
                var locate = annotationPane.GetVisualDescendants().OfType<Button>()
                    .Single(item => item.Name == "LocateIssueAnnotationButton" && item.DataContext == commentItem);
                await Assert.That(ToolTip.GetTip(locate)).IsNull();
                var heading = locate.TranslatePoint(new Point(6, 6), window)!.Value;
                window.MouseMove(heading);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(((ISolidColorBrush)locate.Background!).Color.A).IsEqualTo((byte)0);
                window.MouseMove(new Point(1, 1));
                locate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Assert.That(commentItem.IsSelected).IsTrue();
                await Assert.That(highlights.HighlightCount).IsEqualTo(2);
                await Assert.That(view.FindControl<Button>("AnalyzeIssueDefinitionButton")).IsNull();
                await Assert.That(window.FindControl<Button>("AnalyzeIssueFromChatButton")).IsNull();

                await ResizeIssueQuoteAsync(window, highlights, commentItem, second).ConfigureAwait(true);
                await Assert.That(await model.Browser.FlushIssueAnnotationsAsync().ConfigureAwait(true)).IsTrue();
                await Assert.That(model.Browser.DetailIssue!.CurrentAnnotation!.Comments![0]).IsEqualTo(commentItem.ToComment());

                model.Prompt = "Clarify acceptance coverage.";
                var chatButton = window.FindControl<Button>("SendChatButton")!;
                await Assert.That(chatButton.IsEnabled).IsTrue();
                await ((IAsyncRelayCommand)chatButton.Command!).ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(chat.SentIntent).IsEqualTo(ChatIntent.Discuss);
                await Assert.That(chat.SentContext).IsEqualTo(expected);

                model.HeaderBreadcrumbs[^2].Navigate!.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(view.FindControl<Grid>("IssueDetailPage")!.IsVisible).IsFalse();
                await Assert.That(view.FindControl<Grid>("ProjectOverview")!.IsVisible).IsTrue();
                await Assert.That(model.HeaderBreadcrumbs[^1].Label).IsEqualTo("Issues");
                var indicator = list.GetVisualDescendants().OfType<StackPanel>().Single(panel => panel.Name == "IssueAnnotationIndicator");
                await Assert.That(indicator.IsEffectivelyVisible).IsTrue();
                var annotationCount = indicator.GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "IssueAnnotationCount");
                await Assert.That(annotationCount.Text).IsEqualTo("2");
                PopupCoordinator.CloseActive();

                var check = list.GetVisualDescendants().OfType<CheckBox>().Single();
                await Assert.That(check.IsEffectivelyEnabled).IsTrue();
                var prepared = list.GetVisualDescendants().OfType<TextBlock>().Single(item => item.Name == "IssuePreparationLabel");
                await Assert.That(prepared.IsVisible).IsFalse();
                await Assert.That(ToolTip.GetTip(check)).IsEqualTo(task.DisplayReference);
                model.Browser.PreparationQueue = new(0, 0, [], [new(Guid.NewGuid(), "repo", PreparationStatus.NeedsInput, 1,
                    "Choose an output", DateTimeOffset.UtcNow, project, [observation.Reference,]),]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(prepared.Text).IsEmpty();
                await Assert.That(ToolTip.GetTip(check)).IsEqualTo(task.DisplayReference);
                await Assert.That(check.IsEffectivelyEnabled).IsTrue();
                model.Browser.PreparationQueue = PreparationQueueSnapshot.Empty;
                var batch = new TaskPreparation(Guid.NewGuid(), [observation.Reference, new(902, "r1"),], "main", false,
                    PreparationStatus.NeedsInput, [], [], [new(observation.Issue.Id, "", "Choose an output"),], null, null);
                model.Browser.PreparationRequests = [new(batch, "Batch"),];
                Dispatcher.UIThread.RunJobs();
                await Assert.That(prepared.Text).IsEmpty();
                await Assert.That(ToolTip.GetTip(check)).IsEqualTo(task.DisplayReference);
                var retry = new TaskPreparation(Guid.NewGuid(), [observation.Reference,], "main", false,
                    PreparationStatus.Prepared, [], [task.Id,], [], null, null);
                model.Browser.PreparationRequests = [new(batch, "Batch"), new(retry, "Retry"),];
                Dispatcher.UIThread.RunJobs();
                await Assert.That(prepared.IsVisible).IsFalse();
                await Assert.That(ToolTip.GetTip(check)).IsEqualTo(task.DisplayReference);
                model.Browser.PreparationRequests = [];
                model.Browser.ToggleRowCommand.Execute(observation);
                await Assert.That(model.Browser.IsRowSelected(observation)).IsTrue();
                await Assert.That(model.Browser.PreparationSelection.Count).IsEqualTo(0);
                var outdated = task with
                {
                    Revisions = [task.Current with
                    {
                        Sources = [task.Current.Sources.Single() with { Source = earlier.Reference, },],
                    },],
                };
                var changed = new TaskOverview(outdated, PreparedTaskStatus.Backlog, null);
                await Assert.That(model.Browser.SourceChangeText(changed)).Contains($"#{observation.Issue.Number}");
                await Assert.That(await model.Browser.NavigateToChatContextAsync(expected).ConfigureAwait(true)).IsTrue();
                await Assert.That(model.Browser.IsIssueDetailOpen).IsTrue();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(highlights.HighlightCount).IsEqualTo(2);
                await Assert.That(model.Browser.IssueAnnotationComments[0].ToComment()).IsEqualTo(commentItem.ToComment());
                foreach (var item in model.Browser.IssueAnnotationComments.ToArray())
                {
                    var locateButton = annotationPane.GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Name == "LocateIssueAnnotationButton" && button.DataContext == item);
                    locateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(item.Number).IsEqualTo(1);
                    model.Browser.RemoveIssueAnnotationCommentCommand.Execute(item);
                    Dispatcher.UIThread.RunJobs();
                }

                await Assert.That(await model.Browser.FlushIssueAnnotationsAsync().ConfigureAwait(true)).IsTrue();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                await Assert.That(annotationPane.IsEffectivelyVisible).IsFalse();
                await Assert.That(highlights.HighlightCount).IsEqualTo(0);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TypedReferencesOpenRealIssueTaskAndReviewViewsAcrossProjectsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var first = await fixture.RegisterAsync().ConfigureAwait(false);
        var firstSource = fixture.Service.State.Projects.Single().Issues.Issues.Single();
        var firstRepository = fixture.Repository;
        fixture.RepositoryById = id => id == firstRepository.Id ? firstRepository : fixture.Repository;
        fixture.RemoteFullName = "owner/other";
        fixture.Repository = fixture.Repository with { Id = 43, FullName = fixture.RemoteFullName, };
        var checkout = Path.Combine(fixture.Root, "other");
        Directory.CreateDirectory(checkout);
        var second = await fixture.Service.RegisterAsync(checkout, "origin",
            fixture.Service.State.Connections.Single().Connection.Id, false, CancellationToken.None).ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single(item => item.Registration.Identity == second).Registration;
        var review = new ManagedReview(1, 201, 21, new Uri("https://github.com/owner/other/pull/21"),
            ["candidate-old", "candidate-current",]);
        var issues = new ManagedIssues(new(1, [firstSource,], []), [review,]);
        var task = new PreparedTask(1,
            [new(1, "development", "Linked Task", "Deliver", "Context", [], [], [], "main", "commit", [], [], "Delivery"),], null);
        var tasks = new LinkedTaskFixture(new([new(task, PreparedTaskStatus.Backlog, null),], [], [firstSource,], []));
        var resolver = new ProjectObjectResolver(fixture.Service, tasks, issues);
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime,
                fixture.Service, appearance, tasks, issues, resolver);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                await model.Browser.OpenFolderAsync(fixture.Root).ConfigureAwait(true);
                await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                model.Browser.SelectProjectCommand.Execute(fixture.Service.State.Projects.Single(item
                    => item.Registration.Identity == first));
                Dispatcher.UIThread.RunJobs();
                var view = window.GetVisualDescendants().OfType<WorkspaceBrowserView>().Single();
                await Assert.That(view.FindControl<TextBox>("ObjectReferenceInput")).IsNull();
                model.Browser.ObjectReferenceText = "owner/other/!1";
                await model.Browser.OpenObjectReferenceCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                await Assert.That(model.Browser.SelectedProject?.Registration.Identity).IsEqualTo(second);
                await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(2);
                await Assert.That(model.Browser.SelectedReview?.Reference).IsEqualTo("!1");
                await Assert.That(model.Browser.ReviewNativeReference).IsEqualTo("PR #21");
                await Assert.That(model.Browser.IsReviewDetailOpen).IsTrue();
                await Assert.That(model.ChatScope?.WorkspaceId).IsEqualTo(registration.ProjectStateId);
                var reviewDetail = view.FindControl<ReviewDetailView>("ReviewDetailPage")!;
                await Assert.That(reviewDetail.FindControl<SelectableTextBlock>("CurrentReviewCandidate")!.Text)
                    .IsEqualTo("candidate-current");
                await Assert.That(reviewDetail.FindControl<ItemsControl>("ReviewCandidateHistory")!.ItemCount).IsEqualTo(2);
                await Assert.That(reviewDetail.FindControl<Button>("OpenReviewRepositoryButton")!.IsVisible).IsTrue();
                model.Browser.ReviewSearch = "not-a-matching-review";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.VisibleReviews.Count).IsEqualTo(0);
                model.Browser.ReviewSearch = "21";
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.Browser.VisibleReviews.Count).IsEqualTo(1);

                model.Browser.ObjectReferenceText = "#1";
                await model.Browser.OpenObjectReferenceCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(0);
                await Assert.That(model.Browser.IssueDetailReference).IsEqualTo("#1");
                await Assert.That(model.ChatScope?.IssueId).IsEqualTo(1);

                model.Browser.ObjectReferenceText = "&1";
                await model.Browser.OpenObjectReferenceCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Browser.SelectedProjectTab).IsEqualTo(1);
                await Assert.That(model.Browser.SelectedTask?.Task.Reference).IsEqualTo("&1");
                await Assert.That(model.ChatScope?.TaskId).IsEqualTo(1);

                model.Browser.ObjectReferenceText = "!99";
                await model.Browser.OpenObjectReferenceCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(model.Browser.ObjectReferenceDiagnostic.Length > 0).IsTrue();
                await Assert.That(model.Browser.SelectedTask?.Task.Id).IsEqualTo(1);
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static IssueDefinition CreateDefinition(TaskIssueSelection source, int version, string title, string? guidance)
    {
        return new(1, version, source, title, "Objective", "Background", ["Scope",], ["Constraints",],
            [new("r1", "Outcome requirement"), new("r2", "Frame requirement", Kind: TaskCriterionKind.Frame),],
            [
                new("c1", "r1", "Outcome", "Outcome proof", TaskCriterionKind.Outcome),
                new("c2", "r2", "Preserve existing behavior", "Frame proof", TaskCriterionKind.Frame),
            ], ["Unresolved question",], new(DateTimeOffset.UnixEpoch.AddMinutes(version), "main", "target-commit",
                RuntimeKind.Codex, "model", "session", "run", guidance, [], false));
    }

    private static async Task ResizeIssueQuoteAsync(MainWindow window, IssueAnnotationHighlightLayer layer,
        IssueAnnotationCommentViewModel note, IssueAnnotationCommentViewModel next)
    {
        Point Handle(string name)
        {
            window.UpdateLayout();
            var control = layer.Children.Single(child => child.Classes.Contains(name));
            return control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
        }

        Point NextLine(bool start)
        {
            var text = layer.AnnotationBounds(next.Id)!.Value;
            return layer.TranslatePoint(new Point(start ? text.Left : text.Right, text.Center.Y), window)!.Value;
        }

        var original = note.ToComment();
        var end = Handle("issueRangeEnd");
        var target = NextLine(false);
        window.MouseDown(end, MouseButton.Left);
        window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(layer.Children.Count(child => child.Classes.Contains("issueRegion") && child.DataContext == note))
            .IsGreaterThan(1);
        await Assert.That(note.ToComment()).IsEqualTo(original);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.MouseUp(target, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(note.ToComment()).IsEqualTo(original);
        await Assert.That(layer.Children.Count(child => child.Classes.Contains("issueRegion") && child.DataContext == note))
            .IsEqualTo(1);

        window.MouseDown(Handle("issueRangeEnd"), MouseButton.Left);
        window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        window.MouseUp(target, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        await Assert.That(note.Quote).IsEqualTo("Requirement Keep existing behavior");
        var badge = layer.Children.Single(child => child.Classes.Contains("issueReference") && child.DataContext == note);
        await Assert.That(badge.Bounds.Bottom <= layer.AnnotationBounds(note.Id)!.Value.Top).IsTrue();

        var start = NextLine(true);
        window.MouseDown(Handle("issueRangeStart"), MouseButton.Left);
        window.MouseMove(start, RawInputModifiers.LeftMouseButton);
        window.MouseUp(start, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        await Assert.That(note.Quote).IsEqualTo(next.Quote);
        await Assert.That(note.TextOffset).IsEqualTo(next.TextOffset);
        await Assert.That(note.Markdown).IsEqualTo(original.Markdown);
        await Assert.That(note.Id).IsEqualTo(original.Id);
        await Assert.That(note.IsSelected).IsTrue();
        var badges = layer.Children.Where(child => child.Classes.Contains("issueReference")).ToArray();
        await Assert.That(badges[0].Bounds.Intersects(badges[1].Bounds)).IsFalse();
    }

    private sealed class ManagedIssues(ManagedIssue issue, IReadOnlyList<ManagedReview>? reviews = null) : IManagedIssueService
    {
        public string? Guidance { get; private set; }

        public int? SelectedId { get; private set; }

        public int DetailReads { get; private set; }

        public Task<ManagedIssue> ReadDetailAsync(RepositoryIdentity project, int issueId, CancellationToken cancellationToken)
        {
            DetailReads++;
            return Task.FromResult(issue);
        }

        public Task<IReadOnlyList<ManagedIssue>> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ManagedIssue>>([issue,]);
        }

        public Task<ManagedIssue> AnalyzeAsync(RepositoryIdentity project, int issueId, string? guidance,
            CancellationToken cancellationToken)
        {
            Guidance = guidance;
            SelectedId = issueId;
            var definition = CreateDefinition(issue.Source.Reference, 2, "Current definition", guidance);
            issue = issue with
            {
                Definitions = [.. issue.Definitions, definition with
                    { Provenance = definition.Provenance with { Discussion = issue.Discussion, }, },],
            };
            return Task.FromResult(issue);
        }

        public Task<ManagedIssue> SaveAnnotationAsync(RepositoryIdentity project, int issueId, int expectedRevision, string markdown,
            CancellationToken cancellationToken, IReadOnlyList<IssueAnnotationComment>? comments = null)
        {
            issue = issue with
            {
                AnnotationHistory = [.. issue.AnnotationHistory ?? [],
                    new(expectedRevision + 1, markdown, DateTimeOffset.UtcNow, comments),],
            };
            return Task.FromResult(issue);
        }

        public Task<IReadOnlyList<ManagedReview>> ReadReviewsAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ManagedReview>>(reviews ?? []);
        }

        public Task<ManagedReview> ObserveReviewAsync(RepositoryIdentity project, long nativeId, int nativeNumber, Uri nativeUrl,
            string candidateRevision, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class LinkedTaskFixture(TaskProjectView view) : ITaskService
    {
        public Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
        {
            return Task.FromResult(view);
        }

        public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
            IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
            TaskControlAction action, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}