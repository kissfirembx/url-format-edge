# Agent 安装指南

本文件写给**帮助用户在本机安装本项目**的 Agent。目标：在 Windows 上安装桌面小助手，并在用户当前使用的 Chromium 浏览器（EGO / Chrome / Edge 等）里加载扩展，最后实际验证。

## 边界

- 只做安装和验证；不要 `git push`、不要发布应用商店、不要给用户以外的人发消息。
- 不需要管理员权限，不要请求提权。
- 不要打开无关的新浏览器窗口；优先使用用户当前打开的浏览器。
- 不要通过修改浏览器 `Secure Preferences`、注册表或注入方式强行塞扩展；扩展只能通过浏览器界面「加载已解压的扩展程序」安装。
- 没有界面操作能力时，不要声称扩展已经装好；自动完成小助手部分，并明确告诉用户最后需要手点的步骤。

## 步骤

### 1. 确认环境

- 系统必须是 Windows 10/11。
- 当前目录或下载解压后的目录里必须同时有：
  - `install.ps1`
  - `extension\manifest.json`
  - `helper\install.ps1`
  - `helper\bin\EdgeUrlFormatHelper.exe`

如果用户只给了 GitHub 地址，先下载仓库或 Release 压缩包并解压，再继续。

### 2. 安装并启动桌面小助手

在项目根目录运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

要求：

- 检查退出码和输出；
- 脚本会把小助手安装到 `%LOCALAPPDATA%\EdgeUrlFormatHelper`，设置当前用户开机启动，启动它，并自动请求 `http://127.0.0.1:47653/status`；
- 如果失败，读取 `%LOCALAPPDATA%\EdgeUrlFormatHelper\helper.log` 的最后 30 行排查，不要反复盲试。

验证小助手：

```powershell
Invoke-RestMethod http://127.0.0.1:47653/status
```

返回中应包含 `"running": true` 和 `"helper": true`。

### 3. 在浏览器里加载扩展

扩展目录就是项目里的 `extension` 文件夹（绝对路径），不是整个项目根目录。

**如果当前 Agent 有电脑/浏览器界面操作能力，并且用户已授权操作浏览器：**

1. 在用户当前使用的 EGO / Chrome / Edge 中打开 `chrome://extensions`（EGO 同样支持这个地址）。
2. 打开右上角「开发者模式」。
3. 点击「加载已解压的扩展程序」。
4. 选择 `<项目根目录>\extension`。
5. 确认列表里出现「URL 格式设置（Edge 风格）」，版本 **1.0.7**，且开关处于启用状态。
6. 如果工具栏没有图标，可以提示用户把扩展固定出来；不固定也不影响地址栏 `Ctrl+C`。

**如果当前 Agent 无法操作浏览器界面：**

停止在浏览器这一步，告诉用户只需手动做：

1. 打开 `chrome://extensions`
2. 开启「开发者模式」→「加载已解压的扩展程序」
3. 选择 `<项目根目录>\extension`

### 4. 验证

- 小助手：再次请求 `http://127.0.0.1:47653/status`，确认 `running: true`。
- 扩展：如果 Agent 能操作浏览器，打开任意普通网页（如 `https://example.com`），等页面加载完成，在地址栏按 `Ctrl+C`，再到文档或输入框按 `Ctrl+V`，检查是否得到带标题的超链接（链接模式）或纯网址（纯文本模式）。
- 如果测试覆盖了用户剪贴板，先提醒用户并尽量恢复原剪贴板内容；不要复制敏感内容。
- 如果浏览器是内置受限页面（`chrome://`、`edge://`、扩展商店等），不要拿这些页面验证失败。

### 5. 汇报

简洁告诉用户：

- 小助手是否安装并运行（PID / 版本）；
- 扩展是否已经加载；如果没有界面权限，列出用户还需手动点的 3 步；
- 怎么使用：打开网页 → 等加载完成 → 地址栏 `Ctrl+C` → 文档里 `Ctrl+V`；
- 怎么卸载：`helper\uninstall.ps1` + 浏览器扩展页移除。

更完整的用户说明见 [`INSTALL.md`](INSTALL.md)，项目原理见 [`README.md`](README.md)。