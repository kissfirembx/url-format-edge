/* Background Service Worker */
importScripts('lib.js');
'use strict';

const Lib = self.URLFmtLib;
const HELPER_BASE = Lib.HELPER_BASE;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/* ------------------------------------------------------------------ */
/* HTML 元数据解析（助手未连接、或需要为任意链接取标题时使用）              */
/* ------------------------------------------------------------------ */
function decodeEntities(s) {
  return String(s || '')
    .replace(/&#x([0-9a-f]+);/gi, (m, h) => String.fromCodePoint(parseInt(h, 16)))
    .replace(/&#(\d+);/g, (m, d) => String.fromCodePoint(parseInt(d, 10)))
    .replace(/&nbsp;/gi, ' ')
    .replace(/&quot;/gi, '"')
    .replace(/&apos;/gi, "'")
    .replace(/&#39;/g, "'")
    .replace(/&lt;/gi, '<')
    .replace(/&gt;/gi, '>')
    .replace(/&amp;/gi, '&');
}

function parseAttrs(tag) {
  const out = {};
  const re = /([\w:-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))/g;
  let m;
  while ((m = re.exec(tag))) {
    out[m[1].toLowerCase()] = decodeEntities(m[2] !== undefined ? m[2] : (m[3] !== undefined ? m[3] : m[4]));
  }
  return out;
}

function absUrl(u, base) {
  if (!u) return '';
  try { return new URL(u, base).href; } catch (e) { return ''; }
}

function parseHtmlMeta(html, baseUrl) {
  const out = { title: '', description: '', keywords: '', image_url: '', og_type: '', favicon_url: '' };
  if (!html) return out;
  const tm = /<title[^>]*>([\s\S]*?)<\/title>/i.exec(html);
  if (tm) out.title = decodeEntities(tm[1]).replace(/\s+/g, ' ').trim();

  const meta = {};
  const metaRe = /<meta\b[^>]*>/gi;
  let m;
  while ((m = metaRe.exec(html))) {
    const a = parseAttrs(m[0]);
    const key = (a.property || a.name || a.itemprop || '').toLowerCase();
    if (key && a.content !== undefined && meta[key] === undefined) meta[key] = a.content;
  }
  out.description = meta['og:description'] || meta['twitter:description'] || meta['description'] || '';
  out.keywords = meta['keywords'] || '';
  out.image_url = absUrl(meta['og:image'] || meta['twitter:image'] || meta['twitter:image:src'] || '', baseUrl);
  out.og_type = meta['og:type'] || '';

  const linkRe = /<link\b[^>]*>/gi;
  while ((m = linkRe.exec(html))) {
    const a = parseAttrs(m[0]);
    const rel = (a.rel || '').toLowerCase();
    if (/\bicon\b/.test(rel) && a.href) {
      out.favicon_url = absUrl(a.href, baseUrl);
      break;
    }
  }
  return out;
}

async function fetchPageMeta(url) {
  if (!/^https?:/i.test(url)) return null;
  try {
    const ctl = new AbortController();
    const timer = setTimeout(() => ctl.abort(), 6000);
    const resp = await fetch(url, { signal: ctl.signal, credentials: 'omit', redirect: 'follow' });
    clearTimeout(timer);
    if (!resp.ok) return null;
    const ct = resp.headers.get('content-type') || '';
    if (ct && !/html|xml|text\/plain/i.test(ct)) return null;
    const buf = await resp.arrayBuffer();
    const html = new TextDecoder('utf-8').decode(buf.slice(0, 500000));
    return parseHtmlMeta(html, resp.url || url);
  } catch (e) {
    return null;
  }
}

/* 在标签页上下文中抓取与 Edge 一致的元数据（document.title、og、favicon） */
function collectMetaInPage() {
  const m = (sel) => {
    const el = document.querySelector(sel);
    return el && el.content ? el.content : '';
  };
  const abs = (u) => { try { return new URL(u, location.href).href; } catch (e) { return ''; } };
  const norm = (s) => String(s || '').replace(/\s+/g, ' ').trim();
  const cjkCount = (s) => (String(s || '').match(/[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]/g) || []).length;
  const docTitleNorm = norm(document.title);
  const imtState = (document.documentElement && document.documentElement.getAttribute('imt-state')) || '';
  let imtWrappers = [];
  // 页面未翻译时不扫描标题 DOM，避免 B 站这类大页面注入脚本卡顿
  const rawWrappers = document.querySelectorAll('.immersive-translate-target-wrapper');
  if (rawWrappers.length) imtWrappers = Array.from(rawWrappers).slice(0, 120);
  const imtActive = !!(imtState || imtWrappers.length);

  // 沉浸式翻译等翻译插件：提取页面中“翻译后的标题”
  const stripImtNodes = (el) => {
    const c = el.cloneNode(true);
    c.querySelectorAll('[class*="immersive-translate"]').forEach((n) => {
      const cls = String(n.className || '');
      if (/immersive-translate-(target-wrapper|target-translation|target-inner)/.test(cls)) n.remove();
    });
    return c;
  };
  const getSuffix = (doc) => {
    const sm = doc.match(/\s+[-|–—]\s+([^-|–—]{1,30})$/);
    return sm ? doc.slice(doc.length - sm[0].length) : '';
  };
  let hOrig = '';
  let hTrans = '';
  let hBy = '';
  let h1Seen = '';
  try {
    const cands = [];
    if (imtWrappers.length) {
      const seenBoxes = [];
      for (const w of imtWrappers) {
        let box = w.closest('h1, h2, h3, [role="heading"], #title, [id$="-title"], [class*="title"]');
        if (!box) {
          const prev = w.previousElementSibling;
          if (prev && /^H[1-3]$/.test(prev.tagName)) box = prev;
        }
        if (!box || seenBoxes.indexOf(box) >= 0) continue;
        seenBoxes.push(box);
        if ((box.textContent || '').length > 600) continue;
        const r = box.getBoundingClientRect ? box.getBoundingClientRect() : null;
        if (!r || r.width < 2 || r.height < 2) continue;
        const inner = w.querySelector('.immersive-translate-target-inner') || w;
        const trans = norm(inner.textContent);
        const orig = norm(stripImtNodes(box).textContent);
        if (!trans || !orig || trans === orig) continue;
        if (cands.some((c) => c.orig === orig && c.trans === trans)) continue;
        const isH1 = box.tagName === 'H1' || (box.getAttribute('role') === 'heading' && box.getAttribute('aria-level') === '1');
        const origInTitle = orig.length >= 2 && docTitleNorm.includes(orig);
        cands.push({ orig: orig, trans: trans, isH1: isH1, origInTitle: origInTitle, score: (origInTitle ? 100 : 0) + (isH1 ? 60 : (box.tagName === 'H2' ? 30 : 10)) });
      }
    }
    cands.sort((a, b) => (b.score - a.score) || (a.orig.length - b.orig.length));
    const best = cands.find((c) => c.origInTitle) || cands.find((c) => c.isH1) || null;
    if (best) { hOrig = best.orig; hTrans = best.trans; hBy = 'wrapper'; }

    // 兜底：某些翻译模式会直接原地替换 h1 文本（无 wrapper），也把它识别为译文
    const heads = Array.from(document.querySelectorAll('h1, [role="heading"][aria-level="1"]')).slice(0, 6);
    for (const h of heads) {
      const r = h.getBoundingClientRect ? h.getBoundingClientRect() : null;
      if (!r || r.width < 2 || r.height < 2) continue;
      const txt = norm(h.textContent);
      if (!txt) continue;
      if (!h1Seen) h1Seen = txt.slice(0, 120);
      if (!hTrans && imtActive && txt !== docTitleNorm && !docTitleNorm.includes(txt)) {
        const docCjk = cjkCount(docTitleNorm);
        const hCjk = cjkCount(txt);
        const scriptDiff = (docCjk > 0) !== (hCjk > 0);
        if (scriptDiff || (hCjk >= docCjk + 2 && txt.length <= Math.max(80, docTitleNorm.length))) {
          hTrans = txt;
          hBy = 'inplace-h1';
          break;
        }
      }
    }
  } catch (e) { /* ignore */ }

  let title = docTitleNorm || document.title || '';
  let titleBy = 'document.title';
  if (imtActive && title) {
    // 1) 沉浸式翻译的“翻译标题”模式：document.title = 译文 + " --- " + 原文
    const sep = ' --- ';
    const sepIdx = title.indexOf(sep);
    if (sepIdx > 0) {
      const left = norm(title.slice(0, sepIdx));
      const right = norm(title.slice(sepIdx + sep.length));
      const scriptDiff = (cjkCount(left) > 0) !== (cjkCount(right) > 0);
      const headingInOriginal = !!(hOrig && hOrig.length >= 2 && right.includes(hOrig));
      if (left && right && left !== right && (scriptDiff || headingInOriginal)) { title = left; titleBy = 'dual-title'; }
    }
    // 2) 标题未走“ --- ”双语格式（如 YouTube）：用页面可见标题里的译文替换原文
    if (title === docTitleNorm && hTrans) {
      if (hOrig && hOrig.length >= 2 && title.includes(hOrig)) { title = norm(title.replace(hOrig, hTrans)); titleBy = 'visible-heading-replace'; }
      else if (hBy === 'inplace-h1') { title = hTrans + getSuffix(docTitleNorm); titleBy = 'inplace-heading'; }
      else { title = hTrans + (hOrig ? '' : getSuffix(docTitleNorm)); titleBy = 'visible-heading'; }
    }
  }
  const debug = {
    state: imtState,
    imt: imtActive,
    wrappers: imtWrappers.length,
    docLen: docTitleNorm.length,
    doc: docTitleNorm.slice(0, 100),
    h1: h1Seen,
    hBy: hBy,
    origLen: hOrig.length,
    orig: hOrig.slice(0, 100),
    transLen: hTrans.length,
    trans: hTrans.slice(0, 100),
    by: titleBy,
    out: norm(title).slice(0, 100)
  };

  const icons = Array.from(document.querySelectorAll('link[rel]')).filter((l) => /\bicon\b/i.test(l.rel));
  const icon = icons.length ? icons[0] : null;
  return {
    title: title,
    description: m('meta[property="og:description"]') || m('meta[name="twitter:description"]') || m('meta[name="description"]') || '',
    keywords: m('meta[name="keywords"]') || '',
    image_url: abs(m('meta[property="og:image"]') || m('meta[name="twitter:image"]') || m('meta[name="twitter:image:src"]') || ''),
    og_type: m('meta[property="og:type"]') || '',
    favicon_url: icon ? abs(icon.getAttribute('href') || '') : '',
    readyState: document.readyState,
    debug: debug
  };
}

function normUrl(u) {
  try {
    const x = new URL(u);
    x.hash = '';
    return x.href.replace(/\/$/, '');
  } catch (e) { return String(u || '').replace(/\/$/, ''); }
}

async function resolveUrlInfo(url, opts) {
  const requireTab = !!(opts && opts.requireTab);
  const noFetch = !!(opts && opts.noFetch);
  const info = { title: '', description: '', keywords: '', image_url: '', og_type: '', favicon_url: '', debug: '', activeTab: false, loading: false, readyState: '', ready: false };
  let domOk = false;
  const ver = (chrome.runtime && chrome.runtime.getManifest) ? chrome.runtime.getManifest().version : '';
  const dbg = { ver: ver, tab: false, exec: '', fetch: false };

  // 1) 优先匹配当前活动标签页（多个同 URL 标签页时避免读到后台旧页面）
  try {
    const target = normUrl(url);
    let tab = null;
    let isActive = false;
    try {
      const activeTabs = await chrome.tabs.query({ active: true, lastFocusedWindow: true });
      const at = activeTabs && activeTabs[0];
      if (at && at.url && (normUrl(at.url) === target || at.url === url)) { tab = at; isActive = true; }
    } catch (e) { /* ignore */ }
    if (!tab) {
      const tabs = await chrome.tabs.query({});
      tab = tabs.find((t) => t.url && normUrl(t.url) === target) || tabs.find((t) => t.url && t.url === url);
    }
    if (!tab && requireTab) return null;
    if (tab) {
      dbg.tab = true;
      info.activeTab = isActive;
      info.loading = tab.status === 'loading';
      if (tab.title) info.title = tab.title;
      if (tab.id >= 0 && /^https?:/i.test(tab.url || '')) {
        try {
          const res = await chrome.scripting.executeScript({ target: { tabId: tab.id }, func: collectMetaInPage });
          const meta = res && res[0] && res[0].result;
          if (meta) {
            domOk = true;
            dbg.exec = 'ok';
            if (meta.debug) Object.assign(dbg, meta.debug);
            if (meta.readyState) info.readyState = meta.readyState;
            if (meta.title) info.title = meta.title;
            info.description = meta.description || '';
            info.keywords = meta.keywords || '';
            info.image_url = meta.image_url || '';
            info.og_type = meta.og_type || '';
            info.favicon_url = meta.favicon_url || '';
          } else {
            dbg.exec = 'empty';
          }
        } catch (e) {
          dbg.exec = 'err:' + String((e && e.message) || e).slice(0, 100);
        }
      } else {
        dbg.exec = 'not-http';
      }
    } else {
      dbg.note = 'no-tab';
    }
  } catch (e) {
    dbg.note = 'query-err:' + String((e && e.message) || e).slice(0, 80);
  }

  // 2) 没拿到标签页 DOM 元数据（标签页不在当前列表 / 页面受保护）→ 直接抓取目标页面
  if (!noFetch && (!domOk || !info.title)) {
    dbg.fetch = true;
    const fetched = await fetchPageMeta(url);
    if (fetched) {
      if (!info.title && fetched.title) info.title = fetched.title;
      if (!domOk) {
        info.description = fetched.description || info.description;
        info.keywords = fetched.keywords || info.keywords;
        info.image_url = fetched.image_url || info.image_url;
        info.og_type = fetched.og_type || info.og_type;
        info.favicon_url = fetched.favicon_url || info.favicon_url;
      }
    }
  }

  // 3) 兜底标题：主机名（与 Edge 对错误页的处理一致）
  if (!info.title) {
    try { info.title = new URL(url).hostname || url; } catch (e) { info.title = url; }
  }
  info.ready = !!(domOk && !info.loading && info.readyState === 'complete' && info.title);
  // 复核请求只认真实、已加载完成的页面 DOM；拿不到就不回，避免用旧标题覆盖已修正结果
  if (noFetch && !info.ready) return null;
  dbg.titleLen = info.title.length;
  info.debug = JSON.stringify(dbg);
  return info;
}

chrome.runtime.onInstalled.addListener(() => {
  chrome.alarms.create('helper-keepalive', { periodInMinutes: 0.5 });
  Lib.getSettings().then(Lib.notifyHelper);
  ensureHelperPoll();
});

chrome.runtime.onStartup.addListener(() => {
  chrome.alarms.create('helper-keepalive', { periodInMinutes: 0.5 });
  Lib.getSettings().then(Lib.notifyHelper);
  ensureHelperPoll();
});

chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === 'helper-keepalive') {
    Lib.getSettings().then(Lib.notifyHelper);
    ensureHelperPoll();
  }
});

