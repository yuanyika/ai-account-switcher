<p align="center">
  <img src="docs/images/hero-banner.jpg" alt="AI 桌面端账号切换器 — ChatGPT / Codex 与 Antigravity IDE" width="100%" />
</p>

<h1 align="center">AI 桌面端账号切换器（Windows）</h1>

<p align="center">
  <a href="https://github.com/yuanyika/ai-account-switcher/actions/workflows/build-and-release.yml"><img src="https://github.com/yuanyika/ai-account-switcher/actions/workflows/build-and-release.yml/badge.svg" alt="Build & Verify" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-teal.svg" alt="License: MIT" /></a>
  <a href="#快速开始"><img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-blue.svg" alt="Platform: Windows 10/11 x64" /></a>
  <a href="#快速开始"><img src="https://img.shields.io/badge/单文件便携版-~175%20KB-brightgreen.svg" alt="单文件便携版 ~175 KB" /></a>
</p>

<p align="center">
  <strong>简体中文</strong> · <a href="README.en.md">English</a> · <a href="docs/GUIDE.zh-CN.md">新手上手教程</a> · <a href="SECURITY.md">安全架构说明</a>
</p>

**极简、零依赖、无广告的 Windows 本地多账号切换器**，包含两款独立单文件便携工具：
**`ChatGPT-Account-Switcher.exe`**（ChatGPT / Codex 桌面端与 CLI）与 **`Antigravity-Account-Switcher.exe`**（Google Antigravity IDE）。

全仓仅 **17 个纯 C# 源文件**、**0 个第三方依赖包**，用 Windows 系统自带编译器 `csc.exe` 即可在 5 秒内自行编出 **~175 KB** 原生 `.exe`。专为只想**干净、透明、放心切号**的用户设计——不装 50MB 全家桶、不挂广告与中转站、不常驻后台端口、不篡改客户端文件。

> 第一次使用？推荐先看 **[3 步新手上手教程（docs/GUIDE.zh-CN.md）](docs/GUIDE.zh-CN.md)**，一分钟上手并查阅常见问题。

---

## 为什么做一款 175 KB 的极简切换器？

| 对比维度 | 重型全家桶工具 | **AI Account Switcher** |
| :--- | :--- | :--- |
| **体积与可审计性** | 40–60 MB 安装包、数百个模块、依赖庞大构建链 | **~175 KB 绿色单文件**、**17 个 C# 文件**、**0 外部依赖** —— 喝杯咖啡就能通读源码并自行编译 |
| **纯净与联网边界** | 远程拉取公告/配置、内置推广横幅或中转站返佣、常驻本机 WebSocket 端口 | **零广告、零中转站、零遥测、零后台监听端口** —— Antigravity 常规切号 **100% 离线** |
| **客户端安全性** | 注入客户端界面/脚本、定时自动唤醒、或强杀客户端进程 | **零注入、零自动唤醒、绝不强杀 IDE** —— 只按官方原生认证位点做原子换仓 |
| **加密与开源协议** | 密钥文件常与数据同目录，或采用限制商用的非标准协议 | **Windows 原生 DPAPI (`CurrentUser`)** 绑定系统登录主密钥 + 严格用户 ACL + **标准 MIT 协议** |

---

## 切号原理：它到底做了什么？

两款工具共享同一套本地安全内核（`src/Shared/`），**不修改任何客户端安装包**，只对官方原生本地登录凭据做原子备份与切换：

| 独立便携程序 | 原生凭据位点 | 核心机制 |
| :--- | :--- | :--- |
| **`ChatGPT-Account-Switcher.exe`** *(~178 KB)* | `~/.codex/auth.json` | 将各账号登录态用 Windows DPAPI 加密归档；以 `account_id + user_id` 的 SHA-256 区分**同邮箱下的个人 Plus 与团队 Business 工作区**；通过隔离 `codex app-server` 读取 5 小时 & 周额度；支持隔离浏览器登录新号与一键撤回。 |
| **`Antigravity-Account-Switcher.exe`** *(~172 KB)* | Windows 凭据管理器 (`gemini:antigravity`) | 直接调用 Win32 `CredReadW` / `CredWriteW` 严格限定单凭据槽（`1–2560 B`）并用后清零内存；零预设自动建槽（`Slot1`、`Slot2`…）；仅发送温和 `WM_CLOSE`（绝不强杀 `Antigravity` / `language_server` / `agy`）；通过 `CreateProcessW` + `NUL` 句柄拉起客户端，避免 Electron `EPIPE` 崩溃。 |

