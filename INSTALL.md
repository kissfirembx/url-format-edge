# 安装说明

适用于 **Windows 10/11** 上的 EGO、Chrome、Edge、Brave、Vivaldi 等 Chromium 内核浏览器。

安装分两部分：

1. **桌面小助手**：监听剪贴板，把地址栏复制出来的网址补全成 Edge 同款格式。
2. **浏览器扩展**：提供「链接 / 纯文本」设置，并把当前网页的真实标题、翻译后的标题告诉小助手。

---

## 方式一：让 Agent 帮你安装（推荐）

如果你在用能操作电脑的 Agent（比如豆包办公、Claude Code、Codex 等），把下面这段话发给它：

> 请先阅读当前仓库里的 `AGENTS.md` 和 `INSTALL.md`，然后帮我安装「URL 格式设置（Edge 风格）」：
> 1. 运行仓库根目录的 `install.ps1`，安装并启动桌面小助手；
> 2. 如果我有 EGO / Chrome / Edge 浏览器并且你能够操作界面，请在我的浏览器里打开 `chrome://extensions`，开启开发者模式，加载仓库里的 `extension` 文件夹；
> 3. 如果无法操作浏览器界面，请把最后需要我手点的那几步明确告诉我；
> 4. 最后实际验证 `http://127.0.0.1:47653/status` 并告诉我结果。

Agent 会按 [`AGENTS.md`](AGENTS.md) 的步骤执行；如果它没有桌面操作权限，至少会自动完成小助手安装，并把浏览器里最后 3 步告诉你。

---

## 方式二：自己安装（3 步）

### 第 1 步：安装并启动桌面小助手

在项目根目录打开 PowerShell，运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
```

看到「桌面小助手已运行」就成功了。也可以直接运行 `helper\install.ps1`。

小助手没有窗口，只会出现在任务栏右下角托盘（可能在折叠区）；会设置当前用户开机自启，不需要管理员权限。

### 第 2 步：加载浏览器扩展

1. 在 EGO / Chrome / Edge 地址栏打开 `chrome://extensions`
2. 打开右上角的「开发者模式」
3. 点击「加载已解压的扩展程序」
4. 选择**项目里的 `extension` 文件夹**（注意：不是整个项目根目录）
5. 确认「URL 格式设置（Edge 风格）」已出现并处于启用状态

### 第 3 步：验证

1. 打开任意网页（比如 `https://example.com`），等页面加载完成。
2. 在地址栏按 `Ctrl+C`。
3. 到记事本、Word 或聊天框里按 `Ctrl+V`：
   - 扩展里选「链接」：粘贴出来是带标题、能点击的超链接，例如 `Example Domain`。
   - 扩展里选「纯文本」：粘贴出来只有网址本身。

也可以直接打开 `http://127.0.0.1:47653/status`，看到 `"running":true` 就说明小助手正在工作。

---

## 常见问题

**粘贴出来还是一长串网址？**

- 确认小助手在运行：打开 `http://127.0.0.1:47653/status`。
- 确认扩展已经加载并且版本是 1.0.7。
- 刷新网页，等页面加载完成后再去地址栏按 `Ctrl+C`。
- 地址栏 `Ctrl+C` 后稍等片刻再粘贴，小助手需要一点时间补全标题。

**扩展弹窗显示「未启动」？**

重新运行根目录的 `install.ps1`；还不行就看日志：

`%LOCALAPPDATA%\EdgeUrlFormatHelper\helper.log`

**会不会收集我的隐私？**

不会。扩展只在你主动复制时读取当前网页的标题和网址，用来生成剪贴板内容；与助手的通信只在本机 `127.0.0.1:47653` 上进行，不连接外部服务器。

**怎么卸载？**

```powershell
# 卸载桌面小助手
powershell -NoProfile -ExecutionPolicy Bypass -File .\helper\uninstall.ps1
```

然后在浏览器 `chrome://extensions` 里点该扩展的「移除」。

---

## 从 GitHub 下载

- 仓库地址：`https://github.com/kissfirembx/url-format-edge`
- 发布包下载：`https://github.com/kissfirembx/url-format-edge/releases`

下载 ZIP 后解压，再按上面的步骤操作即可；不需要安装 Node.js、Python 或 Visual Studio。