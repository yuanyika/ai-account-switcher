# Contributing & Extending

This repository is intentionally structured as a **small, modular, zero-dependency C# monorepo** so users can both use the prebuilt switchers out of the box and easily customize or extend them for additional AI desktop apps (for example, Claude Desktop, Cursor, Windsurf, etc.).

---

## Architecture Overview

```text
src/
├── Shared/          # Shared security, launcher, settings, i18n, and WPF UI primitives
├── ChatGPT/         # File-based auth (~/.codex/auth.json) switcher + JSON-RPC quota reader
└── Antigravity/     # Win32 Credential Manager (gemini:antigravity) switcher
```

### Reusable Primitives in `src/Shared/`

| File | What It Provides |
| :--- | :--- |
| `SecurityPrimitives.cs` | `SwitchError`, `RejectReparse`, ACL-hardened directory/file creation, bounded reads, atomic `WriteThrough` writes, DPAPI `ProtectBytesVerified`/`UnprotectFile`, constant-time `BytesEqual`, `ZeroBytes`, `SingleInstanceHost` |
| `DetachedLauncher.cs` | Win32 `CreateProcessW` launcher with detached `NUL` stdio handles (prevents Electron `EPIPE` crashes) + optional `TryRunPostLaunchHook` |
| `AppSettings.cs` | Persistent `settings.json` (`Language`, `ProxyMode`: `none`/`system`/`custom`, validated `CustomProxyUrl`, client/CLI/launcher/hook overrides) |
| `I18n.cs` | Lightweight zero-dependency `I18n.T(en, zh)` and `I18n.F(...)` runtime bilingual switcher |
| `UiTheme.cs` | Shared WPF styling, ClearType helpers, parameterized accent palettes (`UseEmeraldPalette`, `UseCobaltPalette`), and bilingual `CommonDialogs` |
| `SettingsDialog.cs` | Drop-in WPF Settings modal with file browse buttons and proxy URL validation |

---

## Compiler Compatibility Note (Important)

To preserve **zero-dependency builds** using Windows' built-in `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, all C# files target **C# 5 syntax** on `.NET Framework 4.x`:

- Use string concatenation or `String.Format` (avoid `$"..."` interpolation).
- Avoid `?.` null-conditional operators, `nameof(...)`, expression-bodied members (`=>`), inline `out var`, and C# 8+ `using var`.
- Keep external dependencies to built-in Windows/.NET Framework assemblies only.

---

## How to Add a New AI Client Switcher

1. Create `src/<NewApp>/` with:
   - Your credential storage/adapter class (file-based or Win32 Credential Manager), reusing `SecurityPrimitives` for DPAPI + ACL + reparse checks + atomic writes.
   - Your client runtime detector (process gate + gentle close + `DetachedLauncher`).
   - Your WPF `MainWindow.cs` (pick a distinct accent palette in `UiTheme`) and `Program.cs` using `SingleInstanceHost.Run(...)`.
   - `app.manifest` (`PerMonitorV2`).
2. Add an isolated test file `tests/<NewApp>SwitcherTests.cs` using **100% synthetic `@example.test` fixtures** (never touch real user credentials or live processes in tests!).
3. Register the new build target in `scripts/Build.ps1` and `.github/workflows/build-and-release.yml`.

---

## Pre-PR Verification Checklist

Before opening a pull request, run both checks locally:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\PrivacyAudit.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```

Both must exit with code `0`. Never commit real email addresses, local user paths, tokens, `.dpapi` files, or built `.exe` binaries.
