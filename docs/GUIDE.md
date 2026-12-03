# Beginner's Guide: AI Account Switcher (Windows)

English Guide | [简体中文教程](GUIDE.zh-CN.md) | [Back to README](../README.en.md)

---

## 1. What Does This Repository Do?

If you use multiple **OpenAI ChatGPT / Codex accounts** (or multiple Personal Plus / Team Business workspaces under the same email) or multiple **Google Antigravity IDE accounts** on Windows, logging out and signing back in repeatedly is slow and error-prone—while closed-source or cloud-synced switchers create unnecessary security risk.

This repository gives you **two standalone, zero-dependency, ~175 KB portable Windows utilities** that encrypt your logins locally using Windows **DPAPI** so you can switch accounts in one click, check rate limits, and undo mistakes safely:

| Executable | Target Client | Best For |
| :--- | :--- | :--- |
| **`ChatGPT-Account-Switcher.exe`** | ChatGPT / Codex Desktop & Codex CLI | Switching multiple ChatGPT accounts & same-email workspaces (Plus / Business / Enterprise), viewing 5h & weekly rate limits |
| **`Antigravity-Account-Switcher.exe`** | Google Antigravity IDE | Safely switching multiple Google Antigravity accounts with custom labels/tags and gentle IDE exit (never force-kills processes) |

Both executables are completely independent—**download only the one you need, or both**. Everything stays strictly on your PC with zero cloud sync and zero telemetry.

---

## 2. How to Get It (Two Options)

