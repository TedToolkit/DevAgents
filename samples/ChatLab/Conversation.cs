// -----------------------------------------------------------------------
// <copyright file="Conversation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.ChatLab;

public sealed class Conversation(string title, string prompt, string response)
{
    private int[] offsets = [];

    private string full = "";

    private double position;

    public string Title { get; } = title;

    private readonly List<ChatMessage> messages = [Create("Owner", prompt), Create("Agent", response),];

    public IReadOnlyList<ChatMessage> Messages
    {
        get
        {
            return messages;
        }
    }

    public bool Streaming { get; private set; }

    public bool Paused { get; set; }

    private static ChatMessage Create(string author, string text)
    {
        return new(Guid.NewGuid(), DateTimeOffset.UnixEpoch, author, text);
    }

    private void Update(string content)
    {
        messages[^1] = Messages[^1] with { Text = content, };
    }

    public void Replay()
    {
        if (!Streaming)
        {
            full = Messages[^1].Text;
        }

        // Emit table rows atomically so incomplete cells cannot shrink ImGui's persistent column widths.
        offsets = StringInfo.ParseCombiningCharacters(full)
            .Where(IsBoundary).ToArray();
        position = 0;
        Update("");
        Streaming = true;
        Paused = false;
    }

    private bool IsBoundary(int offset)
    {
        if (offset == 0 || full[offset - 1] == '\n')
        {
            return true;
        }

        var start = full.AsSpan(0, offset).LastIndexOf('\n') + 1;
        return full[start] != '|';
    }

    public void Send(string input)
    {
        if (Streaming || string.IsNullOrWhiteSpace(input))
        {
            return;
        }

        var count = new StringInfo(input).LengthInTextElements;
        messages.Add(Create("Owner", input));
        messages.Add(Create("Agent", $"""
            收到，共 **{count}** 个文本元素。这是本地模拟回复。

            {response}
            """));
        Replay();
    }

    public void Advance(double seconds, int rate)
    {
        if (!Streaming || Paused)
        {
            return;
        }

        var previous = (int)position;
        position += seconds * rate;
        var current = (int)position;
        if (current >= offsets.Length)
        {
            Finish();
        }
        else if (current != previous)
        {
            Update(full[..offsets[current]]);
        }
    }

    public void Finish()
    {
        if (!Streaming)
        {
            return;
        }

        Update(full);
        Streaming = false;
        Paused = false;
    }

    public static Conversation[] Examples()
    {
        return
        [
            new("Chat performance", "帮我看看 DevAgents 的聊天性能，流式输出时怎么减少重复渲染？", """
                ### 让聊天记录保持流畅

                建议把消息分成 **历史记录** 和 **正在生成的回复** 两部分。

                | 内容 | 更新策略 | 时机 |
                | --- | --- | --- |
                | 历史消息 | 复用 Markdown 文档 | 文本或宽度变化 |
                | 当前回复 | 合并新收到的文字 | 每次界面更新 |

                只在内容变化时创建新的文档，后续帧复用解析结果。

                ```csharp
                var document = new MarkdownDocument(message);
                document.Render();
                ```

                如果你向上滚动查看历史，新的回复不会把你拉回底部。
                """),
            new("Chinese input", "我想试试中文输入和中英文混排。", """
                ### 中文输入测试

                试着在输入框中连续输入一段中文，使用拼音候选词，然后按回车确认。选词时不应该提前发送消息。输入完成后，可以使用下面的快捷键。

                - **Enter** 发送消息
                - **Shift + Enter** 插入换行

                如需测试长文本，复制这条回复并粘贴到输入框，观察消息发送后的自动换行。缩小窗口再试一次，确认没有文字被截断。
                """),
            new("Markdown review", "给我一份 Markdown 格式的代码审查示例。", """
                ### Review · PR #173

                **建议** 在构建任务启动之前检查取消标记。

                > 长时间运行的任务需要及时响应取消请求。

                ```csharp
                token.ThrowIfCancellationRequested();
                await queue.RunAsync(token);
                ```

                - [x] 添加取消检查
                - [ ] 补充回归测试

                在输入框中粘贴自己的 Markdown，发送后即可预览。
                """),
        ];
    }
}