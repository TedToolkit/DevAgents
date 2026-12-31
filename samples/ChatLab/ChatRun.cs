// -----------------------------------------------------------------------
// <copyright file="ChatRun.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.ChatLab;

public sealed class ChatRun(Conversation[] examples)
{
    public static IServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => Conversation.Examples());
        services.AddSingleton<ChatRun>();
        return services;
    }

    public void Profile(string output, Action<string> prepare, Action render, Action<string> capture)
    {
        ArgumentNullException.ThrowIfNull(prepare);
        ArgumentNullException.ThrowIfNull(render);
        ArgumentNullException.ThrowIfNull(capture);
        Directory.CreateDirectory(output);
        var chat = examples[0];
        var csv = new List<string>() { "phase,step,messages,tail_chars,prepare_us,elapsed_us,thread_bytes", };
        const string Input = "中文输入与流式输出测试，观察历史记录变长后的变化。";
        var draft = "";
        Step("first", 0);
        Repeat("warm", 10);
        Repeat("redraw", 24);
        for (var i = 0; i < Input.Length; i++)
        {
            draft = Input[..(i + 1)];
            Step("input", i);
        }

        capture(Path.Combine(output, "input.png"));
        draft = "";
        Stream("stream2");
        for (var i = 0; i < 9; i++)
        {
            chat.Send(Input);
            chat.Finish();
        }

        Repeat("expand", 5);
        Repeat("redraw20", 24);
        Stream("stream20");
        capture(Path.Combine(output, "end.png"));
        File.WriteAllLines(Path.Combine(output, "frames.csv"), csv);

        void Step(string name, int step)
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.GetTimestamp();
            prepare(draft);
            var prepared = Stopwatch.GetTimestamp();
            render();
            var elapsed = Stopwatch.GetElapsedTime(clock).TotalMicroseconds;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            var count = chat.Messages.Count;
            var length = chat.Messages[^1].Text.Length;
            var setup = Stopwatch.GetElapsedTime(clock, prepared).TotalMicroseconds;
            csv.Add(string.Create(CultureInfo.InvariantCulture, $"{name},{step},{count},{length},{setup:F1},{elapsed:F1},{bytes}"));
        }

        void Repeat(string name, int count)
        {
            for (var i = 0; i < count; i++)
            {
                Step(name, i);
            }
        }

        void Stream(string name)
        {
            chat.Replay();
            for (var i = 0; chat.Streaming; i++)
            {
                chat.Advance(0.05, 40);
                Step(name, i);
            }
        }
    }
}