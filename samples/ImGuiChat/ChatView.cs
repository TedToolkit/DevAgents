// -----------------------------------------------------------------------
// <copyright file="ChatView.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Numerics;
using System.Text;

using DevAgents.ChatLab;

using Hexa.NET.ImGui;

using ktsu.ImGui.Markdown;
using ktsu.ImGui.SyntaxHighlighting;

using TedToolkit.Hexa.Raii;

namespace DevAgents.ImGuiChat;

internal sealed class ChatView
{
    private const string TestInput = "中文输入测试，Hello DevAgents！";

    private static readonly Vector4 Ink = Color(0xe2e8ef);

    private static readonly Vector4 Muted = Color(0x99a9bb);

    private static readonly Vector4 Mint = Color(0x62dfbf);

    private static readonly Vector4 Canvas = Color(0x12161e);

    private static readonly Vector4 Rail = Color(0x0e1118);

    private static readonly Vector4 Panel = Color(0x1b2230);

    private static readonly Vector4 Line = Color(0x2b3443);

    private static readonly Vector4 Active = Color(0x193633);

    private readonly Conversation[] examples;

    private readonly Dictionary<Guid, Message> documents = [];

    private readonly byte[] buffer = new byte[65536];

    private readonly ImFontPtr regular;

    private readonly ImFontPtr bold;

    private readonly MarkdownConfig markdown;

    private readonly float scale;

    private int index;

    private int rate = 40;

    private bool focus = true;

    private bool submit;

    private bool follow = true;

    private bool clear;

    private double copiedUntil;

    private Guid copied;

    private string previous = "";

    private string? pausedText;

    public unsafe ChatView(float scale, Conversation[] examples)
    {
        this.scale = scale;
        this.examples = examples;
        var io = ImGui.GetIO();
        regular = io.Fonts.AddFontFromFileTTF(Path.Combine(AppContext.BaseDirectory, "Fonts", "IBMPlexSansSC-Regular.ttf"), 17 * scale);
        bold = io.Fonts.AddFontFromFileTTF(Path.Combine(AppContext.BaseDirectory, "Fonts", "IBMPlexSansSC-Bold.ttf"), 17 * scale);
        var monoPath = Path.Combine(AppContext.BaseDirectory, "Fonts", "MapleMonoNormalNL-CN-Regular.ttf");
        var mono = io.Fonts.AddFontFromFileTTF(monoPath, 16 * scale);
        io.FontDefault = regular;
        var style = ImGui.GetStyle();
        style.WindowBorderSize = 0;
        style.WindowPadding = Vector2.Zero;
        style.FramePadding = new Vector2(7, 5) * scale;
        style.FrameRounding = 6 * scale;
        style.ScrollbarSize = 10 * scale;
        style.ItemSpacing = new Vector2(7, 5) * scale;
        style.CellPadding = new Vector2(9, 6) * scale;
        style.Colors[(int)ImGuiCol.WindowBg] = Canvas;
        style.Colors[(int)ImGuiCol.Text] = Ink;
        style.Colors[(int)ImGuiCol.FrameBg] = Panel;
        style.Colors[(int)ImGuiCol.ChildBg] = Vector4.Zero;
        style.Colors[(int)ImGuiCol.Border] = Line;
        style.Colors[(int)ImGuiCol.TableHeaderBg] = Panel;
        style.Colors[(int)ImGuiCol.TableBorderStrong] = Line;
        style.Colors[(int)ImGuiCol.TableBorderLight] = Line;
        style.Colors[(int)ImGuiCol.ScrollbarBg] = Canvas;
        style.Colors[(int)ImGuiCol.ScrollbarGrab] = Color(0x394759);
        markdown = new()
        {
            FontResolver = (role, _) => role is MarkdownFontRole.Bold or MarkdownFontRole.BoldItalic
                or MarkdownFontRole.H1 or MarkdownFontRole.H2 or MarkdownFontRole.H3 ? bold : regular,
            HeadingScales = [1.5f, 1.35f, 1.23f, 1.1f, 1, 1,],
            ParagraphSpacingPixels = 7 * scale,
            CodeBlockRenderer = (language, code) =>
            {
                using var font = ImGuiRaii.Font(mono, 16 * scale);
                ImGuiSyntaxHighlighting.Render(code.TrimEnd('\n'), language ?? "text");
            },
            OnLinkClicked = url => ImGui.SetClipboardText(url),
        };
    }

