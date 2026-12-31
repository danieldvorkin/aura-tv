# Changelog

All notable changes to **Aura TV** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [1.6.0] — 2026

### Added
- **Highest-Resolution Streaming Engine:**
  - Strips the `"Microsoft Edge WebView2"` brand from `Sec-CH-UA` / `navigator.userAgentData` via Chrome DevTools Protocol (`Emulation.setUserAgentOverride`) so streaming CDNs see genuine desktop Microsoft Edge while preserving hardware **PlayReady SL3000 4K HDR**.
  - Automatic maximum-quality enforcement for **YouTube** (up to 4K60 HDR, skipping ads and respecting manual picks in `.ytp-quality-menu`), **Twitch** (Source / `chunked`), **HLS.js** (`capLevelToPlayerSize = false`, 50 Mbps initial ABR estimate), and **Video.js / VHS** players.
  - **Native 100% Pixel Zoom During Video:** Preserves enlarged 4K browsing menu zoom on catalogs and automatically switches to native `1:1` pixels during full-viewport unmuted video playback (with wide hysteresis to prevent oscillation).
  - **Live Decoded Resolution HUD Badge:** Real-time `4K UHD`, `1440p QHD`, `1080p HD`, and `720p HD` badge in the Stream Bar and Control Center, paired with a 1-click **Max Quality** button.
  - **Live PlayReady SL3000 & 4K Codec Readiness Probe:** Built into **Settings → System & DRM**, checking `com.microsoft.playready.recommendation.3000`, HEVC, AV1, VP9, Dolby Digital+ (`ec-3`), and Windows HDR status live, plus a 1-click `edge://media-internals` button.
- **App-Only Per-Process Audio Routing Hardening:**
  - Routes **only** Aura TV's owned WebView2 audio and MediaFoundation processes via `Windows.Media.Internal.AudioPolicyConfig` (`IAudioPolicyConfigFactory`, supporting both Windows 11 21H2+ and Windows 10 downlevel IIDs) using `.NET 8`-safe raw `HSTRING` P/Invokes — never altering Windows' global default audio device.
  - Automatically syncs newly spawned WebView2 child processes via `ProcessInfosChanged`, captures pre-existing routes, and cleanly restores them on exit, tray park, and Windows sign-out/shutdown.
  - Lock-free atomic audio snapshots and off-lock COM teardown to eliminate audio callback deadlocks.

### Fixed
- **Rock-Solid Play / Pause & Focus Preservation:**
  - Applied Win32 `WS_EX_NOACTIVATE` to non-modal stream bars and floating escape pills so clicking or revealing controls never steals keyboard focus from video players.
  - Removed redundant `WM_APPCOMMAND` media-key interception so hardware media keys pass cleanly to Windows SMTC / WebView2 without double-toggle races.
  - Upgraded Shadow-DOM and same-origin iframe media tracking (plus trusted CDP `Space` fallback) for Xbox controller `X` play/pause across Disney+, Apple TV+, Netflix, Prime Video, Spotify, and YouTube.
  - Added a `1.5s` playback pause debounce to keep DWM DirectFlip / MPO stable during brief buffering or seeking.

---

## [1.5.0]

### Added
- **38 Built-In Streaming Services Catalog (`CatalogVersion = 2`):** Expanded from core services to 38 built-in platforms with bespoke vector tiles across **Essentials**, **Canadian TV** (**STACKTV**, **Crave**, **Citytv+**, **CBC Gem**, **ICI TOU.TV**), **Live Sports** (**Sportsnet+**, **TSN**, **DAZN**, **Fubo**, **F1 TV**, **NBA League Pass**, **MLB.TV**), **Entertainment & Music** (**Max**, **Paramount+**, **discovery+**, **AMC+**, **BritBox**, **Hayu**, **Shudder**, **MUBI**, **Criterion Channel**, **Acorn TV**, **Crunchyroll**, **Dropout**, **Nebula**, **Plex**, **Spotify**, **Apple Music**, **Twitch**), and **Free & Library** (**Tubi**, **Pluto TV**, **Kanopy**, **NFB**).
- **Custom Apps Presets & In-Place Editing:** One-click presets for **Jellyfin**, **Emby**, **Hoopla**, **Rakuten Viki**, and **Vimeo**, plus editing any custom app in place.
- **Built-In Desktop "Connect Account" Hub:** Dedicated `ConnectAccountWindow` supporting password managers, `Ctrl+V`, Back/Reload, OAuth/2FA popups, and `AccountAuthVerifier` with strict member-only cookie and locale-aware post-login verification (zero false positives from guest cookies).
- **Per-Service Complete Sign-Out:** Clears cookies, `local_storage`, `indexeddb`, `cache_storage`, and `service_workers` per origin via CDP `Storage.clearDataForOrigin`.

