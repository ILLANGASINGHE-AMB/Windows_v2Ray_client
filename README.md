# Windows V2Ray / VLESS Client

<p align="center">
  <strong>A standalone, single-file Windows VLESS &amp; universal proxy desktop client with an embedded <code>sing-box</code> core and modern dark UI.</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20(x64)-0A84FF?style=flat-square" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-10.0%20Self--Contained-512BD4?style=flat-square" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Core-sing--box%201.14.7-26C958?style=flat-square" alt="sing-box 1.14.7" />
  <img src="https://img.shields.io/badge/Portable-Single%20.exe-orange?style=flat-square" alt="Single EXE" />
</p>

---

## Overview

**Windows V2Ray Client** is a lightweight, portable desktop proxy application built to run out of the box as a **single `.exe` file** (`dist/V2RayClient.exe`) with **zero installation** and **no external runtime dependencies**.

It embeds the official `sing-box` core directly inside the executable, manages the Windows System Proxy and optional full-system Wintun VPN (`TUN`) mode, and supports `VLESS` (`REALITY`, `XTLS-Vision`, `TLS`, `WS`, `gRPC`, `HTTPUpgrade`) alongside `VMess`, `Trojan`, `Shadowsocks`, `Hysteria2`, and `TUIC`.

---

## Screenshots

| Home | Configs | Settings |
| :---: | :---: | :---: |
| ![Home](./screenshots/home.jpeg) | ![Configs](./screenshots/configs.jpeg) | ![Settings](./screenshots/settings.jpeg) |

| Add Config | QR Scan & Quick Import |
| :---: | :---: |
| ![Add Config](./screenshots/add-config.jpeg) | ![QR Scan](./screenshots/qr-scan.jpeg) |

---

## Quick Start (End Users)

1. Download **[`dist/V2RayClient.exe`](./dist/V2RayClient.exe)** onto any Windows 10 or Windows 11 (64-bit) PC.
2. Double-click **`V2RayClient.exe`** — no installer, `.NET` setup, or separate `sing-box.exe` download is needed.
3. Open the **Configs** tab, click **`+` → Import from Clipboard** (with any `vless://` link or subscription URL copied) or scan a QR code on your screen.
4. Click **Tap To Connect** on the bottom dock.

> **Note:** On first launch, `V2RayClient.exe` automatically unpacks its embedded `sing-box` engine into `%LOCALAPPDATA%\V2RayClient\bin\` and stores your profiles in `%LOCALAPPDATA%\V2RayClient\state.json`, keeping your Desktop or Downloads folder clean.

---

## Key Features

### One-Tap Connection & Telemetry (`Home`)
- **Live Core Metrics:** Real-time memory usage (`MB`), cumulative upload/download bytes, and live transfer speeds streamed over the local Clash WebSocket API.
- **Real Exit Country Flag & IP Masking:** Detects the live tunnel's exit country via geo-IP lookup (`ipwho.is` / `ip-api.com` with direct-IP fallback), renders crisp flags on Windows via an embedded Twemoji flag font, and masks active server IPs on screen (`56.1****1.32 🇸🇬`) with click-to-reveal toggle.
- **Tunnel Health Watchdog & Auto-Failover:** Runs an initial reachability probe ~1.8s after connecting, then tests live end-to-end tunnel traffic every **20 seconds** by default (configurable 15–60s in *Settings → Speed Test Settings*) using dual HTTP `204` endpoints.
- **Clear Unreachable State & Recovery:** On repeated probe failures, displays a **Server unreachable** banner (with a **Retry Now** button), switches the dock and status row to an amber/red unreachable state, and automatically fails over to the lowest-latency reachable backup server (or reconnects when back online) with in-app and Windows System Tray notifications.
- **Smart Connect:** Automatically benchmarks servers and connects to the lowest-latency node.
- **Sleep & Wake Handling:** Listens to Windows power events (`PowerModes.Suspend` / `PowerModes.Resume`) to disconnect on sleep (when *Stop on sleep* is enabled) and verify/recover tunnel connectivity on wake.

### Multi-Protocol & Subscription Management (`Configs`)
- **First-Class VLESS Support:**
  - `REALITY` (`pbk`, `sid`, `spx`), `XTLS-Vision` (`xtls-rprx-vision`), `TLS`, and `uTLS` browser fingerprints (`chrome`, `firefox`, `safari`, `ios`, `random`)
  - Transports: `TCP` (raw & HTTP header), `WebSocket` (including automatic `?ed=2048` Cloudflare early-data handling), `gRPC`, `HTTP/2`, `HTTPUpgrade`, and `QUIC`
  - Full IPv4 and IPv6 (`[2001:db8::1]:443`) endpoint support
- **Additional Protocols:** `vmess://` (Base64 JSON & URL formats), `trojan://`, `ss://` (SIP002 & Shadowsocks 2022), `hy2://` / `hysteria2://`, and `tuic://`.
- **Remote Subscriptions:**
  - Parses Base64 and plaintext subscription feeds
  - Displays bandwidth usage bars from `Subscription-Userinfo` headers (`upload`, `download`, `total`, `expire`)
  - Sends optional `x-hwid` device headers for HWID-bound subscription panels
