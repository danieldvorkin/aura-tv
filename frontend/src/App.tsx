import React, { Suspense, lazy, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AppSettings,
  MemorySnapshot,
  NavTab,
  StreamingService,
  SystemState,
} from './types';
import { mergeAllServices } from './data/catalog';
import {
  createInitialState,
  isNativeHost,
  postToHost,
  saveSettingsToHost,
  subscribeHostEvents,
} from './bridge/nativeBridge';
import {
  playBackSound,
  playLaunchSound,
  playSelectSound,
  setSoundEnabled,
} from './utils/sounds';
import {
  moveSpatialFocus,
  setSpatialMode,
  SpatialDirection,
} from './utils/spatialNav';
import { TopNavBar } from './components/TopNavBar';
import { HomeView } from './components/HomeView';
import { ErrorBoundary } from './components/ErrorBoundary';
import type { SettingsTab } from './components/SettingsView';

const UpNextView = lazy(() =>
  import('./components/UpNextView').then((m) => ({ default: m.UpNextView }))
);
const SearchView = lazy(() =>
  import('./components/SearchView').then((m) => ({ default: m.SearchView }))
);
const ServicesStoreView = lazy(() =>
  import('./components/ServicesStoreView').then((m) => ({ default: m.ServicesStoreView }))
);
const SettingsView = lazy(() =>
  import('./components/SettingsView').then((m) => ({ default: m.SettingsView }))
);
const ControlCenter = lazy(() =>
  import('./components/ControlCenter').then((m) => ({ default: m.ControlCenter }))
);
const AppSwitcher = lazy(() =>
  import('./components/AppSwitcher').then((m) => ({ default: m.AppSwitcher }))
);
const AerialScreensaver = lazy(() =>
  import('./components/AerialScreensaver').then((m) => ({ default: m.AerialScreensaver }))
);
const FirstRunSetup = lazy(() =>
  import('./components/FirstRunSetup').then((m) => ({ default: m.FirstRunSetup }))
);

function computeRemainingMinutes(isoUtc?: string | null): number {
  if (!isoUtc) return 0;
  const diffMs = Date.parse(isoUtc) - Date.now();
  if (!Number.isFinite(diffMs) || diffMs <= 0) return 0;
  return Math.ceil(diffMs / 60000);
}