---

## [1.4.0]

### Added
- **Never-Trapped Over-Video Exit Controls:** Always-reachable frosted `‹ Aura Home | Controls | Exit` pill while browsing or signing in (auto-hides during active full-viewport video playback), `DownOnly` auto-scaling Stream Bar that never clips on small windows or 4K@300% DPI, and a host-native `100ms` top-edge/corner cursor detector with stacked-monitor awareness.
- **System Tray Park & Silent Startup (`--tray`):** Zero-dependency Win32 `Shell_NotifyIconW` tray icon (survives `explorer.exe` restarts), `Ctrl+Shift+T` shortcut, off-screen zero-flash `--tray` startup, and Windows `HKCU\...\Run` auto-start toggle.
- **Host-Managed OLED Sleep Timer:** `15m`, `30m`, `60m`, `90m`, and `2h` presets with a 1-minute warning toast that continues ticking reliably even while Home WebView is suspended during a movie.
- **Live Network Monitor:** Physical NIC status tracking (Ethernet / Wi-Fi / Offline) filtering out virtual Hyper-V, WSL, VMware, VirtualBox, and Tailscale adapters.

---

## [1.3.0]

### Added
- **Zero-Idle Background Suspension:** Automatic `CoreWebView2.TrySuspendAsync()` for hidden Home UI and up to 4 warm background streaming sessions, resuming instantly on demand.
- **Household Profiles Manager:** Create, edit, and delete household profiles, each keeping its own Top Dock pins, Up Next watchlist, and recent apps.
- **Per-Service 4K Web Zoom (`75%–175%`):** Global default zoom plus per-service overrides adjustable via `Ctrl+` / `Ctrl-` / `Ctrl+0`, Control Center, Settings, or the Tile Quick Menu.
- **Right-Click / `Shift+F10` Frosted Tile Quick Menu:** Quick access to Connect Account, Zoom, Pin/Unpin, Reorder, Edit Custom App, and Sign Out directly from the Home Screen.

---

## [1.2.0]

### Added
- **Xbox / XInput Controller Engine:** Multi-slot (`0–3`) auto-detection, radial deadzone with hysteresis, foreground-only adaptive polling (`16ms` active / `500ms` idle), long-press `B` Home jump, double-tap `View` App Switcher, `LB`/`RB` volume control, and full Control Center gamepad navigation.
- **Slide-Over Liquid Glass Control Center:** Unified `Ctrl+Shift+C` drawer available both on Home and over live video streams (`OverlayWindow`).
- **OLED Blackout Curtain & Ambient Aerial Screensaver:** Pure black (`#000000`) OLED sleep curtain and 4 curated slow-drifting Aerial scenes (Orbital Aurora, Big Sur Coast, Patagonia, Tokyo Skyline).
- **Hardware EDID Display Targeting:** `QueryDisplayConfig` `MonitorDevicePath` tracking and automatic reconnection on `WM_DISPLAYCHANGE`, plus mixed-DPI physical `SetWindowPos` overlay sync.

---

## [1.1.0]

### Added
- **Warm Multi-Session App Switcher (`Ctrl+Tab`):** Keep up to 4 streaming apps warm simultaneously with instant switching and auto-pause/mute when returning Home.
- **Dark-Themed OAuth & 2FA Popup Windows (`AuthPopupWindow`):** Seamless login flows for Apple ID, Google, Bell Media, Rogers, and Disney provider SSO.
- **Up Next Watchlist & Universal Search:** Save any active stream to Up Next (`+ Up Next`) with cleaned page titles, and search across direct and SPA streaming services.
- **First-Run TV Setup Wizard & Single-Instance Enforcement:** Guided display/audio setup on multi-monitor PCs plus named Win32 mutex/event wake behavior.

---

## [1.0.0]

### Added
- Initial release of **Aura TV** — native **.NET 8 WPF** + **Microsoft Edge WebView2** living-room streaming hub with an **Apple TV (tvOS Liquid Glass)** React + TypeScript interface, embedded single-file `wwwroot.zip` delivery, PlayReady + Widevine DRM support, and portable `AuraTV.exe` publishing.