- **Built-in QR Tools:**
  - **Scan QR on Screen:** Captures monitors directly to import visible `vless://` QR codes
  - **Import QR Image / Config File:** Supports `.png`, `.jpg`, `.webp`, `.bmp`, `.txt`, and `.json`
  - **Share Modal:** Generates scannable QR codes, canonical `vless://` URIs, and raw `sing-box` JSON configs
- **Concurrent Latency Testing:** Fast multi-threaded `Ping All`, per-group ping, and real end-to-end HTTP `204` tunnel latency check (`Tap to ping!`).

### Windows Integration & Safety (`Settings`)
- **3 Tunnel Modes:**
  1. **System Proxy (Default):** Configures `HKCU\...\Internet Settings` + WinInet `InternetSetOption` refresh instantly **without requiring Administrator rights**.
  2. **TUN Mode (Full VPN):** Routes all system TCP/UDP traffic via `sing-box`'s built-in Wintun stack (`system`, `mixed`, or `gvisor`), with automatic one-click UAC elevation prompt when needed.
  3. **Local Proxy Only:** Exposes local Mixed HTTP/SOCKS5 proxy (`127.0.0.1:2080`) without modifying Windows proxy settings.
- **Crash-Safe Proxy & Process Cleanup:**
  - Attaches `sing-box.exe` to a Windows **Job Object** (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) so the OS kernel guarantees zero orphan proxy processes even if `V2RayClient.exe` is force-killed.
  - Automatically restarts or fails over if `sing-box.exe` exits unexpectedly during an active session.
  - Restores Windows System Proxy settings automatically on exit, Windows logoff/shutdown, unhandled exceptions, and stale startup recovery.
- **DNS & Routing Controls:**
  - **DNS Modes:** `DoU` (UDP), `DoH` (HTTPS), `DoT` (TLS), and `FakeIP` with Cloudflare, Google, and Quad9 presets.
  - **Routing Rules:** `Bypass LAN & Private`, `Global`, `Bypass LAN + Block Ads`, plus custom Direct, Proxy, and Blocked domains/CIDRs.
- **DPI Circumvention & Diagnostics:**
  - Optional **TLS Record Fragment**, **h2mux Multiplexing**, and **Traffic Sniffing**
  - Live scrolling core log viewer and one-click emergency **Reset Windows Proxy** button
  - System Tray (`NotifyIcon`) integration, single-instance window activation, *Always on Top*, and *Launch at Windows Startup*

---

## Resilience & Error Handling

| Scenario | Behavior |
|---|---|
| **Invalid config or core startup failure** | Validated with `sing-box check` before launch; displays the exact error toast and logs full output in *Diagnostics*. |
| **Server unreachable at connect or mid-session** | Detected by the tunnel watchdog (initial probe at ~1.8s, then every 15–60s with a 5s confirmation retry). Marks the server `Timeout`, shows the **Server unreachable** banner & red/amber dock state, and triggers auto-failover if enabled. |
| **Backup server available** | Pings candidate nodes (with a 90s anti-loop cooldown on recently failed servers), switches automatically to the lowest-latency live server, and sends in-app + Windows System Tray notifications. |
| **Single server or local network drop** | Re-initializes cleanly without green flickering, keeps the **Server unreachable** state visible with a **Retry Now** button, probes on schedule, and notifies **Connection Restored** as soon as connectivity returns. |
| **Unexpected core crash / sleep / shutdown** | Auto-recovers from unexpected `sing-box.exe` exits; cleans up Windows System Proxy on app exit, sleep, logoff, shutdown, or stale startup recovery. |