---

## 界面预览

### ChatGPT / Codex 账号切换器（`ChatGPT-Account-Switcher.exe`）

![ChatGPT / Codex 账号切换器](docs/images/showcase-chatgpt-zh.jpg)

### Antigravity 账号切换器（`Antigravity-Account-Switcher.exe`）

![Antigravity 账号切换器](docs/images/showcase-antigravity-zh.jpg)

> 支持 **简体中文 / English** 实时切换、`PerMonitorV2` 高分屏渲染、自定义备注与冷却标签，以及右上角统一设置中心（直连 / 系统代理 / 自定义 HTTP(S) 代理、自定义路径与启动脚本）。以上截图由隔离测试程序使用 100% 虚构 `@example.test` 数据在 150% DPI 下自动生成。

---

## 快速开始

### 方式一：直接下载绿色单文件（免安装）
1. 前往 **[GitHub Releases](https://github.com/yuanyika/ai-account-switcher/releases)** 按需下载 `ChatGPT-Account-Switcher.exe` 与/或 `Antigravity-Account-Switcher.exe`。
2. （推荐）对照同版本 `SHA256SUMS.txt` 校验文件指纹：
   ```powershell
   Get-FileHash .\ChatGPT-Account-Switcher.exe, .\Antigravity-Account-Switcher.exe -Algorithm SHA256
   ```
3. 双击即用，不写注册表，删除文件即卸载。

### 方式二：5 秒自行编译（零外部依赖，最安心）
仅需 Windows 10 / 11（x64），使用系统自带 `.NET Framework 4.x` 编译器（`csc.exe`，**无需安装 `.NET SDK` 或 Visual Studio**）：

```powershell
git clone https://github.com/yuanyika/ai-account-switcher.git
cd ai-account-switcher
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```

构建并通过全部隔离安全测试后，产物输出到 `dist\` 目录（含两个 `.exe` 与 `SHA256SUMS.txt`）。

---

## 目录结构与文档

```text
src/
├── Shared/        # 6 个文件：DPAPI/ACL/重解析点拦截、独立启动器、双语、主题与设置弹窗
├── ChatGPT/       # 4 个文件：auth.json 加密库、客户端探测、额度 RPC、翠绿原生界面
└── Antigravity/   # 7 个文件：Win32 凭据槽、零预设目录、温和退出运行时、蓝靛原生界面
docs/              # 中英双语上手教程、双女主视觉封面与 150% DPI 虚构数据演示图
tests/             # 100% 虚构数据隔离单测与 150% DPI 演示图生成器
scripts/           # 零依赖构建脚本（Build.ps1）、图标生成与隐私审计脚本
```

- **[3 步新手上手教程与 FAQ](docs/GUIDE.zh-CN.md)** — 详细使用步骤、命令行参数（`--lang`、`--data-dir`）与卸载方法
- **[安全架构说明](SECURITY.md)** — 完整威胁模型、全部联网请求清单与源码审计说明
- **[贡献指南](CONTRIBUTING.md)** — 如何基于 `src/Shared/` 扩展更多 AI 桌面端切换器

---

## 致谢与协议

- ChatGPT / Codex 本地 `auth.json` 处理与隔离 `codex app-server` 额度查询思路参考并改编自 [Gerson369/chatgpt-codex-switch](https://github.com/Gerson369/chatgpt-codex-switch)（MIT License），详见 [NOTICE](NOTICE)。
- 本项目为社区独立本地工具，**与 OpenAI 及 Google 无任何官方关联、背书或合作关系**。
- 采用 **[MIT License](LICENSE)** 开源。
