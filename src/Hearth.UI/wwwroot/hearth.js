// Inside the Hearth phone app (its web view adds "HearthApp" to the user agent).
if (navigator.userAgent.includes("HearthApp")) document.documentElement.classList.add("in-app");

// Wider screens can hide the side panel (the button at the top of the rail). Remembered on this device and set here,
// before the first paint, so the panel doesn't flash open on start.
const hearthSidebar = (function () {
  const KEY = "hearth-sidebar";
  const root = document.documentElement;
  try { if (localStorage.getItem(KEY) === "hidden") root.dataset.sidebar = "hidden"; } catch { /* storage blocked */ }
  return {
    hidden() { return root.dataset.sidebar === "hidden"; },
    toggle() {
      const hide = root.dataset.sidebar !== "hidden";
      if (hide) root.dataset.sidebar = "hidden"; else delete root.dataset.sidebar;
      try { if (hide) localStorage.setItem(KEY, "hidden"); else localStorage.removeItem(KEY); } catch { /* this session only */ }
      return hide;
    },
  };
})();

// Keyboard shortcuts (Ctrl+/ lists them; Ctrl is ⌘ on a Mac). Ones that need the app (new chat, the side panel) go
// to the rail, which registers itself with attach().
const hearthKeys = (function () {
  let dotnet = null;
  const typing = (el) => !!el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));
  const phone = () => window.matchMedia("(max-width: 820px)").matches;
  function focusSearch(tries) {
    const box = [...document.querySelectorAll(".sidebar .search-box input")].find((el) => el.getClientRects().length > 0);
    if (box) { box.focus(); box.select(); return; }
    if (tries > 0) setTimeout(() => focusSearch(tries - 1), 80);
  }
  function run(action) {
    switch (action) {
      case "focus": document.querySelector(".composer textarea")?.focus(); return;
      case "help": document.getElementById("shortcuts")?.showModal(); return;
      case "copy-code": {
        const blocks = document.querySelectorAll(".msg.assistant .md pre code");
        if (blocks.length) window.hearth.copy(blocks[blocks.length - 1].innerText);
        return;
      }
      case "search":
        Promise.resolve(dotnet?.invokeMethodAsync("Shortcut", action, phone())).finally(() => focusSearch(10));
        return;
      default: dotnet?.invokeMethodAsync("Shortcut", action, phone());
    }
  }
  document.addEventListener("keydown", (e) => {
    if (e.defaultPrevented || e.isComposing || e.altKey) return;
    const mod = e.ctrlKey || e.metaKey;
    const key = e.key.toLowerCase();
    let action = null;
    if (mod && !e.shiftKey && key === "k") action = "search";
    else if (mod && e.shiftKey && key === "o") action = "new-chat";
    else if (mod && e.shiftKey && key === "s") action = "panel";
    else if (mod && e.shiftKey && e.code === "Semicolon") action = "copy-code";
    else if (mod && !e.shiftKey && (key === "/" || e.code === "Slash")) action = "help";
    else if (!mod && !e.shiftKey && key === "/" && !typing(document.activeElement) && !document.querySelector("dialog[open]")) action = "focus";
    if (!action) return;
    e.preventDefault();
    run(action);
  });
  return { attach(ref) { dotnet = ref; }, detach(ref) { if (dotnet === ref) dotnet = null; }, run };
})();

