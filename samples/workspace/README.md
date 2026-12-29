# Local sample project

This offline project is a scratch workspace for an individual DevAgents preview. Run `pwsh -NoProfile -File build/verify.ps1` from the checkout to verify it.

The starting implementation in `src/Items.ps1` lists the titles of saved items in their original order. Use the selected Task to extend it. Keep changes local to the assigned worktree. Do not contact repository hosts or configure remotes.

Add regression assertions to `tests/Items.Tests.ps1`. It is a standalone PowerShell script and does not require Pester. The verification entry point `build/verify.ps1` runs this file.
