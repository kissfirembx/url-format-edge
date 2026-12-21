/* 公共逻辑：扩展页面（popup / offscreen）与 Service Worker 共用 */
(function (global) {
  'use strict';

  const HELPER_BASE = 'http://127.0.0.1:47653';
  const SETTINGS_KEY = 'urlFormatSettings';
  const DEFAULT_SETTINGS = { enabled: true, format: 'link' };

  async function getSettings() {
    try {
      const r = await chrome.storage.local.get(SETTINGS_KEY);
      const s = r[SETTINGS_KEY] || {};
      return {
        enabled: s.enabled !== false,
        format: s.format === 'plain' ? 'plain' : 'link'
      };
    } catch (e) {
      return Object.assign({}, DEFAULT_SETTINGS);
    }
  }

  async function saveSettings(patch) {
    const cur = await getSettings();
    const next = Object.assign({}, cur, patch);
    await chrome.storage.local.set({ [SETTINGS_KEY]: next });
    notifyHelper(next);
    return next;
  }

  // 与 Edge 实测一致：关闭“更改 URL 复制和粘贴格式”时等同于「链接」
  function effectiveFormat(settings) {
    return settings.enabled && settings.format === 'plain' ? 'plain' : 'link';
  }

  function escapeHtml(s) {
    return String(s)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function buildAnchorHtml(url, title) {
    return '<a href="' + escapeHtml(url) + '">' + escapeHtml(title || url) + '</a>';
  }

  // Edge 实测：edge://、chrome:// 等内部页面不做增强，只写纯文本
  function isEnhanceableUrl(url) {
    try {
      const u = new URL(url);
      return u.protocol === 'http:' || u.protocol === 'https:' || u.protocol === 'file:';
    } catch (e) {
      return false;
    }
  }

  // 必须运行在拥有焦点的扩展页面（popup 或 offscreen）中
  async function writeUrlClipboard(url, title, format) {
    if (format === 'plain' || !isEnhanceableUrl(url)) {
      await navigator.clipboard.writeText(url);
      return 'plain';
    }
    const html = buildAnchorHtml(url, title || url);
    const item = new ClipboardItem({
      'text/plain': new Blob([url], { type: 'text/plain' }),
      'text/html': new Blob([html], { type: 'text/html' })
    });
    await navigator.clipboard.write([item]);
    return 'link';
  }

  async function notifyHelper(settings) {
    try {
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 800);
      await fetch(HELPER_BASE + '/config', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ mode: effectiveFormat(settings) }),
        signal: ctl.signal
      });
      clearTimeout(timer);
    } catch (e) {
      /* 助手未运行属于正常情况 */
    }
  }

  async function notifyHelperSuppress(url) {
    try {
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 500);
      await fetch(HELPER_BASE + '/suppress', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ url: url }),
        signal: ctl.signal
      });
      clearTimeout(timer);
    } catch (e) {
      /* 助手未运行属于正常情况 */
    }
  }

  global.URLFmtLib = {
    HELPER_BASE,
    SETTINGS_KEY,
    DEFAULT_SETTINGS,
    getSettings,
    saveSettings,
    effectiveFormat,
    escapeHtml,
    buildAnchorHtml,
    isEnhanceableUrl,
    writeUrlClipboard,
    notifyHelper,
    notifyHelperSuppress
  };
})(typeof self !== 'undefined' ? self : window);