// -----------------------------------------------------------------------
// <copyright file="DesktopWindow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using System.Runtime.InteropServices;

using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.SDL3;
using Hexa.NET.SDL3;

namespace DevAgents.ImGui.Controls;

public sealed unsafe partial class DesktopWindow(RenderScheduler scheduler, SdlWindowChrome chrome)
{
    private static readonly SDLDialogFileCallback _picked = OnPicked;

    private Hexa.NET.SDL3.SDLWindowPtr _window;

    private volatile bool _activate;

    private volatile bool _exiting;

    public string Preedit { get; private set; } = "";

    public bool EditorFocused { get; set; }

    public bool Submit { get; private set; }

    public bool Dark { get; private set; }

    public ImTextureRef Icons { get; private set; }

    public ImTextureRef Logo { get; private set; }

    public void Activate()
    {
        _activate = true;
        scheduler.RequestFrame();
    }

    public void Close()
    {
        _exiting = true;
        scheduler.RequestFrame();
    }

    public Task<string?> PickPathAsync(bool folder, in CancellationToken cancellationToken)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(result);
        if (folder)
        {
            SDL.ShowOpenFolderDialog(_picked, GCHandle.ToIntPtr(handle), _window, (byte*)null, false);
        }
        else
        {
            SDL.ShowOpenFileDialog(_picked, GCHandle.ToIntPtr(handle), _window, default(SDLDialogFileFilterPtr), 0, (byte*)null, false);
        }