// Theme: chosen in Settings → Appearance and saved in Hearth's settings. The last one applied is cached on this
// device so the next start paints in the right colors before Blazor connects (this file loads in <head>).
const hearthTheme = (function () {
  const KEY = "hearth-theme-v2";
  const root = document.documentElement;
  const media = window.matchMedia ? window.matchMedia("(prefers-color-scheme: light)") : null;
  let current = null;
  let applied = [];

  // Readable text on a custom accent: dark text on light colors, white on dark ones.
  function textOn(hex) {
    const n = parseInt(hex.slice(1), 16);
    const lin = (c) => { c /= 255; return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4); };
    const l = 0.2126 * lin(n >> 16 & 255) + 0.7152 * lin(n >> 8 & 255) + 0.0722 * lin(n & 255);
    return l > 0.4 ? "#111111" : "#ffffff";
  }

  function apply(t) {
    current = t;
    const mode = t.mode === "light" || t.mode === "dark" ? t.mode : (media && media.matches ? "light" : "dark");
    root.dataset.theme = mode;
    root.dataset.palette = t.palette || "hearth";
    for (const name of applied) root.style.removeProperty(name);
    applied = [];
    const vars = Object.assign({}, (mode === "light" ? t.light : t.dark) || {});
    if (t.accent && /^#[0-9a-f]{6}$/i.test(t.accent)) {
      vars["--accent"] = t.accent;
      vars["--accent-text"] = textOn(t.accent);
      // Links and focus rings need to stand out from the page: nudge the accent toward the text color.
      vars["--brand"] = `color-mix(in srgb, ${t.accent} 78%, ${mode === "light" ? "#000" : "#fff"})`;
    }
    for (const [name, value] of Object.entries(vars)) {
      if (!/^--[a-z0-9-]+$/.test(name)) continue;
      root.style.setProperty(name, value);
      applied.push(name);
    }
    syncMud();
    window.hearth?.redrawDiagrams?.(); // drawn in the old theme's colors
    const meta = document.querySelector('meta[name="theme-color"]');
    if (meta) meta.content = getComputedStyle(root).getPropertyValue("--bg").trim() || meta.content;
  }

  // MudBlazor mixes some colors as rgba(var(--mud-palette-x-rgb), alpha): give it "r,g,b" versions of the theme's
  // colors (hearth.css points the rest of MudBlazor's palette straight at Hearth's variables).
  const MUD_RGB = { primary: "--accent", secondary: "--brand", tertiary: "--ok", info: "--brand", success: "--ok",
    warning: "--warn", error: "--danger", dark: "--text", "text-primary": "--text", divider: "--line" };
  let ctx = null;
  function rgbOf(value) {
    try {
      ctx = ctx || document.createElement("canvas").getContext("2d");
      ctx.fillStyle = "#000"; ctx.fillStyle = value;
      const c = ctx.fillStyle;
      if (c[0] === "#") { const n = parseInt(c.slice(1, 7), 16); return `${n >> 16 & 255},${n >> 8 & 255},${n & 255}`; }
      const m = c.match(/[\d.]+/g);
      return m ? m.slice(0, 3).map((x) => Math.round(+x)).join(",") : null;
    } catch { return null; }
  }
  function syncMud() {
    const css = getComputedStyle(root);
    for (const [name, v] of Object.entries(MUD_RGB)) {
      const rgb = rgbOf(css.getPropertyValue(v).trim());
      if (rgb) root.style.setProperty(`--mud-palette-${name}-rgb`, rgb);
    }
  }

  if (media) {
    const onChange = () => { if (current && current.mode !== "light" && current.mode !== "dark") apply(current); else syncMud(); };
    if (media.addEventListener) media.addEventListener("change", onChange); else if (media.addListener) media.addListener(onChange);
  }

  // Before anything paints: the cached theme, else an older per-device light/dark choice.
  try {
    const cached = localStorage.getItem(KEY);
    if (cached) apply(JSON.parse(cached));
    else {
      const old = localStorage.getItem("hearth-theme") || localStorage.getItem("locus-theme");
      if (old === "light" || old === "dark") root.dataset.theme = old;
    }
  } catch { /* storage blocked: defaults until settings load */ }
  if (!current) syncMud();

  return {
    apply(t) {
      apply(t);
      try { localStorage.setItem(KEY, JSON.stringify(t)); } catch { /* per-session only */ }
    },
    isDark() { return root.dataset.theme !== "light"; },
    // The light/dark choice older versions kept on this device (carried into settings once).
    legacy() {
      try { return localStorage.getItem("hearth-theme") || localStorage.getItem("locus-theme") || ""; } catch { return ""; }
    },
  };
})();

// Text size, spacing, font and link underlines (Settings → Appearance → Text and reading). Cached on this device like
// the theme, so the first paint already uses them. The size scales the root font, which every rem in hearth.css follows.
const hearthReading = (function () {
  const KEY = "hearth-reading-v1";
  const root = document.documentElement;
  function apply(r) {
    const size = Math.min(200, Math.max(80, Number(r && r.size) || 100));
    if (size === 100) root.style.removeProperty("--text-scale"); else root.style.setProperty("--text-scale", String(size / 100));
    root.dataset.spacing = r && r.spacing === "roomy" ? "roomy" : "normal";
    root.dataset.font = r && (r.font === "legible" || r.font === "serif") ? r.font : "standard";
    if (r && r.underline) root.dataset.links = "underline"; else delete root.dataset.links;
  }
  try { const cached = localStorage.getItem(KEY); if (cached) apply(JSON.parse(cached)); } catch { /* defaults until settings load */ }
  return {
    apply(r) {
      apply(r);
      try { localStorage.setItem(KEY, JSON.stringify(r)); } catch { /* this session only */ }
    },
  };
})();

