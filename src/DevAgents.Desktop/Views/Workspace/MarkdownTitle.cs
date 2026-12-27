// -----------------------------------------------------------------------
// <copyright file="MarkdownTitle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevAgents.Desktop.Views;

internal sealed class MarkdownTitle : TextBlock
{
    public static readonly StyledProperty<string?> MarkdownProperty =
        AvaloniaProperty.Register<MarkdownTitle, string?>(nameof(Markdown));

    private static readonly MarkdownPipeline _pipeline =
        new MarkdownPipelineBuilder().DisableHtml().UseEmphasisExtras(EmphasisExtraOptions.Strikethrough).Build();

    public string? Markdown
    {
        get
        {
            return GetValue(MarkdownProperty);
        }

        set
        {
            SetValue(MarkdownProperty, value);
        }
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(TextBlock);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != MarkdownProperty && change.Property != FontWeightProperty)
        {
            return;
        }

        var text = Markdown?.ReplaceLineEndings(" ") ?? "";
        var document = Markdig.Markdown.Parse(text, _pipeline);
        var inlines = new InlineCollection();
        foreach (var block in document.Descendants<LeafBlock>())
        {
            if (block.Inline is not { } content)
            {
                continue;
            }

            if (inlines.Count > 0)
            {
                inlines.Add(new Run(" ") { FontWeight = FontWeight, });
            }

            AppendInlines(content, inlines, FontWeight);
        }

        if (inlines.Count == 0)
        {
            inlines.Add(new Run(text) { FontWeight = FontWeight, });
        }

        Inlines = inlines;
    }

    private static void AppendInlines(ContainerInline source, InlineCollection target, FontWeight weight)
    {
        foreach (var item in source)
        {
            switch (item)
            {
                case LiteralInline literal:
                    target.Add(new Run(literal.Content.ToString()) { FontWeight = weight, });
                    break;

                case CodeInline code:
                    target.Add(new Run(code.Content) { FontFamily = FontFamily.Parse("Consolas, monospace"), FontWeight = weight, });
                    break;

                case HtmlEntityInline entity:
                    target.Add(new Run(entity.Transcoded.ToString()) { FontWeight = weight, });
                    break;

                case AutolinkInline link:
                    target.Add(new Run(link.Url) { TextDecorations = Avalonia.Media.TextDecorations.Underline, FontWeight = weight, });
                    break;

                case LineBreakInline:
                    target.Add(new Run(" ") { FontWeight = weight, });
                    break;

                case EmphasisInline emphasis:
                    var styled = new Span() { FontWeight = weight, };
                    if (emphasis.DelimiterChar == '~')
                    {
                        styled.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
                    }
                    else if (emphasis.DelimiterCount > 1)
                    {
                        styled.FontWeight = FontWeight.Bold;
                    }
                    else
                    {
                        styled.FontStyle = FontStyle.Italic;
                    }

                    AppendInlines(emphasis, styled.Inlines, styled.FontWeight);
                    target.Add(styled);
                    break;

                case LinkInline link:
                    var label = new Span() { TextDecorations = Avalonia.Media.TextDecorations.Underline, };
                    AppendInlines(link, label.Inlines, weight);
                    target.Add(label);
                    break;

                case ContainerInline container:
                    AppendInlines(container, target, weight);
                    break;
            }
        }
    }
}