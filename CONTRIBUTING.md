# Contributing to Aura TV

Thank you for your interest in contributing to **Aura TV**! Whether you are fixing a bug, adding a streaming service, improving Xbox controller ergonomics, or refining the tvOS Liquid Glass UI, your help is welcome.

---

## Development Setup

### Prerequisites
- **Windows 10 or Windows 11 (x64)**
- **[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** (`8.0.x`)
- **[Node.js](https://nodejs.org/)** (`20+` or `22 LTS`) with `npm`
- **Microsoft Edge WebView2 Runtime (Evergreen)** (already included on modern Windows 10/11)

### Running Locally

1. **Fork and clone the repository:**
   ```powershell
   git clone https://github.com/danieldvorkin/aura-tv.git
   cd aura-tv
   ```

2. **Install frontend dependencies and build the UI:**
   ```powershell
   cd frontend
   npm ci
   npm run build
   ```

3. **Run the native WPF host pointing to your local `frontend/dist` folder:**
   ```powershell
   cd ..\host
   dotnet run -- --windowed --dev-ui ..\frontend\dist
   ```
   Using `--dev-ui` lets you iterate rapidly on `frontend/` (rebuild with `npm run build` and reload) without repacking `wwwroot.zip` every time.

4. **Verify a full single-file release build before submitting a PR:**
   ```powershell
   powershell -ExecutionPolicy Bypass -File .\build.ps1
   ```
   > Pass `-FrameworkDependent` for a faster local sanity check if you already have the .NET 8 Desktop Runtime installed.

---

## Repository Layout

```text
aura-tv/
├── frontend/                  # React 19 + TypeScript + Vite Liquid Glass UI
│   ├── public/art/            # Hero & Aerial screensaver artwork
│   └── src/
│       ├── bridge/            # Typed WebView2 postMessage bridge (nativeBridge.ts)
│       ├── components/        # HomeView, ServicesStoreView, ControlCenter, SettingsView, etc.
│       ├── data/catalog.ts    # 38 built-in streaming services, Aerial scenes & default settings
│       ├── styles/tvos.css    # Liquid Glass design tokens & 10-foot responsive layout
│       └── utils/             # Spatial 10-foot focus nav & subtle UI sound effects
├── host/                      # Native .NET 8 WPF + Win32/COM Host
│   ├── MainWindow.xaml.cs     # WebView2 pool, Client Hints, Quality Engine, IPC & shortcuts
│   ├── OverlayWindow.xaml(.cs)# WS_EX_NOACTIVATE floating pill, Stream Bar, Control Center & Blackout
│   ├── ConnectAccountWindow.* # Clean desktop sign-in & verification hub
│   ├── AuthPopupWindow.*      # Dark-themed OAuth / SSO / 2FA popup windows
│   └── Services/
│       ├── AccountAuthVerifier.cs  # Login URLs, strict member cookies & locale login-wall checks
│       ├── AudioService.cs         # Per-process AudioPolicyConfig routing & WASAPI volume
│       ├── DisplayService.cs       # QueryDisplayConfig EDID targeting & mixed-DPI Win32 bounds
│       ├── GamepadService.cs       # Multi-slot XInput polling & hysteresis
│       ├── NetworkService.cs       # Physical NIC monitoring (filters virtual adapters)
│       ├── SettingsStore.cs        # Atomic JSON persistence & household profiles
│       ├── SleepService.cs         # Display keep-awake execution state
│       ├── StartupService.cs       # HKCU Windows sign-in Run key
│       ├── TrayService.cs          # Zero-dependency Win32 Shell_NotifyIconW tray icon
│       └── WebAssetExtractor.cs    # Embedded wwwroot.zip SHA-256 content-hashed extraction
└── build.ps1                  # Frontend build + wwwroot.zip pack + single-file publish
```

---

## Adding a Built-In Streaming Service

To add a new service to Aura TV's built-in catalog, update these three places cleanly:

1. **`frontend/src/data/catalog.ts`** — Add a `StreamingService` entry to `BUILTIN_SERVICES` with a unique `id`, `name`, `url`, optional `searchUrl` (`{q}` for `direct` or base search page for `spa`), colors, `category`, and hero metadata.
2. **`frontend/src/components/ServiceArtwork.tsx`** — Add a clean bespoke vector logo / wordmark for the new `id` so the 5:3 tile looks crisp at 1080p and 4K.
3. **`host/Services/AccountAuthVerifier.cs`** — Add a `ServiceAuthProfile` with the official `LoginUrl`, `Domains`, `CookieDomains`, and `LoginWallPathPrefixes`.
   - **Important:** Never mark guest-browsable pages as authenticated, and never trust visitor/anonymous cookies. If a site allows guest browsing without a strict member-only cookie, leave `AuthenticatedPathPrefixes` empty so users confirm cleanly in `ConnectAccountWindow` with zero false positives.

---

## Engineering Guidelines

- **Protect 4K DRM & DirectFlip:** Never break desktop Microsoft Edge Client Hints (`ApplyCleanDesktopEdgeIdentityAsync`) or leave visible transparent overlay pixels on top of active full-viewport video playback.
- **Never Steal Video Focus:** Keep `WS_EX_NOACTIVATE` active on non-modal overlays (`TopHoverZone`, `StreamTopBar`, toasts, volume HUD) so `Space` and media keys keep working seamlessly.
- **Never Touch Global Windows Audio:** All audio routing in `AudioService.cs` must remain strictly per-process via `AudioPolicyConfig` on Aura TV's owned WebView2 PIDs.
- **Respect 10-Foot Ergonomics:** Every new interactive UI control in `frontend/` must include the `.focusable` class and work cleanly with keyboard arrow keys, `Enter`, `Esc`, and an Xbox/XInput controller.
- **Zero Personal Paths or Secrets:** Never commit local user paths, `settings.json`, `WebView2Profile/`, tokens, or compiled `.exe`/`.zip` artifacts.

---

## Submitting a Pull Request

1. Create a focused feature or fix branch from `main` (e.g., `fix/audio-reconnect` or `feat/add-service-xyz`).
2. Keep commits clean and descriptive (Conventional Commits such as `feat:`, `fix:`, `docs:`, `refactor:` are preferred).
3. Test your changes in both **fullscreen** and **windowed** modes, and verify keyboard + gamepad navigation if touching UI.
4. Ensure `frontend` builds cleanly (`npm run build` with zero TypeScript errors) and `host` compiles cleanly (`dotnet build host/AuraTV.csproj -c Release`).
5. Open a Pull Request using the PR template and include screenshots or short notes for UI changes.