// Hide parts of a picture before it's sent (Composer → Hide parts). Dragging draws a box over the picture; the boxes are
// kept as fractions of its size so they fit the picture at any resolution, and burn() paints them black for good.
const hearthHide = (function () {
  const state = new WeakMap();
  const clamp = (v) => Math.min(1, Math.max(0, v));
  function rect(a, b) { return { x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), w: Math.abs(a.x - b.x), h: Math.abs(a.y - b.y) }; }
  function place(el, r) {
    el.style.left = r.x * 100 + "%"; el.style.top = r.y * 100 + "%";
    el.style.width = r.w * 100 + "%"; el.style.height = r.h * 100 + "%";
  }
  function open(dialog, dotnet) {
    const surface = dialog.querySelector(".hide-surface");
    const s = { boxes: [], dotnet };
    state.set(dialog, s);
    const at = (e) => {
      const r = surface.getBoundingClientRect();
      return { x: clamp((e.clientX - r.left) / r.width), y: clamp((e.clientY - r.top) / r.height) };
    };
    let start = null, live = null;
    surface.addEventListener("pointerdown", (e) => {
      if (e.button !== 0) return;
      e.preventDefault();
      surface.setPointerCapture(e.pointerId);
      start = at(e);
      live = document.createElement("div");
      live.className = "hide-box";
      surface.appendChild(live);
      place(live, rect(start, start));
    });
    surface.addEventListener("pointermove", (e) => { if (start) place(live, rect(start, at(e))); });
    const finish = (e, keep) => {
      if (!start) return;
      const r = rect(start, at(e));
      start = null;
      if (keep && r.w > 0.004 && r.h > 0.004) s.boxes.push({ box: r, el: live }); else live.remove();
      live = null;
      dotnet.invokeMethodAsync("BoxesChanged", s.boxes.length);
    };
    surface.addEventListener("pointerup", (e) => finish(e, true));
    surface.addEventListener("pointercancel", (e) => finish(e, false));
    dialog.addEventListener("cancel", (e) => { e.preventDefault(); dotnet.invokeMethodAsync("Escaped"); });
    dialog.addEventListener("keydown", (e) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "z" && s.boxes.length) {
        e.preventDefault();
        s.boxes.pop().el.remove();
        dotnet.invokeMethodAsync("BoxesChanged", s.boxes.length);
      }
    });
    dialog.showModal();
  }
  // Paints the boxes black on a copy of the picture. maxSide > 0 shrinks bigger pictures to fit (keeps the reply small).
  async function burn(src, boxes, maxSide) {
    const img = new Image();
    img.src = src;
    await img.decode();
    let w = img.naturalWidth, h = img.naturalHeight;
    const scale = maxSide > 0 && Math.max(w, h) > maxSide ? maxSide / Math.max(w, h) : 1;
    w = Math.max(1, Math.round(w * scale)); h = Math.max(1, Math.round(h * scale));
    const canvas = document.createElement("canvas");
    canvas.width = w; canvas.height = h;
    const g = canvas.getContext("2d");
    g.drawImage(img, 0, 0, w, h);
    g.fillStyle = "#000";
    for (const b of boxes) {
      // Rounded outward, so no edge of what's hidden is left.
      const x = Math.floor(b.x * w), y = Math.floor(b.y * h);
      g.fillRect(x, y, Math.ceil((b.x + b.w) * w) - x, Math.ceil((b.y + b.h) * h) - y);
    }
    const url = canvas.toDataURL("image/jpeg", 0.9);
    return url.slice(url.indexOf(",") + 1);
  }
  return {
    open,
    burn,
    boxes(dialog) { return (state.get(dialog)?.boxes || []).map((b) => b.box); },
    undo(dialog) { const s = state.get(dialog); if (s && s.boxes.length) s.boxes.pop().el.remove(); return s ? s.boxes.length : 0; },
    clear(dialog) { const s = state.get(dialog); if (s) { for (const b of s.boxes) b.el.remove(); s.boxes = []; } return 0; },
    close(dialog) { if (dialog && dialog.open) dialog.close(); state.delete(dialog); },
  };
})();

// Settings search: hides cards and options that don't match, highlights the words, and reports how many matched.
const hearthSettingsSearch = (function () {
  let state = null;
  const ITEM_HIDE = "data-search-hidden";

  function textOf(el) {
    let t = el.textContent || "";
    el.querySelectorAll && el.querySelectorAll("[placeholder],[title],[aria-label]").forEach((x) => {
      // Labels on controls count too (icon buttons and empty fields have no text of their own).
      t += " " + (x.getAttribute("aria-label") || "") + " " + (x.getAttribute("title") || "");
    });
    return t.toLowerCase();
  }

  function clear(container) {
    container.querySelectorAll(`[${ITEM_HIDE}]`).forEach((el) => el.removeAttribute(ITEM_HIDE));
    if (window.CSS && CSS.highlights) CSS.highlights.delete("hearth-search");
  }

  function highlight(container, words) {
    if (!(window.CSS && CSS.highlights && window.Highlight)) return;
    const ranges = [];
    const walker = document.createTreeWalker(container, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      if (node.parentElement && node.parentElement.closest(`[${ITEM_HIDE}], option, script, style, .search-empty`)) continue;
      const text = node.nodeValue.toLowerCase();
      for (const w of words) {
        for (let i = text.indexOf(w); i >= 0; i = text.indexOf(w, i + w.length)) {
          const r = new Range(); r.setStart(node, i); r.setEnd(node, i + w.length); ranges.push(r);
        }
      }
    }
    CSS.highlights.set("hearth-search", new Highlight(...ranges));
  }

  function run() {
    if (!state) return 0;
    const { container, words } = state;
    clear(container);
    if (!words.length) return 0;
    const matches = (el) => { const t = textOf(el); return words.every((w) => t.includes(w)); };
    const cards = [...container.querySelectorAll(".card")].filter((c) => !c.parentElement.closest(".card"));
    let shown = 0;
    for (const card of cards) {
      const heading = card.querySelector(":scope > h3, :scope > .row h3, :scope > header h3");
      if (heading && matches(heading)) { shown++; continue; }
      if (!matches(card)) { card.setAttribute(ITEM_HIDE, ""); continue; }
      // Only some of the card matches: keep its title and the options that match.
      shown++;
      for (const child of card.children) {
        if (child.matches("h3, h4, header") || child.contains(heading)) continue;
        if (!matches(child)) child.setAttribute(ITEM_HIDE, "");
      }
    }
    highlight(container, words);
    return shown;
  }

  return {
    // Filters `container` for `query`; keeps filtering cards that load or change later and tells
    // `dotnet.SearchCountChanged(n)` whenever the number of matching cards changes.
    run(container, query, dotnet) {
      if (!container) return 0;
      const words = (query || "").toLowerCase().split(/\s+/).filter(Boolean);
      if (!state || state.container !== container) {
        if (state) state.observer.disconnect();
        let pending = false;
        const observer = new MutationObserver(() => {
          if (pending) return;
          pending = true;
          requestAnimationFrame(() => {
            pending = false;
            if (!state) return;
            const n = run();
            if (n !== state.count) { state.count = n; state.dotnet && state.dotnet.invokeMethodAsync("SearchCountChanged", n).catch(() => {}); }
          });
        });
        observer.observe(container, { childList: true, subtree: true, characterData: true });
        state = { container, observer, words, dotnet, count: -1 };
      }
      state.words = words; state.dotnet = dotnet;
      const n = run();
      state.count = n;
      return n;
    },
    stop() {
      if (!state) return;
      state.observer.disconnect();
      clear(state.container);
      state = null;
    },
  };
})();

