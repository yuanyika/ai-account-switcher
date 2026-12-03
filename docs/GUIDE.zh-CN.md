# 新手上手教程：AI 桌面端账号切换器

[English Guide](GUIDE.md) | 简体中文教程 | [返回中文 README](../README.zh-CN.md)

---

## 1. 这个仓库是干什么用的？

如果你在 Windows 电脑上同时有多个 **OpenAI ChatGPT / Codex 账号（或同邮箱的个人 Plus + 团队 Business 工作区）**，或者多个 **Google Antigravity IDE 账号**，平时切换账号往往需要反复退出登录、重走浏览器授权，既耗时又容易切混。

本仓库提供两款**纯本地、零依赖、仅 ~175 KB** 的原生小工具，帮你在本地加密保存多个账号的登录状态，实现**一键切换、查看额度、随时撤回**：

| 工具文件名 | 适用客户端 | 适合什么场景 |
| :--- | :--- | :--- |
| **`ChatGPT-Account-Switcher.exe`** | ChatGPT / Codex 桌面端 & Codex CLI | 多个 ChatGPT 账号切换、同邮箱多工作区（Plus / Business / Enterprise）隔离、一眼查看各账号 5 小时 & 周剩余额度 |
| **`Antigravity-Account-Switcher.exe`** | Google Antigravity IDE | 多个 Google Antigravity 账号安全切换、支持备注与冷却标签、温和退出绝不强杀 IDE |

两款工具完全独立，**按需只下载你需要的那一个即可**，也可同时使用；所有凭据全部使用 Windows 本机 **DPAPI** 加密存储在你的电脑上，**绝不上传任何云端服务器**。

---

## 2. 如何获取工具（二选一）

