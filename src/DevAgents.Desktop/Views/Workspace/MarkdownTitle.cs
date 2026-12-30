// -----------------------------------------------------------------------
// <copyright file="MarkdownTitle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Markup.Xaml.MarkupExtensions;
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
        var writer = new TitleWriter(Inlines ??= [], FontWeight);
        foreach (var block in document.Descendants<LeafBlock>())
        {
            if (block.Inline is not { } content)
            {
                continue;
            }

            if (writer.HasContent)
            {
                writer.Text(" ");
            }

            writer.Append(content);
        }

        if (!writer.HasContent)
        {
            writer.Text(text);
        }

        writer.Finish();
    }

    /// <summary>Reuses attached text runs and spans as a row changes its title.</summary>
    private sealed class TitleWriter(InlineCollection target, FontWeight weight)
    {
        private int _index;

        public bool HasContent
        {
            get
            {
                return _index != 0;
            }
        }

        public void Text(string text, bool code = false, bool underline = false)
        {
            var run = Next<Run>();
            run.FontWeight = weight;
            if (code)
            {
                run.Bind(FontFamilyProperty, new DynamicResourceExtension("MarkdownCodeFontFamily"));
            }
            else if (run.IsSet(FontFamilyProperty))
            {
                run.ClearValue(FontFamilyProperty);
            }

            if (underline)
            {
                run.TextDecorations = Avalonia.Media.TextDecorations.Underline;
            }
            else if (run.IsSet(TextDecorationsProperty))
            {
                run.ClearValue(TextDecorationsProperty);
            }

            run.Text = text;
        }

        public void Append(ContainerInline source)
        {
            foreach (var item in source)
            {
                switch (item)
                {
                    case LiteralInline literal:
                        Text(literal.Content.ToString());
                        break;

                    case CodeInline code:
                        Text(code.Content, code: true);
                        break;

                    case HtmlEntityInline entity:
                        Text(entity.Transcoded.ToString());
                        break;

                    case AutolinkInline link:
                        Text(link.Url, underline: true);
                        break;

                    case LineBreakInline:
                        Text(" ");
                        break;

                    case EmphasisInline:
                    case LinkInline:
                        AppendSpan((ContainerInline)item);
                        break;

                    case ContainerInline container:
                        Append(container);
                        break;
                }
            }
        }

        public void Finish()
        {
            while (target.Count > _index)
            {
                target.RemoveAt(target.Count - 1);
            }
        }

        private void AppendSpan(ContainerInline source)
        {
            var span = Next<Span>();
            var strike = source is EmphasisInline { DelimiterChar: '~', };
            var bold = !strike && source is EmphasisInline { DelimiterCount: > 1, };
            if (source is LinkInline)
            {
                span.ClearValue(FontWeightProperty);
                span.TextDecorations = Avalonia.Media.TextDecorations.Underline;
            }
            else
            {
                span.FontWeight = bold ? FontWeight.Bold : weight;
                if (strike)
                {
                    span.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
                }
                else
                {
                    span.ClearValue(TextDecorationsProperty);
                }
            }

            if (source is EmphasisInline && !strike && !bold)
            {
                span.FontStyle = FontStyle.Italic;
            }
            else
            {
                span.ClearValue(FontStyleProperty);
            }

            var nested = new TitleWriter(span.Inlines, bold ? FontWeight.Bold : weight);
            nested.Append(source);
            nested.Finish();
        }

        private T Next<T>()
            where T : Avalonia.Controls.Documents.Inline, new()
        {
            if (_index < target.Count && target[_index] is not T)
            {
                Finish();
            }

            if (_index == target.Count)
            {
                target.Add(new T());
            }

            return (T)target[_index++];
        }
    }
}