---

## Architecture

```mermaid
flowchart LR
    UI["Embedded Dark UI<br/>(WebView2 HTML/CSS/JS)"] <-->|JSON RPC & Events| Host["C# .NET 10 WinForms Host<br/>(MainForm + System Tray)"]
    Host --> Codec["ShareLinkCodec &<br/>Subscription Service"]
    Host --> Builder["SingBoxConfigBuilder<br/>(sing-box 1.14 Schema)"]
    Host --> WinSys["WindowsSystemHelper<br/>(WinInet Proxy, DWM, JobObject)"]
    Host <-->|Process + Clash WS API| Core["Embedded sing-box.exe<br/>(System Proxy / Wintun VPN)"]
```

### Project Structure

```text
├── dist/
│   └── V2RayClient.exe                # Prebuilt standalone Windows x64 executable
├── src/V2RayClient/
│   ├── Assets/app.ico                 # Multi-resolution Windows application icon
│   ├── EmbeddedCore/                  # Bundled sing-box 1.14.7 Windows x64 archive & manifest
│   ├── Models/AppModels.cs            # Proxy node, subscription, settings & telemetry DTOs
│   ├── Services/
│   │   ├── AppPaths.cs                # %LOCALAPPDATA%\V2RayClient storage & core self-extractor
│   │   ├── QrHelper.cs                # Screen/file QR scanner (ZXing) & QR generator (QRCoder)
│   │   ├── ShareLinkCodec.cs          # URI parser & exporter (VLESS, VMess, Trojan, SS, Hy2, TUIC)
│   │   ├── SingBoxConfigBuilder.cs    # Validated sing-box 1.14 JSON configuration builder
│   │   ├── StateStore.cs              # Atomic JSON state persistence
│   │   ├── SubscriptionAndPingService.cs # HWID subscription fetcher, geo-IP lookup & tunnel health probes
│   │   ├── TunnelEngine.cs            # Process supervisor, health watchdog & Clash WebSocket telemetry
│   │   └── WindowsSystemHelper.cs     # WinInet registry proxy, JobObject, UAC & DWM APIs
│   ├── UI/                            # Embedded dark UI (index.html, styles.css, app.js, TwemojiCountryFlags.woff2)
│   ├── MainForm.cs                    # WinForms + WebView2 host, RPC router, failover coordinator & System Tray
│   ├── Program.cs                     # Single-instance mutex & entrypoint
│   ├── app.manifest                   # Windows 10/11 compatibility & asInvoker manifest
│   └── V2RayClient.csproj             # Self-contained single-file publish configuration
├── build-windows.bat                  # One-step build script for Windows
└── build-windows.sh                   # Cross-compile script for macOS / Linux
```

---

## Building from Source

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (supports building on Windows, macOS, or Linux via `EnableWindowsTargeting`)

### Build on Windows
```bat
build-windows.bat
```

### Cross-Compile on macOS / Linux
```bash
./build-windows.sh
```

Both scripts output the self-contained single-file executable to `dist/V2RayClient.exe`.

---

## Acknowledgements

- **[SagerNet/sing-box](https://github.com/SagerNet/sing-box):** Universal proxy platform embedded as the tunnel core (GPLv3 — license included inside the extracted core bundle).
- **[Twemoji](https://github.com/jdecked/twemoji) country flags** (CC-BY 4.0) via [country-flag-emoji-polyfill](https://github.com/talkjs/country-flag-emoji-polyfill) (MIT): renders flag emoji correctly on Windows.
- Server country is detected on connect using the free [ipwho.is](https://ipwho.is) geo-IP service.
