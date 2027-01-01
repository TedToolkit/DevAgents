# DevAgents Chat Lab

These standalone measurement fixtures live outside the production solution. To run the experimental desktop against application services, see the [ImGui desktop guide](../../docs/development/imgui-desktop.md).

## Try it

Run these commands from the DevAgents worktree on Windows x64 with the repository .NET 11 SDK.

```powershell
dotnet run -c Release --project samples/ImGuiChat
```

Select a conversation, type Chinese or paste Markdown, then use Enter to send and Shift+Enter for a new line. Replay restarts the most recent local response. Change speed, pause, resume or finish the response. Copy preserves the source Markdown. Clicking a link copies its URL. For narrow windows use Next demo to switch samples.

All replies are scripted and thread state is in memory. The input is a 64 KiB UTF-8 buffer with manual newlines. Test the platform IME with a real candidate list, including confirmation, cancellation, focus changes and different display scales. The automated check covers committed text, simulated composition, Shift+Enter and the send guard. Physical IME interaction remains unverified.

## Boundaries

- The shared ChatLab project uses the existing `Application.Contracts.Dtos.ChatMessage`. Microsoft DI creates the scripted conversations and the measurement driver for each process. Each UI has an independent composition root. The samples do not resolve production agents, access worktrees, or call remote services.
- ImGuiChat owns the SDL3 event loop, IME guard, Dear ImGui backend and message layout. It uses TedToolkit.Hexa.Raii for paired drawing calls and ktsu for Markdown and syntax highlighting. The standalone style probe compares ktsu, Hexa.Raii and raw calls. This is a sample implementation, without a live `IChatService`.
- Each message caches a parsed document and measured height for its current width and source. The viewport skips previously measured bodies outside it. Headers still scale with the message count. Streaming replaces only the active message. The fixture emits whole pipe-table rows to avoid unstable widths while a header is incomplete. Display-only hard breaks cover ordinary Chinese prose. Rich inline spans, long code lines and tables can still exceed narrow panes.
- AvaloniaChatProbe is a measurement fixture. It links the production `MarkdownDocumentView` source, uses Fluent controls, and applies changed Markdown strings as the desktop binding does. It omits the SukiUI workspace, production command handling and the rest of the desktop. Its buttons are visual fixtures.
- The separate ImGui desktop host consumes the service interfaces through DI. The sample measurements do not establish full application performance or UI parity.

## Reproduce

```powershell
dotnet run -c Release --project samples/ImGuiChat -- --check artifacts/chat-check
dotnet run -c Release --project samples/ImGuiChat -- --measure
pwsh -NoProfile -NonInteractive -File samples/ChatLab/compare.ps1 -Rounds 5
pwsh -NoProfile -NonInteractive -File build/verify.ps1 -Mode Targeted -Filter '/*/*/DesktopChatExperienceTests/*'
```

Use `--record artifacts/chat-frames` instead of `--check` for a complete sequence of 20 frames per second. The hidden window uses software rendering. The verification script exercises the original desktop. The two samples require the separate checks above.

The comparison script publishes both samples for Windows x64 in Release with the shared runtime. It excludes PDBs from byte totals, runs each backend in fresh processes, changes the order between rounds, compares the phase and message-length sequence, and saves per-frame CSV and two screenshots per run. It reports pooled nearest-rank percentiles. Output folders are unique by default.

Both programs draw 1120 × 800. The input phase applies 25 successive draft prefixes. Streams advance in simulated 50 ms steps with 2 and 20 messages. No network, delays or image encoding enter the measured callback. Rendering an unchanged frame measures forced redraw cost. Idle power requires a different test.

| Column | Meaning |
| --- | --- |
| prepare_us | Avalonia control updates, dispatcher jobs, layout and scroll, or ImGui frame construction through Render |
| elapsed_us | Preparation plus Skia bitmap rendering, SDL software rendering, or default driver submission through FlushRenderer |
| thread_bytes | Managed bytes on the calling thread across both stages. Native memory, GPU storage and other threads are excluded. |

The driver can queue asynchronous work. Its submission time cannot be compared with completed CPU rasterization. Neither path measures screen presentation, native input latency or process startup. The two layouts and feature sets differ. Verify parity and real native end-to-end interaction before deciding to replace a desktop frontend.
