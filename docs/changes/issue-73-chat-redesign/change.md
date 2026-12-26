# Issue #73: Redesign Right-Side Chat Pane with Tab-Aware Switching, Structured Options, and Status Tracking

## Goal

Redesign the right-side Chat pane so that it is simple, conversational (turn-by-turn), tab-aware across all scopes (`Issues`, `Tasks`, `Reviews`, `Settings`, `Setup`, and item details `#N`, `&N`, `!N`, Preparation), powered by the dedicated `AgentRole.Chat` with Antigravity-style structured question options, and tracked in the bottom Status Bar for unread and waiting-for-response conversations.

## Architecture & Slices

1. **Contracts, Storage & Dedicated Chat Agent (`DevAgents.Application.Contracts`, `DevAgents.Agents`, `DevAgents.Application`, `DevAgents.Infrastructure`)**
   - Add `ChatTabKind`, `ChatQuestion`, and `ChatQuestionOption`; extend `ChatContext` (`ReviewId`, `Tab`), `AggregateChatScope` (`Tab`), and `ChatMessage` (`Questions`) with backwards-compatible defaults.
   - Update `ChatProjectData` validation and AOT JSON contexts.
   - Add `ChatReplySchema`, `ChatReplyResponse`, `ChatReplyJsonContext`, `ChatReplyParser`, and `ChatPromptBuilder` in `DevAgents.Agents/Chat/` so `AgentRole.Chat` responds concisely per active tab/item and emits structured question options when clarifying or offering choices.
   - Update `ChatService` and `ChatService.Aggregate` to supply tab-aware context evidence and parse structured replies with plain-text fallback.

2. **Per-Conversation State, Tab-Aware Switching & Status Tracking (`DevAgents.Desktop`)**
   - Key conversation state by `ChatConversationKey` (`Project` or `Aggregate`) with per-context draft preservation, snapshot caching, and non-canceling in-flight requests across tab/scope switches.
   - Deterministically resolve the active conversation for every tab (`Issues`, `Tasks`, `Reviews`, `Settings`, `Setup`) and item detail (`#N`, `&N`, `!N`, Preparation) without cross-tab leakage.
   - Track waiting and unread conversations in `WorkspaceViewModel.Sessions`, supporting direct click-to-navigate, in-flight cancellation, and `MarkAllChatsReadCommand`.

3. **Simple Turn-by-Turn UI & Antigravity-Style Question Card (`DevAgents.Desktop`)**
   - Differentiate Owner (primary accent bubble + right avatar + structured Q&A reply rendering), Agent (left AI avatar + clean card + attached question chin), and System/Action Event lines (low-contrast Option B centered divider with expandable details drawer) while revealing concise timestamps inline on row hover without tooltips.
   - Support morphing `Send` ↔ `Stop` composer controls and an inline per-conversation `Response stopped` + `Continue` banner when a reply is interrupted.
   - Render `Recommended` as an eyebrow above the option label to prevent clipping on narrow panes, auto-advance single-select questions, and switch the primary footer CTA between `Next` and `Submit`.
   - Implement sticky-bottom auto-scroll with a floating "Latest" jump pill when scrolled up and fix `RetryPreparationButton` visibility via `ShowRetryPreparationAction`.

## Verification Plan & Results

- `ChatServiceTests` (35/35 passed): structured `ChatQuestion` JSON reply parsing & plain-text fallback, tab-scoped `ChatContext` (`Tasks`, `Reviews`, `Settings`, `Setup`), `ReviewId`, and `AggregateChatScope` with `Tab` isolation & validation.
- `WorkspaceDesktopTests`, `IssueDesktopTests`, `DesktopAgentActivityTests`, `DesktopAppearanceTests`, `ArchitectureTests`, and `DesktopChatExperienceTests`: tab-aware switching, draft preservation, non-canceling in-flight requests, Status Bar waiting/unread tracking & `MarkAllChatsReadCommand`, and `ChatQuestionCard` interaction.
- Code formatting via `dotnet format whitespace --verify-no-changes` and `dotnet format style --verify-no-changes`.
- Full test suite via `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`.
