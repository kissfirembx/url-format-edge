# URL 格式设置（Edge 风格）

**复制网址，粘贴出来是标题。**

把 Microsoft Edge 的「URL 格式设置」搬到 EGO、Chrome、Edge、Brave、Vivaldi 等 Chromium 内核浏览器。

![演示动画：不开扩展 vs 开了扩展](store/assets/演示动画-开启前后对比.gif)

> 一句话看懂：不开扩展时，在地址栏复制视频网址，粘贴出来是一长串 `https://...`；开了扩展后，同样按 `Ctrl+C`，粘贴出来会变成 **「我在动物园 - YouTube」** 这样能点的标题链接。用翻译插件翻译外文网页后，复制的也是译文标题。

### 不开扩展 vs 开了扩展

| 场景 | 在笔记里按 `Ctrl+V` 的结果 |
| --- | --- |
| 不开扩展 | `https://www.youtube.com/watch?v=jNQXAC9IVRw` |
| 开了扩展（链接模式） | [我在动物园 - YouTube](https://www.youtube.com/watch?v=jNQXAC9IVRw) |
| 开了扩展（纯文本模式） | `https://www.youtube.com/watch?v=jNQXAC9IVRw` |

## 功能

- **只做地址栏 `Ctrl+C` 复制**：在任意 Chromium 浏览器地址栏复制网址，自动变成设置好的格式。
- **两种格式**：扩展弹窗里选「链接」（带页面标题的超链接）或「纯文本」（只有网址）。
- **识别译文标题**：用沉浸式翻译等插件翻译外文网页后，复制的是翻译后的标题。
- **不乱改**：复制普通文字、图片、多个网址时，扩展不会改动剪贴板。
- 本版本（1.0.7）没有右键菜单、没有快捷键复制、没有弹窗复制按钮。

## 怎么用

> 详细图文步骤见 [`INSTALL.md`](INSTALL.md)；想让 Agent 自动安装，把 [`AGENTS.md`](AGENTS.md) 和 [`INSTALL.md`](INSTALL.md) 发给它，或直接运行根目录的 `install.ps1`。

1. **安装并启动桌面小助手**（Windows 10/11）：在项目根目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1`，或从 GitHub Releases 下载并运行 `EdgeUrlFormatHelper.exe`。小助手没有窗口，只驻留在任务栏托盘。
2. **加载扩展**：在 EGO / Chrome / Edge 地址栏打开 `chrome://extensions`，打开右上角「开发者模式」，点「加载已解压的扩展程序」，选择本项目里的 `extension` 文件夹（不是整个项目）。
3. **复制**：打开想复制的网页，等页面加载完成，在地址栏按 `Ctrl+C`，再到 Word、笔记或聊天框里按 `Ctrl+V`。

> 为什么需要小助手：浏览器扩展无法拦截地址栏里的 `Ctrl+C`。小助手监听 Windows 剪贴板，把地址栏复制出来的纯文本网址补全成与 Edge 实测一致的格式，并通过本机 `127.0.0.1:47653` 与扩展通信。

## 目录结构

```
URL复制扩展/
├─ README.md                    本文件
├─ INSTALL.md                   安装说明（用户版）
├─ AGENTS.md                    安装说明（给 Agent 自动执行）
├─ install.ps1                  一键安装小助手并输出扩展目录
├─ extension/                   Chromium 扩展（在 EGO / Chrome / Edge 里加载此目录）
│  ├─ manifest.json             MV3 清单（仅保留 storage / tabs / scripting / alarms）
│  ├─ lib.js                    设置、HTML 转义、助手桥接公共库
│  ├─ background.js             Service Worker：解析页面标题/译文标题、与助手桥接
│  ├─ popup.html / popup.css / popup.js   设置弹窗（开关 + 链接 / 纯文本）
│  └─ icons/                    扩展图标
├─ helper/                      桌面剪贴板助手（Windows）
│  ├─ Program.cs                C# 源码（.NET Framework 4.x / C# 5，无第三方依赖）
│  ├─ build.ps1 / install.ps1 / uninstall.ps1
│  └─ bin/EdgeUrlFormatHelper.exe
├─ docs/
│  └─ Edge-URL格式设置-能力与复刻说明.md   Edge 能力的实测记录与方案说明
└─ store/
   ├─ 上架文案.md               商店文案、素材清单、审核备注
   ├─ assets/                   截图、宣传图、图标、演示 GIF / MP4
   └─ src/                      素材的 HTML 源文件
```

## 桌面小助手说明

- **安装位置**：`%LOCALAPPDATA%\EdgeUrlFormatHelper\EdgeUrlFormatHelper.exe`
- **开机启动**：`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\EdgeUrlFormatHelper.lnk`
- **配置与日志**：`%LOCALAPPDATA%\EdgeUrlFormatHelper\config.json`、`helper.log`
- **托盘菜单**：显示当前模式、暂停监听、打开配置文件夹、退出
- **设置同步**：扩展里切换「链接 / 纯文本」后，会实时同步给助手
- **本地桥接端口**：`127.0.0.1:47653`，仅本机回环
- **元数据来源**：优先向扩展询问当前标签页的真实标题和 DOM 元数据；扩展不在线时，助手自己抓取页面 `<title>` / `meta`；仍失败则回退为主机名

### 修改助手配置

优先在扩展弹窗里改「链接 / 纯文本」。只有需要调整浏览器进程白名单、暂停监听或打开调试日志时，才改 `%LOCALAPPDATA%\EdgeUrlFormatHelper\config.json`（改完在托盘右键退出再重开）：

```json
{
  "mode": "link",
  "enabled": true,
  "foregroundCheck": true,
  "debug": false,
  "browsers": ["msedge", "chrome", "ego", "chromium", "brave", "vivaldi"]
}
```

## 已知限制

1. **地址栏 `Ctrl+C` 必须依赖小助手**：浏览器扩展无法拦截地址栏复制；不运行小助手时，扩展只保存设置，地址栏 `Ctrl+C` 不会自动增强。
2. **受保护页面**：`chrome://`、`edge://`、扩展商店、内置 PDF 查看器等页面无法注入脚本，复制出来是普通网址。
3. **助手只处理纯文本网址剪贴板**：如果剪贴板里已经含有富文本格式（例如从网页正文复制的内容），助手不会改动。
4. **程序未签名**：首次运行 `EdgeUrlFormatHelper.exe` 可能遇到 SmartScreen 提示，选择「仍要运行」即可。不联网、不收集数据。
5. **Windows 防火墙**：助手只监听 `127.0.0.1:47653`，允许专用网络或直接取消都不影响本地使用。

## 卸载

```powershell
# 在项目根目录执行：卸载桌面小助手（保留扩展）
pwsh -NoProfile -File .\helper\uninstall.ps1

# 扩展在对应的 chrome://extensions 页面点“移除”
```

## 验证记录

- Edge 原版行为与剪贴板字节结构已完整实测，详见 `docs/Edge-URL格式设置-能力与复刻说明.md`。
- 助手输出的 `HTML Format`、`Link Preview Format`、`Titled Hyperlink Format` 与 Edge 原版逐字节一致；纯文本模式不写 `HTML Format`。
- 1.0.6 修复了“页面未加载完就复制导致写入旧标题”，写入后会在约 0.25–8 秒内复核；页面翻译完成后复制的是译文标题。
- 1.0.7 已移除右键菜单、快捷键复制、弹窗复制按钮以及对应权限，仅保留地址栏 `Ctrl+C` 所需的设置与桥接逻辑；已在无头 Edge 中加载扩展并确认弹窗与小助手状态正常。

## 商店上架素材

Chrome Web Store 与 Microsoft Edge Add-ons 的文案、截图、宣传图和演示动画见 [`store/上架文案.md`](store/上架文案.md)。商店尚未发布。

## 许可证

[MIT](LICENSE) © 2026 kissfirembx