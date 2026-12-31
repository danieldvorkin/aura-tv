<div align="center">

<img src="docs/images/hero-banner.png" alt="Aura TV — Apple TV Experience for Windows HDMI TVs" width="100%" />

# Aura TV

### The Apple TV (tvOS 26 Liquid Glass) Living-Room Streaming Hub for Windows HDMI TVs

**38 built-in streaming services · Hardware PlayReady SL3000 4K HDR · App-only HDMI TV audio routing · Single-file portable `.exe` · Xbox gamepad ready**

[![Release v1.6.0](https://img.shields.io/badge/release-v1.6.0-38BDF8?style=for-the-badge&logo=github&logoColor=white)](https://github.com/danieldvorkin/aura-tv/releases/latest)
[![Windows 10/11 x64](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white)](#installation)
[![.NET 8 WPF + WebView2](https://img.shields.io/badge/.NET%208%20WPF-WebView2-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](#architecture)
[![38 Built-In Services](https://img.shields.io/badge/services-38%20built--in-A855F7?style=for-the-badge)](#38-built-in-streaming-services--custom-apps)
[![PlayReady SL3000 4K](https://img.shields.io/badge/DRM-PlayReady%20SL3000%204K-22C55E?style=for-the-badge)](#4k-hdr-readiness-checklist)
[![MIT License](https://img.shields.io/badge/license-MIT-F59E0B?style=for-the-badge)](LICENSE)

<br />

**[⬇ Download AuraTV.exe (v1.6.0)](https://github.com/danieldvorkin/aura-tv/releases/latest)**

<sub>Portable single-file Windows x64 executable · No installer required · Uses Windows' built-in Evergreen WebView2 Runtime</sub>

<br />

[Visual Showcase](#visual-showcase) · [Why Aura TV?](#why-aura-tv) · [Features](#standout-features-v160) · [38 Services](#38-built-in-streaming-services--custom-apps) · [Architecture](#architecture) · [Controls](#controls--shortcuts) · [Installation](#installation) · [4K HDR Checklist](#4k-hdr-readiness-checklist)

</div>

---

**Aura TV** turns any Windows 10/11 PC connected to a wall-mounted HDMI TV into a genuine 10-foot living-room streaming appliance. Built on **native .NET 8 WPF** and **Evergreen Microsoft Edge WebView2** paired with a **React 19 Liquid Glass UI**, Aura TV delivers hardware-backed **PlayReady SL3000 4K HDR** playback, **app-only per-process HDMI audio routing** (so your desktop headphones, Discord, and games stay completely untouched), **zero-idle tab suspension**, and full **Xbox controller / remote / keyboard** navigation — all packaged inside a single portable `AuraTV.exe`.

---

## Visual Showcase

<table>
  <tr>
    <td width="50%">
      <img src="docs/images/screen-home.png" alt="Aura TV Home Screen with Top Shelf Hero and Liquid Glass Top Dock" width="100%" />
      <br />
      <strong>tvOS 26 Liquid Glass Home Screen</strong> — Two-layer crossfading Top Shelf spotlight, frosted Top Dock, 6-column 3D parallax app tiles, and instant Tray/Exit controls.
    </td>
    <td width="50%">
      <img src="docs/images/screen-services.png" alt="Aura TV Services Hub showing 38 Built-In Streaming Services" width="100%" />
      <br />
      <strong>38 Built-In Services &amp; Custom Apps</strong> — Bespoke vector tiles organized across Essentials, Canadian TV, Live Sports, Entertainment &amp; Music, Free &amp; Library, plus Custom Apps.
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/images/screen-control-center.png" alt="Aura TV Slide-Over Liquid Glass Control Center" width="100%" />
      <br />
      <strong>Slide-Over Liquid Glass Control Center</strong> — Household profiles, app-only audio routing &amp; volume, OLED Sleep Timer, HDMI display picker, and running streams from anywhere (<kbd>Ctrl+Shift+C</kbd> or Gamepad <kbd>Y</kbd>).
    </td>
    <td width="50%">
      <img src="docs/images/screen-settings-audio.png" alt="Aura TV App-Only HDMI TV Audio Routing Settings" width="100%" />
      <br />
      <strong>App-Only HDMI TV Audio Routing</strong> — Send only Aura TV's sound to your living-room TV via Windows' native per-app audio policy while keeping your global PC output untouched.
    </td>
  </tr>
</table>

---

## Why Aura TV?

Most HTPC launchers are either Electron wrappers that break 4K DRM, or ordinary browser tabs that steal desktop audio, burn CPU in the background, and trap you inside fullscreen video players without a remote-friendly way out.

| Capability | Aura TV (Native .NET 8 WPF + WebView2) | Electron Wrappers | Plain Desktop Browser |
| :--- | :---: | :---: | :---: |
| **Hardware PlayReady SL3000 (4K HDR) + Widevine** | Native via Windows Evergreen Edge WebView2 | Missing PlayReady SL3000 & Widevine CDM out of the box | Edge only (manual fullscreen & tab juggling) |
| **App-Only Per-Process HDMI Audio Routing** | Built-in (`AudioPolicyConfig`) — global Windows audio untouched | Changes global default or requires manual Windows Mixer | Manual Windows Volume Mixer per browser profile |
| **Zero-Idle Background Suspension** | Automatic `CoreWebView2.TrySuspendAsync()` for Home & background apps | Multiple Chromium renderers idle in RAM/GPU | Open streaming tabs keep burning CPU/GPU |
| **DirectFlip / MPO & Never-Trapped Exit Controls** | `WS_EX_NOACTIVATE` overlay hides cleanly during playback; instant edge/Esc/Gamepad reveal | Standard web overlays break DirectFlip or steal focus | Browser chrome fights fullscreen video players |
| **True 10-Foot Living-Room UI & Xbox Gamepad** | tvOS 26 Liquid Glass, XInput multi-slot controller, Aerials, OLED Sleep | Desktop-first or DIY skins | Mouse & keyboard only |
| **Distribution & Footprint** | Single portable `AuraTV.exe` (uses OS Evergreen WebView2) | Bundles full Chromium + Node runtime per install | Separate browser profile & bookmarks |

---

## Standout Features (v1.6.0)

### App-Only Per-Process Audio Routing (Global Windows Sound Untouched)
Route **only Aura TV** — including spawned 4K PlayReady `MediaFoundationServiceBroker` and HTML5 WebView2 audio processes — directly to your HDMI wall TV speakers using Windows 10/11's native `Windows.Media.Internal.AudioPolicyConfig` (`IAudioPolicyConfigFactory`) via `.NET 8`-safe raw `HSTRING` P/Invokes:
- Your global Windows default audio device (desk studio monitors, headphones, Discord, games) is **never modified**.
- Automatically binds newly spawned WebView2 media/audio child processes via `ProcessInfosChanged`, and re-applies your HDMI TV audio route `1.5s` after TV power-on / `WM_DISPLAYCHANGE`.
- Aura TV's volume slider, mute toggle, and Xbox controller `LB` / `RB` adjust **exclusively** your chosen TV endpoint via WASAPI `IAudioEndpointVolume`.
- Cleanly restores any prior WebView2 audio route when parked in the System Tray, closed, or during Windows shutdown.

### Maximum Resolution & Quality Engine + Live HUD
- **Genuine Desktop Microsoft Edge Identity:** Strips the embedded `"Microsoft Edge WebView2"` brand from `Sec-CH-UA` / `navigator.userAgentData` via Chrome DevTools Protocol (`Emulation.setUserAgentOverride`), so streaming platforms deliver full desktop Microsoft Edge quality tiers with hardware **PlayReady SL3000 4K HDR**, HEVC, AV1, VP9, and Dolby Digital+ (`ec-3`).
- **Auto-Max Player Quality:** Automatically locks **YouTube** to the highest available stream (up to **4K60 HDR**, skipping ads and respecting manual quality picks inside `.ytp-quality-menu`), pre-seeds **Twitch** to **Source** (`chunked`), patches **HLS.js** (`capLevelToPlayerSize = false`, 50 Mbps initial ABR estimate), and selects top bitrate levels on **Video.js / VHS** players.
- **Native 1:1 Pixel Zoom During Video:** Keep enlarged menu zoom (e.g., `125%` or `140%`) while browsing 4K TV catalogs, then automatically switch to crisp **100% native pixels** when full-viewport unmuted video plays (with wide enter/exit hysteresis so menu zoom never caps ABR resolution and muted browse trailers never cause flicker).
- **Live Quality HUD & 1-Click Max Quality:** Displays a color-coded decoded resolution pill (**`4K UHD`**, **`1440p QHD`**, **`1080p HD`**, **`720p HD`**) in the Stream Bar & Control Center alongside a **Max Quality** button.
- **Built-In 4K & PlayReady SL3000 Readiness Probe:** Open **Settings → System & DRM** to check live PlayReady SL3000 hardware security, HEVC/AV1/VP9/Dolby Digital+ decoders, Windows HDR status, and 1-click `edge://media-internals` diagnostics.

### 38 Built-In Streaming Services + Custom Apps
All 38 services include handcrafted vector artwork, custom hero backdrops, ambient tile glow, and deep search support (where available):

| Category | Built-In Services |
| :--- | :--- |
| **Essentials (5)** | Apple TV+, Netflix, Disney+, Prime Video, YouTube *(with optional `youtube.com/tv` Leanback Mode)* |
| **Canadian TV (5)** | Crave *(HBO / CTV / Starz)*, STACKTV *(Global TV + 16 Corus networks)*, Citytv+, CBC Gem, ICI TOU.TV |
| **Live Sports (7)** | Sportsnet+, TSN, DAZN, Fubo, F1 TV, NBA League Pass, MLB.TV |
| **Entertainment & Music (17)** | Max, Paramount+, discovery+, AMC+, BritBox, Hayu, Shudder, MUBI, Criterion Channel, Acorn TV, Crunchyroll, Dropout, Nebula, Plex, Spotify, Apple Music, Twitch |
| **Free & Library (4)** | Tubi, Pluto TV, Kanopy, NFB *(National Film Board of Canada)* |
| **Custom Apps (Unlimited)** | Add any streaming site or self-hosted server with 1-click presets for **Jellyfin**, **Emby**, **Hoopla**, **Rakuten Viki**, and **Vimeo** — complete with custom URL, `{q}` search template, monogram, and accent color |

### Built-In Desktop "Connect Account" Hub (Zero False Positives)
- Open **Settings → Accounts & Profiles** (or right-click any Home tile) and click **Connect Account** to sign in inside a clean, standard desktop window with full **password manager**, right-click paste, `Ctrl+C`/`Ctrl+V`, Back/Reload, and dark-themed **OAuth / SSO / 2FA popup** support (Apple ID, Google, Bell Media, Rogers, Disney, and more).
- `AccountAuthVerifier` uses locale-aware login-wall detection (`/en-ca`, `/fr-ca`, etc.) and strict member-only auth verification — never fooled by logged-out visitor cookies (such as Netflix's guest `SecureNetflixId`).
- Per-service **Disconnect** cleanly wipes cookies **and** `local_storage`, `indexeddb`, `cache_storage`, and `service_workers` via CDP `Storage.clearDataForOrigin`.

### Never-Trapped Over-Video Exit Controls & DirectFlip Preservation
- **Focus-Preserving `WS_EX_NOACTIVATE` Overlay:** Aura TV's floating controls live in a separate transparent WPF `OverlayWindow` synced to exact physical pixel bounds via Win32 `SetWindowPos` (immune to mixed-DPI scaling skew) and marked `WS_EX_NOACTIVATE` so controls **never** steal keyboard focus from HTML5 video players.
- **Always-Reachable Floating Pill:** While browsing catalogs, picking profiles, or signing in, a compact frosted **`‹ Aura Home | Controls | Exit`** pill stays docked at top-center — and automatically hides during active full-viewport playback (with a `1.5s` pause debounce) so Windows DWM DirectFlip / Multi-Plane Overlay (MPO) stays engaged and OLED TVs remain spotless.
- **Instant Reveal & Auto-Scaling Stream Bar:** Move your cursor to the top edge or top-left/top-right corners (via a host-native `100ms` cursor detector that works even over stacked monitors and cross-origin iframes), tap `Esc`, or press Gamepad `B` anytime to reveal the full auto-scaling (`DownOnly` Viewbox) Stream Bar with **Aura Home**, **Back**, **Reload**, **Quality Badge**, **+ Up Next**, **Apps**, **Display**, **Controls**, **Close App**, **Tray**, and **Exit**.
- **Rock-Solid Play / Pause:** Native Windows SMTC hardware media keys pass cleanly through to WebView2 (zero double-toggle races), while Xbox `X` uses Shadow-DOM & same-origin iframe media tracking (plus trusted CDP `Space` fallback for cross-origin players).

### Living-Room Polish
- **Zero-Idle Background Suspension:** Keeps up to **4 warm streaming sessions** for instant switching (`Ctrl+Tab`), while automatically pausing and suspending hidden streaming tabs and the Home WebView (`CoreWebView2.TrySuspendAsync()`) to eliminate background CPU/GPU drain.
- **System Tray Park & Silent Startup:** Park quietly in the Windows System Tray (`Ctrl+Shift+T`) or boot silently with `--tray` (stored cleanly in `HKCU\...\Run`, zero visual flash, zero-dependency Win32 `Shell_NotifyIconW` icon that survives `explorer.exe` restarts). Single-instance enforcement automatically wakes and focuses your existing window.
- **Hardware EDID HDMI Display Targeting:** Uses Windows `QueryDisplayConfig` hardware monitor device paths so your HDMI Wall TV is remembered across reboots and automatically reconnected on `WM_DISPLAYCHANGE`.
- **OLED Blackout, Sleep Timer & Aerials:** One-click pure `#000000` OLED Blackout sleep curtain, host-managed Sleep Timer (`15m–2h` with a 1-minute warning toast that runs even while Home is suspended), and 4 slow-drifting Ambient Aerial screensaver scenes.
- **Household Profiles & Per-Service 4K Web Zoom:** Separate Top Dock pins, Up Next watchlists, and recent app lists per profile, plus per-service zoom overrides (`75%–175%`) adjustable via `Ctrl+` / `Ctrl-` / `Ctrl+0`, Control Center, or the Right-Click / `Shift+F10` Tile Quick Menu.
- **Smart Xbox / XInput Controller Support:** Automatically tracks active input across XInput slots `0–3` (so virtual controllers or racing wheels on slot 0 never block your living-room gamepad), with radial deadzone hysteresis and foreground-only polling.

---

## Architecture

```mermaid
flowchart LR
    User["Living-Room Inputs (Keyboard / Mouse / Remote / Xbox XInput)"] --> Host["Native .NET 8 WPF Host (MainWindow + Win32 Interop)"]

    subgraph NativeServices["Native Windows Services (C# / Win32 / COM)"]
        Audio["AudioService (AudioPolicyConfig App-Only Routing + WASAPI)"]
        Display["DisplayService (QueryDisplayConfig EDID + Mixed-DPI Bounds)"]
        Gamepad["GamepadService (XInput Slots 0-3 + CDP Key Dispatch)"]
        Auth["AccountAuthVerifier (Strict Cookies + Locale Login-Wall Check)"]
        Lifecycle["TrayService + SleepService + NetworkService + SettingsStore"]
    end

    Host <--> Audio
    Host <--> Display
    Host <--> Gamepad
    Host <--> Auth
    Host <--> Lifecycle

    Host -->|"Embedded wwwroot.zip (app.auratv.local)"| HomeWV["Home WebView2 (React 19 + TypeScript Liquid Glass UI)"]
    Host -->|"WS_EX_NOACTIVATE Physical Sync"| Overlay["OverlayWindow (Floating Pill, Stream Bar, Control Center, OLED Blackout)"]
    Host -->|"Up to 4 Warm Sessions + TrySuspendAsync"| StreamWV["Streaming WebView2 Pool (Desktop Edge Client Hints + PlayReady SL3000)"]
    Host -->|"User-Initiated OAuth / 2FA"| Popups["ConnectAccountWindow + AuthPopupWindow"]
    Audio -->|"Per-PID Audio Policy"| StreamWV
    StreamWV -->|"Top-Frame Quality + Playback Bridge"| Host
```

---

## Controls & Shortcuts

| Action | Keyboard / Mouse / Remote | Xbox / XInput Controller |
| :--- | :--- | :--- |
| **Navigate & Select** | Arrow Keys + `Enter` *(or Mouse)* | D-Pad / Left Stick + `A` |
| **Tile Quick Menu** *(Connect, Zoom, Pin, Sign Out)* | Right-Click or `Shift + F10` | — |
| **Back / Close Drawer or Modal** | `Esc` | `B` |
| **Reveal Controls Over Fullscreen Video** | Move mouse to top edge or top-left/top-right corners, or tap `Esc` | Tap `B` |
| **Return to Aura Home** *(from any stream)* | Click **`‹ Aura Home`**, double-tap `Esc`, `Alt + Home`, `Ctrl + Shift + H`, or `Browser Home` | `View` (Back) or Hold `B` (`0.7s`) |
| **Open Control Center** *(Audio, Quality, Sleep, Zoom, TV)* | `Ctrl + Shift + C` | `Y` or `Menu` (Start) |
| **App Switcher** *(switch up to 4 warm streams)* | `Ctrl + Tab` | Double-tap `View` |
| **Switch to Next Display / HDMI TV** | `Ctrl + Shift + M` | — |
| **Park Quietly in Windows System Tray** | `Ctrl + Shift + T` | — |
| **Zoom Active Streaming Site** (`75%–175%`) | `Ctrl +` / `Ctrl -` / `Ctrl + 0` | Control Center → Stream Page Zoom |
| **Toggle Borderless Fullscreen** | `F11` or `Alt + Enter` | — |
| **Play / Pause Active Stream** | `Space` or Hardware Media Play/Pause | `X` |
| **Volume Up / Down / Mute** | Hardware Volume Keys | `RB` / `LB` *(controls Aura TV's routed output)* |
| **Exit Aura TV Cleanly** *(from anywhere)* | Click **`Exit`** pill or press `Alt + F4` | Control Center → Exit Aura TV |

---

## Installation

### Requirements
- **Windows 10 (64-bit) or Windows 11 (64-bit)**
- **Microsoft Edge WebView2 Runtime (Evergreen)** — pre-installed on Windows 11 and modern Windows 10 (if missing, Aura TV detects it on launch and offers Microsoft's official download link).

### Quick Start (Recommended)
1. Download **`AuraTV.exe`** from the [**Latest GitHub Release**](https://github.com/danieldvorkin/aura-tv/releases/latest).
2. Place `AuraTV.exe` anywhere you like (for example, `C:\Apps\AuraTV\AuraTV.exe`) and double-click to launch — no installer or administrator rights required.
3. On first launch with multiple monitors, follow the **TV Setup Wizard** to pick your HDMI Wall TV and preferred **App-Only Audio Output**.
4. Open **Settings → Accounts & Profiles** and use **Connect Account** to sign in once to your streaming services.

### Command-Line Flags

Create Windows shortcuts with any combination of these optional flags:

| Flag | Description |
| :--- | :--- |
| `--display <N>` | Launch directly onto monitor index `<N>` (1-indexed, e.g., `AuraTV.exe --display 2`) |
| `--fullscreen` | Force borderless fullscreen mode on launch |
| `--windowed` | Launch in a centered DPI-scaled desktop window |
| `--tray` | Start silently parked in the Windows System Tray with zero visual flash and zero idle CPU/GPU |
| `--dev-ui <path>` | *(Developers)* Load frontend assets from a local directory instead of the embedded `wwwroot.zip` |

Example living-room shortcut:
```powershell
AuraTV.exe --display 2 --fullscreen
```

---

## Building From Source

### Prerequisites
- **Windows 10/11 x64**
- **[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** (`8.0.x`)
- **[Node.js](https://nodejs.org/)** (`20+` or `22 LTS`) with `npm`

### One-Command Release Build
```powershell
git clone https://github.com/danieldvorkin/aura-tv.git
cd aura-tv
cd frontend
npm ci
cd ..
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This script:
1. Builds the React 19 + TypeScript + Vite Liquid Glass UI (`frontend/dist`).
2. Packs it into `host/Assets/wwwroot.zip` for single-file embedding.
3. Publishes a self-contained single-file `release\AuraTV.exe` (`win-x64`).

> **Tip:** Pass `-FrameworkDependent` to `build.ps1` if you already have the .NET 8 Desktop Runtime installed and want a much smaller binary.

### Local Frontend + Host Development
```powershell
# 1. Build the frontend once (or run Vite rebuilds)
cd frontend
npm install
npm run build

# 2. Launch the WPF host pointed directly at your local frontend/dist folder
cd ..\host
dotnet run -- --windowed --dev-ui ..\frontend\dist
```

---

## 4K HDR Readiness Checklist

To achieve true **4K UHD HDR** playback on DRM-protected platforms like Netflix and Apple TV+:

- [ ] **HDCP 2.2 Connection:** Connect your GPU to an **HDMI 2.0 / 2.1** port on your 4K TV with a High-Speed / Ultra High-Speed HDMI cable. *(Note: PlayReady SL3000 requires every active connected display playing protected video to support HDCP 2.2 — if a secondary non-HDCP monitor causes fallback, move Aura TV onto your HDMI TV.)*
- [ ] **HEVC Video Extensions:** Install Microsoft's **HEVC Video Extensions** from the Microsoft Store (required by Windows for hardware 4K HEVC/H.265 decoding in PlayReady).
- [ ] **Windows HDR (Optional for HDR10/Dolby Vision):** Enable **Use HDR** for your TV under **Windows Settings → System → Display → HDR**.
- [ ] **Provider Account Quality:** Set **Netflix Account → Playback Settings → Data usage per screen** to **High**, and **Plex Web → Settings → Quality** to **Maximum**.
- [ ] **Verify Inside Aura TV:** Open **Settings → System & DRM** to confirm **`PlayReady SL3000 Active`**, **HEVC / AV1 / VP9 / Dolby Digital+ (`ec-3`)**, and optionally open **`edge://media-internals`** with one click.

---

## Privacy, Local Storage & Uninstall

Aura TV is **100% local-first** with **zero telemetry, zero analytics, and zero backend servers**. It communicates only with the streaming websites you open.

All local data is stored cleanly in one folder:
- `%LOCALAPPDATA%\AuraTV\settings.json` — Display target, profiles, Up Next bookmarks, per-service zoom, and verified account flags
- `%LOCALAPPDATA%\AuraTV\WebView2Profile\` — Persistent Edge WebView2 cookies, sign-in sessions, and DRM caches
- `%LOCALAPPDATA%\AuraTV\ui-cache\` — SHA-256 content-hashed extraction cache of the embedded UI
- `%LOCALAPPDATA%\AuraTV\logs\crash.log` — Unhandled exception diagnostics (if any occur)

**To uninstall:** Turn off **Launch on Windows Sign-In** in Settings (if enabled), delete `AuraTV.exe`, and remove `%LOCALAPPDATA%\AuraTV\`.

---

## Contributing & License

Contributions, bug reports, and new streaming service additions are very welcome! Please read **[CONTRIBUTING.md](CONTRIBUTING.md)** and check **[CHANGELOG.md](CHANGELOG.md)** for full version history.

Licensed under the **[MIT License](LICENSE)** — Copyright © 2026 Daniel Dvorkin.

<sub>All streaming service names, trademarks, and brand marks belong to their respective owners. Aura TV is an independent, unofficial living-room web host and is not affiliated with Apple Inc. or any listed streaming provider.</sub>