// Libraries for math (KaTeX) and diagrams (Mermaid), in Hearth's own files (wwwroot/vendor), loaded the first time a
// reply needs one.
const hearthLibs = (function () {
  const base = "_content/Hearth.UI/vendor/";
  const loading = {};
  const script = (src) => loading[src] ??= new Promise((ok, fail) => {
    const s = document.createElement("script");
    s.src = base + src;
    s.async = true;
    s.onload = ok;
    s.onerror = () => { delete loading[src]; s.remove(); fail(new Error("Couldn't load " + src)); };
    document.head.appendChild(s);
  });
  return {
    katex() {
      if (!document.querySelector('link[data-lib="katex"]')) {
        const css = document.createElement("link");
        css.rel = "stylesheet";
        css.href = base + "katex/katex.min.css";
        css.dataset.lib = "katex";
        document.head.appendChild(css);
      }
      return script("katex/katex.min.js").then(() => window.katex);
    },
    async mermaid() {
      await script("mermaid/mermaid.min.js");
      const m = window.mermaid;
      const theme = hearthTheme.isDark() ? "dark" : "default";
      // "strict": labels can't hold HTML or scripts, and clicks in diagrams do nothing.
      if (m.hearthTheme !== theme) { m.initialize({ startOnLoad: false, securityLevel: "strict", theme }); m.hearthTheme = theme; }
      return m;
    },
  };
})();

