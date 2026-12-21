# Microsoft Edge「URL 格式设置」能力实测与复刻说明

> 测试环境：Windows 10 22H2，Microsoft Edge 159.0.4402.72；对照浏览器 ego lite 0.6.5.39（Chrome 158.0.8127.89）。  
> 测试方式：隔离用户目录启动浏览器 + CDP 驱动 + Win32 `EnumClipboardFormats`/`GetClipboardData` 原始字节采样。

---

## 一、Edge 这个功能的全部能力

### 1. 设置入口与持久化

- 入口：`edge://settings/appearance/browserBehavior` 页面底部「URL 格式设置」。
- 控件：开关「更改 URL 复制和粘贴格式」；两个单选项「链接」「纯文本」。
- 文案：
  - 链接：「将 URL 粘贴为超链接标题。通过在后台加载目标页面，添加页面标题为链接文本的链接。」
  - 纯文本：「将 URL 粘贴为 Web 地址。」
- 偏好存储：`Preferences` 文件顶层键 `edge_share.enhanced_copy_paste`：
  - `enable_secondary_ecp`：bool，控制开关，新配置默认 `false`；
  - `default_url_format`：`3` = 链接，`1` = 纯文本。
- **重要实测结论**：关闭开关时复制结果与「开启 + 链接」完全一致；要得到纯文本，必须开启开关并选择「纯文本」。“关闭”并不等于纯文本。

### 2. 地址栏 Ctrl+C 的剪贴板格式

| 场景 | 写入的剪贴板格式 |
| --- | --- |
| 开启 + 链接（或关闭开关） | `CF_UNICODETEXT`(13)、`CF_LOCALE`(16)、`CF_TEXT`(1)、`OEMTEXT`(7)、`HTML Format`(49524)、`Link Preview Format`(49391)、`Titled Hyperlink Format`(50109) |
| 开启 + 纯文本 | `CF_UNICODETEXT`、`CF_LOCALE`、`CF_TEXT`、`OEMTEXT`、`Titled Hyperlink Format`、`Link Preview Format`；**不写 `HTML Format`** |
| `edge://` 等内部页面 | 仅 `CF_UNICODETEXT`、`CF_LOCALE`、`CF_TEXT`、`OEMTEXT`（相当于纯文本，不做增强） |
| `file:///...` | 链接模式下写 `HTML Format` 与 `Titled Hyperlink Format`；`Link Preview Format` 只有 4 个字段（无元数据字段） |
| 无法访问的 URL（如 `http://127.0.0.1:9/nope`） | 仍写标题超链接；标题回退为错误页标题（实测为 `127.0.0.1`，即主机名） |
| 网页正文里选中 URL 文本复制 | 不附加上述私有格式；增强只针对地址栏 |

说明：
- `HTML Format` 与 `Titled Hyperlink Format` 的实际内容字节级相同。
- 纯文本模式虽不写 `HTML Format`，但保留 `Titled Hyperlink Format` 和 `Link Preview Format`；这样普通富文本编辑器因缺少 HTML 而默认粘贴为纯文本，而 Edge 自己的“粘贴为 → 链接”仍可借私有格式恢复。

### 3. 私有格式的字节结构

#### 3.1 `HTML Format` / `Titled Hyperlink Format`（CF_HTML）

- UTF-8 字节，末尾带 NUL；`GlobalSize` 比 `EndHTML` 大 1。
- 头部固定 **105 字节**：

```text
Version:0.9\r\n
StartHTML:0000000105\r\n
EndHTML:0000000NNN\r\n
StartFragment:0000000141\r\n
EndFragment:0000000NNN\r\n
```

- 正文：

```text
<html>\r\n<body>\r\n<!--StartFragment--><a href="URL">TITLE</a><!--EndFragment-->\r\n</body>\r\n</html>\0
```

- 偏移全部是 **UTF-8 字节偏移**，10 位十进制零填充。
- 没有 `SourceURL:` 头。
- HTML 转义规则（实测）：`&`→`&amp;`、`<`→`&lt;`、`>`→`&gt;`、`"`→`&quot;`、`'`→`&#39;`；中文、emoji 原样 UTF-8。
- 示例（`http://127.0.0.1:8765/rich.html`，标题 `Rich & <b>Title</b> "引号" 'apos' 😀`）：
  `StartHTML=105`、`StartFragment=141`、`EndFragment=261`、`EndHTML=297`，文件总长 298 字节。

#### 3.2 `Link Preview Format`