### 方式 A：直接下载预编译版本（最简单）
1. 打开本仓库右侧的 **[Releases 页面](https://github.com/yuanyika/ai-account-switcher/releases)**。
2. 按需下载 `ChatGPT-Account-Switcher.exe` 和/或 `Antigravity-Account-Switcher.exe`，放到任意文件夹（无需安装，双击即用）。
3. （推荐）对照同版本 `SHA256SUMS.txt` 核验文件指纹：
   ```powershell
   Get-FileHash .\ChatGPT-Account-Switcher.exe -Algorithm SHA256
   Get-FileHash .\Antigravity-Account-Switcher.exe -Algorithm SHA256
   ```

### 方式 B：用 Windows 自带编译器 5 秒自行编译（最安心，零额外安装）
无需安装 Visual Studio 或 `.NET SDK`，Windows 10/11 系统自带编译器：
```powershell
git clone https://github.com/yuanyika/ai-account-switcher.git
cd ai-account-switcher
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build.ps1 -Target All -Verify
```
编译完成后，两个 `.exe` 就在 `dist\` 文件夹中，同时会自动跑完一整套隔离安全测试。

---

## 3. ChatGPT / Codex 账号切换器：3 步上手

![ChatGPT 切换器中文界面](screenshots/chatgpt-switcher-zh.png)

### 第 1 步：保存你当前的第 1 个账号
1. 先正常打开 ChatGPT / Codex 官方客户端并登录你的第 1 个账号。
2. 双击打开 `ChatGPT-Account-Switcher.exe`。
3. 点击顶部 **「保存当前登录」**，程序会用 Windows DPAPI 把当前 `~/.codex/auth.json` 加密存入本机库。

### 第 2 步：录入第 2 个（或更多）账号
1. 点击 **「+ 添加 / 重登账号」**。
2. 程序会在临时隔离目录里调用官方 `codex login` 打开你的浏览器，登录第 2 个 ChatGPT 账号（或选择同一个邮箱下的另一个工作区）。
3. 浏览器授权完成后回到切换器，弹窗确认保存即可——此时你的第 1 个账号丝毫不受影响。

### 第 3 步：一键切换与查看额度
- **一键切换**：双击任意非当前卡片，或点击右侧 **「切换并启动」**。如果客户端正在运行，程序会提示你先安全退出，再自动写入凭据并重新拉起客户端。
- **查看 5 小时 & 周额度**：点击卡片上的 **`↻`** 按钮刷新单个账号，或点顶部 **「刷新全部额度」** 批量刷新。
- **编辑备注 / 撤回**：点卡片右侧 **`···`** 可给账号起易懂的别名（如“主力团队”“备用 Plus”）；切换后如果后悔，点顶部提示条里的 **「撤回上次切换」** 即可一键还原。

---

## 4. Antigravity 账号切换器：3 步上手

![Antigravity 切换器中文界面](screenshots/antigravity-switcher-zh.png)

### 第 1 步：自动建槽并保存第 1 个账号
1. 先正常在 Antigravity IDE 里登录你的第 1 个 Google 账号。
2. 双击打开 `Antigravity-Account-Switcher.exe`（首次打开列表为空，零预设账号）。
3. 点击 **「保存当前登录」**：
   - 程序会自动识别当前邮箱并创建 `Slot1` 加密备份；
   - 如果你使用的是 Antigravity 2.32.1+ 无本地邮箱标签凭据，程序会先弹窗说明并**经你明确点击允许后**，发起一次只读 Google UserInfo 请求读取已验证邮箱。

### 第 2 步：录入第 2 个（或更多）账号
1. 点击顶部 **「首次录入…」**。
2. 若 Antigravity 正在运行，按提示温和退出 IDE；程序会先自动备份当前账号、仅清空 `gemini:antigravity` 登录槽并重新打开 Antigravity 到登录页。
3. 在 Antigravity 中登录第 2 个 Google 账号，登录成功后回到切换器点 **「保存当前登录」**，程序会自动创建 `Slot2` 并完成绑定。
   - *(你也可以提前点「+ 新增槽位」预登记预期邮箱，再用「首次录入…」依次绑定。)*

### 第 3 步：安全切换与标签管理
- **一键切换**：双击任意已保存卡片或点 **「切换并启动」**。
- **绝不强杀 IDE**：切换前程序只向已核实的 Antigravity 窗口发送温和关闭信号；如果右下角托盘或 `language_server` / `agy` 仍在运行，程序会引导你手动按 `Ctrl+Q` 或在托盘右键选择 `Quit` 后点「重新检测」，绝不强杀以免丢失代码或 Agent 会话。
- **备注与冷却标签**：点卡片右上角 **`···`** →「编辑备注与手工标签…」，可自由标注「主力」「备用」「额度冷却中」等本地标签。

---

## 5. 常用设置说明（右上角「设置」）

点击主窗口右上角 **「设置」**，无需重启即可生效：

1. **界面语言**：支持「自动跟随系统」「English」「简体中文」实时切换。
2. **网络代理模式**（默认「直连」）：
   - **直连（无代理）**：不走代理，并向 Electron 客户端传入 `--no-proxy-server`。
   - **跟随系统/环境代理**：复用 Windows 系统代理或当前环境变量。
   - **自定义 HTTP/HTTPS 代理**：填写本地代理地址（如 `http://127.0.0.1:7890`；出于安全考虑禁止在地址中嵌入 `user:pass@` 密码）。
3. **高级自定义（全部留空即可开箱即用）**：
   - **客户端 / CLI 路径**：如果程序未自动探测到你的安装目录，可手动浏览选择 `.exe`。
   - **自定义启动器**：高级用户可接入自己的 `.exe` / `.ps1` / `.cmd` 启动脚本。
   - **启动后自定义命令**：客户端启动后异步运行的本地脚本（例如自定义主题或环境工具）。

### 命令行快捷参数（适合做多套独立快捷方式）
```powershell
# 指定语言启动
.\ChatGPT-Account-Switcher.exe --lang zh
.\Antigravity-Account-Switcher.exe --lang en

# 指定独立的数据与加密库目录（须为空目录或已初始化的切换器目录）
.\ChatGPT-Account-Switcher.exe --data-dir D:\MySwitchVault\ChatGPT
```

---

## 6. 常见问题（FAQ）

**Q1：双击运行时 Windows SmartScreen 提示“Windows 已保护你的电脑 / 未知发布者”？**  
因为这是个人/社区开源项目，未购买商业 EV 代码签名证书。你有两种完全安心的办法：① 下载后比对 Release 的 `SHA256SUMS.txt` 并点击「更多信息 → 仍要运行」；② 直接克隆源码运行 `scripts\Build.ps1`，用你自己电脑自带的微软编译器 5 秒现场编出来。

**Q2：工具会把我的账号密码或 Token 发给开发者吗？**  
**绝对不会。** 代码全量开源、零外部依赖，且无任何统计埋点或第三方服务器。全部网络行为在 [SECURITY.md](../SECURITY.md) 中逐条透明列出，常规切号全程 100% 离线。

**Q3：为什么切换 Antigravity 时提示“当前凭据无法离线识别，请先保存”？**  
这是刻意设计的安全防线：为了遵守“普通切号 100% 离线、绝不未经同意联网”的原则，当磁盘中出现一个从未绑定过（且不含本地邮箱标签）的新登录时，切换器会先停下来请你点一次「保存当前登录」并明确确认，避免悄悄把 Token 发出去或覆盖未保存的新号。

**Q4：ChatGPT 卡片出现「令牌待续期」黄色标签怎么办？**  
说明上次备份的短期访问令牌（Access Token）已过期，查询额度需要刷新令牌。直接点该卡片的「切换并启动」让官方客户端打开一次（自动续期），或点「+ 添加 / 重登账号」重登一次更新即可。

**Q5：不想用了怎么彻底卸载？**  
直接删除下载的 `.exe` 文件，再删除本地数据目录 `%LOCALAPPDATA%\AIAccountSwitcher` 即可，不会修改你的系统注册表，也不会退出你客户端里当前已登录的账号。