// Small JS helpers shared by every host (MAUI WebView, Photino, browser).
window.hearth = {
  applyTheme(t) { hearthTheme.apply(t); },
  applyReading(r) { hearthReading.apply(r); },
  hideParts: hearthHide,
  sidebarHidden() { return hearthSidebar.hidden(); },
  toggleSidebar() { return hearthSidebar.toggle(); },
  attachShortcuts(ref) { hearthKeys.attach(ref); },
  detachShortcuts(ref) { hearthKeys.detach(ref); },
  showShortcuts() { hearthKeys.run("help"); },
  // Search everything: the arrow keys move through results instead of the caret.
  paletteKeys(input) {
    if (!input || input.dataset.paletteKeys) return;
    input.dataset.paletteKeys = "1";
    input.addEventListener("keydown", (e) => { if (e.key === "ArrowUp" || e.key === "ArrowDown") e.preventDefault(); });
  },
  legacyTheme() { return hearthTheme.legacy(); },
  isDark() { return hearthTheme.isDark(); },
  searchSettings(container, query, dotnet) { return hearthSettingsSearch.run(container, query, dotnet); },
  stopSettingsSearch() { hearthSettingsSearch.stop(); },
  initComposer(textarea, dotnet) {
    const resize = () => {
      textarea.style.height = "auto";
      textarea.style.height = Math.min(textarea.scrollHeight, 240) + "px";
    };
    // The "/" and "@" menus above the box: Up/Down move through them, Enter or Tab picks (the first one by default).
    const menuItems = () => [...(textarea.closest(".composer")?.parentElement?.querySelectorAll(".slash-menu .slash-item") ?? [])];
    textarea.addEventListener("input", resize);
    textarea.addEventListener("input", () => menuItems().forEach((b) => b.classList.remove("active")));
    textarea.addEventListener("keydown", (e) => {
      const items = e.isComposing || e.shiftKey ? [] : menuItems();
      if (items.length && /^(ArrowUp|ArrowDown|Enter|Tab)$/.test(e.key)) {
        e.preventDefault();
        let at = Math.max(0, items.findIndex((b) => b.classList.contains("active")));
        if (e.key === "Enter" || e.key === "Tab") { items[at].click(); return; }
        at = (at + (e.key === "ArrowDown" ? 1 : items.length - 1)) % items.length;
        items.forEach((b, i) => b.classList.toggle("active", i === at));
        items[at].scrollIntoView({ block: "nearest" });
        return;
      }
      // Enter sends, Shift+Enter = newline. On touch devices Enter inserts a newline.
      const touch = window.matchMedia("(pointer: coarse)").matches;
      if (e.key === "Enter" && !e.shiftKey && !e.isComposing && !touch) {
        e.preventDefault();
        dotnet.invokeMethodAsync("SubmitFromJs", textarea.value);
      }
      // The suggested next message, shown in the empty box: Tab takes it.
      else if (e.key === "Tab" && !e.shiftKey && textarea.value === "" && textarea.dataset.suggestion) {
        e.preventDefault();
        textarea.value = textarea.dataset.suggestion;
        textarea.dispatchEvent(new Event("input", { bubbles: true }));
        textarea.setSelectionRange(textarea.value.length, textarea.value.length);
      }
      // A saved prompt's {{blanks}}: Tab selects the next one to type over.
      else if (e.key === "Tab" && !e.shiftKey && textarea.value.includes("{{")) {
        if (window.hearth.selectBlank(textarea, textarea.selectionEnd) || window.hearth.selectBlank(textarea, 0)) e.preventDefault();
      }
      // Esc stops the reply.
      else if (e.key === "Escape") {
        const stop = textarea.closest(".composer")?.querySelector(".send.stop");
        if (stop) { e.preventDefault(); stop.click(); }
      }
    });
    // Paste images straight into the message (screenshots, copied pictures), shrunk like attached ones.
    textarea.addEventListener("paste", async (e) => {
      const files = [...(e.clipboardData?.items || [])]
        .filter((i) => i.kind === "file" && i.type.startsWith("image/")).map((i) => i.getAsFile()).filter(Boolean);
      if (!files.length) return;
      e.preventDefault();
      for (const f of files) {
        try { await dotnet.invokeMethodAsync("PasteImage", (f.name || "pasted").replace(/\.\w+$/, "") + ".jpg", await hearth.shrinkImage(f, 1536)); }
        catch (err) { console.warn("Couldn't paste image", err); }
      }
    });
    resize();
    if (!window.matchMedia("(pointer: coarse)").matches) textarea.focus();
  },
  async shrinkImage(file, max) {
    const bmp = await createImageBitmap(file);
    const scale = Math.min(1, max / Math.max(bmp.width, bmp.height));
    const canvas = document.createElement("canvas");
    canvas.width = Math.round(bmp.width * scale);
    canvas.height = Math.round(bmp.height * scale);
    const ctx = canvas.getContext("2d");
    ctx.fillStyle = "#fff"; // transparent screenshots get a white background in JPEG
    ctx.fillRect(0, 0, canvas.width, canvas.height);
    ctx.drawImage(bmp, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL("image/jpeg", 0.85).split(",")[1];
  },
  // Puts a saved prompt's text in the message box and selects its first {{blank}}.
  setComposerText(textarea, text) {
    textarea.value = text;
    textarea.dispatchEvent(new Event("input", { bubbles: true }));
    textarea.focus();
    if (!this.selectBlank(textarea, 0)) textarea.setSelectionRange(text.length, text.length);
  },
  selectBlank(textarea, from) {
    const re = /\{\{[^{}\n]*\}\}/g;
    re.lastIndex = from;
    const hit = re.exec(textarea.value);
    if (!hit) return false;
    textarea.setSelectionRange(hit.index, hit.index + hit[0].length);
    return true;
  },
  resetComposer(textarea) {
    textarea.value = "";
    textarea.style.height = "auto";
  },
  focus(el) { el?.focus(); },
  // Brings a panel that just opened into view, and puts the cursor in its first text box (or its first button).
  reveal(el) {
    if (!el) return;
    const reduce = matchMedia("(prefers-reduced-motion: reduce)").matches;
    el.scrollIntoView({ block: "nearest", behavior: reduce ? "auto" : "smooth" });
    el.querySelector("textarea, input, button")?.focus({ preventScroll: true });
  },
  // Puts text where the cursor was in the text box inside `container` (a textarea keeps its selection after losing
  // focus), and returns the new value; null when there's no text box. The caller stores the value and re-renders.
  insertAtCursor(container, text) {
    const box = container?.querySelector("textarea, input[type=text]");
    if (!box) return null;
    const at = box.selectionStart ?? box.value.length, end = box.selectionEnd ?? at;
    const before = box.value.slice(0, at), after = box.value.slice(end);
    const pad = before.length > 0 && !/\s$/.test(before) ? " " : "";
    const value = before + pad + text + after;
    const caret = (before + pad + text).length;
    // Set it here too: when Blazor then writes the same value, the browser leaves the cursor where it is.
    box.value = value;
    box.focus();
    box.setSelectionRange(caret, caret);
    return value;
  },

  afterRender(scroller, force) {
    if (!scroller) return;
    // Stick to the bottom while streaming unless the user scrolled up.
    const nearBottom = scroller.scrollHeight - scroller.scrollTop - scroller.clientHeight < 120;
    if (force || nearBottom) scroller.scrollTop = scroller.scrollHeight;
    this.enhance(scroller);
  },

  enhance(root) {
    root.querySelectorAll(".md pre:not([data-enh])").forEach((pre) => {
      pre.dataset.enh = "1";
      let code = pre.querySelector("code");
      if (!code && pre.classList.contains("mermaid")) {
        // Markdig writes ```mermaid blocks as <pre class="mermaid">text</pre>; give them a code element like the others.
        code = document.createElement("code");
        code.className = "language-mermaid";
        code.append(...pre.childNodes);
        pre.append(code);
      }
      const lang = (code?.className.match(/language-(\S+)/) || [])[1] || "";
      const bar = document.createElement("div");
      bar.className = "code-bar";
      bar.innerHTML = `<span>${lang.replace(/[^\w#+.-]/g, "")}</span><button type="button">Copy</button>`;
      bar.querySelector("button").addEventListener("click", (e) => {
        this.copy(code ? code.innerText : pre.innerText);
        e.target.textContent = "Copied";
        setTimeout(() => (e.target.textContent = "Copy"), 1200);
      });
      pre.prepend(bar);
      // Rich previews: HTML/SVG render in a sandboxed frame (no access to Hearth), CSV as a table.
      const kind = /^(html|svg|xml)$/i.test(lang) ? "page" : /^csv$/i.test(lang) ? "table" : null;
      if (kind && code) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.textContent = kind === "page" ? "Preview" : "Table";
        bar.insertBefore(btn, bar.lastElementChild);
        let view = null;
        btn.addEventListener("click", () => {
          if (view) { view.remove(); view = null; btn.textContent = kind === "page" ? "Preview" : "Table"; return; }
          btn.textContent = "Hide";
          if (kind === "page") {
            view = document.createElement("iframe");
            view.className = "code-preview";
            view.setAttribute("sandbox", "allow-scripts");
            view.srcdoc = code.innerText;
          } else {
            view = document.createElement("div");
            view.className = "code-preview table";
            view.innerHTML = this.csvTable(code.innerText);
          }
          pre.after(view);
        });
      }
    });
    root.querySelectorAll(".md a:not([data-enh])").forEach((a) => {
      a.dataset.enh = "1";
      const href = a.getAttribute("href") || "";
      if (!/^https?:\/\//i.test(href)) {
        a.removeAttribute("href"); // block javascript:, file:, etc. from model output
      } else {
        a.target = "_blank";
        a.rel = "noopener noreferrer";
      }
    });
    this.math(root);
    this.diagrams(root);
  },

  // Math: Markdig marks it as <span class="math">\(…\)</span> and <div class="math">\[…\]</div>; KaTeX draws it.
  math(root) {
    const found = [...root.querySelectorAll(".md .math:not([data-enh])")];
    if (!found.length) return;
    found.forEach((el) => (el.dataset.enh = "1"));
    hearthLibs.katex().then((katex) => {
      for (const el of found) {
        if (!el.isConnected) continue;
        const raw = el.textContent.trim();
        const display = el.tagName === "DIV" || raw.startsWith("\\[");
        const tex = raw.replace(/^\\[([]/, "").replace(/\\[)\]]$/, "").trim();
        try { katex.render(tex, el, { displayMode: display, throwOnError: false, output: "htmlAndMathml" }); }
        catch { /* leave the source showing */ }
      }
    }).catch(() => { /* not loaded: the source stays readable */ });
  },

  // Diagrams: ```mermaid blocks are drawn once the reply has finished (a half-written diagram can't be drawn).
  // The code bar gets a Code / Diagram switch.
  diagrams(root) {
    const blocks = [...root.querySelectorAll(".md pre:not([data-diagram]) > code.language-mermaid")]
      .filter((code) => !code.closest(".md")?.querySelector(".cursor"));
    if (!blocks.length) return;
    // Each drawing has a token; one started later (a theme change) replaces it, so only the latest is shown.
    const token = Math.random().toString(36).slice(2);
    blocks.forEach((code) => (code.parentElement.dataset.diagram = token));
    hearthLibs.mermaid().then(async (mermaid) => {
      for (const code of blocks) {
        const pre = code.parentElement;
        if (!pre.isConnected || pre.dataset.diagram !== token) continue;
        const id = "hearth-diagram-" + Math.random().toString(36).slice(2);
        try {
          const { svg } = await mermaid.render(id, code.textContent);
          if (pre.dataset.diagram !== token) continue;
          pre.querySelector(".diagram-view")?.remove();
          pre.querySelector(".diagram-toggle")?.remove();
          const view = document.createElement("div");
          view.className = "diagram-view";
          view.innerHTML = svg;
          pre.appendChild(view);
          pre.classList.add("diagram-shown");
          const bar = pre.querySelector(".code-bar");
          if (bar) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "diagram-toggle";
            btn.textContent = "Code";
            btn.addEventListener("click", () => {
              const showing = pre.classList.toggle("diagram-shown");
              btn.textContent = showing ? "Code" : "Diagram";
            });
            bar.insertBefore(btn, bar.lastElementChild);
          }
        } catch {
          document.getElementById("d" + id)?.remove(); // Mermaid's leftover from a diagram it couldn't draw
          pre.title = "Couldn't draw this diagram. Showing its code.";
        }
      }
    }).catch(() => { /* not loaded: the code stays readable */ });
  },

  // After a theme change: draw the diagrams again in the new colors.
  redrawDiagrams() {
    const drawn = document.querySelectorAll(".md pre[data-diagram]");
    if (!drawn.length) return;
    drawn.forEach((pre) => {
      pre.querySelector(".diagram-view")?.remove();
      pre.querySelector(".diagram-toggle")?.remove();
      pre.classList.remove("diagram-shown");
      delete pre.dataset.diagram;
    });
    this.diagrams(document);
  },

  csvTable(text) {
    const esc = (v) => v.replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
    const rows = [];
    for (const line of text.trim().split(/\r?\n/).slice(0, 500)) {
      const cells = []; let cur = "", q = false;
      for (let i = 0; i < line.length; i++) {
        const ch = line[i];
        if (q) { if (ch === '"' && line[i + 1] === '"') { cur += '"'; i++; } else if (ch === '"') q = false; else cur += ch; }
        else if (ch === '"') q = true; else if (ch === ",") { cells.push(cur); cur = ""; } else cur += ch;
      }
      cells.push(cur); rows.push(cells);
    }
    if (rows.length === 0) return "";
    const [head, ...body] = rows;
    return `<table><thead><tr>${head.map((h) => `<th>${esc(h)}</th>`).join("")}</tr></thead><tbody>${body.map((r) => `<tr>${r.map((c) => `<td>${esc(c)}</td>`).join("")}</tr>`).join("")}</tbody></table>`;
  },

  async copy(text) {
    try { await navigator.clipboard.writeText(text); }
    catch {
      const t = document.createElement("textarea");
      t.value = text; document.body.appendChild(t); t.select();
      document.execCommand("copy"); t.remove();
    }
  },
};

