// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

using DevAgents.ChatLab;
using DevAgents.Desktop.Views;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.AvaloniaChatProbe;

internal sealed class Program(Conversation[] examples, ChatRun run)
{
    private readonly StackPanel messages = new() { Spacing = 14, };

    private readonly TextBox draft = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 65, };

    private readonly ScrollViewer history = new();

    private readonly List<MarkdownDocumentView> documents = [];

    private static void Main(string[] args)
    {
        if (args is not ["--profile", var output])
        {
            return;
        }

        AppBuilder.Configure<Avalonia.Application>().UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions() { UseHeadlessDrawing = false, }).SetupWithoutStarting();
        var app = Avalonia.Application.Current!;
        app.Styles.Add(new FluentTheme());
        var source = new Uri("avares://MarkView.Avalonia/Themes/MarkdownTheme.axaml");
        app.Styles.Add(new StyleInclude(source) { Source = source, });
        app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        using var services = ChatRun.Services().AddSingleton<Program>().BuildServiceProvider();
        services.GetRequiredService<Program>().Profile(output);
    }

    private void Profile(string output)
    {
        var root = new Grid() { ColumnDefinitions = new("230,*"), Background = new SolidColorBrush(Color.Parse("#12161E")), };
        var sidebar = new StackPanel() { Margin = new(16), Spacing = 12, };
        sidebar.Children.Add(new TextBlock() { Text = "DevAgents", FontSize = 21, });
        foreach (var sample in examples)
        {
            sidebar.Children.Add(new Button() { Content = sample.Title, });
        }

        sidebar.Children.Add(new TextBlock() { Text = "Local simulation", });
        root.Children.Add(sidebar);
        var body = new Grid() { RowDefinitions = new("69,*,154"), Margin = new(26, 0), };
        Grid.SetColumn(body, 1);
        root.Children.Add(body);
        var header = new DockPanel();
        var replay = new Button() { Content = "Replay", };
        DockPanel.SetDock(replay, Dock.Right);
        header.Children.Add(replay);
        header.Children.Add(new TextBlock() { Text = examples[0].Title, VerticalAlignment = VerticalAlignment.Center, });
        body.Children.Add(header);
        history.Content = messages;
        Grid.SetRow(history, 1);
        body.Children.Add(history);
        var composer = new StackPanel() { Margin = new(0, 10), Spacing = 6, };
        composer.Children.Add(draft);
        composer.Children.Add(new Button() { Content = "Send", HorizontalAlignment = HorizontalAlignment.Right, });
        Grid.SetRow(composer, 2);
        body.Children.Add(composer);
        var window = new Window()
        {
            Width = 1120,
            Height = 800,
            FontFamily = new("avares://AvaloniaChatProbe/Fonts#IBM Plex Sans SC"),
            FontSize = 17,
            Content = root,
        };
        window.Show();
        try
        {
            draft.Focus();
            using var image = new RenderTargetBitmap(new PixelSize(1120, 800));
            run.Profile(output, text =>
            {
                Update(text);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                history.ScrollToEnd();
                window.UpdateLayout();
            }, () => image.Render(root), path => image.Save(path, PngBitmapEncoderOptions.Default));
        }
        finally
        {
            window.Close();
        }
    }

    private void Update(string text)
    {
        if (draft.Text != text)
        {
            draft.Text = text;
            draft.CaretIndex = text.Length;
        }

        var items = examples[0].Messages;
        for (var i = documents.Count; i < items.Count; i++)
        {
            var item = items[i];
            var row = new StackPanel() { Margin = new(44, 8, 0, 0), Spacing = 6, };
            var heading = new DockPanel();
            var copy = new Button() { Content = "Copy", };
            DockPanel.SetDock(copy, Dock.Right);
            heading.Children.Add(copy);
            heading.Children.Add(new TextBlock()
            {
                Text = item.Author == "Owner" ? "You" : "DevAgents",
                Foreground = Brushes.Turquoise,
                FontWeight = FontWeight.Bold,
            });
            row.Children.Add(heading);
            var viewer = new MarkdownDocumentView() { Markdown = item.Text, };
            documents.Add(viewer);
            row.Children.Add(viewer);
            messages.Children.Add(row);
        }

        if (documents[^1].Markdown == items[^1].Text)
        {
            return;
        }

        documents[^1].Markdown = items[^1].Text;
    }
}