// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;

using DevAgents.ChatLab;

using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.SDL3;
using Hexa.NET.SDL3;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.ImGuiChat;

internal static unsafe class Program
{
    private static void Main(string[] args)
    {
        if (args is ["--measure"])
        {
            ScopeProbe.Run();
            return;
        }

        var record = args is ["--record", _];
        var capture = args is ["--check" or "--record" or "--profile" or "--driver", var path] ? Path.GetFullPath(path) : null;
        if (capture is not null)
        {
            Directory.CreateDirectory(capture);
        }

        Check(SDL.Init((uint)SDLInitFlags.Video));
        var flags = SDLWindowFlags.Resizable | SDLWindowFlags.HighPixelDensity;
        if (capture is not null)
        {
            flags |= SDLWindowFlags.Hidden;
        }

        var scale = capture is not null ? 1 : Math.Clamp(SDL.GetDisplayContentScale(SDL.GetPrimaryDisplay()), 1, 2);
        var width = (int)(1120 * scale);
        var height = (int)(800 * scale);
        SDLRect usable = default;
        if (capture is null && SDL.GetDisplayUsableBounds(SDL.GetPrimaryDisplay(), ref usable))
        {
            width = Math.Min(width, usable.W - 40);
            height = Math.Min(height, usable.H - 80);
        }

        var window = SDL.CreateWindow("DevAgents  /  Chat Lab", width, height, (ulong)flags);
        Check(!window.IsNull);
        SDL.SetWindowMinimumSize(window, (int)(630 * scale), (int)(510 * scale));
        var renderer = capture is null || args[0] == "--driver"
            ? SDL.CreateRenderer(window, (byte*)null) : SDL.CreateRenderer(window, "software");
        Check(!renderer.IsNull);
        var ctx = ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.IniFilename = null;
        ImGuiImplSDL3.SetCurrentContext(ctx);
        var target = (Hexa.NET.ImGui.Backends.SDL3.SDLRenderer*)renderer.Handle;
        Check(ImGuiImplSDL3.InitForSDLRenderer((Hexa.NET.ImGui.Backends.SDL3.SDLWindow*)window.Handle, target));
        Check(ImGuiImplSDL3.SDLRenderer3Init(target));
        try
        {
            using var services = ChatRun.Services()
                .AddSingleton(provider => new ChatView(scale, provider.GetRequiredService<Conversation[]>()))
                .BuildServiceProvider();
            var view = services.GetRequiredService<ChatView>();
            if (args is ["--profile" or "--driver", var destination])
            {
                File.WriteAllText(Path.Combine(destination, "renderer.txt"), SDL.GetRendererNameS(renderer));
                services.GetRequiredService<ChatRun>().Profile(destination, text =>
                {
                    ImGuiImplSDL3.SDLRenderer3NewFrame();
                    ImGuiImplSDL3.NewFrame();
                    ImGui.NewFrame();
                    view.SetDraft(text);
                    view.Draw(0);
                    ImGui.Render();
                }, () =>
                {
                    SDL.RenderClear(renderer);
                    ImGuiImplSDL3.SDLRenderer3RenderDrawData(ImGui.GetDrawData(), target);
                    SDL.FlushRenderer(renderer);
                }, file =>
                {
                    var pixels = SDL.RenderReadPixels(renderer, default);
                    Check(!pixels.IsNull);
                    Check(SDL.SavePNG(pixels, file));
                    SDL.DestroySurface(pixels);
                });
                return;
            }

            var clock = Stopwatch.StartNew();
            Hexa.NET.SDL3.SDLEvent e = default;
            for (var frame = 0; ; frame++)
            {
                var composing = view.Preedit.Length > 0;
                while (SDL.PollEvent(ref e))
                {
                    var kind = (SDLEventType)e.Type;
                    if (kind is SDLEventType.Quit or SDLEventType.WindowCloseRequested or SDLEventType.Terminating)
                    {
                        return;
                    }

                    if (kind == SDLEventType.TextEditing)
                    {
                        view.Preedit = Marshal.PtrToStringUTF8((nint)e.Edit.Text) ?? "";
                        composing |= view.Preedit.Length > 0;
                    }

                    if (kind is SDLEventType.TextInput or SDLEventType.WindowFocusLost)
                    {
                        view.Preedit = "";
                    }

                    // Ignore lock keys. Leave Shift+Enter to the multiline editor.
                    const int Modifiers = 0x0fc3;
                    if (kind == SDLEventType.KeyDown && e.Key.Scancode is SDLScancode.Return or SDLScancode.KpEnter
                        && view.Enter((e.Key.Mod & Modifiers) == 0, composing, e.Key.Repeat != 0))
                    {
                        continue;
                    }

                    ImGuiImplSDL3.ProcessEvent((Hexa.NET.ImGui.Backends.SDL3.SDLEvent*)&e);
                }

                ImGuiImplSDL3.SDLRenderer3NewFrame();
                ImGuiImplSDL3.NewFrame();
                if (capture is not null)
                {
                    view.CheckFrame(frame);
                }

                ImGui.NewFrame();
                view.Draw(capture is null ? Math.Min(clock.Elapsed.TotalSeconds, 0.1) : 0.05);
                clock.Restart();
                ImGui.Render();
                SDL.RenderClear(renderer);
                ImGuiImplSDL3.SDLRenderer3RenderDrawData(ImGui.GetDrawData(), target);
                if (capture is not null && (record || frame is 5 or 20 or 175 or 192 or 214))
                {
                    var pixels = SDL.RenderReadPixels(renderer, default);
                    Check(!pixels.IsNull);
                    Check(SDL.SavePNG(pixels, Path.Combine(capture, $"chat-{frame}.png")));
                    SDL.DestroySurface(pixels);
                    if (frame == 214)
                    {
                        view.Verify();
                        return;
                    }
                }

                SDL.RenderPresent(renderer);
                if (capture is null)
                {
                    SDL.Delay(view.Streaming || view.Editing ? 15u : 32u);
                }
            }
        }
        finally
        {
            ImGuiImplSDL3.SDLRenderer3Shutdown();
            ImGuiImplSDL3.Shutdown();
            ImGui.DestroyContext();
            SDL.DestroyRenderer(renderer);
            SDL.DestroyWindow(window);
            SDL.Quit();
        }
    }

    private static void Check(bool success)
    {
        if (success)
        {
            return;
        }

        throw new InvalidOperationException(SDL.GetErrorS());
    }
}