// ---------- voice ----------
window.hearth.voice = {
  _recorder: null, _chunks: [], _recognition: null, _final: "", _audio: null,

  support() {
    return {
      recorder: !!(navigator.mediaDevices?.getUserMedia && window.MediaRecorder),
      recognition: !!(window.SpeechRecognition || window.webkitSpeechRecognition),
      // Browsers only allow the microphone on https:// or localhost.
      secure: window.isSecureContext === true,
    };
  },

  async startRecording() {
    const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
    const types = ["audio/webm;codecs=opus", "audio/webm", "audio/mp4", "audio/ogg"];
    const mimeType = types.find((t) => MediaRecorder.isTypeSupported?.(t));
    this._chunks = [];
    this._recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
    this._recorder.ondataavailable = (e) => e.data.size && this._chunks.push(e.data);
    this._recorder.start();
  },

  stopRecording() {
    return new Promise((resolve) => {
      const rec = this._recorder;
      if (!rec) return resolve(null);
      rec.onstop = async () => {
        rec.stream.getTracks().forEach((t) => t.stop());
        const blob = new Blob(this._chunks, { type: rec.mimeType || "audio/webm" });
        const buf = new Uint8Array(await blob.arrayBuffer());
        let bin = "";
        for (let i = 0; i < buf.length; i += 0x8000) bin += String.fromCharCode(...buf.subarray(i, i + 0x8000));
        this._recorder = null;
        resolve({ base64: btoa(bin), mime: blob.type });
      };
      rec.stop();
    });
  },

  startRecognition(dotnet, lang) {
    const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
    const r = new SR();
    r.lang = lang || navigator.language;
    r.continuous = true;
    r.interimResults = true;
    this._final = "";
    r.onerror = (e) => {
      if (e.error !== "no-speech" && e.error !== "aborted") dotnet.invokeMethodAsync("OnRecognitionError", e.error);
    };
    r.onresult = (e) => {
      let interim = "";
      for (let i = e.resultIndex; i < e.results.length; i++) {
        if (e.results[i].isFinal) this._final += e.results[i][0].transcript;
        else interim += e.results[i][0].transcript;
      }
      dotnet.invokeMethodAsync("OnPartial", (this._final + interim).trim());
    };
    this._recognition = r;
    r.start();
  },

  stopRecognition() {
    return new Promise((resolve) => {
      const r = this._recognition;
      if (!r) return resolve(this._final.trim());
      r.onend = () => resolve(this._final.trim());
      r.stop();
      this._recognition = null;
      setTimeout(() => resolve(this._final.trim()), 1500);
    });
  },

  // The voices this browser or computer can speak with. Some browsers load them a moment after the page.
  async voices() {
    if (!window.speechSynthesis) return [];
    let list = speechSynthesis.getVoices();
    if (!list.length) {
      await new Promise((resolve) => {
        const done = () => { speechSynthesis.removeEventListener("voiceschanged", done); resolve(); };
        speechSynthesis.addEventListener("voiceschanged", done);
        setTimeout(done, 2000);
      });
      list = speechSynthesis.getVoices();
    }
    return list.map((v) => ({ name: v.name, lang: v.lang, local: v.localService, isDefault: v.default }));
  },

  // Sets the chosen system voice on an utterance; without one (or when it isn't on this device), the language's default.
  useVoice(u, lang, name) {
    const v = name ? speechSynthesis.getVoices().find((x) => x.name === name) : null;
    if (v) { u.voice = v; u.lang = v.lang; } else u.lang = lang || navigator.language;
  },

  speak(text, lang, voice) {
    speechSynthesis.cancel();
    const u = new SpeechSynthesisUtterance(text);
    this.useVoice(u, lang, voice);
    speechSynthesis.speak(u);
  },

  playAudio(base64, mime) {
    this.stopSpeaking();
    this._audio = new Audio(`data:${mime};base64,${base64}`);
    this._audio.play();
  },

  stopSpeaking() {
    try { speechSynthesis.cancel(); } catch {}
    if (this._audio) { this._audio.pause(); this._audio = null; }
  },
};