/* ------------------------------------------------------------------ */
/* 与桌面剪贴板助手桥接：长轮询接收事件 → 返回标签页标题/元数据             */
/* ------------------------------------------------------------------ */
let helperPolling = false;
let helperClientId = '';

function getHelperClientId() {
  if (!helperClientId) {
    helperClientId = 'c' + Date.now().toString(36) + Math.random().toString(36).slice(2, 10);
  }
  return helperClientId;
}

async function ensureHelperPoll() {
  if (helperPolling) return;
  helperPolling = true;
  while (true) {
    try {
      const ctl = new AbortController();
      const timer = setTimeout(() => ctl.abort(), 26000);
      const resp = await fetch(HELPER_BASE + '/events?wait=20&client=' + encodeURIComponent(getHelperClientId()), { cache: 'no-store', signal: ctl.signal });
      clearTimeout(timer);
      if (resp.status === 200) {
        const ev = await resp.json();
        if (ev && ev.id) {
          // 只有当前确实打开着该 URL 标签页的浏览器才应答：
          // 多个 Chromium 浏览器同时装有扩展时，由真正复制地址的那个浏览器返回标题
          const info = await resolveUrlInfo(ev.url, { requireTab: true, noFetch: !!ev.recheck });
          if (!info) continue;
          try {
            await fetch(HELPER_BASE + '/resolve', {
              method: 'POST',
              headers: { 'Content-Type': 'application/json' },
              body: JSON.stringify({ id: ev.id, title: info.title, meta: info, active: !!info.activeTab }),
              signal: AbortSignal.timeout ? AbortSignal.timeout(3000) : undefined
            });
          } catch (e) { /* 助手已超时自行回退 */ }
        }
      } else if (resp.status === 204) {
        // 长轮询正常超时：立刻发起下一轮，不要睡 1 秒，否则正好撞上复制会慢 1 秒
        continue;
      } else {
        await sleep(300);
      }
    } catch (e) {
      // 助手重启/暂未启动：持续重试，不要停止轮询
      await sleep(500);
    }
  }
}

chrome.runtime.onMessage.addListener((msg, sender, sendResponse) => {
  if (msg && msg.type === 'helper-wake') {
    ensureHelperPoll();
    sendResponse({ ok: true });
  }
  return false;
});

// Service Worker 每次被唤醒都尝试恢复与助手的桥接
ensureHelperPoll();

