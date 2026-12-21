/* Popup：Edge 风格设置界面（仅保留地址栏 Ctrl+C 所需设置） */
'use strict';

(function () {
  const Lib = window.URLFmtLib;
  const $ = (id) => document.getElementById(id);
  let settings = { enabled: true, format: 'link' };

  function renderSettings() {
    $('enabled').checked = settings.enabled;
    const radios = document.querySelectorAll('input[name="fmt"]');
    radios.forEach((r) => { r.checked = r.value === settings.format; });
    $('options').classList.toggle('disabled', !settings.enabled);
  }

  async function checkHelper() {
    const badge = $('helperBadge');
    const desc = $('helperDesc');
    try {
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 1200);
      const resp = await fetch(Lib.HELPER_BASE + '/status', { cache: 'no-store', signal: ctl.signal });
      clearTimeout(timer);
      if (!resp.ok) throw new Error('bad status');
      const info = await resp.json();
      badge.className = 'badge on';
      badge.textContent = '运行中';
      const modeText = Lib.effectiveFormat(settings) === 'plain' ? '纯文本' : '标题超链接';
      desc.textContent = '已接管地址栏 Ctrl+C：在任意 Chromium 浏览器地址栏复制 URL，会自动变成「' + modeText + '」。' + (info && info.version ? '（小助手 v' + info.version + '）' : '');
    } catch (e) {
      badge.className = 'badge off';
      badge.textContent = '未启动';
      desc.textContent = '小助手未运行：地址栏 Ctrl+C 暂时不会自动变。请先启动桌面小助手 EdgeUrlFormatHelper。';
    }
  }

  async function init() {
    settings = await Lib.getSettings();
    renderSettings();
    Lib.notifyHelper(settings);
    try { chrome.runtime.sendMessage({ type: 'helper-wake' }); } catch (e) { /* ignore */ }

    $('enabled').addEventListener('change', async (e) => {
      settings = await Lib.saveSettings({ enabled: e.target.checked });
      renderSettings();
      checkHelper();
    });
    document.querySelectorAll('input[name="fmt"]').forEach((r) => {
      r.addEventListener('change', async () => {
        if (!r.checked) return;
        settings = await Lib.saveSettings({ format: r.value });
        renderSettings();
        checkHelper();
      });
    });

    checkHelper();
  }

  document.addEventListener('DOMContentLoaded', init);
})();