- UTF-8 JSON，末尾带 NUL；键按字母序；`<` 转义为 `\u003C`（实测**不转义 `>`**、不转义 `&`）；中文/emoji 原样 UTF-8。
- HTTP(S) 页面字段（按出现顺序）：
  `description`、`domain`、`favicon_url`（仅页面存在 `<link rel=icon>` 时出现）、`image_url`、`keywords`、`og_type`、`preferred_format`、`title`、`type`、`url`。
- 字段取值：
  - `title`：取 `document.title`（不是 `og:title`）；
  - `description`：`og:description` 优先，其次 `twitter:description`，其次 `meta description`；
  - `keywords`：`meta[name=keywords]`；
  - `image_url`：`og:image`（或 twitter:image）解析为绝对 URL；
  - `og_type`：`og:type`，没有则 `"website"`；
  - `favicon_url`：页面 icon 解析为绝对 URL，缺失时不出现该键；
  - `type`：恒为 `"website"`；
  - `domain`：主机名；`localhost`、`127.0.0.1` 等回环地址为空字符串；
  - `preferred_format`：链接模式 = `text/html;content=titled-hyperlink`；纯文本模式 = `text/plain;content=plain-url`；
  - `url`：页面 URL。
- `file://` 页面仅 4 个键：`preferred_format`、`title`、`type`、`url`。

### 4. 粘贴端表现

- 富文本目标（Word、Notion、邮件等）读取 `HTML Format`，得到“页面标题”为可点击文字的超链接；
- `Ctrl+Shift+V` 或纯文本目标读取 `CF_UNICODETEXT`，得到 URL 本身；
- Edge 右键/粘贴选项里的“粘贴为链接”可读取私有格式。

---

## 二、为什么纯扩展无法完整复刻

1. **扩展无法感知地址栏复制**：`Ctrl+C` 发生在浏览器 UI（地址栏），不经过任何网页的 content script；Chromium 扩展 API 也没有全局剪贴板监听。扩展能做到的最多是：
   - 工具栏弹窗、快捷键、右键菜单主动复制当前标签页 URL；
   - 在网页内通过 Clipboard API 或 `execCommand('copy')` 写入 `text/plain + text/html`。
2. **Web Clipboard API 写入格式与 Edge 私有格式不同**：实测页面/扩展通过 `navigator.clipboard.write` 写入 `text/plain + text/html` 时，Chromium 自己包一层 `HTML Format`（带 `SourceURL:` 头、`StartHTML:0000000148`），并附带 `Chromium internal source RFH token`(50006)、`Chromium internal source URL`(50007)；不会产生 Edge 的 `Titled Hyperlink Format` 与 `Link Preview Format`，普通富文本编辑器能识别，但不等同于 Edge 的原生行为。
3. **EGO / Chrome 地址栏原本只写纯文本**：实测 EGO 地址栏复制 B 站地址只产生 `CF_UNICODETEXT`、`CF_LOCALE`、`CF_TEXT`、`OEMTEXT`，没有任何 HTML 格式。

因此要“完整复制”，方案必须是：

```
浏览器扩展（设置界面 + 快捷键/右键/弹窗复制 + 页面元数据）
        +
Windows 桌面剪贴板助手（监听地址栏纯文本 URL → 补写 Edge 同款剪贴板格式）
```

---

## 三、复刻实现

### 1. 扩展（`extension\`）

- **Edge 风格设置界面**：开关 + 两个单选卡片，文案与 Edge 对齐；状态存 `chrome.storage.local`；关闭开关按实测等价于「链接」。
- **复制逻辑**：
  - Service Worker 通过 `chrome.scripting.executeScript` 向当前活动标签页注入复制函数，在 `copy` 事件里写入 `text/plain` 与 `text/html`；
  - 弹窗内直接用 `navigator.clipboard.write`/`writeText`；
  - 纯文本模式只写 `text/plain`，不带 `text/html`。
- **入口**：弹窗按钮、快捷键 `Alt+Shift+C`（按设置）/ `Alt+Shift+X`（纯文本）、页面/图标右键菜单、链接右键菜单。
- **元数据**：页面打开时用 DOM 读取 `document.title`、`og:*`、`meta`、`icon`；不在当前标签页时 `fetch` 目标页面解析；都失败回退主机名。
- **与助手桥接**：Service Worker 启动/保活时长轮询 `GET http://127.0.0.1:47653/events?wait=20`，收到事件后在本地解析元数据并 `POST /resolve` 回传；设置变化时 `POST /config` 同步模式；用户明确点“纯文本”时先 `POST /suppress`，避免被助手再次增强。

