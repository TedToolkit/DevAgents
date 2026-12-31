// -----------------------------------------------------------------------
// <copyright file="ScopeProbe.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Hexa.NET.ImGui;

using ktsu.ImGui.Styler;

using TedToolkit.Hexa.Raii;

namespace DevAgents.ImGuiChat;

internal static class ScopeProbe
{
    public static unsafe void Run()
    {
        ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.DisplaySize = new(1120, 800);
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;
            ImGui.NewFrame();
            const int Count = 100_000;
            const ImGuiStyleVar item = ImGuiStyleVar.FrameRounding;
            var before = ImGui.GetStyle().FrameRounding;
            Action raw = () =>
            {
                ImGui.PushStyleVar(item, 5f);
                ImGui.PopStyleVar();
            };
            Action ted = () => { using var scope = ImGuiRaii.StyleVar(item, 5f); };
            Action ktsu = () => { using var scope = new ScopedStyleVar(item, 5f); };
            foreach (var (name, action) in new[] { ("Raw", raw), ("Hexa.Raii", ted), ("ktsu", ktsu), })
            {
                for (var i = 0; i < Count; i++)
                {
                    action();
                }

                for (var round = 0; round < 3; round++)
                {
                    var start = GC.GetAllocatedBytesForCurrentThread();
                    for (var i = 0; i < Count; i++)
                    {
                        action();
                    }

                    var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
                    Console.WriteLine($"{name}: {bytes} managed bytes / {Count} scopes");
                }

                if (ImGui.GetStyle().FrameRounding != before)
                {
                    throw new InvalidOperationException("Unbalanced style stack");
                }
            }

            ImGui.EndFrame();
        }
        finally
        {
            ImGui.DestroyContext();
        }
    }
}