// ---------- live conversation (hands-free) ----------
// listen() waits for one spoken turn and resolves with { text } (browser recognition) or { base64, mime }
// (recorded clip for a speech-to-text server); null when canceled or nothing was said for a while.
window.hearth.live = {
  _stream: null, _ctx: null, _cancel: null, _audio: null,

  _toBase64(buf) {
    let bin = "";
    for (let i = 0; i < buf.length; i += 0x8000) bin += String.fromCharCode(...buf.subarray(i, i + 0x8000));
    return btoa(bin);
  },

  async listen(useRecorder, lang, dotnet) {
    this.cancel();
    return useRecorder ? this._listenRecorder(dotnet) : this._listenRecognition(lang, dotnet);
  },

  _listenRecognition(lang, dotnet) {
    return new Promise((resolve) => {
      const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
      if (!SR) return resolve(null);
      const r = new SR();
      r.lang = lang || navigator.language;
      r.continuous = false;
      r.interimResults = true;
      let text = "", done = false;
      const finish = (v) => { if (!done) { done = true; clearTimeout(idle); this._cancel = null; resolve(v); } };
      const idle = setTimeout(() => { try { r.abort(); } catch {} finish(null); }, 45000);
      r.onresult = (e) => {
        let interim = "";
        text = "";
        for (let i = 0; i < e.results.length; i++) {
          if (e.results[i].isFinal) text += e.results[i][0].transcript;
          else interim += e.results[i][0].transcript;
        }
        dotnet?.invokeMethodAsync("OnHeard", (text + interim).trim());
      };
      r.onerror = (e) => { if (e.error !== "no-speech" && e.error !== "aborted") finish({ error: e.error }); };
      r.onend = () => finish(text.trim() ? { text: text.trim() } : null);
      this._cancel = () => { try { r.abort(); } catch {} finish(null); };
      r.start();
    });
  },

  async _listenRecorder(dotnet) {
    if (!this._stream || !this._stream.active)
      this._stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } });
    this._ctx ??= new (window.AudioContext || window.webkitAudioContext)();
    if (this._ctx.state === "suspended") await this._ctx.resume();
    const source = this._ctx.createMediaStreamSource(this._stream);
    const analyser = this._ctx.createAnalyser();
    analyser.fftSize = 1024;
    source.connect(analyser);
    const samples = new Float32Array(analyser.fftSize);
    const types = ["audio/webm;codecs=opus", "audio/webm", "audio/mp4", "audio/ogg"];
    const mimeType = types.find((t) => MediaRecorder.isTypeSupported?.(t));

    return new Promise((resolve) => {
      let rec = null, chunks = [], speaking = false, lastVoice = 0, started = performance.now(), done = false, timer = null;
      let noise = 0.01, lastLevel = 0;
      const cleanup = () => { clearInterval(timer); try { source.disconnect(); } catch {} this._cancel = null; };
      const finish = (v) => { if (!done) { done = true; cleanup(); resolve(v); } };
      const stopAndSend = () => {
        if (!rec) return finish(null);
        rec.onstop = async () => {
          const blob = new Blob(chunks, { type: rec.mimeType || "audio/webm" });
          finish({ base64: this._toBase64(new Uint8Array(await blob.arrayBuffer())), mime: blob.type });
        };
        rec.stop();
      };
      timer = setInterval(() => {
        analyser.getFloatTimeDomainData(samples);
        let sum = 0;
        for (const v of samples) sum += v * v;
        const rms = Math.sqrt(sum / samples.length);
        const now = performance.now();
        if (!speaking) noise = noise * 0.95 + rms * 0.05; // track background level
        const loud = rms > Math.max(0.02, noise * 3);
        if (now - lastLevel > 150) { lastLevel = now; dotnet?.invokeMethodAsync("OnLevel", Math.min(1, rms * 8)); }
        if (loud) {
          lastVoice = now;
          if (!speaking) {
            speaking = true;
            chunks = [];
            rec = new MediaRecorder(this._stream, mimeType ? { mimeType } : undefined);
            rec.ondataavailable = (e) => e.data.size && chunks.push(e.data);
            rec.start();
          }
        }
        if (speaking && (now - lastVoice > 1200 || now - started > 60000)) { stopAndSend(); return; }
        if (!speaking && now - started > 45000) finish(null);
      }, 50);
      this._cancel = () => { if (rec && rec.state !== "inactive") { rec.onstop = null; rec.stop(); } finish(null); };
    });
  },

  // Barge-in: while a reply plays, talking over it stops it (so you can interrupt by just speaking). The first half
  // second sets the bar (the reply leaking into the mic); a voice clearly louder than that for ~0.35 s counts.
  async _watchForVoice(onVoice) {
    try {
      if (!this._stream || !this._stream.active)
        this._stream = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } });
      this._ctx ??= new (window.AudioContext || window.webkitAudioContext)();
      if (this._ctx.state === "suspended") await this._ctx.resume();
      const source = this._ctx.createMediaStreamSource(this._stream);
      const analyser = this._ctx.createAnalyser();
      analyser.fftSize = 1024;
      source.connect(analyser);
      const samples = new Float32Array(analyser.fftSize);
      const started = performance.now();
      let bar = 0, loudSince = 0;
      const timer = setInterval(() => {
        analyser.getFloatTimeDomainData(samples);
        let sum = 0;
        for (const v of samples) sum += v * v;
        const rms = Math.sqrt(sum / samples.length);
        const now = performance.now();
        if (now - started < 500) { bar = Math.max(bar, rms); return; }
        if (rms > Math.max(0.05, bar * 3)) {
          loudSince ||= now;
          if (now - loudSince > 350) { stop(); onVoice(); }
        } else loudSince = 0;
      }, 50);
      const stop = () => { clearInterval(timer); try { source.disconnect(); } catch {} };
      return stop;
    } catch { return () => {}; }
  },

  // Resolves when playback finishes: true, or false when it was interrupted (by a tap or by talking over it).
  async speak(text, lang, voice) {
    let unwatch = () => {};
    const finished = await new Promise((resolve) => {
      let cancelled = false;
      speechSynthesis.cancel();
      const u = new SpeechSynthesisUtterance(text);
      window.hearth.voice.useVoice(u, lang, voice);
      u.onend = u.onerror = () => resolve(!cancelled);
      this._cancel = () => { cancelled = true; speechSynthesis.cancel(); resolve(false); };
      speechSynthesis.speak(u);
      this._watchForVoice(() => this.cancel()).then((stop) => (unwatch = stop));
    });
    unwatch();
    return finished;
  },

  async play(base64, mime) {
    let unwatch = () => {};
    const finished = await new Promise((resolve) => {
      let cancelled = false;
      const a = new Audio(`data:${mime};base64,${base64}`);
      this._audio = a;
      a.onended = a.onerror = () => { this._audio = null; resolve(!cancelled); };
      this._cancel = () => { cancelled = true; a.pause(); this._audio = null; resolve(false); };
      a.play().catch(() => resolve(true));
      this._watchForVoice(() => this.cancel()).then((stop) => (unwatch = stop));
    });
    unwatch();
    return finished;
  },

  cancel() {
    const c = this._cancel;
    this._cancel = null;
    if (c) c();
  },

  end() {
    this.cancel();
    try { speechSynthesis.cancel(); } catch {}
    this._stream?.getTracks().forEach((t) => t.stop());
    this._stream = null;
  },
};

window.hearth.downloadImage = (dataUrl, name) => {
  const a = document.createElement("a");
  a.href = dataUrl; a.download = name || "image.png";
  document.body.appendChild(a); a.click(); a.remove();
};