### 2. 桌面剪贴板助手（`helper\`）

- WinForms 托盘程序 + `AddClipboardFormatListener` 监听 `WM_CLIPBOARDUPDATE`；无窗口、无管理员权限、单实例。
- **严格触发条件**：
  1. 剪贴板只含纯文本四类格式（13/16/1/7），不含 `HTML Format`、`Titled Hyperlink Format`、`Link Preview Format` 或任何其他格式；
  2. 内容为单个合法 `http(s)`/`file` URL，无空白/控制字符；
  3. 前台窗口进程属于 Chromium 浏览器白名单（默认含 `ego`、`chrome`、`msedge`、`brave` 等 20+ 种，可在 `config.json` 增删）；
  4. 未被 `/suppress` 抑制、不是助手自己刚写入的内容。
- **写入格式**：
  - 链接模式：严格按 Edge 的 105 字节头模板生成 CF_HTML，写 `HTML Format`、`Titled Hyperlink Format`（同字节）、`Link Preview Format`；
  - 纯文本模式：不写 `HTML Format`，仍写纯文本与另外两个私有格式（与 Edge 实测一致）；
  - 元数据优先使用扩展通过桥接返回的真实标签页标题/DOM 元数据；扩展不在线时助手用 `HttpWebRequest` 抓取页面（带 meta charset 识别）；失败回退主机名。
- **本地 HTTP 桥接**：基于 `TcpListener` 绑定 `127.0.0.1:47653`，不依赖 `HttpListener` 的 URL ACL（普通用户可用）；支持 CORS 预检。

### 3. 与 Edge 实测的差异说明

- 扩展自身的复制（弹窗/快捷键/右键）写入的是 Chromium 标准 `text/html` 包出来的 `HTML Format`，不含 Edge 的 `Titled Hyperlink Format`/`Link Preview Format`，因此粘贴到 Word/Notion 等效果一致，但 Edge 专属私有格式由桌面助手在地址栏复制路径补齐。
- 助手对无法抓取的 HTTP URL 回退标题为主机名，与 Edge 错误页行为一致。
- `chrome://`/`edge://` 等内部 URL 助手不增强（只支持 http/https/file），与 Edge 内部页只写纯文本一致。

---

## 四、验证记录

| 验证项 | 方法 | 结果 |
| --- | --- | --- |
| Edge 链接模式全格式 | 隔离 Edge + 原始剪贴板采样 | 7 种格式、偏移、转义、JSON 字段全部记录 |
| Edge 纯文本模式 | Edge 设置切纯文本后采样 | 无 `HTML Format`，`preferred_format=plain-url`，其余私有格式保留 |
| Edge `edge://` / `file://` / 不可达 URL / 正文复制 | 分别采样 | 内部页纯文本；file 的 Link Preview 仅 4 字段；不可达标题回退主机名；正文复制不增强 |
| 助手链接模式输出 | 模拟地址栏纯文本剪贴板 → 助手增强 → 与 Edge 样本比对 | `HTML Format` 298 B、`Titled` 298 B、`Link Preview` 379 B，**逐字节相同** |
| 助手纯文本模式 | `/config` 切 plain 后重复 | 无 `HTML Format`，`preferred_format=text/plain;content=plain-url` |
| 扩展 ↔ 助手桥接 | 模拟 `/events` 长轮询 + `/resolve` 回传 | 助手采用扩展返回的标题与元数据写出最终剪贴板 |
| `/suppress` | 先抑制再写纯文本 URL | 剪贴板保持仅纯文本，未被再次增强 |
| 扩展复制逻辑 | Chromium 158 实机 `copyActiveTab()` | 链接模式写入 `HTML Format` + 纯文本；纯文本模式无 `HTML Format` |
| 扩展在 EGO 加载 | EGO 隔离实例 `--load-extension` | 扩展成功加载，Service Worker 启动，`tabs`/`windows` API 正常 |

---

## 五、扩展安装与助手管理

- 扩展目录：项目里的 `extension` 文件夹（在任何 Chromium 浏览器 `chrome://extensions` 开发者模式下“加载已解压的扩展程序”）。
- 助手程序：`%LOCALAPPDATA%\EdgeUrlFormatHelper\EdgeUrlFormatHelper.exe`。
- 助手卸载：在项目根目录执行 `pwsh -NoProfile -File .\helper\uninstall.ps1`。
- 助手重新编译：在项目根目录执行 `pwsh -NoProfile -File .\helper\build.ps1`（只需 Windows 自带 .NET Framework 4.x，无需 Visual Studio / .NET SDK）。