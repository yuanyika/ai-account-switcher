<p align="center">
  <img src="docs/images/hero-banner.jpg" alt="AI Account Switcher — ChatGPT / Codex & Antigravity IDE" width="100%" />
</p>

<h1 align="center">AI Account Switcher (Windows)</h1>

<p align="center">
  <a href="https://github.com/yuanyika/ai-account-switcher/actions/workflows/build-and-release.yml"><img src="https://github.com/yuanyika/ai-account-switcher/actions/workflows/build-and-release.yml/badge.svg" alt="Build & Verify" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-teal.svg" alt="License: MIT" /></a>
  <a href="#quick-start"><img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-blue.svg" alt="Platform: Windows 10/11 x64" /></a>
  <a href="#quick-start"><img src="https://img.shields.io/badge/Portable%20EXE-~175%20KB-brightgreen.svg" alt="Size: ~175 KB" /></a>
</p>

<p align="center">
  <strong>English</strong> · <a href="README.zh-CN.md">简体中文</a> · <a href="docs/GUIDE.md">Beginner's Guide</a> · <a href="SECURITY.md">Security Architecture</a>
</p>

**A minimalist, ~175 KB, zero-dependency, ad-free Windows account switcher for [ChatGPT / Codex Desktop](#showcase) and [Google Antigravity IDE](#showcase).**

Pure C# (17 source files, zero third-party packages, compiled directly with Windows' built-in `csc.exe`). Built for people who just want **fast, clean, auditable local account switching**—without installing a 50 MB all-in-one suite, background daemon, client patcher, or ad banner.

> First time here? Read the **[3-Step Beginner's Guide](docs/GUIDE.md)** for a plain-language walkthrough and FAQ.

---

## Why Minimalist?

| | Heavy All-in-One Managers | **AI Account Switcher** |
| :--- | :--- | :--- |
| **Footprint & Auditability** | 40–60 MB installer, hundreds of modules, WebView / Node / Rust toolchain | **~175 KB single portable `.exe`**, **17 C# files**, **0 dependencies** — read the code and compile yourself in 5 seconds |
| **Network & Monetization** | Remote config / announcement feeds, built-in ads or relay referrals, local WebSocket ports | **Zero ads, zero relay links, zero telemetry, zero background ports** — normal Antigravity switching is **100% offline** |
| **Client Safety** | Patches desktop bundles, injects UI scripts, runs auto-wakeup tasks, or kills processes | **Zero injection, zero auto-wakeup, never force-kills your IDE** — touches only the two official native auth slots |
| **Encryption & License** | Often stores encryption keys beside tokens or restricts commercial use (`CC BY-NC-SA`) | **Windows DPAPI (`CurrentUser`)** bound to your OS logon key + strict user ACL + **standard MIT License** |

---

## How It Actually Works

Both tools share a hardened local security core (`src/Shared/`) and swap only the official local authentication state—never modifying client binaries or injecting code:

| Portable Binary | Native Auth Target | What It Does |
| :--- | :--- | :--- |
| **`ChatGPT-Account-Switcher.exe`** *(~178 KB)* | `~/.codex/auth.json` | Encrypts each account/workspace snapshot with Windows DPAPI (keyed by SHA-256 of `account_id + user_id` so Personal Plus and Team Business under the same email never collide); reads verified 5h & weekly quotas via isolated `codex app-server`; supports isolated browser sign-in & one-click undo. |
| **`Antigravity-Account-Switcher.exe`** *(~172 KB)* | Windows Credential Manager (`gemini:antigravity`) | Uses native Win32 `CredReadW` / `CredWriteW` strictly scoped to the `gemini:antigravity` slot (`1–2560 B`) with memory zeroing; starts with zero hardcoded presets (`Slot1`, `Slot2`, …); sends gentle `WM_CLOSE` only (never force-kills `Antigravity` / `language_server` / `agy`); launches detached with clean `NUL` handles to avoid Electron `EPIPE` crashes. |

---

## Showcase

### ChatGPT / Codex Account Switcher (`ChatGPT-Account-Switcher.exe`)

![ChatGPT / Codex Account Switcher](docs/images/showcase-chatgpt-en.jpg)

### Antigravity Account Switcher (`Antigravity-Account-Switcher.exe`)

![Antigravity Account Switcher](docs/images/showcase-antigravity-en.jpg)

> Both tools support live **English / 简体中文** switching, `PerMonitorV2` high-DPI rendering, custom aliases/tags, and an optional Settings dialog (Direct / System / Custom HTTP(S) proxy, custom paths, launcher scripts). Screenshots above are rendered automatically at 150% DPI from 100% synthetic `@example.test` test data.

---

## Quick Start

### Option 1 — Download Portable `.exe` (No Installer)
1. Download `ChatGPT-Account-Switcher.exe` and/or `Antigravity-Account-Switcher.exe` from **[GitHub Releases](https://github.com/yuanyika/ai-account-switcher/releases)**.
2. *(Recommended)* Verify checksums against `SHA256SUMS.txt`:
   ```powershell
   Get-FileHash .\ChatGPT-Account-Switcher.exe, .\Antigravity-Account-Switcher.exe -Algorithm SHA256
   ```
3. Double-click to run. No installation, no registry changes.

### Option 2 — Build Yourself in 5 Seconds (Zero External Tools)
Requires only Windows 10 / 11 (x64) with built-in `.NET Framework 4.x` (`csc.exe` — no `.NET SDK` or Visual Studio needed):

```powershell
git clone https://github.com/yuanyika/ai-account-switcher.git
cd ai-account-switcher
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```

Outputs are written to `dist\` (`ChatGPT-Account-Switcher.exe`, `Antigravity-Account-Switcher.exe`, and `SHA256SUMS.txt`) after running the full isolated test suite.

---

## Project Layout & Docs

```text
src/
├── Shared/        # 6 files: DPAPI/ACL/reparse security, DetachedLauncher, i18n, theme & Settings UI
├── ChatGPT/       # 4 files: ~/.codex/auth.json vault, client/CLI discovery, quota RPC, Emerald UI
└── Antigravity/   # 7 files: Win32 CredManager vault, zero-preset slots, gentle-close runtime, Cobalt UI
docs/              # Bilingual beginner guide, visual banners & synthetic 150% DPI screenshots
tests/             # Synthetic-data isolated tests & 150% DPI preview renderers
scripts/           # Zero-dependency csc.exe builder (Build.ps1), icon generator & privacy audit
```

- **[Beginner's Guide & FAQ](docs/GUIDE.md)** — 3-step setup, CLI flags (`--lang`, `--data-dir`), and uninstall instructions
- **[Security Architecture](SECURITY.md)** — full threat model, exact network request inventory, and verification steps
- **[Contributing](CONTRIBUTING.md)** — how to extend `src/Shared/` for other desktop AI tools

---

## Credits & License

- ChatGPT / Codex local `auth.json` handling and isolated `codex app-server` quota queries were inspired by [Gerson369/chatgpt-codex-switch](https://github.com/Gerson369/chatgpt-codex-switch) (MIT). See [NOTICE](NOTICE).
- Independent community utility; **not affiliated with or endorsed by OpenAI or Google**.
- Licensed under the **[MIT License](LICENSE)**.
