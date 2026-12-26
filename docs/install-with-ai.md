# AI-Guided Installation and Uninstallation Guide

This document is an execution runbook for an AI coding agent (such as Codex CLI, Antigravity, Gemini CLI, or Claude Code) helping a user install, verify, troubleshoot, or safely uninstall **DevAgents** on Windows, macOS, or Linux.

Follow the procedures and guardrails below in order. Do not improvise around native installers, security controls, or user data boundaries.

---

## Non-Negotiable Rules (Guardrails)

1. **Inspect first, confirm before acting.**
   Perform read-only host and prerequisite checks first. Present a concise plan showing the target release version and channel, exact asset name, installation or removal paths, and prerequisite status. Wait for explicit user confirmation before downloading, installing, modifying, or deleting anything.
2. **Use official GitHub Releases and native platform mechanisms.**
   Always install from [TedToolkit/DevAgents Releases](https://github.com/TedToolkit/DevAgents/releases) using the native platform package (Velopack installer on Windows, `.dmg` on macOS, `.tar.gz` archive on Linux). **Never** fall back to `git clone` or building from source with `dotnet` unless the user explicitly asks to build from source.
3. **Verify checksums when available.**
   When `SHA256SUMS` is published with the selected release, verify the downloaded asset's SHA-256 checksum before installing. Abort immediately on mismatch.
4. **Never silently bypass OS security controls.**
   On macOS, DevAgents bundles are ad-hoc signed unless notarized with a maintainer's Apple Developer ID. Explain this clearly and link [Apple's guidance on opening downloaded apps](https://support.apple.com/en-us/102445). Never run `xattr -dr com.apple.quarantine` without the user's explicit consent.
5. **Protect credentials and tokens.**
   Never print, log, echo, or exfiltrate host credentials, OAuth tokens, personal access tokens, or environment secrets.
6. **Never touch external prerequisites or user repositories.**
   During installation, troubleshooting, or uninstallation, **never** uninstall, modify, or clear authentication for external tools (`git`, Codex CLI / `~/.codex`, Antigravity or Gemini CLI / `~/.gemini`, Passenger IDE) or user Git repositories.

---

## Release Channels and Platform Assets

### Selecting a Release Channel

- **Stable channel (default):**
  Query `https://api.github.com/repos/TedToolkit/DevAgents/releases/latest` (or run `gh release view -R TedToolkit/DevAgents`).
- **Nightly pre-release channel (only when the user explicitly requests nightly/pre-release):**
  Query `https://api.github.com/repos/TedToolkit/DevAgents/releases` for the latest pre-release (tagged `yyyy.M.d.N-nightly`).

### Current Release Assets

| OS & Architecture | Release Asset | Format / Mechanism |
| --- | --- | --- |
| Windows x64 (`win-x64`) | `DevAgents-windows-x64.exe` | Velopack installer (pack ID `DevAgentsApp`) |
| macOS Apple Silicon (`osx-arm64`) | `DevAgents-macos-arm64.dmg` | Disk image containing `DevAgents.app` |
| macOS Intel (`osx-x64`) | `DevAgents-macos-x64.dmg` | Disk image containing `DevAgents.app` |
| Linux x64 (`linux-x64`) | `DevAgents-linux-x64.tar.gz` | Archive extracting `devagents/DevAgents` |
| All platforms | `SHA256SUMS` | SHA-256 checksums for all release assets |

> **Important (Windows Velopack):** Do **not** manually download or extract `releases.win-x64.json` or `DevAgentsApp-*-win-x64-full.nupkg`. Those are internal Velopack update-feed files; always run `DevAgents-windows-x64.exe`.

### Legacy Release Compatibility

Older releases (such as `2026.12.21.40`) used versioned portable filenames without `SHA256SUMS`:
- Windows x64: `DevAgents-<version>-win-x64.exe` or `DevAgents-<version>-win-x64.zip`
- macOS Apple Silicon: `DevAgents-<version>-osx-arm64.tar.gz`
- macOS Intel: `DevAgents-<version>-osx-x64.tar.gz`
- Linux x64: `DevAgents-<version>-linux-x64.tar.gz`

Always inspect the asset list of the chosen release first. If the latest stable release only provides legacy portable assets, inform the user (and optionally mention the nightly pre-release channel if they specifically want the Windows Velopack installer or macOS `.dmg`).

### Unsupported Architectures

Prebuilt binaries are not currently published for `win-arm64` or `linux-arm64`. If the host uses an unsupported architecture, explain this clearly and ask whether the user wants to stop or build from source (which requires the .NET 11 SDK).

---

## Installation Procedure

### Step 1 — Inspect Host and Prerequisites (Read-Only)

Run read-only checks to gather:

1. **OS and CPU architecture:**
   - Windows: `[System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture` (PowerShell)
   - macOS / Linux: `uname -s` and `uname -m`
2. **Existing DevAgents installation:**
   - Windows: Check `%LOCALAPPDATA%\DevAgentsApp\current\DevAgents.exe` (Velopack) and `where.exe DevAgents`.
   - macOS: Check `/Applications/DevAgents.app`.
   - Linux: Check `${XDG_DATA_HOME:-$HOME/.local/share}/devagents/DevAgents` and `command -v devagents`.
3. **Required and optional prerequisites:**
   - **Git (required):** `git --version`
   - **Subscription-backed AI runtime (at least one recommended):**
     - Official Codex CLI: `codex --version` (or `DEVAGENTS_CODEX_EXECUTABLE`). Note that interactive `codex login` is owned by Codex.
     - Antigravity CLI (`agy`) or Gemini CLI (`gemini`), or `DEVAGENTS_GEMINI_EXECUTABLE` (optional/alternative).
   - **Passenger IDE (optional, recommended for C# semantic tooling):**
     - Windows: `%LOCALAPPDATA%\PassengerIDE\current\Passenger.exe` or `%LOCALAPPDATA%\PassengerIDE\Passenger.exe`
     - macOS: `/Applications/Passenger.app/Contents/MacOS/Passenger`
     - Linux: `~/.local/bin/passenger-ide`, `/usr/local/bin/passenger-ide`, or `/usr/bin/passenger-ide`
     - Or `DEVAGENTS_PASSENGER_EXECUTABLE`.

### Step 2 — Confirm the Plan with the User

Before downloading or modifying anything, present:
- Detected OS, architecture, and existing DevAgents status
- Selected release tag, channel (`stable` or `nightly`), and exact asset filename
- Target install location
- Status of Git, Codex/Antigravity/Gemini CLI, and Passenger IDE

Wait for explicit user confirmation.

### Step 3 — Download and Verify

Download the selected asset (and `SHA256SUMS` if present in the release) into a fresh temporary directory using `gh release download` (if `gh` is available) or `curl` / `Invoke-WebRequest`.

If `SHA256SUMS` is present:
- Windows (PowerShell): compare `(Get-FileHash -Algorithm SHA256 <asset>).Hash` against the matching entry in `SHA256SUMS`.
- macOS: `shasum -a 256 -c` (or compare `shasum -a 256 <asset>` with `SHA256SUMS`).
- Linux: `sha256sum -c --ignore-missing SHA256SUMS`.

If verification fails, delete the temporary files and stop.

### Step 4 — Install Natively per OS

- **Windows (`DevAgents-windows-x64.exe`):**
  Run the Velopack installer directly and wait for completion:
  ```powershell
  Start-Process -FilePath $installerPath -Wait
  ```
  The installed executable lives at `%LOCALAPPDATA%\DevAgentsApp\current\DevAgents.exe`, with a Start Menu shortcut and built-in Velopack auto-updater.
  *(If installing a legacy `DevAgents-<version>-win-x64.exe` or `.zip`, place it in a user-approved directory instead.)*

- **macOS (`DevAgents-macos-<arch>.dmg`):**
  Mount read-only, copy `DevAgents.app` to `/Applications/`, and detach:
  ```sh
  MOUNT_DIR="$(mktemp -d)"
  hdiutil attach -nobrowse -readonly -mountpoint "$MOUNT_DIR" "$DMG_PATH"
  ditto "$MOUNT_DIR/DevAgents.app" "/Applications/DevAgents.app"
  hdiutil detach "$MOUNT_DIR"
  ```
  Inform the user that the bundle is ad-hoc signed and may trigger Gatekeeper on first launch; share [Apple's guidance on opening downloaded apps](https://support.apple.com/en-us/102445). Only run `xattr -dr com.apple.quarantine /Applications/DevAgents.app` if the user explicitly agrees.
  *(If installing a legacy `DevAgents-<version>-osx-<arch>.tar.gz`, extract `DevAgents.app` into `/Applications/`.)*

- **Linux (`DevAgents-linux-x64.tar.gz`):**
  Extract into `${XDG_DATA_HOME:-$HOME/.local/share}` (which creates `devagents/DevAgents`), ensure executable permissions, and link into `~/.local/bin`:
  ```sh
  DATA_DIR="${XDG_DATA_HOME:-$HOME/.local/share}"
  mkdir -p "$DATA_DIR" "$HOME/.local/bin"
  tar -xzf "$ARCHIVE_PATH" -C "$DATA_DIR"
  chmod 755 "$DATA_DIR/devagents/DevAgents"
  ln -sf "$DATA_DIR/devagents/DevAgents" "$HOME/.local/bin/devagents"
  ```
  Warn the user if `~/.local/bin` is not in `PATH`, and offer to create `~/.local/share/applications/devagents.desktop` pointing to `$DATA_DIR/devagents/DevAgents`.

### Step 5 — Verify and Hand Off

1. Run `<DevAgents-executable> --version` and confirm it exits `0` and prints the installed version.
2. Run `<DevAgents-executable> --check-codex` (inspects runtime and Passenger availability without starting a model turn).
3. Remove the temporary download directory.
4. Report clearly what is ready and what still requires manual user interaction:
   - Launching the desktop application
   - Signing in to Codex (`codex login` or **Settings → Agents** inside DevAgents)
   - Adding GitHub or GitLab connections in **Application Settings → Connections**

---

## Uninstallation Procedure (Tiered and Conservative)

### Step 1 — Close DevAgents

Ask the user to quit DevAgents (including system tray residency) before uninstalling, or request confirmation before stopping any running `DevAgents` process.

### Step 2 — Choose a Cleanup Tier (Default: Tier 1)

Present the tiers below and ask which tier the user wants. **Default to Tier 1.**

#### Tier 1 — Application Only (Default)

Removes only the DevAgents application binary/bundle and shortcuts while preserving all local settings, credentials, and repository data.

- **Windows (Velopack):**
  Run the Velopack uninstaller and wait for completion:
  ```powershell
  & "$env:LOCALAPPDATA\DevAgentsApp\Update.exe" --uninstall
  ```
  **Do not** manually `Remove-Item` `%LOCALAPPDATA%\DevAgentsApp` when `Update.exe` is present, as doing so leaves broken Start Menu shortcuts and Apps & Features registry entries.
  *(For legacy portable installs, remove only the user-confirmed portable directory and any manually created shortcuts.)*
- **macOS:**
  Remove `/Applications/DevAgents.app`.
- **Linux:**
  Remove `${XDG_DATA_HOME:-$HOME/.local/share}/devagents`, `~/.local/bin/devagents`, and `~/.local/share/applications/devagents.desktop` (if present).

#### Tier 2 — Application Data and Host Credentials (Opt-In)

Requires **explicit second confirmation** after listing the exact existing paths on the host.

- **Local application data directory** (`SpecialFolder.LocalApplicationData` + `DevAgents`):
  - **Windows:** `%LOCALAPPDATA%\DevAgents`
  - **macOS & Linux:** `${XDG_DATA_HOME:-$HOME/.local/share}/DevAgents`
  *(Contains `runtime.json`, `appearance.json`, `logs/`, `connections/`, `chat/`, `tasks/`, `relinks/`, caches, and update state.)*
- **Host credential vault entries:**
  DevAgents stores GitHub/GitLab connection tokens in the OS keyring via KeySharp (namespace `com.tedtoolkit.devagents`, service `DevAgents`, legacy service `DevAgents GitHub`).
  - Prefer asking the user to remove accounts inside DevAgents (**Application Settings → Connections**) before uninstalling, or guide them to remove `DevAgents` / `DevAgents GitHub` entries in Windows Credential Manager, macOS Keychain Access, or Linux Secret Service (`secret-tool`). Never print secret values.

#### Tier 3 — Per-Repository `.devagents/` Directories (Never Automatic)

Each registered Git repository stores local Issues, annotations, Task definitions, conversation history, and worktrees under its git-ignored `.devagents/` directory.

- **Never** scan disks or automatically delete `.devagents/` directories.
- Only remove `.devagents/` inside a specific repository if the user explicitly supplies that repository path and confirms permanent loss of local DevAgents state. If `.devagents/worktrees/` contains active Git worktrees, inspect `git worktree list` and prune worktrees cleanly first.

#### External Tools Off-Limits

Never remove or alter `git`, Codex CLI (`~/.codex`), Antigravity/Gemini CLI (`~/.gemini`), Passenger IDE, or repository source files.

### Step 3 — Verify

Confirm the DevAgents executable/bundle is removed and summarize clearly what was deleted versus what was preserved.

---

## Troubleshooting Reference

- **`--check-codex` reports missing runtime or authentication:**
  Confirm `codex --version` works in the user's shell and that they have completed `codex login` (or set `DEVAGENTS_CODEX_EXECUTABLE` / `DEVAGENTS_GEMINI_EXECUTABLE` if installed in a non-standard path).
- **Passenger IDE is not detected:**
  Verify one of the standard installation paths listed in Step 1, or ask the user whether they want to set `DEVAGENTS_PASSENGER_EXECUTABLE`.
- **macOS Gatekeeper blocks opening `DevAgents.app`:**
  Explain that the bundle is ad-hoc signed and point to [Apple's guidance on opening downloaded apps](https://support.apple.com/en-us/102445).
- **Linux `devagents` command not found or fails to open UI:**
  Ensure `~/.local/bin` is on `PATH` and that `DevAgents` is launched inside an active graphical desktop session (X11 or Wayland).
