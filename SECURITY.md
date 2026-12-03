# Security Policy & Architecture

Because these tools handle local authentication credentials, this document explains exactly how credentials are protected, what boundaries and limitations exist, what network calls can ever happen, and how you can audit and compile the binaries yourself.

---

## 1. Zero-Telemetry & Network Transparency

Neither `ChatGPT-Account-Switcher.exe` nor `Antigravity-Account-Switcher.exe` collects analytics, telemetry, crash reports, or communicates with any third-party or developer-controlled server.

The **only** outbound network traffic that can ever occur is triggered explicitly by user action and targets official vendor endpoints only:

| Tool | Triggered Action | Endpoint / Mechanism | Purpose |
| :--- | :--- | :--- | :--- |
| ChatGPT / Codex | Clicking **+ Sign In / Add** | Official `codex.exe login` | Runs OpenAI's official browser OAuth flow inside an isolated temporary `CODEX_HOME`. |
| ChatGPT / Codex | Clicking **↻** or **Refresh Quotas** | Official `codex.exe app-server` | Reads verified account identity and rate-limit windows for the selected workspace. |
| Antigravity | Clicking **Save Active** *only when* the active `gemini:antigravity` credential has no embedded email label and no matching local `refresh_token` | `GET https://openidconnect.googleapis.com/v1/userinfo` (`AllowAutoRedirect = false`), **strictly after an explicit user confirmation dialog bound to the exact SHA-256 fingerprint of that credential** | Reads the verified Google account email so the label-less credential can be bound to the right local slot. |

All normal switching (`Switch & Launch`, `Switch Credentials Only`), enrollment preparation (`Enroll Another`), alias editing, and rollback operations are **100% offline** — Antigravity Switcher never sends OAuth Bearer tokens during switching or enrollment.

---

## 2. Local Credential Protection Model

1. **Windows DPAPI (`DataProtectionScope.CurrentUser`)**:
   - Every saved account backup (`*.dpapi`), recovery journal (`recovery.dpapi` / `last-switch.dpapi`), and archived recovery snapshot is encrypted with Windows DPAPI bound to the current Windows user profile plus tool-specific entropy.
   - Immediately after encryption, `ProtectBytesVerified` performs an in-memory decrypt round-trip check before writing to disk.
   - Raw plaintext byte arrays (`byte[]`) and unmanaged Win32 credential buffers (both `CredReadW` and `CredWriteW`) are explicitly zeroed in `finally` blocks. *(Platform boundary: intermediate immutable .NET `string` objects produced during JSON/Base64 decoding cannot be deterministically wiped in GC memory.)*
2. **Private Directory & File ACL Hardening**:
   - Managed data directories (`%LOCALAPPDATA%\AIAccountSwitcher\<App>` or a dedicated `--data-dir` marked with `.ai-switcher-vault`) are hardened with protected DACLs (`SetAccessRuleProtection(true, false)`) granting access exclusively to the current Windows user SID and `LOCAL SYSTEM (S-1-5-18)`.
   - The switcher refuses to alter ACLs of arbitrary existing non-empty folders passed to `--data-dir`, and rejects `settings.json` not owned by the current Windows user (pausing network & launch actions until re-saved).
   - After atomic replacement (`File.Replace`) of vault files or `~/.codex/auth.json`, destination file ACLs are explicitly tightened to the current user and `SYSTEM`.
3. **Symlink / Directory Junction Rejection**:
   - Before reading, writing, or deleting any credential or configuration path, `SecurityPrimitives.RejectReparse` walks every path component and aborts immediately if `FileAttributes.ReparsePoint` is detected.
4. **Atomic Writes, Pre-Write Re-Checks & Byte-for-Byte Read-Back**:
   - Files are written to unique `.tmp` files with `FileMode.CreateNew` + `FileOptions.WriteThrough` + `Flush(true)` and committed via `File.Replace` / `File.Move`.
   - Before every credential write, clear, rollback, or error-compensation write in Antigravity Switcher, the active `gemini:antigravity` slot is re-read after the final idle check and compared against the expected state (including empty) so concurrent external logins are never overwritten. *(Platform boundary: Win32 `CredWriteW` / `CredDeleteW` does not expose a kernel compare-and-swap API; pre-write verification + process gates minimize the race window.)*
5. **Exact Windows Credential Manager Scoping (Antigravity)**:
   - Win32 `CredReadW` / `CredWriteW` / `CredDeleteW` calls hardcode target `gemini:antigravity` and `CRED_TYPE_GENERIC (1)`, enforce a strict `1–2560` byte blob range, reject null blob pointers and extended attributes (`AttributeCount != 0`), and wipe native memory before `CredFree`.
6. **Process Gates & Session/Path Verification**:
   - Process enumeration is scoped to the current Windows login session (`SessionId`).
   - Close/stop operations only target processes whose full executable path matches a verified desktop client install.
   - Antigravity Switcher **never force-kills** `Antigravity`, `language_server`, or `agy`; it sends `WM_CLOSE` only to verified top-level windows matching the verified `Antigravity.exe` path, and guides the user to quit cleanly if background/tray services remain.
7. **Detached Handle Isolation & Safe Proxy Handling**:
   - Child desktop apps launched via `DetachedLauncher` use `STARTUPINFOEX` + `PROC_THREAD_ATTRIBUTE_HANDLE_LIST` restricted exclusively to freshly opened `NUL` stdio handles (preventing Electron `EPIPE` crashes and parent handle leaks).
   - Custom proxy URLs accept `http://` and `https://` host:port only — embedded `user:pass@` credentials, query strings, paths, and shell metacharacters are strictly rejected both on save and on load.
   - Credential/JSON parse failures never echo raw credential snippets into UI error banners.
8. **Fail-Closed Catalog & Transaction-Scoped Rollback**:
   - Malformed `accounts.json` or `settings.json` pauses write/network operations until repaired; `DeleteSlotAndBackup` verifies the catalog strictly and stages backup removal so a catalog write failure never destroys a backup.
   - Automatic launch-failure rollback is bound to a unique `TransactionId` receipt so a failed launch can never accidentally undo an unrelated previous switch.

---

## 3. Verifying & Building Binaries Yourself

The entire codebase is compact, readable, and contains **zero external NuGet or runtime dependencies**. Audit the source under `src/` and compile locally with Windows' built-in compiler:

```powershell
# 1. Run privacy & hygiene check on tracked files
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\PrivacyAudit.ps1

# 2. Compile both x64 executables and run all isolated synthetic tests
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```

GitHub Releases are built in a read-only `build-and-verify` job (`persist-credentials: false`) and published by a separate tag-only `release` job along with `SHA256SUMS.txt`, `LICENSE`, and `NOTICE`.

---

## 4. Reporting a Vulnerability

If you discover a security bug (for example, an ACL bypass, race condition, credential leakage, or input validation flaw):

1. Open a **GitHub Security Advisory** (Private Vulnerability Reporting) on this repository if enabled, or open a minimal issue requesting a private contact channel without posting exploit details or sensitive tokens publicly.
2. Never attach real `auth.json`, `.dpapi` vault files, OAuth tokens, or personal emails to public issues or pull requests.
