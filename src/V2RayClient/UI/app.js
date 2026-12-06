(() => {
  "use strict";

  const hasNativeHost = !!(window.chrome && window.chrome.webview);
  let rpcSeq = 0;
  const pendingRpc = new Map();

  // Application UI State
  let currentTab = "home"; // home | configs | settings
  let currentSubPage = null; // null | appearance | tunnel | dns | route | subscription | speedtest | advanced | diagnostics | about
  let revealIpTemp = false;
  let pingingAll = false;
  let refreshingGroupId = null;

  let appState = {
    settings: {
      language: "English",
      deviceId: "195067E9-6A6C-56C9-AFCC-805F84309A99",
      selectedNodeId: null,
      stopOnSleep: false,
      smartConnect: false,
      maskIpAddresses: true,
      minimizeToTray: true,
      startWithWindows: false,
      alwaysOnTop: false,
      sortBy: "ping",
      tunnelMode: "system_proxy",
      mixedPort: 2080,
      clashApiPort: 19090,
      allowLan: false,
      tunStack: "system",
      tunMtu: 9000,
      strictRoute: true,
      dnsMode: "dou",
      remoteDns: "1.1.1.1",
      directDns: "8.8.8.8",
      routingPreset: "bypass_lan",
      customDirectDomains: "",
      customProxyDomains: "",
      customBlockedDomains: "",
      autoUpdateSubOnStart: false,
      autoUpdateIntervalHours: 12,
      sendHwidHeader: true,
      subUserAgent: "V2RayClient/1.0 (Windows; sing-box)",
      pingMode: "auto",
      pingTestUrl: "https://cp.cloudflare.com/generate_204",
      pingTimeoutMs: 4000,
      autoFailover: true,
      healthCheckIntervalSec: 20,
      enableMux: false,
      enableTlsFragment: false,
      defaultAllowInsecure: false,
      sniffing: true,
      logLevel: "info"
    },
    groups: [{ id: "local", name: "Local", url: "", collapsed: false }],
    nodes: []
  };

  let runtime = {
    connected: false,
    connecting: false,
    activeNodeId: null,
    activeNodeName: "",
    activeAddress: "",
    countryFlag: "",
    memoryMb: 22.5,
    uploadBytes: 0,
    downloadBytes: 0,
    uploadSpeedBps: 0,
    downloadSpeedBps: 0,
    activePingMs: null,
    healthState: "idle",
    consecutiveFailures: 0,
    healthMessage: "",
    coreVersion: "1.14.7",
    coreReady: true,
    isAdmin: false,
    lastError: ""
  };

  // --- SVG Icons ---
  const Icons = {
    monitor: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="12" rx="2"/><line x1="8" y1="20" x2="16" y2="20"/><line x1="12" y1="16" x2="12" y2="20"/><path d="M7 9h2m-2 3h4"/></svg>`,
    upCircle: `<svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2Zm3.7 9.7a1 1 0 0 1-1.4 0L13 10.4V16a1 1 0 0 1-2 0v-5.6l-1.3 1.3a1 1 0 0 1-1.4-1.4l3-3a1 1 0 0 1 1.4 0l3 3a1 1 0 0 1 0 1.4Z"/></svg>`,
    downCircle: `<svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2Zm3.7 11.7-3 3a1 1 0 0 1-1.4 0l-3-3a1 1 0 0 1 1.4-1.4l1.3 1.3V8a1 1 0 0 1 2 0v5.6l1.3-1.3a1 1 0 0 1 1.4 1.4Z"/></svg>`,
    globe: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="12" cy="12" r="9.5"/><ellipse cx="12" cy="12" rx="4.2" ry="9.5"/><line x1="2.8" y1="9" x2="21.2" y2="9"/><line x1="2.8" y1="15" x2="21.2" y2="15"/></svg>`,
    battery: `<svg width="22" height="16" viewBox="0 0 26 16" fill="none"><rect x="1" y="2" width="21" height="12" rx="3" stroke="#0A84FF" stroke-width="1.8"/><rect x="2.8" y="3.8" width="14" height="8.4" rx="1.6" fill="#0A84FF"/><path d="M23.5 5.5v5" stroke="#7C7C84" stroke-width="2" stroke-linecap="round"/></svg>`,
    smart: `<svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2Zm4.2 12.5H8.5a2.8 2.8 0 0 1-.3-5.58A4.2 4.2 0 0 1 16 7.8a3.4 3.4 0 0 1 .2 6.7Z"/></svg>`,
    routeGreen: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#30D158" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><path d="M12 20v-7"/><path d="M12 13 6 7"/><path d="M12 13l6-6"/><polyline points="6 11 6 7 10 7"/><polyline points="14 7 18 7 18 11"/></svg>`,
    routeWhite: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 20v-7"/><path d="M12 13 6 7"/><path d="M12 13l6-6"/><polyline points="6 11 6 7 10 7"/><polyline points="14 7 18 7 18 11"/></svg>`,
    dnsShield: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M20.5 11A8.5 8.5 0 1 0 11 20.5"/><ellipse cx="12" cy="12" rx="3.8" ry="8.5"/><line x1="4" y1="9.5" x2="19.5" y2="9.5"/><path d="M17.5 14.2 21 15.6v3c0 2.1-1.5 3.4-3.5 4.2-2-.8-3.5-2.1-3.5-4.2v-3l3.5-1.4Z" fill="#252528"/></svg>`,
    qr: `<svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><path d="M4 8V5a1 1 0 0 1 1-1h3M16 4h3a1 1 0 0 1 1 1v3M20 16v3a1 1 0 0 1-1 1h-3M8 20H5a1 1 0 0 1-1-1v-3"/><rect x="7.5" y="7.5" width="3.5" height="3.5"/><rect x="13" y="7.5" width="3.5" height="3.5"/><rect x="7.5" y="13" width="3.5" height="3.5"/><path d="M13 13h3.5v3.5H13z"/></svg>`,
    plus: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>`,
    list: `<svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><line x1="4" y1="7" x2="6" y2="7"/><line x1="9.5" y1="7" x2="20" y2="7"/><line x1="4" y1="12" x2="6" y2="12"/><line x1="9.5" y1="12" x2="20" y2="12"/><line x1="4" y1="17" x2="6" y2="17"/><line x1="9.5" y1="17" x2="20" y2="17"/></svg>`,
    gearSmall: `<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="12" cy="12" r="3.2"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09a1.65 1.65 0 0 0-1-1.51 1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09a1.65 1.65 0 0 0 1.51-1 1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33h.08a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82v.08a1.65 1.65 0 0 0 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1Z"/></svg>`,
    gauge: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round"><path d="M5.6 17.6a8.5 8.5 0 1 1 12.8 0"/><path d="m12 13 3.5-3.5"/></svg>`,
    dotsCircle: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="12" cy="12" r="9"/><circle cx="8.5" cy="12" r="1" fill="currentColor"/><circle cx="12" cy="12" r="1" fill="currentColor"/><circle cx="15.5" cy="12" r="1" fill="currentColor"/></svg>`,
    refresh: `<svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12a9 9 0 0 0-15.4-6.36L3 8"/><polyline points="3 3 3 8 8 8"/><path d="M3 12a9 9 0 0 0 15.4 6.36L21 16"/><polyline points="16 16 21 16 21 21"/></svg>`,
    chevronDown: `<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="6 9 12 15 18 9"/></svg>`,
    chevronRight: `<svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><polyline points="9 6 15 12 9 18"/></svg>`,
    pencil: `<svg width="15" height="15" viewBox="0 0 24 24" fill="currentColor"><path d="M3 17.25V21h3.75L17.8 9.94l-3.75-3.75L3 17.25ZM20.71 7.04a1 1 0 0 0 0-1.41l-2.34-2.34a1 1 0 0 0-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83Z"/></svg>`,
    share: `<svg width="16" height="16" viewBox="0 0 24 24" fill="currentColor"><path d="m14 5 7 7-7 7v-4.2c-5 0-8.5 1.6-11 5.2 1-5 4-10 11-11V5Z"/></svg>`,
    copyBlue: `<svg width="19" height="19" viewBox="0 0 24 24" fill="none" stroke="#0A84FF" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="9" y="9" width="11" height="11" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg>`,
    contrast: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><circle cx="12" cy="12" r="9"/><path d="M12 3a9 9 0 0 1 0 18Z" fill="currentColor"/></svg>`,
    link: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71"/><path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71"/></svg>`,
    speed: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.9"><circle cx="12" cy="12" r="9"/><path d="m12 12 3.5-3.5"/><circle cx="12" cy="12" r="1.2" fill="currentColor"/></svg>`,
    advGear: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8"><circle cx="11" cy="11" r="6.5"/><path d="M11 4.5v13M4.5 11h13"/><circle cx="17.5" cy="17.5" r="3.8" fill="#252528"/><polyline points="16 17.5 17.1 18.6 19.2 16.5"/></svg>`,
    pulse: `<svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><polyline points="2 12 6 12 9 4 13 20 16 10 18 12 22 12"/></svg>`,
    infoCircle: `<svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor"><path d="M12 2a10 10 0 1 0 10 10A10 10 0 0 0 12 2Zm1 15h-2v-6h2Zm0-8h-2V7h2Z"/></svg>`
  };

  // --- RPC Bridge ---
  function callHost(action, payload = {}) {
    if (!hasNativeHost) {
      return mockHostCall(action, payload);
    }
    return new Promise((resolve, reject) => {
      const id = `req_${++rpcSeq}_${Date.now()}`;
      pendingRpc.set(id, { resolve, reject });
      window.chrome.webview.postMessage({ id, action, payload });
    });
  }

  if (hasNativeHost) {
    window.chrome.webview.addEventListener("message", (ev) => {
      const msg = typeof ev.data === "string" ? JSON.parse(ev.data) : ev.data;
      if (!msg) return;

      if (msg.type === "response" && msg.id) {
        const entry = pendingRpc.get(msg.id);
        if (entry) {
          pendingRpc.delete(msg.id);
          if (msg.ok) entry.resolve(msg.data);
          else entry.reject(new Error(msg.error || "Operation failed"));
        }
        return;
      }

      if (msg.type === "event") {
        if (msg.event === "runtimeUpdated" && msg.data) {
          const prevConnected = runtime.connected;
          const prevConnecting = runtime.connecting;
          const prevHealth = runtime.healthState;
          runtime = { ...runtime, ...msg.data };
          updateDockUI();
          if (currentTab === "home") {
            updateHomeLiveMetricsOnly();
            if (prevConnected !== runtime.connected || prevConnecting !== runtime.connecting || prevHealth !== runtime.healthState) {
              renderViewport();
            }
          } else if (currentTab === "configs" && prevHealth !== runtime.healthState) {
            renderViewport();
          }
        } else if (msg.event === "notification" && msg.data) {
          const text = msg.data.title ? `${msg.data.title}: ${msg.data.message}` : msg.data.message;
          showToast(text, 4400, msg.data.level === "warning" ? "warn" : "info");
        } else if (msg.event === "nodePingUpdated" && msg.data) {
          const n = appState.nodes.find((x) => x.id === msg.data.nodeId);
          if (n) {
            n.latencyMs = msg.data.latencyMs;
            if (currentTab === "configs") renderViewport();
          }
        } else if (msg.event === "stateChanged" && msg.data) {
          if (msg.data.state) appState = msg.data.state;
          if (msg.data.runtime) runtime = msg.data.runtime;
          renderAll();
        }
      }
    });
  }

  // --- Formatting Helpers ---
  function esc(str) {
    return String(str ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;");
  }

  function formatBytes(bytes) {
    const n = Number(bytes || 0);
    if (n < 1024) return `${n} B`;
    if (n < 1048576) return `${(n / 1024).toFixed(1)} KB`;
    if (n < 1073741824) return `${(n / 1048576).toFixed(1)} MB`;
    return `${(n / 1073741824).toFixed(2)} GB`;
  }

  function formatSpeed(bps) {
    const n = Number(bps || 0);
    if (n <= 0) return "";
    return `${formatBytes(n)}/s`;
  }

  function maskHostForHome(addr) {
    if (!addr) return "Disconnected";
    if (!appState.settings.maskIpAddresses || revealIpTemp) return addr;
    const parts = addr.split(".");
    if (parts.length === 4) {
      return `${parts[0]}.${parts[1][0] || "1"}****${parts[2].slice(-1)}.${parts[3]}`;
    }
    if (addr.length > 8) {
      return `${addr.slice(0, 4)}****${addr.slice(-4)}`;
    }
    return addr;
  }

  function maskHostPortForCard(addr, port) {
    if (!addr) return `:${port}`;
    if (!appState.settings.maskIpAddresses) return `${addr}:${port}`;
    const parts = addr.split(".");
    if (parts.length === 4) {
      return `${parts[0]}.${parts[1][0] || "1"}****:${port}`;
    }
    if (addr.length > 6) {
      return `${addr.slice(0, 4)}.****:${port}`;
    }
    return `${addr}:${port}`;
  }

  function dnsModeDisplayLabel() {
    const m = (appState.settings.dnsMode || "dou").toLowerCase();
    if (m === "doh") return "DNS (DoH)";
    if (m === "dot") return "DNS (DoT)";
    if (m === "fakeip") return "DNS (FakeIP)";
    return "DNS (DoU)";
  }

  function routingDisplayLabel() {
    const r = (appState.settings.routingPreset || "bypass_lan").toLowerCase();
    if (r === "global") return "Global";
    if (r === "block_ads") return "Bypass LAN + Ads";
    return "Bypass LAN";
  }

  let toastTimer = null;
  function showToast(message, durationMs = 2600, tone = "info") {
    const el = document.getElementById("toast");
    el.textContent = message;
    el.classList.toggle("warn", tone === "warn");
    el.classList.remove("hidden");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add("hidden"), durationMs);
  }

  // --- Rendering ---
  function renderAll() {
    updateTabBarUI();
    updateDockUI();
    renderViewport();
  }

  function updateTabBarUI() {
    document.querySelectorAll(".tab-btn").forEach((btn) => {
      btn.classList.toggle("active", btn.dataset.tab === currentTab);
    });
  }

  function updateDockUI() {
    const btn = document.getElementById("btnConnect");
    const lbl = document.getElementById("connectLabel");
    const pingBtn = document.getElementById("btnTapPing");
    const pingText = document.getElementById("pingTriggerText");
    const dotWrap = document.getElementById("statusDotWrap");

    const isUnreachable = !!runtime.connected && runtime.healthState === "unreachable";
    const isDegraded = !!runtime.connected && runtime.healthState === "degraded";

    btn.classList.toggle("connected", !!runtime.connected && !isUnreachable);
    btn.classList.toggle("unreachable", isUnreachable);
    btn.classList.toggle("connecting", !!runtime.connecting);

    if (runtime.connecting) {
      lbl.textContent = "Connecting...";
    } else if (runtime.connected) {
      lbl.textContent = "Tap To Disconnect";
    } else {
      lbl.textContent = "Tap To Connect";
    }

    dotWrap.classList.toggle("connected", !!runtime.connected && !isUnreachable && !isDegraded);
    dotWrap.classList.toggle("degraded", isDegraded);
    dotWrap.classList.toggle("unreachable", isUnreachable);
    pingBtn?.classList.toggle("unreachable", isUnreachable);

    if (isUnreachable) {
      pingText.textContent = "Unreachable";
    } else if (runtime.connected && runtime.activePingMs && runtime.activePingMs > 0) {
      pingText.textContent = `${runtime.activePingMs} ms`;
    } else {
      pingText.textContent = "Tap to ping!";
    }
  }

  function updateHomeLiveMetricsOnly() {
    const memEl = document.getElementById("homeMemText");
    const upEl = document.getElementById("homeUpText");
    const downEl = document.getElementById("homeDownText");
    const upRateEl = document.getElementById("homeUpRate");
    const downRateEl = document.getElementById("homeDownRate");

    if (memEl) memEl.textContent = `Memory: ${(runtime.memoryMb || 22.5).toFixed(1)} MB`;
    const statusEl = document.getElementById("homeStatusText");
    if (statusEl) statusEl.innerHTML = buildStatusHtml();
    if (upEl) upEl.textContent = `Upload: ${formatBytes(runtime.uploadBytes)}`;
    if (downEl) downEl.textContent = `Download: ${formatBytes(runtime.downloadBytes)}`;
    if (upRateEl) upRateEl.textContent = runtime.connected ? formatSpeed(runtime.uploadSpeedBps) : "";
    if (downRateEl) downRateEl.textContent = runtime.connected ? formatSpeed(runtime.downloadSpeedBps) : "";
  }

  function renderViewport() {
    const vp = document.getElementById("viewport");
    if (currentTab === "home") {
      vp.innerHTML = renderHomeHtml();
      bindHomeEvents();
    } else if (currentTab === "configs") {
      vp.innerHTML = renderConfigsHtml();
      bindConfigsEvents();
    } else if (currentTab === "settings") {
      if (currentSubPage) {
        vp.innerHTML = renderSubPageHtml(currentSubPage);
        bindSubPageEvents(currentSubPage);
      } else {
        vp.innerHTML = renderSettingsRootHtml();
        bindSettingsRootEvents();
      }
    }
  }

  // --- TAB 1: HOME (Matches Main Page.png) ---
  function buildUnreachableBannerHtml() {
    if (!runtime.connected || runtime.healthState !== "unreachable") return "";
    const detail = runtime.healthMessage || (runtime.activeNodeName
      ? `"${runtime.activeNodeName}" is not responding through the tunnel`
      : "Active server is not responding");
    return `
      <div class="unreachable-banner">
        <div class="unreachable-banner-text">
          <span class="unreachable-banner-title">Server unreachable</span>
          <span class="unreachable-banner-sub">${esc(detail)}</span>
        </div>
        <button class="btn-retry-now js-retry-tunnel" type="button">Retry Now</button>
      </div>
    `;
  }

  function bindRetryTunnelButtons() {
    document.querySelectorAll(".js-retry-tunnel").forEach((btn) => {
      btn.addEventListener("click", async () => {
        btn.disabled = true;
        btn.textContent = "Checking...";
        try {
          const res = await callHost("retryNow");
          if (res.state) appState = res.state;
          if (res.runtime) runtime = res.runtime;
          renderAll();
          if (res.recovered) {
            showToast(`Connection restored (${res.latencyMs} ms)`);
          }
        } catch (err) {
          showToast(err.message, 3200, "warn");
          btn.disabled = false;
          btn.textContent = "Retry Now";
        }
      });
    });
  }

  function buildStatusHtml() {
    if (runtime.connected) {
      if (runtime.healthState === "unreachable") {
        return `Status: <span class="status-unreachable-text">Server unreachable</span>`;
      }
      if (runtime.healthState === "degraded") {
        return `Status: <span class="status-degraded-text">Checking connection…</span>`;
      }
      const flag = runtime.countryFlag || "\u{1F310}";
      return `Status: ${esc(maskHostForHome(runtime.activeAddress))} <span class="flag-emoji">${esc(flag)}</span>`;
    }
    const sel = appState.nodes.find((n) => n.id === appState.settings.selectedNodeId) || appState.nodes[0];
    return sel ? `Ready: ${esc(sel.remarks)}` : "Status: Disconnected";
  }

  function renderHomeHtml() {
    const modeBadge = appState.settings.tunnelMode === "tun" ? "TUN VPN" : (appState.settings.tunnelMode === "proxy_only" ? "Local Proxy" : "");
    const statusSub = runtime.connected && runtime.healthState === "unreachable" && runtime.activeNodeName
      ? `<span class="row-sub">${esc(runtime.activeNodeName)} (${esc(maskHostForHome(runtime.activeAddress))})</span>`
      : "";

    return `
      <h1 class="page-hero-title">V2Ray Client</h1>
      ${buildUnreachableBannerHtml()}

      <div class="card-group">
        <div class="card-row">
          <span class="row-icon">${Icons.monitor}</span>
          <div class="row-main">
            <span id="homeMemText" class="row-title">Memory: ${(runtime.memoryMb || 22.5).toFixed(1)} MB</span>
          </div>
        </div>

        <div class="card-row">
          <span class="row-icon">${Icons.upCircle}</span>
          <div class="row-main">
            <span id="homeUpText" class="row-title">Upload: ${formatBytes(runtime.uploadBytes)}</span>
          </div>
          <div class="row-right">
            <span id="homeUpRate" class="rate-pill">${runtime.connected ? formatSpeed(runtime.uploadSpeedBps) : ""}</span>
          </div>
        </div>

        <div class="card-row">
          <span class="row-icon">${Icons.downCircle}</span>
          <div class="row-main">
            <span id="homeDownText" class="row-title">Download: ${formatBytes(runtime.downloadBytes)}</span>
          </div>
          <div class="row-right">
            <span id="homeDownRate" class="rate-pill">${runtime.connected ? formatSpeed(runtime.downloadSpeedBps) : ""}</span>
          </div>
        </div>

        <div id="rowStatusIp" class="card-row clickable" title="Click to toggle IP visibility">
          <span class="row-icon">${Icons.globe}</span>
          <div class="row-main">
            <span id="homeStatusText" class="row-title">${buildStatusHtml()}</span>
            ${statusSub}
          </div>
          ${modeBadge ? `<div class="row-right"><span class="rate-pill">${esc(modeBadge)}</span></div>` : ""}
        </div>

        <div class="card-row">
          <span class="row-icon">${Icons.battery}</span>
          <div class="row-main">
            <span class="row-title">Stop on sleep</span>
          </div>
          <div class="row-right">
            <span class="info-badge" title="Automatically disconnect proxy when Windows enters sleep mode">i</span>
            <label class="switch">
              <input id="chkStopOnSleep" type="checkbox" ${appState.settings.stopOnSleep ? "checked" : ""} />
              <span class="switch-slider"></span>
            </label>
          </div>
        </div>

        <div class="card-row">
          <span class="row-icon">${Icons.smart}</span>
          <div class="row-main">
            <span class="row-title">Smart Connect</span>
          </div>
          <div class="row-right">
            <span class="info-badge" title="Automatically test servers and connect to the lowest-latency VLESS config">i</span>
            <label class="switch">
              <input id="chkSmartConnect" type="checkbox" ${appState.settings.smartConnect ? "checked" : ""} />
              <span class="switch-slider"></span>
            </label>
          </div>
        </div>

        <div id="rowQuickRouting" class="card-row clickable">
          <span class="row-icon">${Icons.routeGreen}</span>
          <div class="row-main">
            <span class="row-title blue">Routing</span>
          </div>
          <div class="row-right">
            <span class="rate-pill">${esc(routingDisplayLabel())}</span>
            <span class="chevron">${Icons.chevronRight}</span>
          </div>
        </div>

        <div id="rowQuickDns" class="card-row clickable">
          <span class="row-icon">${Icons.dnsShield}</span>
          <div class="row-main">
            <span class="row-title blue">${esc(dnsModeDisplayLabel())}</span>
          </div>
          <div class="row-right">
            <span class="chevron">${Icons.chevronRight}</span>
          </div>
        </div>
      </div>
    `;
  }

  function bindHomeEvents() {
    bindRetryTunnelButtons();
    document.getElementById("rowStatusIp")?.addEventListener("click", () => {
      if (runtime.connected) {
        revealIpTemp = !revealIpTemp;
        renderViewport();
      } else {
        currentTab = "configs";
        renderAll();
      }
    });

    document.getElementById("chkStopOnSleep")?.addEventListener("change", async (e) => {
      appState.settings.stopOnSleep = e.target.checked;
      await saveSettingsQuiet();
    });

    document.getElementById("chkSmartConnect")?.addEventListener("change", async (e) => {
      appState.settings.smartConnect = e.target.checked;
      await saveSettingsQuiet();
      if (e.target.checked) showToast("Smart Connect enabled: lowest-ping server will be chosen.");
    });

    document.getElementById("rowQuickRouting")?.addEventListener("click", () => {
      currentTab = "settings";
      currentSubPage = "route";
      renderAll();
    });

    document.getElementById("rowQuickDns")?.addEventListener("click", () => {
      currentTab = "settings";
      currentSubPage = "dns";
      renderAll();
    });
  }

  // --- TAB 2: CONFIGS (Matches Configs page.png) ---
  function renderConfigsHtml() {
    const sortLabel = (appState.settings.sortBy || "ping");
    const sortCap = sortLabel.charAt(0).toUpperCase() + sortLabel.slice(1);

    let groupsHtml = "";
    for (const group of appState.groups) {
      const groupNodes = appState.nodes.filter((n) => n.groupId === group.id);
      if (group.id === "local" && groupNodes.length === 0 && appState.nodes.length === 0) {
        continue;
      }

      const isSub = !!group.url;
      const usedBytes = (group.uploadBytes || 0) + (group.downloadBytes || 0);
      const totalBytes = group.totalBytes || 0;
      const pct = totalBytes > 0 ? Math.min(100, Math.round((usedBytes / totalBytes) * 100)) : (usedBytes > 0 ? 100 : 12);
      const usageText = totalBytes > 0
        ? `${(usedBytes / 1073741824).toFixed(2)} GB / ${(totalBytes / 1073741824).toFixed(1)} GB`
        : `${(usedBytes / 1073741824).toFixed(2)} GB / ∞`;

      groupsHtml += `
        <div class="group-block">
          <div class="group-header-card">
            <div class="group-left-controls">
              ${isSub ? `
                <button class="group-icon-btn blue js-refresh-sub ${refreshingGroupId === group.id ? "spin" : ""}" data-group="${esc(group.id)}" title="Update Subscription" type="button">
                  ${Icons.refresh}
                </button>
              ` : ""}
              <button class="group-icon-btn js-toggle-group" data-group="${esc(group.id)}" title="Collapse / Expand" type="button">
                ${group.collapsed ? Icons.chevronRight : Icons.chevronDown}
              </button>
            </div>

            <div class="group-info js-toggle-group" data-group="${esc(group.id)}" style="cursor:pointer;">
              <div class="group-name">${esc(group.name)} (${groupNodes.length})</div>
              ${isSub ? `
                <div class="sub-progress-track">
                  <div class="sub-progress-fill" style="width:${pct}%"></div>
                </div>
                <div class="sub-usage-row">
                  <span>${esc(usageText)}</span>
                  <span>${totalBytes > 0 ? Math.round(pct) + "%" : "∞"}</span>
                </div>
              ` : `
                <div class="group-meta">${groupNodes.length === 0 ? "No servers in Local" : "No information"}</div>
              `}
            </div>

            <div class="group-right-actions">
              <button class="group-icon-btn blue js-ping-group" data-group="${esc(group.id)}" title="Ping servers in group" type="button">
                ${Icons.gauge}
              </button>
              <button class="group-icon-btn js-menu-group" data-group="${esc(group.id)}" title="Group options" type="button">
                ${Icons.dotsCircle}
              </button>
            </div>
          </div>

          ${!group.collapsed ? `
            <div class="nodes-list">
              ${groupNodes.map((n) => renderNodeCardHtml(n)).join("")}
            </div>
          ` : ""}
        </div>
      `;
    }

    if (appState.nodes.length === 0) {
      groupsHtml = `
        <div class="empty-box">
          <h3>No VLESS Configs Yet</h3>
          <p>Copy any <code>vless://</code> link or subscription URL and import from clipboard, scan a QR code on screen, or add a server manually.</p>
          <div class="empty-actions">
            <button id="btnEmptyPaste" class="btn btn-primary" type="button">Import Clipboard</button>
            <button id="btnEmptyManual" class="btn btn-secondary" type="button">+ Manual VLESS</button>
          </div>
        </div>
      `;
    }

    return `
      <div class="configs-topbar">
        <button id="btnQrMenu" class="circle-icon-btn" title="Scan or Import QR Code" type="button">
          ${Icons.qr}
        </button>
        <div class="pill-action-group">
          <button id="btnAddMenu" class="pill-action-btn" title="Add Config or Subscription" type="button">
            ${Icons.plus}
          </button>
          <button id="btnManageGroups" class="pill-action-btn" title="Group Actions" type="button">
            ${Icons.list}
          </button>
        </div>
      </div>

      <h1 class="page-hero-title">Configs</h1>
      ${buildUnreachableBannerHtml()}

      <div class="configs-subbar">
        <button id="btnCycleSort" class="sort-btn" type="button">
          <span class="sort-label">SORT BY:</span>
          <span class="sort-val">${esc(sortCap)}</span>
        </button>
        <div class="ping-all-wrap">
          <button id="btnPingAll" class="text-action-btn" type="button">${pingingAll ? "Pinging..." : "Ping All"}</button>
          <button id="btnSpeedSettings" class="icon-ghost-btn" title="Speed Test Settings" type="button">
            ${Icons.gearSmall}
          </button>
        </div>
      </div>

      ${groupsHtml}
    `;
  }

  function renderNodeCardHtml(node) {
    const isSelected = appState.settings.selectedNodeId === node.id || runtime.activeNodeId === node.id;
    const badgeProto = (node.protocol || "vless").toUpperCase() === "SHADOWSOCKS"
      ? "SS"
      : ((node.protocol || "vless").toUpperCase() === "HYSTERIA2" ? "HY2" : (node.protocol || "vless").toUpperCase());

    let pingHtml = "";
    if (typeof node.latencyMs === "number") {
      if (node.latencyMs < 0) {
        pingHtml = `<span class="ping-badge bad">Timeout</span>`;
      } else if (node.latencyMs > 350) {
        pingHtml = `<span class="ping-badge warn">${node.latencyMs}ms</span>`;
      } else {
        pingHtml = `<span class="ping-badge">${node.latencyMs}ms</span>`;
      }
    }

    return `
      <div class="node-card ${isSelected ? "selected" : ""} js-select-node" data-id="${esc(node.id)}">
        <div class="node-proto-strip">
          <span>${esc(badgeProto)}</span>
        </div>
        <div class="node-body">
          <div class="node-content">
            <div class="node-title">${esc(node.remarks || node.address)}</div>
            <div class="node-bottom-row">
              <span class="node-host">${esc(maskHostPortForCard(node.address, node.port))}</span>
              ${pingHtml}
            </div>
          </div>
          <div class="node-actions-well">
            <button class="node-round-btn js-edit-node" data-id="${esc(node.id)}" title="Edit Config" type="button">
              ${Icons.pencil}
            </button>
            <button class="node-round-btn js-share-node" data-id="${esc(node.id)}" title="Share QR / Link" type="button">
              ${Icons.share}
            </button>
          </div>
        </div>
      </div>
    `;
  }

  function bindConfigsEvents() {
    bindRetryTunnelButtons();
    document.getElementById("btnQrMenu")?.addEventListener("click", openQrSheet);
    document.getElementById("btnAddMenu")?.addEventListener("click", openAddMenuSheet);
    document.getElementById("btnManageGroups")?.addEventListener("click", openGroupBulkSheet);

    document.getElementById("btnEmptyPaste")?.addEventListener("click", handleImportClipboard);
    document.getElementById("btnEmptyManual")?.addEventListener("click", () => openNodeEditorModal(null));

    document.getElementById("btnCycleSort")?.addEventListener("click", async () => {
      const order = ["ping", "name", "manual"];
      const idx = order.indexOf((appState.settings.sortBy || "ping").toLowerCase());
      appState.settings.sortBy = order[(idx + 1) % order.length];
      await saveSettingsQuiet();
      renderViewport();
    });

    document.getElementById("btnPingAll")?.addEventListener("click", () => runPingGroup(null));

    document.getElementById("btnSpeedSettings")?.addEventListener("click", () => {
      currentTab = "settings";
      currentSubPage = "speedtest";
      renderAll();
    });

    document.querySelectorAll(".js-toggle-group").forEach((el) => {
      el.addEventListener("click", async () => {
        const gid = el.dataset.group;
        const res = await callHost("toggleGroupCollapse", { groupId: gid });
        if (res.state) appState = res.state;
        renderViewport();
      });
    });

    document.querySelectorAll(".js-refresh-sub").forEach((el) => {
      el.addEventListener("click", async (e) => {
        e.stopPropagation();
        const gid = el.dataset.group;
        refreshingGroupId = gid;
        renderViewport();
        try {
          const res = await callHost("refreshSubscription", { groupId: gid });
          if (res.state) appState = res.state;
          showToast(`Subscription updated (${res.count} servers).`);
        } catch (err) {
          showToast(err.message);
        } finally {
          refreshingGroupId = null;
          renderViewport();
        }
      });
    });

    document.querySelectorAll(".js-ping-group").forEach((el) => {
      el.addEventListener("click", (e) => {
        e.stopPropagation();
        runPingGroup(el.dataset.group);
      });
    });

    document.querySelectorAll(".js-menu-group").forEach((el) => {
      el.addEventListener("click", (e) => {
        e.stopPropagation();
        const group = appState.groups.find((g) => g.id === el.dataset.group);
        if (group) openSingleGroupMenu(group);
      });
    });

    document.querySelectorAll(".js-select-node").forEach((card) => {
      card.addEventListener("click", async () => {
        const nodeId = card.dataset.id;
        try {
          const res = await callHost("selectNode", { nodeId });
          if (res.state) appState = res.state;
          if (res.runtime) runtime = res.runtime;
          renderAll();
          if (res.needsAdmin) openAdminPromptModal();
          else if (res.error) showToast(res.error);
        } catch (err) {
          showToast(err.message);
        }
      });
    });

    document.querySelectorAll(".js-edit-node").forEach((btn) => {
      btn.addEventListener("click", (e) => {
        e.stopPropagation();
        const node = appState.nodes.find((n) => n.id === btn.dataset.id);
        if (node) openNodeEditorModal(node);
      });
    });

    document.querySelectorAll(".js-share-node").forEach((btn) => {
      btn.addEventListener("click", async (e) => {
        e.stopPropagation();
        try {
          const info = await callHost("getShareInfo", { nodeId: btn.dataset.id });
          openShareModal(info);
        } catch (err) {
          showToast(err.message);
        }
      });
    });
  }

  // --- TAB 3: SETTINGS (Matches settings.png & settings 2.png) ---
  function renderSettingsRootHtml() {
    const settingsItems = [
      { id: "appearance", icon: Icons.contrast, title: "Appearance" },
      { id: "tunnel", icon: Icons.monitor, title: "Tunnel Settings" },
      { id: "dns", icon: Icons.dnsShield, title: "DNS Settings" },
      { id: "route", icon: Icons.routeWhite, title: "Route Settings" },
      { id: "subscription", icon: Icons.link, title: "Subscription Settings" },
      { id: "speedtest", icon: Icons.speed, title: "Speed Test Settings" },
      { id: "advanced", icon: Icons.advGear, title: "Advanced Settings" },
      { id: "diagnostics", icon: Icons.pulse, title: "Diagnostics" },
      { id: "about", icon: Icons.infoCircle, title: "About" }
    ];

    return `
      <div class="settings-top-header">
        <span class="settings-top-title">Settings</span>
      </div>

      <div class="card-group">
        <div class="card-row no-icon">
          <div class="row-main">
            <span class="row-title">Language</span>
          </div>
          <div class="row-right">
            <span style="color:#98989f; font-size:14px;">English</span>
          </div>
        </div>

        <div class="card-row no-icon full-divider">
          <div class="row-main">
            <span class="row-title">Device ID (HWID)</span>
            <div><span class="hwid-box">${esc(appState.settings.deviceId)}</span></div>
            <span class="row-sub">(Device ID will change on re-install)</span>
          </div>
          <div class="row-right">
            <button id="btnCopyHwid" class="icon-ghost-btn" title="Copy Device ID" type="button">
              ${Icons.copyBlue}
            </button>
          </div>
        </div>

        <div id="rowResetAll" class="card-row no-icon full-divider clickable">
          <div class="row-main">
            <span class="row-title danger">Reset</span>
          </div>
          <div class="row-right">
            <span class="chevron">${Icons.chevronRight}</span>
          </div>
        </div>
      </div>

      <div class="section-caption">Settings</div>

      <div class="card-group">
        ${settingsItems.map((item) => `
          <div class="card-row clickable js-open-subpage" data-sub="${item.id}">
            <span class="row-icon">${item.icon}</span>
            <div class="row-main">
              <span class="row-title">${esc(item.title)}</span>
            </div>
            <div class="row-right">
              <span class="chevron">${Icons.chevronRight}</span>
            </div>
          </div>
        `).join("")}
      </div>
    `;
  }

  function bindSettingsRootEvents() {
    document.getElementById("btnCopyHwid")?.addEventListener("click", async () => {
      await callHost("copyText", { text: appState.settings.deviceId });
      showToast("Device ID (HWID) copied to clipboard.");
    });

    document.getElementById("rowResetAll")?.addEventListener("click", () => {
      openModal("Reset Client", `
        <p style="color:#b8b8c0; font-size:13.5px; line-height:1.5; margin-bottom:16px;">
          This will disconnect any active proxy tunnel, clear all imported configs &amp; subscriptions, and restore default settings.
        </p>
        <div style="display:flex; gap:8px; justify-content:flex-end;">
          <button id="btnCancelReset" class="btn btn-secondary" type="button">Cancel</button>
          <button id="btnConfirmReset" class="btn btn-danger" type="button">Reset Everything</button>
        </div>
      `);
      document.getElementById("btnCancelReset")?.addEventListener("click", closeModal);
      document.getElementById("btnConfirmReset")?.addEventListener("click", async () => {
        const snap = await callHost("resetApp");
        if (snap.state) appState = snap.state;
        if (snap.runtime) runtime = snap.runtime;
        closeModal();
        renderAll();
        showToast("Application reset to defaults.");
      });
    });

    document.querySelectorAll(".js-open-subpage").forEach((row) => {
      row.addEventListener("click", () => {
        currentSubPage = row.dataset.sub;
        renderViewport();
      });
    });
  }

  // --- Settings Sub-Pages ---
  function renderSubPageHeader(title) {
    return `
      <div class="settings-top-header">
        <button id="btnSubBack" class="back-btn" type="button">‹ Settings</button>
        <span class="settings-top-title">${esc(title)}</span>
      </div>
    `;
  }

  function renderSubPageHtml(sub) {
    const s = appState.settings;
    switch (sub) {
      case "appearance":
        return `
          ${renderSubPageHeader("Appearance")}
          <div class="card-group">
            <div class="card-row no-icon">
              <div class="row-main">
                <span class="row-title">Mask Server IP Addresses</span>
                <span class="row-sub">Hides middle octets (e.g. 56.1****1.32) on Home &amp; Configs</span>
              </div>
              <label class="switch"><input data-sbool="maskIpAddresses" type="checkbox" ${s.maskIpAddresses ? "checked" : ""}/><span class="switch-slider"></span></label>
            </div>
            <div class="card-row no-icon full-divider">
              <div class="row-main">
                <span class="row-title">Minimize to System Tray on Close</span>
                <span class="row-sub">Keep proxy active in Windows notification tray</span>
              </div>
              <label class="switch"><input data-sbool="minimizeToTray" type="checkbox" ${s.minimizeToTray ? "checked" : ""}/><span class="switch-slider"></span></label>
            </div>
            <div class="card-row no-icon full-divider">
              <div class="row-main">
                <span class="row-title">Always on Top</span>
                <span class="row-sub">Pin client window above other desktop windows</span>
              </div>
              <label class="switch"><input data-sbool="alwaysOnTop" type="checkbox" ${s.alwaysOnTop ? "checked" : ""}/><span class="switch-slider"></span></label>
            </div>
            <div class="card-row no-icon full-divider">
              <div class="row-main">
                <span class="row-title">Launch at Windows Startup</span>
                <span class="row-sub">Start minimized in tray when signing into Windows</span>
              </div>
              <label class="switch"><input data-sbool="startWithWindows" type="checkbox" ${s.startWithWindows ? "checked" : ""}/><span class="switch-slider"></span></label>
            </div>
          </div>
        `;

      case "tunnel":
        return `
          ${renderSubPageHeader("Tunnel Settings")}
          <div class="form-stack">
            <div class="field-group">
              <label class="field-label">Tunnel Mode</label>
              <select id="selTunnelMode" class="select">
                <option value="system_proxy" ${s.tunnelMode === "system_proxy" ? "selected" : ""}>System Proxy (Recommended • No Admin required)</option>
                <option value="tun" ${s.tunnelMode === "tun" ? "selected" : ""}>TUN Mode (Full System VPN • Requires Admin)</option>
                <option value="proxy_only" ${s.tunnelMode === "proxy_only" ? "selected" : ""}>Local SOCKS5/HTTP Proxy Only (Manual apps)</option>
              </select>
            </div>
            <div class="grid-2">
              <div class="field-group">
                <label class="field-label">Mixed Proxy Port (HTTP/SOCKS5)</label>
                <input id="inpMixedPort" class="input" type="number" min="1024" max="65535" value="${s.mixedPort}" />
              </div>
              <div class="field-group">
                <label class="field-label">TUN Stack</label>
                <select id="selTunStack" class="select">
                  <option value="system" ${s.tunStack === "system" ? "selected" : ""}>System (Fastest)</option>
                  <option value="mixed" ${s.tunStack === "mixed" ? "selected" : ""}>Mixed (System TCP + gVisor)</option>
                  <option value="gvisor" ${s.tunStack === "gvisor" ? "selected" : ""}>gVisor</option>
                </select>
              </div>
            </div>
            <div class="card-group">
              <div class="card-row no-icon">
                <div class="row-main">
                  <span class="row-title">Allow Connections from LAN</span>
                  <span class="row-sub">Share proxy on 0.0.0.0:${s.mixedPort}</span>
                </div>
                <label class="switch"><input data-sbool="allowLan" type="checkbox" ${s.allowLan ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
              <div class="card-row no-icon full-divider">
                <div class="row-main">
                  <span class="row-title">TUN Strict Route</span>
                  <span class="row-sub">Prevent DNS/IP leaks in TUN VPN mode</span>
                </div>
                <label class="switch"><input data-sbool="strictRoute" type="checkbox" ${s.strictRoute ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
            </div>
            <button id="btnSaveSubSettings" class="btn btn-primary" type="button">Save Tunnel Settings</button>
          </div>
        `;

      case "dns":
        return `
          ${renderSubPageHeader("DNS Settings")}
          <div class="form-stack">
            <div class="field-group">
              <label class="field-label">DNS Protocol</label>
              <select id="selDnsMode" class="select">
                <option value="dou" ${s.dnsMode === "dou" ? "selected" : ""}>DoU — DNS over UDP</option>
                <option value="doh" ${s.dnsMode === "doh" ? "selected" : ""}>DoH — DNS over HTTPS</option>
                <option value="dot" ${s.dnsMode === "dot" ? "selected" : ""}>DoT — DNS over TLS</option>
                <option value="fakeip" ${s.dnsMode === "fakeip" ? "selected" : ""}>FakeIP (Instant resolution for TUN)</option>
              </select>
            </div>
            <div class="field-group">
              <label class="field-label">Remote DNS (Queried through VLESS tunnel)</label>
              <input id="inpRemoteDns" class="input" type="text" value="${esc(s.remoteDns)}" placeholder="1.1.1.1 or https://1.1.1.1/dns-query" />
            </div>
            <div class="field-group">
              <label class="field-label">Direct Bootstrap DNS (Resolves server hostname)</label>
              <input id="inpDirectDns" class="input" type="text" value="${esc(s.directDns)}" placeholder="8.8.8.8" />
            </div>
            <div style="display:flex; gap:6px; flex-wrap:wrap;">
              <button class="btn btn-secondary js-dns-preset" data-r="1.1.1.1" data-d="8.8.8.8" type="button">Cloudflare 1.1.1.1</button>
              <button class="btn btn-secondary js-dns-preset" data-r="8.8.8.8" data-d="1.1.1.1" type="button">Google 8.8.8.8</button>
              <button class="btn btn-secondary js-dns-preset" data-r="9.9.9.9" data-d="1.1.1.1" type="button">Quad9 9.9.9.9</button>
            </div>
            <button id="btnSaveSubSettings" class="btn btn-primary" type="button">Apply DNS Settings</button>
          </div>
        `;

      case "route":
        return `
          ${renderSubPageHeader("Route Settings")}
          <div class="form-stack">
            <div class="field-group">
              <label class="field-label">Routing Mode</label>
              <select id="selRoutingPreset" class="select">
                <option value="bypass_lan" ${s.routingPreset === "bypass_lan" ? "selected" : ""}>Bypass LAN &amp; Private Networks (Recommended)</option>
                <option value="global" ${s.routingPreset === "global" ? "selected" : ""}>Global (All Traffic via Proxy)</option>
                <option value="block_ads" ${s.routingPreset === "block_ads" ? "selected" : ""}>Bypass LAN + Block Common Ad Domains</option>
              </select>
            </div>
            <div class="field-group">
              <label class="field-label">Direct Domains / CIDRs (one per line or comma-separated)</label>
              <textarea id="txtDirectRules" class="textarea" placeholder="example.local&#10;192.168.1.0/24">${esc(s.customDirectDomains)}</textarea>
            </div>
            <div class="field-group">
              <label class="field-label">Blocked Domains / CIDRs</label>
              <textarea id="txtBlockedRules" class="textarea" placeholder="ads.example.com">${esc(s.customBlockedDomains)}</textarea>
            </div>
            <button id="btnSaveSubSettings" class="btn btn-primary" type="button">Apply Route Rules</button>
          </div>
        `;

      case "subscription":
        return `
          ${renderSubPageHeader("Subscription Settings")}
          <div class="form-stack">
            <div class="card-group">
              <div class="card-row no-icon">
                <div class="row-main">
                  <span class="row-title">Auto-Update on Startup</span>
                  <span class="row-sub">Refresh remote subscription links when the app opens</span>
                </div>
                <label class="switch"><input data-sbool="autoUpdateSubOnStart" type="checkbox" ${s.autoUpdateSubOnStart ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
              <div class="card-row no-icon full-divider">
                <div class="row-main">
                  <span class="row-title">Send Device HWID Header</span>
                  <span class="row-sub">Includes x-hwid header for HWID-bound subscription panels</span>
                </div>
                <label class="switch"><input data-sbool="sendHwidHeader" type="checkbox" ${s.sendHwidHeader ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
            </div>
            <div class="field-group">
              <label class="field-label">Subscription User-Agent</label>
              <input id="inpSubUa" class="input" type="text" value="${esc(s.subUserAgent)}" />
            </div>
            <button id="btnSaveSubSettings" class="btn btn-primary" type="button">Save Subscription Settings</button>
          </div>
        `;

      case "speedtest":
        return `
          ${renderSubPageHeader("Speed Test Settings")}
          <div class="form-stack">
            <div class="card-group">
              <div class="card-row no-icon">
                <div class="row-main">
                  <span class="row-title">Auto-Failover &amp; Reconnect</span>
                  <span class="row-sub">Switch to next-best server or reconnect on repeated failures</span>
                </div>
                <label class="switch"><input data-sbool="autoFailover" type="checkbox" ${s.autoFailover !== false ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
            </div>
            <div class="field-group">
              <label class="field-label">Ping Method</label>
              <select id="selPingMode" class="select">
                <option value="auto" ${s.pingMode === "auto" ? "selected" : ""}>Auto (HTTP 204 URL test on active tunnel, TCP for list)</option>
                <option value="tcp" ${s.pingMode === "tcp" ? "selected" : ""}>TCP Connect Latency Only</option>
              </select>
            </div>
            <div class="field-group">
              <label class="field-label">Latency &amp; Watchdog Test URL</label>
              <input id="inpPingUrl" class="input" type="text" value="${esc(s.pingTestUrl)}" />
            </div>
            <div class="grid-2">
              <div class="field-group">
                <label class="field-label">Timeout (ms)</label>
                <input id="inpPingTimeout" class="input" type="number" min="1000" max="15000" value="${s.pingTimeoutMs}" />
              </div>
              <div class="field-group">
                <label class="field-label">Watchdog Interval (15-60s)</label>
                <input id="inpHealthInterval" class="input" type="number" min="15" max="60" value="${s.healthCheckIntervalSec || 20}" />
              </div>
            </div>
            <button id="btnSaveSubSettings" class="btn btn-primary" type="button">Save Speed Test Settings</button>
          </div>
        `;

      case "advanced":
        return `
          ${renderSubPageHeader("Advanced Settings")}
          <div class="form-stack">
            <div class="card-group">
              <div class="card-row no-icon">
                <div class="row-main">
                  <span class="row-title">Traffic Sniffing</span>
                  <span class="row-sub">Detect TLS SNI &amp; HTTP hostnames automatically</span>
                </div>
                <label class="switch"><input data-sbool="sniffing" type="checkbox" ${s.sniffing ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
              <div class="card-row no-icon full-divider">
                <div class="row-main">
                  <span class="row-title">TLS Record Fragment</span>
                  <span class="row-sub">Helps bypass SNI / DPI inspection on restrictive networks</span>
                </div>
                <label class="switch"><input data-sbool="enableTlsFragment" type="checkbox" ${s.enableTlsFragment ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
              <div class="card-row no-icon full-divider">
                <div class="row-main">
                  <span class="row-title">Connection Multiplexing (h2mux)</span>
                  <span class="row-sub">Reuse TCP/TLS connections (auto-skipped for XTLS-Vision)</span>
                </div>
                <label class="switch"><input data-sbool="enableMux" type="checkbox" ${s.enableMux ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
              <div class="card-row no-icon full-divider">
                <div class="row-main">
                  <span class="row-title">Allow Insecure TLS by Default</span>
                  <span class="row-sub">Skip certificate verification for self-signed servers</span>
                </div>
                <label class="switch"><input data-sbool="defaultAllowInsecure" type="checkbox" ${s.defaultAllowInsecure ? "checked" : ""}/><span class="switch-slider"></span></label>
              </div>
            </div>
            <div class="field-group">
              <label class="field-label">Core Log Level</label>
              <select id="selLogLevel" class="select">
                <option value="info" ${s.logLevel === "info" ? "selected" : ""}>info</option>
                <option value="warn" ${s.logLevel === "warn" ? "selected" : ""}>warn</option>
                <option value="debug" ${s.logLevel === "debug" ? "selected" : ""}>debug</option>
                <option value="error" ${s.logLevel === "error" ? "selected" : ""}>error</option>
              </select>
            </div>
            <div style="display:flex; gap:8px;">
              <button id="btnSaveSubSettings" class="btn btn-primary" style="flex:1;" type="button">Save Advanced</button>
              <button id="btnOpenDataDir" class="btn btn-secondary" type="button">Open Data Folder</button>
            </div>
          </div>
        `;

      case "diagnostics":
        return `
          ${renderSubPageHeader("Diagnostics")}
          <div class="form-stack">
            <div id="diagMetaCard" class="card-group" style="padding:12px 14px; font-size:12.5px; color:#b8b8c2; line-height:1.6;">
              Loading system proxy &amp; core diagnostics...
            </div>
            <div id="diagLogConsole" class="log-console">Loading logs...</div>
            <div style="display:flex; gap:8px; flex-wrap:wrap;">
              <button id="btnRefreshDiag" class="btn btn-secondary" type="button">Refresh</button>
              <button id="btnCopyDiag" class="btn btn-secondary" type="button">Copy Logs</button>
              <button id="btnClearDiag" class="btn btn-secondary" type="button">Clear</button>
              <button id="btnForceResetProxy" class="btn btn-danger" type="button">Reset Windows Proxy</button>
            </div>
          </div>
        `;

      case "about":
        return `
          ${renderSubPageHeader("About")}
          <div class="card-group" style="padding:18px; line-height:1.6;">
            <h2 style="font-size:20px; margin-bottom:4px;">Windows V2Ray Client</h2>
            <p style="color:#98989f; font-size:13px; margin-bottom:14px;">Portable Single-File VLESS &amp; Universal Proxy Client</p>
            <div style="font-size:13px; color:#d8d8df; display:flex; flex-direction:column; gap:6px;">
              <div><strong>App Version:</strong> 1.0.0 (Standalone x64 EXE)</div>
              <div><strong>Embedded Core:</strong> sing-box ${esc(runtime.coreVersion || "1.14.7")}</div>
              <div><strong>Protocols:</strong> VLESS (REALITY / XTLS-Vision / WS / gRPC / HTTPUpgrade), VMess, Trojan, Shadowsocks, Hysteria2, TUIC</div>
              <div><strong>Modes:</strong> Windows System Proxy &amp; Built-in Wintun VPN</div>
            </div>
          </div>
        `;
    }
    return "";
  }

  function bindSubPageEvents(sub) {
    document.getElementById("btnSubBack")?.addEventListener("click", () => {
      currentSubPage = null;
      renderViewport();
    });

    document.querySelectorAll("[data-sbool]").forEach((chk) => {
      chk.addEventListener("change", async () => {
        appState.settings[chk.dataset.sbool] = chk.checked;
        await saveSettingsWithFeedback();
      });
    });

    document.querySelectorAll(".js-dns-preset").forEach((btn) => {
      btn.addEventListener("click", () => {
        document.getElementById("inpRemoteDns").value = btn.dataset.r;
        document.getElementById("inpDirectDns").value = btn.dataset.d;
      });
    });

    document.getElementById("btnOpenDataDir")?.addEventListener("click", () => callHost("openDataFolder"));

    document.getElementById("btnSaveSubSettings")?.addEventListener("click", async () => {
      const s = appState.settings;
      if (sub === "tunnel") {
        s.tunnelMode = document.getElementById("selTunnelMode").value;
        s.mixedPort = parseInt(document.getElementById("inpMixedPort").value, 10) || 2080;
        s.tunStack = document.getElementById("selTunStack").value;
      } else if (sub === "dns") {
        s.dnsMode = document.getElementById("selDnsMode").value;
        s.remoteDns = document.getElementById("inpRemoteDns").value.trim() || "1.1.1.1";
        s.directDns = document.getElementById("inpDirectDns").value.trim() || "8.8.8.8";
      } else if (sub === "route") {
        s.routingPreset = document.getElementById("selRoutingPreset").value;
        s.customDirectDomains = document.getElementById("txtDirectRules").value;
        s.customBlockedDomains = document.getElementById("txtBlockedRules").value;
      } else if (sub === "subscription") {
        s.subUserAgent = document.getElementById("inpSubUa").value.trim() || "V2RayClient/1.0";
      } else if (sub === "speedtest") {
        s.pingMode = document.getElementById("selPingMode").value;
        s.pingTestUrl = document.getElementById("inpPingUrl").value.trim();
        s.pingTimeoutMs = parseInt(document.getElementById("inpPingTimeout").value, 10) || 4000;
        s.healthCheckIntervalSec = Math.min(60, Math.max(15, parseInt(document.getElementById("inpHealthInterval").value, 10) || 20));
      } else if (sub === "advanced") {
        s.logLevel = document.getElementById("selLogLevel").value;
      }
      await saveSettingsWithFeedback(true);
    });

    if (sub === "diagnostics") {
      loadDiagnosticsView();
      document.getElementById("btnRefreshDiag")?.addEventListener("click", loadDiagnosticsView);
      document.getElementById("btnCopyDiag")?.addEventListener("click", async () => {
        const txt = document.getElementById("diagLogConsole")?.textContent || "";
        await callHost("copyText", { text: txt });
        showToast("Logs copied to clipboard.");
      });
      document.getElementById("btnClearDiag")?.addEventListener("click", async () => {
        await callHost("clearLogs");
        loadDiagnosticsView();
      });
      document.getElementById("btnForceResetProxy")?.addEventListener("click", async () => {
        await callHost("forceResetProxy");
        showToast("Windows System Proxy reset to off.");
        loadDiagnosticsView();
      });
    }
  }

  async function loadDiagnosticsView() {
    try {
      const d = await callHost("getDiagnostics");
      const meta = document.getElementById("diagMetaCard");
      const logBox = document.getElementById("diagLogConsole");
      if (meta) {
        meta.innerHTML = `
          <div><strong>Core Status:</strong> ${d.runtime?.connected ? "Running (Connected)" : "Stopped"} • Admin: ${d.isAdmin ? "Yes" : "Standard User"}</div>
          <div><strong>System Proxy:</strong> ${d.proxyEnabled ? `Enabled (${esc(d.proxyServer)})` : "Disabled"}</div>
          <div><strong>Local Mixed Port:</strong> 127.0.0.1:${appState.settings.mixedPort}</div>
        `;
      }
      if (logBox) {
        logBox.textContent = (d.logs && d.logs.length > 0) ? d.logs.join("\n") : "No core logs recorded yet. Connect to a server to view live tunnel logs.";
        logBox.scrollTop = logBox.scrollHeight;
      }
    } catch (err) {
      showToast(err.message);
    }
  }

  // --- Modals & Sheets ---
  function openModal(title, bodyHtml) {
    const backdrop = document.getElementById("modalBackdrop");
    const dlg = document.getElementById("modalDialog");
    dlg.innerHTML = `
      <div class="modal-header">
        <span class="modal-title">${esc(title)}</span>
        <button id="btnModalCloseX" class="modal-close" type="button">×</button>
      </div>
      <div>${bodyHtml}</div>
    `;
    backdrop.classList.remove("hidden");
    document.getElementById("btnModalCloseX")?.addEventListener("click", closeModal);
  }

  function closeModal() {
    document.getElementById("modalBackdrop").classList.add("hidden");
  }

  document.getElementById("modalBackdrop")?.addEventListener("click", (e) => {
    if (e.target.id === "modalBackdrop") closeModal();
  });

  function openQrSheet() {
    openModal("QR Code & Quick Import", `
      <div class="action-sheet-list">
        <button id="actScanScreen" class="sheet-item" type="button">
          <strong>Scan QR Code on Screen</strong>
          <span>Automatically detects any VLESS/V2Ray QR visible on your monitor</span>
        </button>
        <button id="actImportQrFile" class="sheet-item" type="button">
          <strong>Import QR Image or Config File</strong>
          <span>Select a .png/.jpg QR screenshot or .txt link list</span>
        </button>
        <button id="actPasteClip" class="sheet-item" type="button">
          <strong>Import from Clipboard</strong>
          <span>Paste copied vless:// link, QR image, or subscription URL</span>
        </button>
      </div>
    `);

    document.getElementById("actScanScreen")?.addEventListener("click", async () => {
      closeModal();
      try {
        const res = await callHost("scanQrScreen");
        if (res.state) appState = res.state;
        renderViewport();
        showToast(`Imported ${res.importedCount} config(s) from screen QR!`);
      } catch (err) {
        showToast(err.message);
      }
    });

    document.getElementById("actImportQrFile")?.addEventListener("click", async () => {
      closeModal();
      try {
        const res = await callHost("importFileOrQr");
        if (res.cancelled) return;
        if (res.state) appState = res.state;
        renderViewport();
        showToast(`Imported ${res.importedCount} config(s)!`);
      } catch (err) {
        showToast(err.message);
      }
    });

    document.getElementById("actPasteClip")?.addEventListener("click", () => {
      closeModal();
      handleImportClipboard();
    });
  }

  function openAddMenuSheet() {
    openModal("Add Config", `
      <div class="action-sheet-list">
        <button id="addClip" class="sheet-item" type="button">
          <strong>Import from Clipboard</strong>
          <span>Instant import of vless://, vmess://, trojan://, ss://, hy2://, or subscription</span>
        </button>
        <button id="addPasteModal" class="sheet-item" type="button">
          <strong>Paste Links / URI</strong>
          <span>Paste one or multiple share links manually</span>
        </button>
        <button id="addSubModal" class="sheet-item" type="button">
          <strong>Add Subscription URL</strong>
          <span>Connect a remote V2Ray / VLESS / Clash / sing-box subscription</span>
        </button>
        <button id="addManualVless" class="sheet-item" type="button">
          <strong>New VLESS Config (Manual)</strong>
          <span>Configure VLESS + REALITY / TLS / WebSocket / gRPC parameters</span>
        </button>
      </div>
    `);

    document.getElementById("addClip")?.addEventListener("click", () => {
      closeModal();
      handleImportClipboard();
    });

    document.getElementById("addPasteModal")?.addEventListener("click", () => {
      openModal("Paste Share Links", `
        <div class="form-stack">
          <textarea id="txtPasteLinks" class="textarea" style="min-height:120px;" placeholder="vless://uuid@server:443?security=reality&amp;sni=...#MyServer"></textarea>
          <button id="btnConfirmPaste" class="btn btn-primary" type="button">Import Links</button>
        </div>
      `);
      document.getElementById("btnConfirmPaste")?.addEventListener("click", async () => {
        const text = document.getElementById("txtPasteLinks").value;
        try {
          const res = await callHost("importText", { text, groupId: "local" });
          if (res.state) appState = res.state;
          closeModal();
          renderViewport();
          showToast(res.isSubscription ? `Added subscription (${res.importedCount} nodes)!` : `Imported ${res.importedCount} config(s)!`);
        } catch (err) {
          showToast(err.message);
        }
      });
    });

    document.getElementById("addSubModal")?.addEventListener("click", () => {
      openModal("Add Subscription", `
        <div class="form-stack">
          <div class="field-group">
            <label class="field-label">Remarks (Optional)</label>
            <input id="inpSubName" class="input" type="text" placeholder="e.g. Subscription-Premium" />
          </div>
          <div class="field-group">
            <label class="field-label">Subscription URL (https://...)</label>
            <input id="inpSubUrl" class="input" type="text" placeholder="https://panel.example.com/sub/..." />
          </div>
          <button id="btnConfirmSub" class="btn btn-primary" type="button">Fetch &amp; Save Subscription</button>
        </div>
      `);
      document.getElementById("btnConfirmSub")?.addEventListener("click", async () => {
        const name = document.getElementById("inpSubName").value.trim();
        const url = document.getElementById("inpSubUrl").value.trim();
        const btn = document.getElementById("btnConfirmSub");
        btn.textContent = "Fetching...";
        btn.disabled = true;
        try {
          const res = await callHost("addSubscription", { name, url });
          if (res.state) appState = res.state;
          closeModal();
          renderViewport();
          showToast(`Imported ${res.addedCount} server(s) from subscription!`);
        } catch (err) {
          btn.textContent = "Fetch & Save Subscription";
          btn.disabled = false;
          showToast(err.message);
        }
      });
    });

    document.getElementById("addManualVless")?.addEventListener("click", () => {
      openNodeEditorModal(null);
    });
  }

  function openGroupBulkSheet() {
    openModal("Manage Configs", `
      <div class="action-sheet-list">
        <button id="bulkExportAll" class="sheet-item" type="button">
          <strong>Export All Share Links</strong>
          <span>Copy all server URIs to clipboard</span>
        </button>
        <button id="bulkPingAll" class="sheet-item" type="button">
          <strong>Ping All Servers</strong>
          <span>Test latency across every group</span>
        </button>
      </div>
    `);
    document.getElementById("bulkExportAll")?.addEventListener("click", async () => {
      closeModal();
      const res = await callHost("exportGroup", { groupId: "" });
      showToast(`Copied ${res.count} share link(s) to clipboard.`);
    });
    document.getElementById("bulkPingAll")?.addEventListener("click", () => {
      closeModal();
      runPingGroup(null);
    });
  }

  function openSingleGroupMenu(group) {
    const isSub = !!group.url;
    openModal(group.name, `
      <div class="action-sheet-list">
        ${isSub ? `
          <button id="gmCopySubUrl" class="sheet-item" type="button">
            <strong>Copy Subscription URL</strong>
            <span>${esc(group.url)}</span>
          </button>
        ` : ""}
        <button id="gmExportGroup" class="sheet-item" type="button">
          <strong>Export Group Links</strong>
          <span>Copy share URIs from ${esc(group.name)}</span>
        </button>
        <button id="gmDeleteGroup" class="sheet-item" type="button">
          <strong style="color:#ff453a;">${group.id === "local" ? "Clear Local Configs" : "Delete Subscription"}</strong>
          <span>Remove servers in this group</span>
        </button>
      </div>
    `);
    document.getElementById("gmCopySubUrl")?.addEventListener("click", async () => {
      await callHost("copyText", { text: group.url });
      closeModal();
      showToast("Subscription URL copied.");
    });
    document.getElementById("gmExportGroup")?.addEventListener("click", async () => {
      const res = await callHost("exportGroup", { groupId: group.id });
      closeModal();
      showToast(`Copied ${res.count} link(s).`);
    });
    document.getElementById("gmDeleteGroup")?.addEventListener("click", async () => {
      const res = await callHost("deleteGroup", { groupId: group.id });
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      closeModal();
      renderAll();
      showToast("Group removed.");
    });
  }

  function openNodeEditorModal(existing) {
    const n = existing ? { ...existing } : {
      id: "",
      groupId: "local",
      protocol: "vless",
      remarks: "VLESS Server",
      address: "",
      port: 443,
      uuid: "",
      password: "",
      flow: "xtls-rprx-vision",
      network: "tcp",
      host: "",
      path: "",
      security: "reality",
      sni: "",
      fingerprint: "chrome",
      alpn: "",
      publicKey: "",
      shortId: "",
      allowInsecure: false
    };

    openModal(existing ? "Edit Config" : "New VLESS Config", `
      <div class="form-stack">
        <div class="grid-2">
          <div class="field-group">
            <label class="field-label">Protocol</label>
            <select id="edProto" class="select">
              <option value="vless" ${n.protocol === "vless" ? "selected" : ""}>VLESS</option>
              <option value="trojan" ${n.protocol === "trojan" ? "selected" : ""}>Trojan</option>
              <option value="vmess" ${n.protocol === "vmess" ? "selected" : ""}>VMess</option>
              <option value="shadowsocks" ${n.protocol === "shadowsocks" ? "selected" : ""}>Shadowsocks</option>
              <option value="hysteria2" ${n.protocol === "hysteria2" ? "selected" : ""}>Hysteria2</option>
            </select>
          </div>
          <div class="field-group">
            <label class="field-label">Remarks</label>
            <input id="edRemarks" class="input" type="text" value="${esc(n.remarks)}" />
          </div>
        </div>

        <div class="grid-2">
          <div class="field-group">
            <label class="field-label">Server Address</label>
            <input id="edAddr" class="input" type="text" value="${esc(n.address)}" placeholder="example.com or IP" />
          </div>
          <div class="field-group">
            <label class="field-label">Port</label>
            <input id="edPort" class="input" type="number" value="${n.port || 443}" />
          </div>
        </div>

        <div class="field-group">
          <label class="field-label">UUID / Password</label>
          <input id="edSecret" class="input" type="text" value="${esc(n.uuid || n.password)}" placeholder="UUID or password" />
        </div>

        <div class="grid-2">
          <div class="field-group">
            <label class="field-label">Transport</label>
            <select id="edNet" class="select">
              <option value="tcp" ${n.network === "tcp" ? "selected" : ""}>TCP</option>
              <option value="ws" ${n.network === "ws" ? "selected" : ""}>WebSocket (WS)</option>
              <option value="grpc" ${n.network === "grpc" ? "selected" : ""}>gRPC</option>
              <option value="httpupgrade" ${n.network === "httpupgrade" ? "selected" : ""}>HTTPUpgrade</option>
              <option value="http" ${n.network === "http" ? "selected" : ""}>HTTP/2</option>
            </select>
          </div>
          <div class="field-group" id="edFlowWrap">
            <select id="edFlow" class="select">
              <option value="" ${!n.flow ? "selected" : ""}>None</option>
              <option value="xtls-rprx-vision" ${n.flow === "xtls-rprx-vision" ? "selected" : ""}>xtls-rprx-vision</option>
            </select>
          </div>
        </div>

        <div class="grid-2">
          <div class="field-group">
            <label class="field-label">Security</label>
            <select id="edSec" class="select">
              <option value="reality" ${n.security === "reality" ? "selected" : ""}>REALITY</option>
              <option value="tls" ${n.security === "tls" ? "selected" : ""}>TLS</option>
              <option value="none" ${n.security === "none" ? "selected" : ""}>None</option>
            </select>
          </div>
          <div class="field-group">
            <label class="field-label">uTLS Fingerprint</label>
            <select id="edFp" class="select">
              <option value="chrome" ${n.fingerprint === "chrome" ? "selected" : ""}>chrome</option>
              <option value="firefox" ${n.fingerprint === "firefox" ? "selected" : ""}>firefox</option>
              <option value="safari" ${n.fingerprint === "safari" ? "selected" : ""}>safari</option>
              <option value="ios" ${n.fingerprint === "ios" ? "selected" : ""}>ios</option>
              <option value="random" ${n.fingerprint === "random" ? "selected" : ""}>random</option>
            </select>
          </div>
        </div>

        <div class="grid-2">
          <div class="field-group">
            <label class="field-label">SNI (Server Name)</label>
            <input id="edSni" class="input" type="text" value="${esc(n.sni)}" placeholder="www.microsoft.com" />
          </div>
          <div class="field-group">
            <label class="field-label">WS/HTTP Host</label>
            <input id="edHost" class="input" type="text" value="${esc(n.host)}" />
          </div>
        </div>

        <div class="field-group">
          <label class="field-label">Path / gRPC ServiceName</label>
          <input id="edPath" class="input" type="text" value="${esc(n.path)}" placeholder="/ or serviceName" />
        </div>

        <div class="grid-2" id="edRealityWrap">
          <div class="field-group">
            <label class="field-label">REALITY Public Key (pbk)</label>
            <input id="edPbk" class="input" type="text" value="${esc(n.publicKey)}" />
          </div>
          <div class="field-group">
            <label class="field-label">REALITY Short ID (sid)</label>
            <input id="edSid" class="input" type="text" value="${esc(n.shortId)}" />
          </div>
        </div>

        <div style="display:flex; gap:8px; margin-top:4px;">
          ${existing ? `<button id="btnDeleteNode" class="btn btn-danger" type="button">Delete</button>` : ""}
          <button id="btnSaveNode" class="btn btn-primary" style="flex:1;" type="button">Save Config</button>
        </div>
      </div>
    `);

    const syncEditorVisibility = () => {
      const proto = document.getElementById("edProto").value;
      const sec = document.getElementById("edSec").value;
      document.getElementById("edFlowWrap").classList.toggle("hidden", proto !== "vless");
      document.getElementById("edRealityWrap").classList.toggle("hidden", !(proto === "vless" && sec === "reality"));
    };
    document.getElementById("edProto")?.addEventListener("change", syncEditorVisibility);
    document.getElementById("edSec")?.addEventListener("change", syncEditorVisibility);
    syncEditorVisibility();

    document.getElementById("btnDeleteNode")?.addEventListener("click", async () => {
      const res = await callHost("deleteNode", { nodeId: n.id });
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      closeModal();
      renderAll();
      showToast("Server deleted.");
    });

    document.getElementById("btnSaveNode")?.addEventListener("click", async () => {
      const proto = document.getElementById("edProto").value;
      const secret = document.getElementById("edSecret").value.trim();
      const updated = {
        ...n,
        protocol: proto,
        remarks: document.getElementById("edRemarks").value.trim() || "VLESS Server",
        address: document.getElementById("edAddr").value.trim(),
        port: parseInt(document.getElementById("edPort").value, 10) || 443,
        uuid: (proto === "vless" || proto === "vmess" || proto === "tuic") ? secret : "",
        password: (proto === "trojan" || proto === "shadowsocks" || proto === "hysteria2") ? secret : "",
        network: document.getElementById("edNet").value,
        flow: document.getElementById("edFlow").value,
        security: document.getElementById("edSec").value,
        fingerprint: document.getElementById("edFp").value,
        sni: document.getElementById("edSni").value.trim(),
        host: document.getElementById("edHost").value.trim(),
        path: document.getElementById("edPath").value.trim(),
        publicKey: document.getElementById("edPbk").value.trim(),
        shortId: document.getElementById("edSid").value.trim()
      };

      try {
        const res = await callHost("saveNode", updated);
        if (res.state) appState = res.state;
        if (res.runtime) runtime = res.runtime;
        closeModal();
        renderAll();
        showToast("Server saved.");
      } catch (err) {
        showToast(err.message);
      }
    });
  }

  function openShareModal(info) {
    openModal(info.remarks || "Share Config", `
      ${info.qrDataUri ? `<div class="qr-preview-wrap"><img src="${info.qrDataUri}" alt="QR Code" /></div>` : ""}
      <div class="form-stack">
        <div class="field-group">
          <label class="field-label">Share Link</label>
          <textarea class="textarea" readonly style="min-height:66px;">${esc(info.uri)}</textarea>
        </div>
        <div style="display:flex; gap:8px;">
          <button id="btnCopyShareUri" class="btn btn-primary" style="flex:1;" type="button">Copy Link</button>
          <button id="btnCopySbJson" class="btn btn-secondary" type="button">Copy Core JSON</button>
        </div>
      </div>
    `);

    document.getElementById("btnCopyShareUri")?.addEventListener("click", async () => {
      await callHost("copyText", { text: info.uri });
      showToast("Share URI copied!");
    });
    document.getElementById("btnCopySbJson")?.addEventListener("click", async () => {
      await callHost("copyText", { text: info.singBoxJson });
      showToast("sing-box JSON config copied!");
    });
  }

  function openAdminPromptModal() {
    openModal("Administrator Required for TUN", `
      <p style="color:#c7c7cf; font-size:13.5px; line-height:1.5; margin-bottom:14px;">
        <strong>TUN Mode (Full VPN)</strong> creates a Windows virtual network adapter and requires Administrator privileges.<br/><br/>
        Tip: <strong>System Proxy</strong> mode works without Administrator rights. Would you like to relaunch as Administrator now?
      </p>
      <div style="display:flex; gap:8px; justify-content:flex-end;">
        <button id="btnSwitchSysProxy" class="btn btn-secondary" type="button">Use System Proxy</button>
        <button id="btnConfirmAdmin" class="btn btn-primary" type="button">Relaunch as Admin</button>
      </div>
    `);
    document.getElementById("btnSwitchSysProxy")?.addEventListener("click", async () => {
      closeModal();
      appState.settings.tunnelMode = "system_proxy";
      await saveSettingsQuiet();
      document.getElementById("btnConnect").click();
    });
    document.getElementById("btnConfirmAdmin")?.addEventListener("click", async () => {
      closeModal();
      await callHost("relaunchAsAdmin");
    });
  }

  // --- Core Actions ---
  async function handleImportClipboard() {
    try {
      const res = await callHost("importClipboard");
      if (res.state) appState = res.state;
      renderAll();
      showToast(res.isSubscription
        ? `Added subscription "${res.groupName}" (${res.importedCount} servers)!`
        : `Imported ${res.importedCount} server(s) from clipboard!`);
    } catch (err) {
      showToast(err.message);
    }
  }

  async function runPingGroup(groupId) {
    if (pingingAll) return;
    pingingAll = true;
    renderViewport();
    try {
      const res = await callHost("pingAll", groupId ? { groupId } : {});
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
    } catch (err) {
      showToast(err.message);
    } finally {
      pingingAll = false;
      renderAll();
    }
  }

  async function saveSettingsQuiet() {
    try {
      const res = await callHost("updateSettings", appState.settings);
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      if (res.needsAdmin) openAdminPromptModal();
    } catch (err) {
      showToast(err.message);
    }
  }

  async function saveSettingsWithFeedback(toast = false) {
    try {
      const res = await callHost("updateSettings", appState.settings);
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      renderAll();
      if (res.needsAdmin) openAdminPromptModal();
      else if (res.error) showToast(res.error);
      else if (toast) showToast("Settings applied.");
    } catch (err) {
      showToast(err.message);
    }
  }

  // --- Global Dock Event Listeners ---
  document.querySelectorAll(".tab-btn").forEach((btn) => {
    btn.addEventListener("click", () => {
      currentTab = btn.dataset.tab;
      if (currentTab !== "settings") currentSubPage = null;
      renderAll();
    });
  });

  document.getElementById("btnConnect")?.addEventListener("click", async () => {
    if (runtime.connecting) return;
    try {
      const res = await callHost("toggleConnect");
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      renderAll();
      if (res.needsAdmin) {
        openAdminPromptModal();
      } else if (res.error) {
        showToast(res.error);
      }
    } catch (err) {
      showToast(err.message);
      if (appState.nodes.length === 0) {
        currentTab = "configs";
        renderAll();
      }
    }
  });

  document.getElementById("btnTapPing")?.addEventListener("click", async () => {
    const pingText = document.getElementById("pingTriggerText");
    pingText.textContent = "Pinging...";
    try {
      const res = await callHost("pingActive");
      if (res.state) appState = res.state;
      if (res.runtime) runtime = res.runtime;
      if (res.latencyMs > 0) {
        pingText.textContent = `${res.latencyMs} ms`;
        showToast(`Server latency: ${res.latencyMs} ms`);
      } else {
        pingText.textContent = runtime.connected ? "Unreachable" : "Timeout";
        showToast(runtime.connected ? "Server unreachable through tunnel." : "Ping timed out.", 3200, "warn");
      }
      renderAll();
    } catch (err) {
      pingText.textContent = "Tap to ping!";
      showToast(err.message);
    }
  });

  // --- Standalone Browser Preview Fallback (when previewed outside Windows WebView2) ---
  async function mockHostCall(action, payload) {
    if (action === "getInitialState") {
      appState.groups = [
        { id: "local", name: "Local", url: "", collapsed: false },
        { id: "sub1", name: "Subscription-Uau", url: "https://sub.example.com/vless", uploadBytes: 8289288192, downloadBytes: 57982058496, totalBytes: 0, collapsed: false }
      ];
      appState.nodes = [
        { id: "n1", groupId: "local", protocol: "vless", remarks: "AWS_zoom-ajn@aws.com", address: "56.142.88.32", port: 443, uuid: "b831381d-6324-4d53-ad4f-8cda48b30811", security: "reality", network: "tcp", flow: "xtls-rprx-vision", fingerprint: "chrome", latencyMs: 100, countryFlag: "🇸🇬" },
        { id: "n2", groupId: "local", protocol: "vless", remarks: "Oracle_Indian", address: "144.24.112.19", port: 443, uuid: "b831381d-6324-4d53-ad4f-8cda48b30811", security: "reality", network: "tcp", fingerprint: "chrome", latencyMs: 199, countryFlag: "🇮🇳" },
        { id: "n3", groupId: "sub1", protocol: "vless", remarks: "ajn-ajn@gmail.com", address: "104.21.44.8", port: 443, uuid: "b831381d-6324-4d53-ad4f-8cda48b30811", security: "tls", network: "ws", latencyMs: 155, countryFlag: "🇺🇸" }
      ];
      appState.settings.selectedNodeId = "n1";
      runtime.connected = true;
      runtime.activeNodeId = "n1";
      runtime.activeNodeName = "AWS_zoom-ajn@aws.com";
      runtime.activeAddress = "56.142.88.32";
      runtime.countryFlag = "🇸🇬";
      runtime.memoryMb = 22.5;
      runtime.uploadBytes = 8178892;
      runtime.downloadBytes = 322437120;
      return { state: appState, runtime };
    }
    if (action === "toggleConnect") {
      runtime.connected = !runtime.connected;
      const sel = appState.nodes.find((n) => n.id === appState.settings.selectedNodeId) || appState.nodes[0];
      if (runtime.connected && sel) {
        runtime.activeNodeId = sel.id;
        runtime.activeNodeName = sel.remarks;
        runtime.activeAddress = sel.address;
        runtime.countryFlag = sel.countryFlag || "🇸🇬";
      } else {
        runtime.activeNodeId = null;
      }
      return { state: appState, runtime, ok: true };
    }
    if (action === "selectNode") {
      appState.settings.selectedNodeId = payload.nodeId;
      const sel = appState.nodes.find((n) => n.id === payload.nodeId);
      if (runtime.connected && sel) {
        runtime.activeNodeId = sel.id;
        runtime.activeAddress = sel.address;
        runtime.countryFlag = sel.countryFlag || "🌐";
      }
      return { state: appState, runtime, ok: true };
    }
    if (action === "retryNow") {
      runtime.healthState = "healthy";
      runtime.healthMessage = "";
      runtime.activePingMs = 92;
      return { recovered: true, latencyMs: 92, state: appState, runtime };
    }
    if (action === "pingActive") {
      return { latencyMs: 96, state: appState, runtime: { ...runtime, activePingMs: 96 } };
    }
    if (action === "pingAll") {
      appState.nodes.forEach((n) => { n.latencyMs = 80 + Math.floor(Math.random() * 130); });
      return { state: appState, runtime };
    }
    if (action === "toggleGroupCollapse") {
      const g = appState.groups.find((x) => x.id === payload.groupId);
      if (g) g.collapsed = !g.collapsed;
      return { state: appState };
    }
    if (action === "updateSettings") {
      appState.settings = { ...payload };
      return { state: appState, runtime, ok: true };
    }
    if (action === "copyText") {
      navigator.clipboard?.writeText(payload.text).catch(() => {});
      return { copied: true };
    }
    if (action === "getShareInfo") {
      const n = appState.nodes.find((x) => x.id === payload.nodeId) || appState.nodes[0];
      return { uri: `vless://${n.uuid}@${n.address}:${n.port}?security=${n.security}#${encodeURIComponent(n.remarks)}`, qrDataUri: "", singBoxJson: "{\n  \"type\": \"vless\"\n}", remarks: n.remarks };
    }
    if (action === "getDiagnostics") {
      return { logs: ["[11:02:10] INFO sing-box started (v1.14.7)", "[11:02:10] INFO inbound/mixed[mixed-in]: tcp server started at 127.0.0.1:2080"], proxyEnabled: runtime.connected, proxyServer: "127.0.0.1:2080", isAdmin: false, runtime };
    }
    return { state: appState, runtime, ok: true, message: "Preview mode active" };
  }

  // --- Init ---
  (async function bootstrap() {
    try {
      const snap = await callHost("getInitialState");
      if (snap.state) appState = snap.state;
      if (snap.runtime) runtime = snap.runtime;
    } catch (err) {
      showToast(err.message);
    }
    renderAll();
  })();
})();