        return result.Task.WaitAsync(cancellationToken);
    }

    public void Run(Action<float> initialize, Action pump, Action draw, Func<int, string?>? snapshot = null)
    {
        ArgumentNullException.ThrowIfNull(initialize);
        ArgumentNullException.ThrowIfNull(pump);
        ArgumentNullException.ThrowIfNull(draw);
        var testing = snapshot is not null;
        Check(SDL.Init((uint)SDLInitFlags.Video));
        const SDLWindowFlags flags = SDLWindowFlags.Resizable | SDLWindowFlags.HighPixelDensity
            | SDLWindowFlags.Hidden | SDLWindowFlags.Borderless;

        var scale = testing ? 1 : Math.Clamp(SDL.GetDisplayContentScale(SDL.GetPrimaryDisplay()), 1, 2);
        var width = (int)(1460 * scale);
        var height = (int)(880 * scale);
        SDLRect usable = default;
        if (!testing && SDL.GetDisplayUsableBounds(SDL.GetPrimaryDisplay(), ref usable))
        {
            width = Math.Min(width, usable.W - 40);
            height = Math.Min(height, usable.H - 80);
        }

        _window = SDL.CreateWindow("DevAgents", width, height, (ulong)flags);
        Check(!_window.IsNull);
        chrome.Attach(_window, scale);
        SDL.SetWindowMinimumSize(_window, (int)(1060 * scale), (int)(680 * scale));
        var renderer = !testing
            ? SDL.CreateRenderer(_window, (byte*)null) : SDL.CreateRenderer(_window, "software");
        Check(!renderer.IsNull);
        _renderer = renderer;
        var surface = SDL.LoadPNG(Path.Combine(AppContext.BaseDirectory, "logo.png"));
        Check(!surface.IsNull);
        SDL.SetWindowIcon(_window, surface);
        var texture = SDL.CreateTextureFromSurface(renderer, surface);
        SDL.DestroySurface(surface);
        Check(!texture.IsNull);
        Logo = new(null, new(texture.Handle));
        var atlas = SDL.LoadPNG(Path.Combine(AppContext.BaseDirectory, "icons.png"));
        Check(!atlas.IsNull);
        var icons = SDL.CreateTextureFromSurface(renderer, atlas);
        SDL.DestroySurface(atlas);
        Check(!icons.IsNull);
        Icons = new(null, new(icons.Handle));
        var ctx = Gui.CreateContext();
        var io = Gui.GetIO();
        io.IniFilename = null;
        ImGuiImplSDL3.SetCurrentContext(ctx);
        var target = (Hexa.NET.ImGui.Backends.SDL3.SDLRenderer*)renderer.Handle;
        Check(ImGuiImplSDL3.InitForSDLRenderer((Hexa.NET.ImGui.Backends.SDL3.SDLWindow*)_window.Handle, target));
        Check(ImGuiImplSDL3.SDLRenderer3Init(target));
        try
        {
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
            scheduler.Start();
            initialize(scale);
            Hexa.NET.SDL3.SDLEvent e = default;
            var clock = Stopwatch.StartNew();
            var settle = 2;
            var minimized = false;
            var keys = new HashSet<SDLScancode>();
            var frame = 0;
            while (!_exiting)
            {
                var active = keys.Count > 0 || (frame > 0 && Gui.IsMouseDown(ImGuiMouseButton.Left));
                var blink = !minimized && io.WantTextInput;
                var received = false;
                if ((minimized || (settle == 0 && !active)) && !scheduler.Pending)
                {
                    received = SDL.WaitEventTimeout(ref e, blink ? 400 : 1000);
                    if (!received && !blink && !scheduler.Pending)
                    {
                        continue;
                    }
                }

                if (!testing && !minimized && frame > 0 && clock.ElapsedMilliseconds < 16)
                {
                    SDL.Delay((uint)Math.Max(0, 16 - clock.ElapsedMilliseconds));
                }

                clock.Restart();
                if (_activate)
                {
                    _activate = false;
                    SDL.RestoreWindow(_window);
                    SDL.RaiseWindow(_window);
                }

                Submit = false;
                _drops.Clear();
                var composing = Preedit.Length > 0;
                while (received || SDL.PollEvent(ref e))
                {
                    received = false;
                    if (scheduler.IsWake(e.Type))
                    {
                        continue;
                    }

                    var kind = (SDLEventType)e.Type;

                    // Allow ImGui to apply queued input, focus changes and layout on subsequent frames.
                    settle = Math.Max(settle, kind is SDLEventType.KeyDown or SDLEventType.MouseButtonDown ? 3 : 2);
                    switch (kind)
                    {
                        case SDLEventType.WindowMinimized:
                            minimized = true;
                            keys.Clear();
                            break;

                        case SDLEventType.WindowRestored:
                        case SDLEventType.WindowMaximized:
                            minimized = false;
                            break;

                        case SDLEventType.DropFile:
                            if (Marshal.PtrToStringUTF8((nint)e.Drop.Data) is { } pathToOpen)
                            {
                                _drops.Add((pathToOpen, new(e.Drop.X, e.Drop.Y)));
                            }

                            break;

                        case SDLEventType.KeyDown:
                            keys.Add(e.Key.Scancode);
                            break;

                        case SDLEventType.KeyUp:
                            keys.Remove(e.Key.Scancode);
                            break;

                        case SDLEventType.WindowFocusLost:
                            keys.Clear();
                            break;
                    }

                    if (kind is SDLEventType.Quit or SDLEventType.WindowCloseRequested or SDLEventType.Terminating)
                    {
                        return;
                    }

                    if (kind == SDLEventType.TextEditing)
                    {
                        Preedit = Marshal.PtrToStringUTF8((nint)e.Edit.Text) ?? "";
                        composing |= Preedit.Length > 0;
                    }

                    if (kind is SDLEventType.TextInput or SDLEventType.WindowFocusLost)
                    {
                        Preedit = "";
                    }

                    if (kind == SDLEventType.KeyDown && e.Key.Scancode is SDLScancode.Return or SDLScancode.KpEnter
                        && EditorFocused && (e.Key.Mod & 0x0f03) == 0)
                    {
                        Submit |= !composing && e.Key.Repeat == 0;
                        continue;
                    }

                    ImGuiImplSDL3.ProcessEvent((Hexa.NET.ImGui.Backends.SDL3.SDLEvent*)&e);
                }

                scheduler.Acknowledge();
                pump();
                if (minimized || _exiting)
                {
                    continue;
                }

                chrome.Refresh();
                EditorFocused = false;
                ImGuiImplSDL3.SDLRenderer3NewFrame();
                ImGuiImplSDL3.NewFrame();
                Gui.NewFrame();
                Dark = SDL.GetSystemTheme() == SDLSystemTheme.Dark;
                draw();
#if DEBUG
                if (testing && frame == 1)
                {
                    chrome.CheckRegions();
                }
#endif
                Gui.Render();
                SDL.RenderClear(renderer);
                ImGuiImplSDL3.SDLRenderer3RenderDrawData(Gui.GetDrawData(), target);
                if (snapshot?.Invoke(frame) is { } path)
                {
                    var pixels = SDL.RenderReadPixels(renderer, default);
                    Check(!pixels.IsNull);
                    try
                    {
                        Check(SDL.SavePNG(pixels, path));
                    }
                    finally
                    {
                        SDL.DestroySurface(pixels);
                    }
                }

                SDL.RenderPresent(renderer);
                ReleasePreviews(false);
                if (frame == 0 && !testing)
                {
                    Check(SDL.ShowWindow(_window));
                }

                frame++;
                settle = Math.Max(0, settle - 1);
            }
        }
        finally
        {
            scheduler.Stop();
            ImGuiImplSDL3.SDLRenderer3Shutdown();
            ImGuiImplSDL3.Shutdown();
            Gui.DestroyContext();
            ReleasePreviews(true);
            SDL.DestroyTexture(icons);
            SDL.DestroyTexture(texture);
            SDL.DestroyRenderer(renderer);
            SDL.DestroyWindow(_window);
            GC.KeepAlive(chrome);
            SDL.Quit();
        }
    }

    private static void OnPicked(void* data, byte** files, int index)
    {
        var handle = GCHandle.FromIntPtr((nint)data);
        var result = (TaskCompletionSource<string?>)handle.Target!;
        handle.Free();
        if (files is null)
        {
            result.TrySetException(new InvalidOperationException(SDL.GetErrorS()));
            return;
        }

        result.TrySetResult(Marshal.PtrToStringUTF8((nint)files[0]));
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