    public bool Editing { get; private set; }

    public string Preedit { get; set; } = "";

    public bool Streaming
    {
        get
        {
            return Current.Streaming && !Current.Paused;
        }
    }

    private Conversation Current
    {
        get
        {
            return examples[index];
        }
    }

    public bool Enter(bool plain, bool composing, bool repeat)
    {
        if (!Editing || !plain)
        {
            return false;
        }

        submit |= !repeat && !composing && Preedit.Length == 0 && !Current.Streaming;
        return true;
    }

    public void Draw(double delta)
    {
        Current.Advance(delta, rate);
        var size = ImGui.GetIO().DisplaySize;
        ImGui.SetNextWindowPos(Vector2.Zero);
        ImGui.SetNextWindowSize(size);
        using var window = ImGuiRaii.Window("Chat Lab", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollWithMouse);
        var width = size.X / scale;
        var height = size.Y / scale;
        var sidebar = width >= 900 ? 230 : 0;
        if (sidebar > 0)
        {
            Sidebar(height);
        }

        var left = sidebar + Math.Max(26, (width - sidebar - 880) / 2);
        var right = width - (left - sidebar);
        Label(left, 21, "DevAgents   /   ", Muted, 17);
        Label(left + 115, 20, Current.Title, Ink, 18, true);
        if (Button("Replay", right - 93, 15, 93, 34, Panel, Ink))
        {
            Current.Replay();
            follow = true;
        }

        if (sidebar == 0 && Button("Next demo", right - 201, 15, 100, 34, Panel, Mint))
        {
            Switch((index + 1) % examples.Length);
        }

        Box(sidebar, 64, width - sidebar, 1, Line);
        var composer = height - 144;
        At(left, 69);
        using (var history = ImGuiRaii.Child("Messages", V(right - left, composer - 79)))
        {
            if (history)
            {
                History();
            }
        }

        Composer(left, composer, right - left);
    }

    public void SetDraft(string text)
    {
        if (previous == text)
        {
            return;
        }

        previous = text;
        ImGuiP.ClearActiveID();
        Array.Clear(buffer);
        Encoding.UTF8.GetBytes(text, buffer);
        focus = true;
    }

    public void CheckFrame(int frame)
    {
        if (frame == 2)
        {
            ImGui.GetIO().AddInputCharactersUTF8(TestInput);
        }

        if (frame == 4)
        {
            Preedit = "pin yin";
            Enter(true, false, false);
            if (submit || Draft() != TestInput)
            {
                throw new InvalidOperationException("UTF-8 input or candidate confirmation failed.");
            }

            Preedit = "";
        }

        if (frame == 7)
        {
            Enter(true, false, false);
        }

        if (frame == 177 || frame == 198)
        {
            Switch(index + 1);
        }

        if (frame == 180)
        {
            ImGui.GetIO().AddInputCharactersUTF8("第一行");
        }

        if (frame is 183 or 184)
        {
            var io = ImGui.GetIO();
            io.AddKeyEvent(ImGuiKey.ModShift, frame == 183);
            io.AddKeyEvent(ImGuiKey.Enter, frame == 183);
        }

        if (frame == 187)
        {
            ImGui.GetIO().AddInputCharactersUTF8("第二行");
        }

        if (frame == 195)
        {
            if (Draft() != "第一行\n第二行" || Current.Messages.Count != 2)
            {
                throw new InvalidOperationException("Shift+Enter did not preserve the two-line draft.");
            }

            clear = true;
        }

        if (frame == 20 && (!Streaming || Current.Messages[^1].Text.Length == 0))
        {
            throw new InvalidOperationException("No partial response.");
        }

        if (frame is not (21 or 25))
        {
            return;
        }

        if (frame == 25 && Current.Messages[^1].Text != pausedText)
        {
            throw new InvalidOperationException("Reply advanced while paused.");
        }

        pausedText = Current.Messages[^1].Text;
        Current.Paused = !Current.Paused;
    }

