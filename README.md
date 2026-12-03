<div align="center">

# ClaudeGo — Claude Code on your OpenCode Go subscription

**Run Claude Code with the models in your [OpenCode Go](https://opencode.ai/go) plan — Kimi, GLM, DeepSeek and the rest — from one `claudego` command.**
A small Windows app sets up your key, picks a model for each role, shows your Go usage and installs the command. Free, open source, no proxy.

[![Latest release](https://img.shields.io/github/v/release/ehabmansour1/ClaudeGo?label=download&color=0067D6)](https://github.com/ehabmansour1/ClaudeGo/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/ehabmansour1/ClaudeGo/total?color=00BCD4)](https://github.com/ehabmansour1/ClaudeGo/releases)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows)](#install)
[![License: MIT](https://img.shields.io/github/license/ehabmansour1/ClaudeGo)](LICENSE)
[![Build](https://img.shields.io/github/actions/workflow/status/ehabmansour1/ClaudeGo/build.yml)](https://github.com/ehabmansour1/ClaudeGo/actions)

![ClaudeGo: Claude Code on your OpenCode Go subscription](docs/social-preview.png)

**[⬇ Download ClaudeGo (zip, 320 KB)](https://github.com/ehabmansour1/ClaudeGo/releases/latest)**

</div>

## Why ClaudeGo

OpenCode Go exposes an Anthropic-compatible endpoint, so Claude Code can talk to it directly — you only need the right environment variables. ClaudeGo sets them up for you and keeps them out of your normal Claude Code setup:

- **No proxy** — no claude-code-router, no local server, no Node. Claude Code talks straight to `opencode.ai`.
- **One command, three shells** — type `claudego` in cmd, PowerShell or Git Bash. Plain `claude` keeps working with your Anthropic account.
- **A model per role** — pick the main model, the Sonnet-class model, the subagent model and the background model from your plan's catalog.
- **See your limits** — 5-hour, weekly and monthly Go usage at a glance, with reset times.
- **Compare models** — context size, prices per 1M tokens, your plan's monthly allowance per model, and a one-click test.
- **Keeps your setup** — `claudego` uses its own config folder, and can share your existing Claude Code skills, commands, agents and plugins with it.
- **Portable** — a small zip: no installer, no admin rights, no telemetry.

## Install

1. Subscribe to [OpenCode Go](https://opencode.ai/go) and copy your API key (it starts with `oc_sk_`).
2. [Download `ClaudeGo-<version>-win-x64.zip`](https://github.com/ehabmansour1/ClaudeGo/releases/latest) and extract **the whole zip** into a folder you keep, e.g. `C:\Users\<you>\ClaudeGo\` (the Start-menu shortcut points to it). `ClaudeGo.exe` needs the three Microsoft WebView2 DLLs next to it.
3. Run `ClaudeGo.exe`. Windows SmartScreen may say *"Windows protected your PC"* because the exe isn't code-signed yet — click **More info → Run anyway**. Some antivirus web filters also warn about brand-new unsigned downloads; every release is built by GitHub Actions from this source, and you can always [build it yourself](#build-from-source).
4. In the **Setup** card, paste the key and click **Verify & install**. ClaudeGo checks the key with OpenCode, saves it with sensible default models, and installs the `claudego` command.
5. Open a **new** terminal and run `claudego` — or click **Open claudego** in the app. If ClaudeGo had to add `%USERPROFILE%\.local\bin` to your PATH, close and reopen Windows Terminal or VS Code first (a new tab in a window that was already open may not see it), or just use **Open claudego**.

**Or with [Scoop](https://scoop.sh):**

```powershell
scoop bucket add ehabmansour1 https://github.com/ehabmansour1/scoop-bucket
scoop install claudego
```

Then open **ClaudeGo** from the Start menu and continue at step 4.

Requirements:

- Windows 10 or 11 (x64).
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) — built into Windows 11. On Windows 10 it is often already installed; if not, ClaudeGo shows the download link.
- [Claude Code](https://docs.claude.com/en/docs/claude-code/setup) installed (the native installer or npm). ClaudeGo tells you if it can't find `claude`.

**Uninstall:** in the **Command** card click **Remove** (deletes the two `claudego` launcher files ClaudeGo wrote), then delete the ClaudeGo folder and the *ClaudeGo* Start-menu shortcut. Your key, settings and `claudego` sessions stay in `%USERPROFILE%\.claude-go` — delete that folder too if you want them gone. The app's browser cache is in `%LOCALAPPDATA%\ClaudeGo`.

## How it works

Claude Code reads its endpoint, key and models from environment variables. The `claudego` command sets them from your saved settings and then starts `claude`:

| Variable | Value |
|---|---|
| `ANTHROPIC_BASE_URL` | `https://opencode.ai/inference/go/anthropic` |
| `ANTHROPIC_AUTH_TOKEN` | your Go key (`GO_API_KEY`) |
| `ANTHROPIC_API_KEY` | cleared, so an Anthropic key in your environment can't take over |
| `ANTHROPIC_MODEL`, `ANTHROPIC_DEFAULT_OPUS_MODEL` | main model (`GO_MODEL`) |
| `ANTHROPIC_DEFAULT_SONNET_MODEL` | Sonnet model (`GO_SONNET`) |
| `ANTHROPIC_DEFAULT_HAIKU_MODEL` | background model (`GO_HAIKU`) |
| `CLAUDE_CODE_SUBAGENT_MODEL` | subagent model (`GO_SUBAGENT`) |
| `CLAUDE_CONFIG_DIR` | `%USERPROFILE%\.claude-go` — a separate Claude Code config, so `claudego` and `claude` don't share logins or history |

### Settings file

Everything is saved in `%USERPROFILE%\.claude-go\profile.env`, a plain `KEY=value` file (LF line endings, `#` comments) that the app edits for you:

```ini
GO_API_KEY=oc_sk_...
GO_MODEL=kimi-k3.1-pro
GO_SONNET=glm-5.3
GO_HAIKU=deepseek-v4.1-flash
GO_SUBAGENT=glm-5.3
GO_SKIP_PERMISSIONS=0
```

The values above are the defaults written when you first save a key (any role that is still empty gets one; if a default is missing from your plan's model list, ClaudeGo picks a listed model instead). You can edit the file by hand; ClaudeGo keeps any lines it doesn't know.

### The `claudego` command

**Install** writes two launchers to `%USERPROFILE%\.local\bin` — the folder where Claude Code's native installer puts `claude.exe`, so it is normally on your PATH already (if not, ClaudeGo adds it to your user PATH):

- `claudego.cmd` — for cmd and PowerShell.
- `claudego` (a bash script, no extension) — for Git Bash.

It also creates the `.claude-go` config folder and, if you leave *Share my Claude Code skills, commands, agents and plugins* on, links `skills`, `commands`, `agents` and `plugins` there to the ones in your `%USERPROFILE%\.claude` (NTFS junctions; nothing is copied or deleted). Any arguments are passed on to Claude Code unchanged, e.g. `claudego --continue`. If a `claudego.cmd` or `claudego` that ClaudeGo didn't write is already there, it is kept as a `.bak` copy first, and **Remove** never deletes it.

**One-off model override** — use another main model for one session without changing your settings:

```bat
:: cmd
cmd /c "set CLAUDEGO_MODEL=glm-5.3&& claudego"
```

```powershell
# PowerShell (lasts for this terminal)
$env:CLAUDEGO_MODEL = 'glm-5.3'; claudego
```

```bash
# Git Bash
CLAUDEGO_MODEL=glm-5.3 claudego
```

### Model roles

| Role | Used by Claude Code for |
|---|---|
| **Main** | your conversation, and anything that asks for the Opus model |
| **Sonnet** | anything that asks for the Sonnet model (e.g. `/model sonnet`) |
| **Subagents** | the subagents Claude Code starts for side tasks |
| **Background** | small background jobs Claude Code sends to the Haiku model, such as titles and summaries — pick a cheap, fast model |

Every Go text model works through the Anthropic endpoint, whatever API its vendor normally uses.

## Screenshots

<p align="center">
  <img src="docs/panel.png" alt="ClaudeGo main window: Go usage for the 5-hour window, this week and this month, and the models in use" width="720">
</p>

<p align="center">
  <img src="docs/models.png" alt="ClaudeGo available models table with context, prices per 1M tokens, plan allowance and value" width="720">
</p>

<p align="center">
  <img src="docs/setup.png" alt="ClaudeGo first-run setup: paste your OpenCode Go key and install the claudego command" width="720">
</p>

## Usage limits

OpenCode Go checks your usage against your plan's limit in three windows:

- **5-hour window** — up to 20% of your monthly limit in any rolling 5 hours.
- **Weekly** — up to 50% of your monthly limit; the week resets on Monday at 00:00 UTC.
- **Monthly** — the full limit for your billing month.

ClaudeGo shows how much of each window you have **used**, and when it resets (amber from 70%, red from 90%).

Each model also has its own **monthly allowance** that depends on your plan (Go, Go Plus or Go Teams). ClaudeGo detects your plan and shows the allowance in the models table, next to the price per 1M input and output tokens. **Value** = allowance ÷ output price: higher means more work per month before that model runs out. Some models cost double at weekday peak hours; they are marked **2× peak**.

## FAQ

**How do I use Claude Code with OpenCode Go?**
Install Claude Code, run ClaudeGo, paste your Go API key and click **Verify & install**. Then type `claudego` in a new terminal. Under the hood it points `ANTHROPIC_BASE_URL` at `https://opencode.ai/inference/go/anthropic` — see [How it works](#how-it-works).

**Do I need a proxy like claude-code-router?**
No. OpenCode Go speaks the Anthropic Messages API itself, so Claude Code connects to it directly.

**Which model is best for frontend?**
There is no single answer, and the catalog changes. Open **Available models** and hover a model to read its description, or type e.g. `frontend` in the **Filter** box (it searches the descriptions too). Compare the allowance and value for your plan, and use **Test** to try a model. Then try it for one session with `CLAUDEGO_MODEL` before making it your main model.

**Does it work in Git Bash / WSL?**
Git Bash: yes, through the `claudego` bash script. WSL is not covered — the launchers run the Windows `claude`, not one installed inside WSL.

**Will it change my normal Claude Code setup?**
No. `claudego` uses its own config folder (`%USERPROFILE%\.claude-go`). `claude` keeps using your Anthropic login and `%USERPROFILE%\.claude`. With sharing on, both see the same skills, commands, agents and plugins.

**Where is my API key stored?**
In plain text in `%USERPROFILE%\.claude-go\profile.env`. Like everything in your user profile it is readable by your Windows account (and administrators), not by other standard users — but any program you run can read it. It is sent only to `opencode.ai`. ClaudeGo shows it masked.

**Is skip-permissions on by default?**
No. Claude Code asks before running commands and editing files, as usual. The **Skip permission prompts** toggle adds `--dangerously-skip-permissions` to `claudego`; only turn it on if you understand the risk.

**How do I check my OpenCode Go usage?**
Open ClaudeGo — the top of the window shows the 5-hour, weekly and monthly usage. See [Usage limits](#usage-limits).

**Can I keep using my Claude subscription too?**
Yes. Use `claude` for your Anthropic account and `claudego` for OpenCode Go, side by side.

## Build from source

Uses the C# compiler that ships with Windows:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The first build downloads the pinned [Microsoft WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) from NuGet into `.deps\`. The result is `ClaudeGo.exe` in the repo root (with the three WebView2 DLLs copied next to it) and the release zip in `out\`.

Release builds are made by GitHub Actions (`.github/workflows/build.yml`) from the tagged source.

### Developer options

| Option | What it does |
|---|---|
| `--demo` | Runs with sample data: no network calls, and it never reads or changes your settings, launchers or PATH (it only uses its own WebView2 cache in `%LOCALAPPDATA%\ClaudeGo`). |
| `--demo --shot <folder>` | Saves the README images (`panel.png`, `models.png`, `setup.png`, `social-preview.png`) to the folder and exits. |
| `--selftest <file>` | Read-only check of your real setup (settings file found, usage call, model count, install state) written to a text file. Never writes the key. |
| `--home <dir>` | Uses `<dir>` instead of your user profile for `.claude-go` and `.local\bin`. Doesn't touch PATH or the Start menu. |
| `--install-test <dir>` | Installs the launchers, config folder and junctions into `<dir>` (no PATH or Start-menu changes) and writes a report to `<dir>\install-test.txt`. |
| `--devtools` | Enables the WebView2 developer tools. |

## Privacy

ClaudeGo itself sends requests only to `opencode.ai`, with your key, to check your usage, list models, detect your plan (one 1-token request to a cheap model each time the app opens; it counts toward your usage) and run the model tests you start. It has no telemetry and no local server, and it turns off WebView2's SmartScreen lookups for its own page. It stores your settings in `%USERPROFILE%\.claude-go\profile.env` and its browser cache in `%LOCALAPPDATA%\ClaudeGo`. The GitHub link in the footer opens in your default browser only when you click it.

## Third-party notices

The ClaudeGo zip includes the [Microsoft WebView2 SDK](https://www.nuget.org/packages/Microsoft.Web.WebView2) (`Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.WinForms.dll`, `WebView2Loader.dll`), © Microsoft Corporation, unmodified and signed by Microsoft, redistributed under its BSD-style license. The full license text and notices are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is also attached to every release.

## Disclaimer

ClaudeGo is an unofficial, independent project. It is not affiliated with, endorsed by or supported by Anthropic, OpenCode or SST. "Claude" and "Claude Code" are trademarks of Anthropic. Your use of OpenCode Go is subject to OpenCode's terms.

## License

[MIT](LICENSE) © Ehab Mansour