### Option A: Download Prebuilt Portable EXEs (Fastest)
1. Go to the **[GitHub Releases](https://github.com/yuanyika/ai-account-switcher/releases)** page.
2. Download `ChatGPT-Account-Switcher.exe` and/or `Antigravity-Account-Switcher.exe` and place them in any folder—no installation required.
3. *(Recommended)* Verify SHA-256 checksums against `SHA256SUMS.txt`:
   ```powershell
   Get-FileHash .\ChatGPT-Account-Switcher.exe -Algorithm SHA256
   Get-FileHash .\Antigravity-Account-Switcher.exe -Algorithm SHA256
   ```

### Option B: Build From Source in 5 Seconds (Zero External Tools Needed)
You do **not** need Visual Studio or the `.NET SDK`—Windows 10/11 includes `csc.exe` out of the box:
```powershell
git clone https://github.com/yuanyika/ai-account-switcher.git
cd ai-account-switcher
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```
Both `.exe` binaries appear in `dist\` after passing the full isolated test suite.

---

## 3. ChatGPT / Codex Switcher in 3 Steps

![ChatGPT Switcher English UI](screenshots/chatgpt-switcher-en.png)

### Step 1: Save Your Current Login
1. Sign into your first account in the official ChatGPT / Codex client as usual.
2. Open `ChatGPT-Account-Switcher.exe`.
3. Click **Save Active**—your current `~/.codex/auth.json` is encrypted with Windows DPAPI and stored in your private local vault.

### Step 2: Add a Second Account (or Workspace)
1. Click **+ Sign In / Add**.
2. The switcher launches official `codex login` inside an isolated temporary directory so your active login stays untouched.
3. Complete sign-in in your browser, return to the switcher, and click **Save Account**.

### Step 3: One-Click Switch & Quota Check
- **Switch**: Double-click any card or click **Switch & Launch**. If ChatGPT is running, the switcher guides you through closing it cleanly before swapping credentials and launching.
- **Check Quotas**: Click **`↻`** on a card or **Refresh Quotas** at the top to view verified 5-hour and weekly remaining quotas.
- **Alias & Undo**: Click **`···`** to set a nickname (e.g., `Primary Team`, `Personal Plus`). If you change your mind after switching, click **Undo Last Switch** in the top banner.

---

## 4. Antigravity Switcher in 3 Steps

![Antigravity Switcher English UI](screenshots/antigravity-switcher-en.png)

### Step 1: Capture Your First Account (Auto-Creates `Slot1`)
1. Sign into your first Google account inside Antigravity IDE.
2. Open `Antigravity-Account-Switcher.exe` (starts clean with zero hardcoded presets).
3. Click **Save Active**:
   - The switcher automatically creates `Slot1` and encrypts your `gemini:antigravity` credential locally.
   - On Antigravity 2.32.1+ label-less credentials, the switcher first asks for your explicit confirmation before making a single read-only Google UserInfo request to read the verified email.

### Step 2: Enroll Another Account (`Slot2`, `Slot3`, …)
1. Click **Enroll Another…**.
2. If Antigravity is open, close it cleanly as prompted. The switcher backs up your active account first, clears only `gemini:antigravity`, and launches Antigravity to the sign-in screen.
3. Sign into your next Google account inside Antigravity, then return and click **Save Active** to auto-create `Slot2`.
   - *(You can also click **+ Add Slot** to pre-register expected emails beforehand.)*

### Step 3: Safe Switching & Local Tags
- **Switch**: Double-click any saved card or click **Switch & Launch**.
- **Never Force-Kills Your IDE**: Before switching, the switcher only sends a gentle `WM_CLOSE` to verified Antigravity windows. If tray processes, `language_server`, or `agy` remain open, it prompts you to quit cleanly (`Ctrl+Q` or Tray → Quit) and click **Re-check**, protecting unsaved code and running agent tasks.
- **Aliases & Status Tags**: Click **`···`** → **Edit Alias & Status Tag…** to add local notes like `Primary`, `Backup`, or `Cooldown`.

---

## 5. Settings Overview (Top-Right `Settings` Button)

Changes apply immediately without restarting:

1. **Interface Language**: `Auto (System Language)`, `English`, or `简体中文`.
2. **Network Proxy Mode** (defaults to `Direct`):
   - **Direct (No Proxy)**: No proxy; passes `--no-proxy-server` to Electron clients.
   - **System / Env Proxy**: Follows your Windows system proxy or environment proxy variables.
   - **Custom HTTP/HTTPS Proxy**: Enter a local proxy URL such as `http://127.0.0.1:7890` (embedded `user:pass@` credentials are blocked for safety).
3. **Optional Overrides (Leave Blank for Out-of-the-Box Auto-Detection)**:
   - **Client / CLI Executable Path**: Manually browse for an `.exe` if auto-detection doesn't find a custom install location.
   - **Custom Launcher**: Power users can point to a custom `.exe`, `.ps1`, or `.cmd`/`.bat` launcher script.
   - **Post-Launch Hook**: Optional absolute path to a local executable/script run asynchronously after the client starts.

### Optional Command-Line Flags
```powershell
# Launch in a specific language
.\ChatGPT-Account-Switcher.exe --lang en
.\Antigravity-Account-Switcher.exe --lang zh

# Use a dedicated portable vault directory (must be empty or already initialized by this tool)
.\Antigravity-Account-Switcher.exe --data-dir D:\MySwitchVault\Antigravity
```

---

## 6. Frequently Asked Questions (FAQ)

**Q1: Windows SmartScreen says "Unknown publisher" when I run the downloaded `.exe`.**  
As a free open-source community project, binaries are not commercially code-signed. You can either verify `SHA256SUMS.txt` and click **More info → Run anyway**, or build from source in 5 seconds with `scripts\Build.ps1` using Windows' built-in compiler.

**Q2: Are my credentials or tokens ever uploaded anywhere?**  
**Never.** All backups are encrypted locally with Windows DPAPI (`CurrentUser`). Every possible vendor network call is documented transparently in [SECURITY.md](../SECURITY.md), and normal switching is 100% offline.

**Q3: Why does Antigravity Switcher ask me to click "Save Active" before switching away from an unrecognized login?**  
Because normal switching is strictly offline and never silently transmits your OAuth token. If a brand-new label-less login is active, the switcher pauses before modifying anything and asks you to verify & save it explicitly so no session is ever lost or queried without consent.

**Q4: Why does a ChatGPT card show "Token Expired"?**  
The cached short-lived access token has expired. Click **Switch & Launch** on that card once so the official client refreshes it (or click **+ Sign In / Add** to sign in again).

**Q5: How do I uninstall completely?**  
Delete the `.exe` file(s) and remove `%LOCALAPPDATA%\AIAccountSwitcher`. Nothing is written to the Windows Registry, and your currently active client login remains untouched.