    public void Verify()
    {
        var chat = examples[0];
        if (chat.Messages.Count != 4 || chat.Messages[^2].Text != TestInput || chat.Streaming
            || !chat.Messages[^1].Text.EndsWith(chat.Messages[1].Text, StringComparison.Ordinal) || Draft().Length != 0)
        {
            throw new InvalidOperationException("Stream completion failed.");
        }

        Console.WriteLine($"Passed UTF-8, IME guard and streaming ({chat.Messages.Count} messages).");
    }

    private static Vector4 Color(int rgb)
    {
        return new((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);
    }

    private static uint Pack(Vector4 color)
    {
        return ImGui.ColorConvertFloat4ToU32(color);
    }

    private Vector2 V(float x, float y)
    {
        return new(x * scale, y * scale);
    }

    private void At(float x, float y)
    {
        ImGui.SetCursorPos(V(x, y));
    }

    private void Box(float x, float y, float w, float h, Vector4 color, float radius = 0)
    {
        ImGui.GetWindowDrawList().AddRectFilled(V(x, y), V(x + w, y + h), Pack(color), radius * scale);
    }

    private void Label(float x, float y, string text, Vector4 color, float size = 16, bool strong = false)
    {
        using var font = ImGuiRaii.Font(strong ? bold : regular, size * scale);
        ImGui.GetWindowDrawList().AddText(V(x, y), Pack(color), text);
    }

    private bool Button(string text, float x, float y, float w, float h, Vector4 fill, Vector4 ink, bool alignLeft = false)
    {
        At(x, y);
        using var font = ImGuiRaii.Font(bold, 15 * scale);
        var click = ImGui.InvisibleButton(text, V(w, h));
        var hover = ImGui.IsItemHovered();
        if (hover)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        Box(x, y, w, h, hover ? Vector4.Lerp(fill, Ink, 0.12f) : fill, 7);
        var offset = alignLeft ? 14 : (w - (ImGui.CalcTextSize(text).X / scale)) / 2;
        ImGui.GetWindowDrawList().AddText(V(x + offset, y + ((h - 15) / 2)), Pack(ink), text);
        return click;
    }

    private void Sidebar(float height)
    {
        Box(0, 0, 230, height, Rail);
        Box(229, 0, 1, height, Line);
        Box(20, 18, 30, 30, Mint, 8);
        Label(26, 22, ">_", Rail, 18, true);
        Label(62, 21, "DevAgents", Ink, 21, true);
        Label(23, 91, "CONVERSATIONS", Muted, 13, true);
        for (var i = 0; i < examples.Length; i++)
        {
            if (Button(examples[i].Title, 12, 120 + (i * 45), 205, 39, i == index ? Active : Rail, i == index ? Mint : Ink, true))
            {
                Switch(i);
            }
        }

        Box(22, height - 204, 184, 1, Line);
        Label(23, height - 181, "STREAM SPEED", Muted, 13, true);
        var x = 22;
        foreach (var speed in new[] { 20, 40, 80, })
        {
            if (Button(speed switch { 20 => "0.5x", 40 => "1x", _ => "2x", }, x, height - 150, 57, 33,
                speed == rate ? Active : Panel, speed == rate ? Mint : Muted))
            {
                rate = speed;
            }

            x += 64;
        }

        ImGui.GetWindowDrawList().AddCircleFilled(V(29, height - 67), 4 * scale, Pack(Mint));
        Label(43, height - 76, "Local simulation", Ink, 16, true);
        Label(23, height - 47, "ktsu.ImGui  +  Hexa.Raii", Muted, 14);
    }

    private void Switch(int next)
    {
        index = next;
        follow = true;
        focus = true;
    }

    private void History()
    {
        if (ImGui.IsWindowHovered() && ImGui.GetIO().MouseWheel > 0)
        {
            follow = false;
        }

        if (ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 1 && ImGui.GetIO().MouseWheel <= 0)
        {
            follow = true;
        }

        using var thread = ImGuiRaii.ID(index);
        for (var i = 0; i < Current.Messages.Count; i++)
        {
            var message = Current.Messages[i];
            using var id = ImGuiRaii.ID(i);
            ImGui.Dummy(V(1, 11));
            var p = ImGui.GetCursorScreenPos();
            var agent = message.Author != "Owner";
            var live = agent && Current.Streaming && message == Current.Messages[^1];
            var accent = agent ? Mint : Color(0xaeb7ff);
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(p, p + V(30, 30), Pack(agent ? Active : Color(0x303457)), 8 * scale);
            using (ImGuiRaii.Font(bold, 15 * scale))
            {
                draw.AddText(p + V(6, 7), Pack(accent), agent ? "DA" : "Me");
                draw.AddText(p + V(44, 6), Pack(accent), agent ? "DevAgents" : "You");
                if (live)
                {
                    draw.AddText(p + V(144, 6), Pack(Muted), Current.Paused ? "Paused" : "Streaming...");
                }
            }

            ImGui.SetCursorPosX(ImGui.GetWindowWidth() - (93 * scale));
            using (ImGuiRaii.Font(regular, 14 * scale))
            using (ImGuiRaii.StyleColor(ImGuiCol.Button, Canvas))
            using (ImGuiRaii.StyleColor(ImGuiCol.Text, Muted))
            {
                if (ImGui.Button(copied == message.Id && ImGui.GetTime() < copiedUntil ? "Copied" : "Copy", V(68, 28)))
                {
                    ImGui.SetClipboardText(message.Text);
                    copiedUntil = ImGui.GetTime() + 1.5;
                    copied = message.Id;
                }
            }

            ImGui.Indent(44 * scale);
            using (ImGuiRaii.Font(regular, 17 * scale))
            {
                if (!documents.TryGetValue(message.Id, out var document))
                {
                    document = new();
                    documents.Add(message.Id, document);
                }

                var available = ImGui.GetContentRegionAvail().X;
                if (document.CanSkip(message.Text, available))
                {
                    ImGui.Dummy(new Vector2(available, document.Height - ImGui.GetStyle().ItemSpacing.Y));
                }
                else
                {
                    var top = ImGui.GetCursorPosY();
                    document.Document(message.Text, available).Render(markdown);
                    document.Height = ImGui.GetCursorPosY() - top;
                }
            }

            ImGui.Unindent(44 * scale);
            ImGui.Dummy(V(1, 7));
            if (message != Current.Messages[^1])
            {
                ImGui.Separator();
            }
        }

        if (!follow)
        {
            return;
        }

        ImGui.SetScrollHereY(1);
    }

    private string Draft()
    {
        return Encoding.UTF8.GetString(buffer.AsSpan(0, Array.IndexOf(buffer, (byte)0)));
    }

    private unsafe void Composer(float x, float y, float width)
    {
        Box(x, y, width, 123, Editing ? Color(0x396e66) : Line, 13);
        Box(x + 1, y + 1, width - 2, 121, Panel, 12);
        At(x + 9, y + 8);
        if (focus)
        {
            ImGui.SetKeyboardFocusHere();
            focus = false;
        }

        if (clear)
        {
            ImGuiP.ClearActiveID();
            Array.Clear(buffer);
            ImGui.SetKeyboardFocusHere();
            clear = false;
        }

        fixed (byte* data = buffer)
        {
            ImGui.InputTextMultiline("##prompt", data, (nuint)buffer.Length, V(width - 18, 64));
        }

        Editing = ImGui.IsItemActive();
        if (buffer[0] == 0 && Preedit.Length == 0)
        {
            Label(x + 19, y + 15, "Write a message or paste Markdown...", Muted);
        }

        Label(x + 17, y + 91, Preedit.Length > 0 ? Preedit : "Enter to send     Shift + Enter for a new line", Muted, 14);
        if (Current.Streaming)
        {
            if (Button(Current.Paused ? "Resume" : "Pause", x + width - 204, y + 78, 91, 34, Line, Ink))
            {
                Current.Paused = !Current.Paused;
            }

            if (Button("Finish", x + width - 103, y + 78, 89, 34, Mint, Rail))
            {
                Current.Finish();
            }
        }
        else if ((Button("Send   ↑", x + width - 113, y + 78, 99, 34, Mint, Rail) || submit) && Preedit.Length == 0)
        {
            var input = Draft();
            if (!string.IsNullOrWhiteSpace(input))
            {
                Current.Send(input);
                clear = true;
                follow = true;
            }
        }

        submit = false;
    }
}