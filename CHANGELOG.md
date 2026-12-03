# Changelog

## 1.0.0 — 2026-12-03

First public release.

- `ClaudeGo.exe`: a single-file Windows app (WinForms + WebView2) for running Claude Code on an OpenCode Go subscription.
- First-run setup: paste your OpenCode Go key, verify it with OpenCode, save it with default models and install the `claudego` command in one step.
- `claudego` command for cmd, PowerShell (`claudego.cmd`) and Git Bash (`claudego`), installed to `%USERPROFILE%\.local\bin`, with the one-off `CLAUDEGO_MODEL` override.
- Separate Claude Code config folder (`%USERPROFILE%\.claude-go`), optionally sharing your skills, commands, agents and plugins through junctions.
- Model picker for the main, Sonnet, subagent and background roles.
- Go usage for the 5-hour window, this week and this month, with reset times.
- Model catalog with context size, input and output prices, per-plan monthly allowance, value and a one-click test; plan auto-detected.
- "Skip permission prompts" toggle (off by default).
- Developer options: `--demo`, `--demo --shot <folder>`, `--selftest <file>`, `--home <dir>`, `--install-test <dir>`, `--devtools`.