export const App: React.FC = () => {
  const [system, setSystem] = useState<SystemState>(() => createInitialState());
  const [hasReceivedHostState, setHasReceivedHostState] = useState(!isNativeHost());
  const [activeTab, setActiveTab] = useState<NavTab>('home');
  const [controlCenterOpen, setControlCenterOpen] = useState(false);
  const [appSwitcherOpen, setAppSwitcherOpen] = useState(false);
  const [screensaverOpen, setScreensaverOpen] = useState(false);
  const [screensaverSceneId, setScreensaverSceneId] = useState<string | null>(null);
  const [setupWizardManualOpen, setSetupWizardManualOpen] = useState(false);
  const [childModalOpen, setChildModalOpen] = useState(false);
  const [isStreaming, setIsStreaming] = useState(false);
  const [modalCloseSignal, setModalCloseSignal] = useState(0);
  const [cookieStatuses, setCookieStatuses] = useState<Record<string, boolean>>({});
  const [hasCheckedCookies, setHasCheckedCookies] = useState(!isNativeHost());
  const [cursorHidden, setCursorHidden] = useState(false);
  const [pendingUpNextService, setPendingUpNextService] = useState<string | null>(null);
  const [pendingCustomModal, setPendingCustomModal] = useState(false);
  const [pendingEditCustomId, setPendingEditCustomId] = useState<string | null>(null);
  const [pendingSettingsSection, setPendingSettingsSection] = useState<SettingsTab | null>(null);
  const [memoryStats, setMemoryStats] = useState<MemorySnapshot | null>(null);
  const [browserToast, setBrowserToast] = useState<string | null>(null);
  const [sleepRemainingMinutes, setSleepRemainingMinutes] = useState<number>(() =>
    computeRemainingMinutes(system.sleepTimerEndsAtUtc)
  );

  const [switcherGamepadSignal, setSwitcherGamepadSignal] = useState<{ action: string; seq: number } | null>(null);
  const [aerialGamepadStep, setAerialGamepadStep] = useState<{ dir: -1 | 1; seq: number } | null>(null);

  const mainRef = useRef<HTMLElement | null>(null);
  const settingsRef = useRef<AppSettings>(system.settings);
  settingsRef.current = system.settings;

  const lastActivityRef = useRef<number>(Date.now());
  const lastPointerRef = useRef<{ x: number; y: number } | null>(null);
  const toastTimerRef = useRef<number | null>(null);
  const saveDebounceRef = useRef<number | null>(null);
  const volumeThrottleRef = useRef<number>(0);
  const volumeTrailingTimerRef = useRef<number | null>(null);
  const gamepadSeqRef = useRef<number>(0);

  // Memoize strictly on customApps so changing UI scale / audio / pins does NOT re-trigger 17-domain cookie checks
  const allServices = useMemo(
    () => mergeAllServices(system.settings.customApps),
    [system.settings.customApps]
  );

  const activeProfile = useMemo(() => {
    return (
      system.settings.profiles.find((p) => p.id === system.settings.activeProfileId) ||
      system.settings.profiles[0] || {
        id: 'primary',
        name: 'Living Room',
        initials: 'LR',
        accent: '#38BDF8',
      }
    );
  }, [system.settings.profiles, system.settings.activeProfileId]);

  const showFirstRunSetup =
    setupWizardManualOpen ||
    (hasReceivedHostState && !system.settings.hasCompletedSetup && system.monitors.length > 0);

  // Live state ref so mount-once IPC listener NEVER reads stale closures
  const liveUiRef = useRef({
    activeTab,
    controlCenterOpen,
    appSwitcherOpen,
    screensaverOpen,
    childModalOpen,
    showFirstRunSetup,
    isStreaming,
  });
  liveUiRef.current = {
    activeTab,
    controlCenterOpen,
    appSwitcherOpen,
    screensaverOpen,
    childModalOpen,
    showFirstRunSetup,
    isStreaming,
  };

  // Drive --ui-scale directly on <html> so ALL rem & em typography scales cleanly across 1080p/1440p/4K
  useEffect(() => {
    document.documentElement.style.setProperty('--ui-scale', String(system.settings.uiScale || 1.0));
  }, [system.settings.uiScale]);

  useEffect(() => {
    setSoundEnabled(system.settings.soundEffectsEnabled);
  }, [system.settings.soundEffectsEnabled]);

  // Reset scroll position to top cleanly whenever switching top-level tabs
  useEffect(() => {
    mainRef.current?.scrollTo({ top: 0, behavior: 'instant' as ScrollBehavior });
  }, [activeTab]);

  // Track Sleep Timer countdown (native host fires OLED sleep directly; browser preview cleans up locally)
  useEffect(() => {
    const refresh = () => {
      const rem = computeRemainingMinutes(system.sleepTimerEndsAtUtc);
      setSleepRemainingMinutes(rem);
      if (!isNativeHost() && system.sleepTimerEndsAtUtc && rem <= 0) {
        setSystem((prev) => ({ ...prev, sleepTimerEndsAtUtc: null }));
        setBrowserToast('Preview mode: Sleep Timer elapsed (would enter OLED Sleep)');
      }
    };
    refresh();
    if (!system.sleepTimerEndsAtUtc) return;
    const id = window.setInterval(refresh, 15000);
    return () => window.clearInterval(id);
  }, [system.sleepTimerEndsAtUtc]);

  // Browser preview online/offline listener fallback
  useEffect(() => {
    if (isNativeHost()) return;
    const syncNet = () => {
      const online = navigator.onLine;
      setSystem((prev) => ({
        ...prev,
        network: {
          isOnline: online,
          type: online ? 'ethernet' : 'offline',
          adapterName: online ? 'Ethernet' : 'No Network',
        },
      }));
    };
    window.addEventListener('online', syncNet);
    window.addEventListener('offline', syncNet);
    return () => {
      window.removeEventListener('online', syncNet);
      window.removeEventListener('offline', syncNet);
    };
  }, []);

  useEffect(() => {
    return () => {
      if (toastTimerRef.current) window.clearTimeout(toastTimerRef.current);
      if (saveDebounceRef.current) window.clearTimeout(saveDebounceRef.current);
      if (volumeTrailingTimerRef.current) window.clearTimeout(volumeTrailingTimerRef.current);
    };
  }, []);

  const showToast = useCallback((message: string) => {
    if (isNativeHost()) {
      postToHost('showToast', { message });
    } else {
      setBrowserToast(message);
      if (toastTimerRef.current) window.clearTimeout(toastTimerRef.current);
      toastTimerRef.current = window.setTimeout(() => setBrowserToast(null), 3200);
    }
  }, []);

  const checkCookies = useCallback(() => {
    if (!isNativeHost()) return;
    postToHost('checkSessionCookies', {
      services: allServices.map((s) => ({ id: s.id, url: s.url })),
    });
  }, [allServices]);

  const dispatchGamepadAction = useCallback((action: string) => {
    lastActivityRef.current = Date.now();
    setCursorHidden(true);
    setSpatialMode(true);

    const ui = liveUiRef.current;

    if (ui.screensaverOpen) {
      if (action === 'Left' || action === 'Right') {
        gamepadSeqRef.current += 1;
        setAerialGamepadStep({ dir: action === 'Right' ? 1 : -1, seq: gamepadSeqRef.current });
      } else {
        playSelectSound();
        setScreensaverOpen(false);
        setScreensaverSceneId(null);
      }
      return;
    }

    if (ui.appSwitcherOpen) {
      gamepadSeqRef.current += 1;
      setSwitcherGamepadSignal({ action, seq: gamepadSeqRef.current });
      return;
    }

    // If focused on a range slider, Left/Right adjusts value cleanly instead of leaving the slider
    const activeEl = document.activeElement as HTMLInputElement | null;
    if (
      activeEl &&
      activeEl.tagName === 'INPUT' &&
      activeEl.type === 'range' &&
      (action === 'Left' || action === 'Right')
    ) {
      const step = Number(activeEl.step) || 5;
      const min = Number(activeEl.min) || 0;
      const max = Number(activeEl.max) || 100;
      const cur = Number(activeEl.value) || 0;
      const next = Math.max(min, Math.min(max, cur + (action === 'Right' ? step : -step)));
      const setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set;
      setter?.call(activeEl, String(next));
      activeEl.dispatchEvent(new Event('input', { bubbles: true }));
      activeEl.dispatchEvent(new Event('change', { bubbles: true }));
      return;
    }

    if (action === 'Up' || action === 'Down' || action === 'Left' || action === 'Right') {
      moveSpatialFocus(action as SpatialDirection);
    } else if (action === 'Select') {
      const el = document.activeElement as HTMLElement | null;
      if (el && el.classList.contains('focusable')) {
        el.click();
      } else {
        moveSpatialFocus('Down');
      }
    } else if (action === 'Back') {
      playBackSound();
      if (ui.showFirstRunSetup) {
        dismissFirstRunRef.current();
      } else if (ui.controlCenterOpen) {
        setControlCenterOpen(false);
      } else if (ui.childModalOpen) {
        setModalCloseSignal((n) => n + 1);
      } else if (ui.activeTab !== 'home') {
        setActiveTab('home');
      }
    }
  }, []);

  // Mount-once native IPC listener (zero redundant init calls, zero stale closures!)
  useEffect(() => {
    const unsub = subscribeHostEvents((msg) => {
      switch (msg.type) {
        case 'systemState':
          setHasReceivedHostState(true);
          settingsRef.current = msg.payload.settings;
          setSystem(msg.payload);
          break;
        case 'audioState':
          setSystem((prev) => ({ ...prev, audio: msg.payload }));
          break;
        case 'networkState':
          setSystem((prev) => ({ ...prev, network: msg.payload }));
          break;
        case 'memoryState':
          setMemoryStats(msg.payload);
          break;
        case 'streamMode':
          setIsStreaming(Boolean(msg.payload.active));
          if (!msg.payload.active) {
            lastActivityRef.current = Date.now();
          } else {
            setScreensaverOpen(false);
            setScreensaverSceneId(null);
          }
          break;
        case 'activeSessions':
          setSystem((prev) => ({ ...prev, activeSessions: msg.payload }));
          break;
        case 'cookieStatuses':
          setHasCheckedCookies(true);
          setCookieStatuses(msg.payload);
          break;
        case 'serviceSignedOut':
          setCookieStatuses((prev) => ({ ...prev, [msg.payload.appId]: false }));
          break;
        case 'toggleControlCenter':
          if (liveUiRef.current.showFirstRunSetup) break;
          setModalCloseSignal((n) => n + 1);
          setAppSwitcherOpen(false);
          setSwitcherGamepadSignal(null);
          setScreensaverOpen(false);
          setAerialGamepadStep(null);
          setControlCenterOpen((v) => !v);
          break;
        case 'openAppSwitcher':
          if (liveUiRef.current.showFirstRunSetup) break;
          setModalCloseSignal((n) => n + 1);
          setControlCenterOpen(false);
          setScreensaverOpen(false);
          setAerialGamepadStep(null);
          setSwitcherGamepadSignal(null);
          setAppSwitcherOpen(true);
          break;
        case 'goHome':
          setIsStreaming(false);
          lastActivityRef.current = Date.now();
          setModalCloseSignal((n) => n + 1);
          setControlCenterOpen(false);
          setAppSwitcherOpen(false);
          setSwitcherGamepadSignal(null);
          setScreensaverOpen(false);
          setAerialGamepadStep(null);
          setActiveTab('home');
          break;
        case 'gamepad':
          dispatchGamepadAction(msg.payload.action);
          break;
      }
    });

    postToHost('init');
    return unsub;
  }, [dispatchGamepadAction]);

  // Run initial cookie status check once services stabilize
  useEffect(() => {
    const t = window.setTimeout(() => checkCookies(), 900);
    return () => window.clearTimeout(t);
  }, [checkCookies]);

  // Keyboard 10-foot spatial navigation (browser preview shortcuts only when NOT in native host to avoid double-toggles)
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      lastActivityRef.current = Date.now();
      const ui = liveUiRef.current;
      if (ui.screensaverOpen || ui.appSwitcherOpen) return;

      // Browser preview fallback shortcuts (in native host, MainWindow.PreviewKeyDown is the single deferred authority)
      if (!isNativeHost()) {
        if (e.ctrlKey && e.shiftKey && (e.key === 'C' || e.key === 'c')) {
          if (ui.showFirstRunSetup) return;
          e.preventDefault();
          setModalCloseSignal((n) => n + 1);
          setAppSwitcherOpen(false);
          setSwitcherGamepadSignal(null);
          setControlCenterOpen((v) => !v);
          return;
        }
        if (e.ctrlKey && e.key === 'Tab') {
          if (ui.showFirstRunSetup) return;
          e.preventDefault();
          setModalCloseSignal((n) => n + 1);
          setControlCenterOpen(false);
          setSwitcherGamepadSignal(null);
          setAppSwitcherOpen((v) => !v);
          return;
        }
      }

      const activeEl = document.activeElement as HTMLInputElement | null;
      const tag = (activeEl?.tagName || '').toLowerCase();
      const isTextInput = (tag === 'input' && activeEl?.type !== 'range') || tag === 'textarea';
      const isRangeInput = tag === 'input' && activeEl?.type === 'range';
      const isSelect = tag === 'select';

      if (e.key === 'Escape') {
        if (ui.controlCenterOpen || ui.childModalOpen) return; // Handled by overlay's capture listener
        if (ui.showFirstRunSetup) {
          e.preventDefault();
          playBackSound();
          dismissFirstRunRef.current();
          return;
        }
        if (ui.activeTab !== 'home' && !isTextInput && !isSelect) {
          e.preventDefault();
          playBackSound();
          setActiveTab('home');
        }
        return;
      }

      if (isTextInput) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault();
          setCursorHidden(true);
          moveSpatialFocus(e.key === 'ArrowDown' ? 'Down' : 'Up');
        }
        return;
      }

      if (isRangeInput) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
          e.preventDefault();
          setCursorHidden(true);
          moveSpatialFocus(e.key === 'ArrowDown' ? 'Down' : 'Up');
        }
        return;
      }

      if (isSelect) return;

      if (e.key === 'ArrowUp' || e.key === 'ArrowDown' || e.key === 'ArrowLeft' || e.key === 'ArrowRight') {
        e.preventDefault();
        setCursorHidden(true);
        const dir = e.key.replace('Arrow', '') as SpatialDirection;
        moveSpatialFocus(dir);
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  // Mouse activity reveals cursor + clears spatial-only focus mode (>4px delta prevents desk micro-jitter from wiping gamepad focus!)
  useEffect(() => {
    let cursorTimer: number | null = window.setTimeout(() => setCursorHidden(true), 3600);

    const revealPointer = () => {
      lastActivityRef.current = Date.now();
      setCursorHidden(false);
      setSpatialMode(false);
      if (cursorTimer) window.clearTimeout(cursorTimer);
      cursorTimer = window.setTimeout(() => setCursorHidden(true), 3400);
    };

    const onMouseMove = (e: MouseEvent) => {
      const prev = lastPointerRef.current;
      if (prev && Math.hypot(e.clientX - prev.x, e.clientY - prev.y) < 4) {
        return;
      }
      lastPointerRef.current = { x: e.clientX, y: e.clientY };
      revealPointer();
    };

    const onMouseDown = () => revealPointer();

    const onWheel = () => {
      lastActivityRef.current = Date.now();
    };

    window.addEventListener('mousemove', onMouseMove, { passive: true });
    window.addEventListener('mousedown', onMouseDown, { passive: true });
    window.addEventListener('wheel', onWheel, { passive: true });

    const idleCheck = window.setInterval(() => {
      const ui = liveUiRef.current;
      const mins = system.settings.screensaverTimeoutMinutes;
      if (
        mins <= 0 ||
        ui.isStreaming ||
        ui.childModalOpen ||
        ui.screensaverOpen ||
        ui.controlCenterOpen ||
        ui.appSwitcherOpen ||
        ui.showFirstRunSetup
      ) {
        return;
      }
      if (Date.now() - lastActivityRef.current >= mins * 60 * 1000) {
        setScreensaverSceneId(null);
        setScreensaverOpen(true);
      }
    }, 5000);

    return () => {
      window.removeEventListener('mousemove', onMouseMove);
      window.removeEventListener('mousedown', onMouseDown);
      window.removeEventListener('wheel', onWheel);
      if (cursorTimer) window.clearTimeout(cursorTimer);
      window.clearInterval(idleCheck);
    };
  }, [system.settings.screensaverTimeoutMinutes]);

  // Compute next settings outside React state updater so StrictMode never double-posts IPC or overwrites debounced saves
  const updateSettings = useCallback(
    (updater: (prev: AppSettings) => AppSettings, immediate = true) => {
      const rawNext = updater(settingsRef.current);

      // Keep active profile's stored pinnedAppIds / upNext / recentAppIds synchronized
      const syncedProfiles = rawNext.profiles.map((p) => {
        if (p.id !== rawNext.activeProfileId) return p;
        return {
          ...p,
          pinnedAppIds: [...rawNext.pinnedAppIds],
          upNext: [...rawNext.upNext],
          recentAppIds: [...rawNext.recentAppIds],
        };
      });

      const nextSettings: AppSettings = { ...rawNext, profiles: syncedProfiles };
      settingsRef.current = nextSettings;
      setSystem((prev) => ({ ...prev, settings: nextSettings }));

      if (immediate) {
        if (saveDebounceRef.current) window.clearTimeout(saveDebounceRef.current);
        saveSettingsToHost(nextSettings);
      } else {
        if (saveDebounceRef.current) window.clearTimeout(saveDebounceRef.current);
        saveDebounceRef.current = window.setTimeout(() => {
          saveSettingsToHost(settingsRef.current);
        }, 220);
      }
    },
    []
  );

  // Switching household profile genuinely swaps that profile's Top Dock pins, Up Next queue & Recents!
  const switchProfile = useCallback(
    (profileId: string) => {
      const target = settingsRef.current.profiles.find((p) => p.id === profileId);
      if (!target) return;
      updateSettings((prev) => {
        const found = prev.profiles.find((p) => p.id === profileId);
        if (!found) return prev;
        return {
          ...prev,
          activeProfileId: profileId,
          pinnedAppIds: found.pinnedAppIds ? [...found.pinnedAppIds] : [...prev.pinnedAppIds],
          upNext: found.upNext ? [...found.upNext] : [],
          recentAppIds: found.recentAppIds ? [...found.recentAppIds] : [],
        };
      });
      showToast(`Switched profile to ${target.name}`);
    },
    [updateSettings, showToast]
  );

  const launchService = useCallback(
    (service: StreamingService) => {
      playLaunchSound();
      if (isNativeHost()) {
        postToHost('launchApp', {
          appId: service.id,
          name: service.name,
          url: service.url,
          accentColor: service.glowColor,
          forceNavigate: false,
        });
      } else {
        showToast(`Preview mode: Would launch ${service.name} (${service.url})`);
      }
    },
    [showToast]
  );

  const launchUrl = useCallback(
    (service: StreamingService, url: string, toastHint?: string) => {
      playLaunchSound();
      if (isNativeHost()) {
        postToHost('launchApp', {
          appId: service.id,
          name: service.name,
          url,
          accentColor: service.glowColor,
          forceNavigate: true,
          toastHint: toastHint || '',
        });
      } else {
        showToast(`Preview mode: Would open ${url}`);
      }
    },
    [showToast]
  );

  const launchSearch = useCallback(
    (
      service: StreamingService,
      _query: string,
      targetUrl: string,
      clipboardHint?: string,
      toastHint?: string
    ) => {
      playLaunchSound();
      if (isNativeHost()) {
        postToHost('launchApp', {
          appId: service.id,
          name: service.name,
          url: targetUrl,
          accentColor: service.glowColor,
          forceNavigate: true,
          clipboardHint: clipboardHint || '',
          toastHint: toastHint || '',
        });
      } else {
        showToast(toastHint || `Preview mode: Search ${service.name} → ${targetUrl}`);
      }
    },
    [showToast]
  );

  const resumeSession = useCallback((appId: string) => {
    playLaunchSound();
    setSwitcherGamepadSignal(null);
    setAppSwitcherOpen(false);
    postToHost('switchSession', { appId });
  }, []);

  const closeSession = useCallback((appId: string) => {
    postToHost('closeSession', { appId });
  }, []);

  const moveDisplay = useCallback(
    (deviceName: string, fullscreen = system.isFullscreen) => {
      postToHost('moveToDisplay', { deviceName, fullscreen });
      if (!isNativeHost()) {
        const mon = system.monitors.find((m) => m.deviceName === deviceName) || null;
        setSystem((prev) => ({ ...prev, currentMonitor: mon }));
        showToast(`Switched display target to ${mon?.friendlyName}`);
      }
    },
    [system.isFullscreen, system.monitors, showToast]
  );

  const setFullscreen = useCallback((fullscreen: boolean) => {
    postToHost('setFullscreen', { fullscreen });
    if (!isNativeHost()) {
      setSystem((prev) => ({ ...prev, isFullscreen: fullscreen }));
    }
  }, []);

  const setVolume = useCallback((volume: number) => {
    setSystem((prev) => ({
      ...prev,
      audio: { ...prev.audio, volumePercent: volume, muted: volume > 0 ? false : prev.audio.muted },
    }));
    const now = Date.now();
    if (volumeTrailingTimerRef.current) {
      window.clearTimeout(volumeTrailingTimerRef.current);
      volumeTrailingTimerRef.current = null;
    }
    if (now - volumeThrottleRef.current >= 40) {
      volumeThrottleRef.current = now;
      postToHost('setVolume', { volume });
    } else {
      volumeTrailingTimerRef.current = window.setTimeout(() => {
        volumeTrailingTimerRef.current = null;
        volumeThrottleRef.current = Date.now();
        postToHost('setVolume', { volume });
      }, 45);
    }
  }, []);

  const toggleMute = useCallback(() => {
    const nextMuted = !system.audio.muted;
    setSystem((prev) => ({
      ...prev,
      audio: { ...prev.audio, muted: nextMuted },
    }));
    postToHost('setMute', { muted: nextMuted });
  }, [system.audio.muted]);

  const selectAudioDevice = useCallback((deviceId: string, rememberPreferred = true) => {
    postToHost('setAudioDevice', { deviceId, rememberPreferred });
    if (!isNativeHost()) {
      setSystem((prev) => {
        const isAppRouted = Boolean(deviceId);
        const picked = prev.audio.devices.find((d) => d.id === deviceId);
        return {
          ...prev,
          audio: {
            ...prev.audio,
            defaultDeviceId: deviceId,
            deviceName: picked?.name || 'Windows Default',
            isAppRouted,
            devices: prev.audio.devices.map((d) => ({ ...d, isDefault: d.id === deviceId })),
          },
        };
      });
    }
  }, []);

  const setSleepTimer = useCallback(
    (minutes: number) => {
      if (isNativeHost()) {
        postToHost('setSleepTimer', { minutes });
      } else {
        const iso = minutes > 0 ? new Date(Date.now() + minutes * 60000).toISOString() : null;
        setSystem((prev) => ({ ...prev, sleepTimerEndsAtUtc: iso }));
        showToast(minutes > 0 ? `Sleep Timer set for ${minutes} minutes` : 'Sleep Timer cancelled');
      }
    },
    [showToast]
  );

  const parkInTray = useCallback(() => {
    if (isNativeHost()) {
      postToHost('parkInTray');
    } else {
      showToast('Preview mode: Would park Aura TV quietly in the Windows System Tray');
    }
  }, [showToast]);

  const setStartup = useCallback(
    (enabled: boolean, startInTray: boolean) => {
      if (isNativeHost()) {
        postToHost('setStartup', { enabled, startInTray });
      } else {
        updateSettings((prev) => ({ ...prev, launchAtStartup: enabled, startInTray }));
        showToast(enabled ? 'Preview mode: Enabled Windows Startup' : 'Preview mode: Disabled Windows Startup');
      }
    },
    [updateSettings, showToast]
  );

  const connectAccount = useCallback(
    (service: StreamingService, autoLaunchAfter = false, isReconnect = false) => {
      playSelectSound();
      if (isNativeHost()) {
        postToHost('connectAccount', {
          appId: service.id,
          name: service.name,
          url: service.url,
          accentColor: service.glowColor,
          autoLaunchAfter,
          isReconnect,
        });
      } else {
        setCookieStatuses((prev) => ({ ...prev, [service.id]: true }));
        showToast(`Preview mode: Connected ${service.name}`);
      }
    },
    [showToast]
  );

  const signOutService = useCallback(
    (svc: StreamingService) => {
      if (isNativeHost()) {
        postToHost('signOutService', { appId: svc.id, url: svc.url, name: svc.name });
      } else {
        setCookieStatuses((prev) => ({ ...prev, [svc.id]: false }));
        showToast(`Preview mode: Signed out of ${svc.name}`);
      }
    },
    [showToast]
  );

  const openControlCenter = useCallback(() => {
    setModalCloseSignal((n) => n + 1);
    setAppSwitcherOpen(false);
    setSwitcherGamepadSignal(null);
    postToHost('refreshSystemState');
    setControlCenterOpen(true);
  }, []);

  const openAppSwitcher = useCallback(() => {
    setModalCloseSignal((n) => n + 1);
    setControlCenterOpen(false);
    setSwitcherGamepadSignal(null);
    setAppSwitcherOpen(true);
  }, []);

  const closeControlCenter = useCallback(() => setControlCenterOpen(false), []);
  const closeAppSwitcher = useCallback(() => {
    setSwitcherGamepadSignal(null);
    setAppSwitcherOpen(false);
  }, []);
  const dismissScreensaver = useCallback(() => {
    playSelectSound();
    lastActivityRef.current = Date.now();
    setAerialGamepadStep(null);
    setScreensaverOpen(false);
    setScreensaverSceneId(null);
  }, []);

  const clearPendingUpNext = useCallback(() => setPendingUpNextService(null), []);
  const clearPendingCustomModal = useCallback(() => setPendingCustomModal(false), []);
  const clearPendingEditCustom = useCallback(() => setPendingEditCustomId(null), []);
  const clearPendingSettingsSection = useCallback(() => setPendingSettingsSection(null), []);

  const dismissFirstRunSetup = useCallback(() => {
    setSetupWizardManualOpen(false);
    updateSettings((prev) => (prev.hasCompletedSetup ? prev : { ...prev, hasCompletedSetup: true }));
  }, [updateSettings]);

  const dismissFirstRunRef = useRef(dismissFirstRunSetup);
  dismissFirstRunRef.current = dismissFirstRunSetup;

  const requestMemoryStats = useCallback(() => {
    if (isNativeHost()) {
      postToHost('getMemoryStats');
    } else {
      setMemoryStats({
        hostWorkingSetMb: 48.2,
        webViewTotalMb: 196.4,
        totalMb: 244.6,
        webViewProcessCount: 5,
        systemMemoryLoadPercent: 42,
        warmSessionCount: 0,
        suspendedSessionCount: 0,
      });
    }
  }, []);

  const freeMemoryNow = useCallback(() => {
    if (isNativeHost()) {
      postToHost('freeMemory');
    } else {
      showToast('Preview mode: Freed idle background sessions & compacted host RAM');
      requestMemoryStats();
    }
  }, [showToast, requestMemoryStats]);

  const startScreensaver = useCallback((sceneId?: string) => {
    setAerialGamepadStep(null);
    setScreensaverSceneId(sceneId || null);
    setScreensaverOpen(true);
  }, []);

  return (
    <div className={`aura-root ${cursorHidden ? 'cursor-hidden' : ''}`}>
      <TopNavBar
        activeTab={activeTab}
        onSelectTab={setActiveTab}
        currentMonitor={system.currentMonitor}
        activeSessions={system.activeSessions}
        activeProfile={activeProfile}
        network={system.network}
        sleepRemainingMinutes={sleepRemainingMinutes}
        onOpenControlCenter={openControlCenter}
        onOpenAppSwitcher={openAppSwitcher}
        onParkInTray={parkInTray}
        onExitApp={() => postToHost('exitApp')}
      />

      <main ref={mainRef} className="aura-main">
        <ErrorBoundary
          resetKey={activeTab}
          label="Aura TV View"
          onResetHome={activeTab === 'home' ? undefined : () => setActiveTab('home')}
        >
          <Suspense fallback={<div className="lazy-fallback-shell" aria-busy="true" />}>
            {activeTab === 'home' && (
              <HomeView
                allServices={allServices}
                settings={system.settings}
                activeSessions={system.activeSessions}
                cookieStatuses={cookieStatuses}
                hasCheckedCookies={hasCheckedCookies}
                pauseCarousel={controlCenterOpen || appSwitcherOpen || screensaverOpen || showFirstRunSetup}
                modalCloseSignal={modalCloseSignal}
                onLaunchService={launchService}
                onConnectAccount={connectAccount}
                onOpenConnectedAccounts={() => {
                  setPendingSettingsSection('accounts');
                  setActiveTab('settings');
                }}
                onLaunchUrl={launchUrl}
                onResumeSession={resumeSession}
                onUpdateSettings={updateSettings}
                onSignOutService={signOutService}
                onEditCustomApp={(svcId) => {
                  setPendingEditCustomId(svcId);
                  setActiveTab('services');
                }}
                onOpenAddCustomApp={() => {
                  setPendingCustomModal(true);
                  setActiveTab('services');
                }}
                onOpenUpNextAdd={(svcId) => {
                  setPendingUpNextService(svcId);
                  setActiveTab('upnext');
                }}
                onStartScreensaver={() => startScreensaver()}
                onModalStateChange={setChildModalOpen}
                onNotify={showToast}
              />
            )}

            {activeTab === 'upnext' && (
              <UpNextView
                allServices={allServices}
                settings={system.settings}
                activeSessions={system.activeSessions}
                initialAddServiceId={pendingUpNextService}
                modalCloseSignal={modalCloseSignal}
                onClearInitialAdd={clearPendingUpNext}
                onLaunchService={launchService}
                onLaunchUrl={launchUrl}
                onResumeSession={resumeSession}
                onUpdateSettings={updateSettings}
                onModalStateChange={setChildModalOpen}
              />
            )}

            {activeTab === 'search' && (
              <SearchView
                allServices={allServices}
                enabledAppIds={system.settings.enabledAppIds}
                onLaunchService={launchService}
                onLaunchSearch={launchSearch}
              />
            )}

            {activeTab === 'services' && (
              <ServicesStoreView
                allServices={allServices}
                settings={system.settings}
                initialOpenCustomModal={pendingCustomModal}
                initialEditCustomId={pendingEditCustomId}
                modalCloseSignal={modalCloseSignal}
                onClearInitialCustomModal={clearPendingCustomModal}
                onClearInitialEditCustom={clearPendingEditCustom}
                onLaunchService={launchService}
                onUpdateSettings={updateSettings}
                onModalStateChange={setChildModalOpen}
              />
            )}

            {activeTab === 'settings' && (
              <SettingsView
                monitors={system.monitors}
                currentMonitor={system.currentMonitor}
                isFullscreen={system.isFullscreen}
                audio={system.audio}
                settings={system.settings}
                runtime={system.runtime}
                memoryStats={memoryStats}
                gamepadConnected={system.gamepadConnected}
                allServices={allServices}
                cookieStatuses={cookieStatuses}
                initialSection={pendingSettingsSection}
                modalCloseSignal={modalCloseSignal}
                onClearInitialSection={clearPendingSettingsSection}
                onUpdateSettings={updateSettings}
                onMoveDisplay={moveDisplay}
                onSetFullscreen={setFullscreen}
                onRefreshSystem={() => postToHost('refreshSystemState')}
                onRequestMemoryStats={requestMemoryStats}
                onFreeMemory={freeMemoryNow}
                onSetVolume={setVolume}
                onToggleMute={toggleMute}
                onSelectAudioDevice={selectAudioDevice}
                onOpenWindowsSound={() => postToHost('openWindowsSound')}
                onSwitchProfile={switchProfile}
                onCheckCookies={checkCookies}
                onConnectAccount={(svc, isReconnect = false) => connectAccount(svc, false, isReconnect)}
                onLaunchService={launchService}
                onSignOutService={signOutService}
                onSignOutAll={() => postToHost('signOutAll')}
                onStartScreensaver={startScreensaver}
                onEnterBlackout={() => postToHost('enterBlackout')}
                onParkInTray={parkInTray}
                onSetStartup={setStartup}
                onOpenSetupWizard={() => setSetupWizardManualOpen(true)}
                onOpenDrmDiagnostics={() => postToHost('openDrmDiagnostics')}
                onExitApp={() => postToHost('exitApp')}
                onModalStateChange={setChildModalOpen}
                onNotify={showToast}
              />
            )}
          </Suspense>
        </ErrorBoundary>
      </main>

      <ErrorBoundary
        resetKey={`${controlCenterOpen}-${appSwitcherOpen}-${screensaverOpen}-${showFirstRunSetup}`}
        label="Aura TV Overlay"
        overlay
        onResetHome={() => {
          setControlCenterOpen(false);
          setAppSwitcherOpen(false);
          setSwitcherGamepadSignal(null);
          setScreensaverOpen(false);
          setAerialGamepadStep(null);
          setScreensaverSceneId(null);
          setSetupWizardManualOpen(false);
        }}
      >
        <Suspense fallback={null}>
          {controlCenterOpen && (
          <ControlCenter
            monitors={system.monitors}
            currentMonitor={system.currentMonitor}
            isFullscreen={system.isFullscreen}
            audio={system.audio}
            network={system.network}
            sleepRemainingMinutes={sleepRemainingMinutes}
            settings={system.settings}
            activeSessions={system.activeSessions}
            onClose={closeControlCenter}
            onMoveDisplay={(dev) => moveDisplay(dev, system.isFullscreen)}
            onToggleFullscreen={() => setFullscreen(!system.isFullscreen)}
            onSetVolume={setVolume}
            onToggleMute={toggleMute}
            onSelectAudioDevice={(devId) => selectAudioDevice(devId, true)}
            onOpenWindowsSound={() => postToHost('openWindowsSound')}
            onSwitchProfile={switchProfile}
            onManageProfiles={() => {
              setPendingSettingsSection('accounts');
              setActiveTab('settings');
            }}
            onSetSleepTimer={setSleepTimer}
            onStartScreensaver={() => startScreensaver()}
            onEnterBlackout={() => postToHost('enterBlackout')}
            onParkInTray={parkInTray}
            onOpenSettings={() => setActiveTab('settings')}
            onOpenAppSwitcher={openAppSwitcher}
            onResumeSession={resumeSession}
            onExitApp={() => postToHost('exitApp')}
          />
        )}

        {appSwitcherOpen && (
          <AppSwitcher
            sessions={system.activeSessions}
            allServices={allServices}
            gamepadActionSignal={switcherGamepadSignal}
            onResume={resumeSession}
            onCloseSession={closeSession}
            onDismiss={closeAppSwitcher}
          />
        )}

        {screensaverOpen && (
          <AerialScreensaver
            category={system.settings.screensaverCategory}
            initialSceneId={screensaverSceneId}
            gamepadStepSignal={aerialGamepadStep}
            onDismiss={dismissScreensaver}
          />
        )}

        {showFirstRunSetup && (
          <FirstRunSetup
            monitors={system.monitors}
            currentMonitor={system.currentMonitor}
            audio={system.audio}
            settings={system.settings}
            onComplete={({ displayDeviceName, audioDeviceId, defaultStreamZoom }) => {
              setSetupWizardManualOpen(false);
              updateSettings((prev) => ({
                ...prev,
                hasCompletedSetup: true,
                preferredAudioDeviceId: audioDeviceId || null,
                autoSwitchAudioToTv: false,
                defaultStreamZoom,
                launchFullscreen: true,
              }));
              selectAudioDevice(audioDeviceId || '', true);
              if (displayDeviceName) {
                moveDisplay(displayDeviceName, true);
              }
            }}
            onSkip={dismissFirstRunSetup}
          />
        )}
        </Suspense>
      </ErrorBoundary>

      {browserToast && <div className="browser-toast liquid-glass-dark">{browserToast}</div>}
    </div>
  );
};
