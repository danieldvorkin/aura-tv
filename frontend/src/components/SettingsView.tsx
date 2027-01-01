import React, { useEffect, useRef, useState } from 'react';
import {
  Check,
  CheckCircle2,
  Edit3,
  ExternalLink,
  Gamepad2,
  Info,
  KeyRound,
  LogOut,
  Minus,
  Monitor,
  Moon,
  PanelBottomClose,
  Plus,
  Power,
  RefreshCw,
  RotateCcw,
  ShieldCheck,
  Sparkles,
  Trash2,
  UserPlus,
  Volume2,
  VolumeX,
  X,
  Zap,
} from 'lucide-react';
import {
  AppSettings,
  AudioState,
  MemorySnapshot,
  MonitorDescriptor,
  ProfileEntry,
  RuntimeInfo,
  StreamingService,
} from '../types';
import { AERIAL_SCENES } from '../data/catalog';
import { getContrastText } from './TopNavBar';
import { focusFirstInScope } from '../utils/spatialNav';
import { playBackSound, playSelectSound } from '../utils/sounds';

export type SettingsTab = 'display' | 'audio' | 'accounts' | 'screensaver' | 'controls' | 'system';

interface Props {
  monitors: MonitorDescriptor[];
  currentMonitor: MonitorDescriptor | null;
  isFullscreen: boolean;
  audio: AudioState;
  settings: AppSettings;
  runtime: RuntimeInfo;
  memoryStats: MemorySnapshot | null;
  gamepadConnected: boolean;
  allServices: StreamingService[];
  cookieStatuses: Record<string, boolean>;
  initialSection?: SettingsTab | null;
  modalCloseSignal?: number;
  onClearInitialSection?: () => void;
  onUpdateSettings: (updater: (prev: AppSettings) => AppSettings, immediate?: boolean) => void;
  onMoveDisplay: (deviceName: string, fullscreen: boolean) => void;
  onSetFullscreen: (fs: boolean) => void;
  onRefreshSystem: () => void;
  onRequestMemoryStats: () => void;
  onFreeMemory: () => void;
  onSetVolume: (vol: number) => void;
  onToggleMute: () => void;
  onSelectAudioDevice: (deviceId: string, rememberPreferred?: boolean) => void;
  onOpenWindowsSound: () => void;
  onSwitchProfile: (profileId: string) => void;
  onCheckCookies: () => void;
  onConnectAccount: (service: StreamingService, isReconnect?: boolean) => void;
  onLaunchService: (service: StreamingService) => void;
  onSignOutService: (service: StreamingService) => void;
  onSignOutAll: () => void;
  onStartScreensaver: (sceneId?: string) => void;
  onEnterBlackout: () => void;
  onParkInTray: () => void;
  onSetStartup: (enabled: boolean, startInTray: boolean) => void;
  onOpenSetupWizard: () => void;
  onOpenDrmDiagnostics: () => void;
  onExitApp: () => void;
  onModalStateChange?: (open: boolean) => void;
  onNotify?: (message: string) => void;
}

const SECTIONS: { id: SettingsTab; label: string; icon: React.ReactNode }[] = [
  { id: 'display', label: 'Display & HDMI TV', icon: <Monitor size={20} /> },
  { id: 'audio', label: 'Audio & Sleep', icon: <Volume2 size={20} /> },
  { id: 'accounts', label: 'Accounts & Profiles', icon: <KeyRound size={20} /> },
  { id: 'screensaver', label: 'Aerial Screensaver', icon: <Sparkles size={20} /> },
  { id: 'controls', label: 'Remote & Shortcuts', icon: <Gamepad2 size={20} /> },
  { id: 'system', label: 'System & DRM', icon: <Info size={20} /> },
];

const AERIAL_CATEGORIES: { id: string; label: string }[] = [
  { id: 'all', label: 'All' },
  { id: 'space', label: 'Space' },
  { id: 'coast', label: 'Coast' },
  { id: 'mountains', label: 'Mountains' },
  { id: 'city', label: 'City' },
];

const PROFILE_ACCENTS = [
  '#38BDF8',
  '#A78BFA',
  '#34D399',
  '#F472B6',
  '#FB923C',
  '#FACC15',
  '#EF4444',
  '#6366F1',
];

function deriveInitials(rawName: string): string {
  const parts = rawName.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return 'TV';
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[1][0]).toUpperCase();
}

export const SettingsView: React.FC<Props> = ({
  monitors,
  currentMonitor,
  isFullscreen,
  audio,
  settings,
  runtime,
  memoryStats,
  gamepadConnected,
  allServices,
  cookieStatuses,
  initialSection,
  modalCloseSignal,
  onClearInitialSection,
  onUpdateSettings,
  onMoveDisplay,
  onSetFullscreen,
  onRefreshSystem,
  onRequestMemoryStats,
  onFreeMemory,
  onSetVolume,
  onToggleMute,
  onSelectAudioDevice,
  onOpenWindowsSound,
  onSwitchProfile,
  onCheckCookies,
  onConnectAccount,
  onLaunchService,
  onSignOutService,
  onSignOutAll,
  onStartScreensaver,
  onEnterBlackout,
  onParkInTray,
  onSetStartup,
  onOpenSetupWizard,
  onOpenDrmDiagnostics,
  onExitApp,
  onModalStateChange,
  onNotify,
}) => {
  const [section, setSection] = useState<SettingsTab>(initialSection || 'display');
  const [confirmSignOutAll, setConfirmSignOutAll] = useState(false);
  const [confirmExit, setConfirmExit] = useState(false);
  const [armedDeleteProfileId, setArmedDeleteProfileId] = useState<string | null>(null);
  const [mediaProbe, setMediaProbe] = useState<{
    checked: boolean;
    playReadySl3000: boolean;
    hevc: boolean;
    av1: boolean;
    vp9: boolean;
    atmos: boolean;
    hdr: boolean;
  }>({
    checked: false,
    playReadySl3000: false,
    hevc: false,
    av1: false,
    vp9: false,
    atmos: false,
    hdr: false,
  });

  // Household Profile Create/Edit Modal
  const [profileModalOpen, setProfileModalOpen] = useState(false);
  const [editingProfileId, setEditingProfileId] = useState<string | null>(null);
  const [profileName, setProfileName] = useState('');
  const [profileInitials, setProfileInitials] = useState('');
  const [profileAccent, setProfileAccent] = useState('#38BDF8');

  const prevCloseSignalRef = useRef(modalCloseSignal);

  useEffect(() => {
    if (initialSection) {
      setSection(initialSection);
      onClearInitialSection?.();
    }
  }, [initialSection, onClearInitialSection]);

  useEffect(() => {
    setConfirmSignOutAll(false);
    setConfirmExit(false);
    setArmedDeleteProfileId(null);
    if (section === 'accounts') {
      onCheckCookies();
    }
  }, [section, onCheckCookies]);

  // Live memory footprint polling whenever System & DRM tab is open (zero cost when closed)
  useEffect(() => {
    if (section !== 'system') return;
    onRequestMemoryStats();
    const id = window.setInterval(onRequestMemoryStats, 10000);
    return () => window.clearInterval(id);
  }, [section, onRequestMemoryStats]);

  // Live hardware 4K / PlayReady SL3000 / codec readiness probe whenever System & DRM tab opens
  useEffect(() => {
    if (section !== 'system') return;
    let cancelled = false;
    const runProbe = async () => {
      const mse = typeof MediaSource !== 'undefined';
      const hevc = mse && MediaSource.isTypeSupported('video/mp4; codecs="hvc1.1.6.L150.90"');
      const av1 = mse && MediaSource.isTypeSupported('video/mp4; codecs="av01.0.12M.10"');
      const vp9 = mse && MediaSource.isTypeSupported('video/webm; codecs="vp09.00.50.08"');
      const atmos = mse && MediaSource.isTypeSupported('audio/mp4; codecs="ec-3"');
      const hdr =
        typeof window !== 'undefined' &&
        typeof window.matchMedia === 'function' &&
        window.matchMedia('(dynamic-range: high)').matches;

      let playReadySl3000 = false;
      if (typeof navigator !== 'undefined' && typeof navigator.requestMediaKeySystemAccess === 'function') {
        try {
          await navigator.requestMediaKeySystemAccess('com.microsoft.playready.recommendation.3000', [
            {
              initDataTypes: ['cenc'],
              videoCapabilities: [
                { contentType: 'video/mp4; codecs="hvc1.1.6.L150.90"', robustness: '3000' },
                { contentType: 'video/mp4; codecs="avc1.640033"', robustness: '3000' },
              ],
            },
          ]);
          playReadySl3000 = true;
        } catch {
          playReadySl3000 = false;
        }
      }

      if (!cancelled) {
        setMediaProbe({ checked: true, playReadySl3000, hevc, av1, vp9, atmos, hdr });
      }
    };
    void runProbe();
    return () => {
      cancelled = true;
    };
  }, [section, currentMonitor?.deviceName, currentMonitor?.width, currentMonitor?.height]);

  // Auto-disarm destructive buttons after 4 seconds
  useEffect(() => {
    if (!confirmSignOutAll) return;
    const t = window.setTimeout(() => setConfirmSignOutAll(false), 4000);
    return () => window.clearTimeout(t);
  }, [confirmSignOutAll]);

  useEffect(() => {
    if (!confirmExit) return;
    const t = window.setTimeout(() => setConfirmExit(false), 4000);
    return () => window.clearTimeout(t);
  }, [confirmExit]);

  useEffect(() => {
    if (!armedDeleteProfileId) return;
    const t = window.setTimeout(() => setArmedDeleteProfileId(null), 4000);
    return () => window.clearTimeout(t);
  }, [armedDeleteProfileId]);

  // Profile modal focus scope + Gamepad B / Esc handling
  useEffect(() => {
    onModalStateChange?.(profileModalOpen);
    if (profileModalOpen) {
      const t = window.setTimeout(() => focusFirstInScope('.modal-card input'), 40);
      return () => window.clearTimeout(t);
    }
  }, [profileModalOpen, onModalStateChange]);

  useEffect(() => {
    return () => {
      onModalStateChange?.(false);
    };
  }, [onModalStateChange]);

  useEffect(() => {
    if (modalCloseSignal !== prevCloseSignalRef.current) {
      prevCloseSignalRef.current = modalCloseSignal;
      if (profileModalOpen) setProfileModalOpen(false);
    }
  }, [modalCloseSignal, profileModalOpen]);

  useEffect(() => {
    if (!profileModalOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        setProfileModalOpen(false);
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [profileModalOpen]);

  const openCreateProfile = () => {
    playSelectSound();
    setEditingProfileId(null);
    setProfileName('');
    setProfileInitials('');
    setProfileAccent(PROFILE_ACCENTS[settings.profiles.length % PROFILE_ACCENTS.length]);
    setProfileModalOpen(true);
  };

  const openEditProfile = (p: ProfileEntry) => {
    playSelectSound();
    setEditingProfileId(p.id);
    setProfileName(p.name);
    setProfileInitials(p.initials);
    setProfileAccent(p.accent || '#38BDF8');
    setProfileModalOpen(true);
  };

  const saveProfile = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmedName = profileName.trim();
    if (!trimmedName) return;
    const cleanInitials = (profileInitials.trim() || deriveInitials(trimmedName))
      .slice(0, 2)
      .toUpperCase();

    if (editingProfileId) {
      onUpdateSettings((prev) => ({
        ...prev,
        profiles: prev.profiles.map((p) =>
          p.id === editingProfileId
            ? { ...p, name: trimmedName, initials: cleanInitials, accent: profileAccent }
            : p
        ),
      }));
      onNotify?.(`Updated profile “${trimmedName}”`);
    } else {
      const id = `profile-${Date.now()}`;
      const created: ProfileEntry = {
        id,
        name: trimmedName,
        initials: cleanInitials,
        accent: profileAccent,
        pinnedAppIds: [...settings.pinnedAppIds],
        upNext: [],
        recentAppIds: [],
      };
      onUpdateSettings((prev) => ({
        ...prev,
        profiles: [...prev.profiles, created],
      }));
      onNotify?.(`Added household profile “${trimmedName}”`);
    }

    playSelectSound();
    setProfileModalOpen(false);
  };

  const deleteProfile = (p: ProfileEntry) => {
    if (settings.profiles.length <= 1) return;
    if (armedDeleteProfileId !== p.id) {
      playSelectSound();
      setArmedDeleteProfileId(p.id);
      return;
    }
    playBackSound();
    setArmedDeleteProfileId(null);
    onUpdateSettings((prev) => {
      const remaining = prev.profiles.filter((x) => x.id !== p.id);
      if (remaining.length === 0) return prev;
      if (prev.activeProfileId === p.id) {
        const fallback = remaining[0];
        return {
          ...prev,
          profiles: remaining,
          activeProfileId: fallback.id,
          pinnedAppIds: fallback.pinnedAppIds ? [...fallback.pinnedAppIds] : [...prev.pinnedAppIds],
          upNext: fallback.upNext ? [...fallback.upNext] : [],
          recentAppIds: fallback.recentAppIds ? [...fallback.recentAppIds] : [],
        };
      }
      return { ...prev, profiles: remaining };
    });
    onNotify?.(`Deleted profile “${p.name}”`);
    window.requestAnimationFrame(() => focusFirstInScope('.profile-manager-card .focusable, .settings-pane-header .hero-btn-primary'));
  };

  const adjustPerServiceZoom = (serviceId: string, delta: number, reset = false) => {
    playSelectSound();
    onUpdateSettings((prev) => {
      const nextMap = { ...(prev.serviceZoomLevels || {}) };
      if (reset) {
        delete nextMap[serviceId];
      } else {
        const cur = nextMap[serviceId] ?? prev.defaultStreamZoom ?? 1.0;
        nextMap[serviceId] = Math.round(Math.max(0.75, Math.min(1.75, cur + delta)) * 100) / 100;
      }
      return { ...prev, serviceZoomLevels: nextMap };
    });
    if (reset) {
      window.requestAnimationFrame(() => focusFirstInScope('.zoom-override-row .focusable, .settings-pane .seg-btn.is-active'));
    }
  };

  const resetAllServiceZooms = () => {
    playBackSound();
    onUpdateSettings((prev) => ({ ...prev, serviceZoomLevels: {} }));
    onNotify?.('Reset all per-service zoom overrides to default');
  };

  const enabledServices = allServices.filter((s) => settings.enabledAppIds.includes(s.id));
  const connectedCount = enabledServices.filter((s) => Boolean(cookieStatuses[s.id])).length;
  const zoomOverrideEntries = Object.entries(settings.serviceZoomLevels || {}).map(([id, zoom]) => ({
    id,
    zoom,
    service: allServices.find((s) => s.id === id),
  }));

  return (
    <div className="page-container settings-layout">
      <aside className="settings-sidebar liquid-glass">
        <div className="settings-sidebar-header">
          <h1>Settings</h1>
          <span>Aura TV {runtime.appVersion}</span>
        </div>
        <div className="settings-nav-list">
          {SECTIONS.map((s) => (
            <button
              key={s.id}
              type="button"
              className={`settings-nav-item focusable ${section === s.id ? 'is-active' : ''}`}
              onClick={() => {
                playSelectSound();
                setSection(s.id);
              }}
            >
              {s.icon}
              <span>{s.label}</span>
            </button>
          ))}
        </div>
      </aside>

      <div className="settings-content">
        {section === 'display' && (
          <div key="display" className="settings-pane">
            <div className="settings-pane-header">
              <div>
                <h2>Display &amp; Wall HDMI TV</h2>
                <p>
                  Choose which connected monitor or HDMI wall TV Aura TV launches onto. Your display hardware ID is remembered even across reboots and HDMI reconnects.
                </p>
              </div>
              <div className="settings-header-btns">
                <button
                  type="button"
                  className="glass-pill-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onOpenSetupWizard();
                  }}
                >
                  <span>TV Setup Wizard</span>
                </button>
                <button
                  type="button"
                  className="glass-pill-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onRefreshSystem();
                  }}
                >
                  <RefreshCw size={16} />
                  <span>Rescan</span>
                </button>
              </div>
            </div>

            <div className="monitors-grid">
              {monitors.map((mon) => {
                const isActive = currentMonitor?.deviceName === mon.deviceName;
                return (
                  <div
                    key={mon.deviceName}
                    className={`monitor-card liquid-glass ${isActive ? 'is-active' : ''}`}
                  >
                    <div className="monitor-card-top">
                      <Monitor size={26} />
                      <span className={`monitor-pill ${isActive ? 'is-live' : ''}`}>
                        {isActive
                          ? 'Active TV Target'
                          : mon.isHdmi
                            ? 'HDMI Display'
                            : mon.isPrimary
                              ? 'Primary Display'
                              : 'External'}
                      </span>
                    </div>
                    <h3>{mon.friendlyName}</h3>
                    <div className="monitor-specs">
                      {mon.width} × {mon.height} · {mon.refreshRateHz}Hz · DPI {Math.round(mon.dpiScale * 100)}%
                    </div>
                    <button
                      type="button"
                      className={`focusable ${isActive ? 'glass-pill-btn' : 'hero-btn-primary'}`}
                      onClick={() => {
                        playSelectSound();
                        onMoveDisplay(mon.deviceName, isFullscreen);
                      }}
                    >
                      {isActive ? 'Currently Showing Here' : 'Send Aura TV to This Display'}
                    </button>
                  </div>
                );
              })}
            </div>

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>Borderless Fullscreen Mode (F11)</strong>
                  <span>Recommended when running on your HDMI wall TV.</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${isFullscreen ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onSetFullscreen(!isFullscreen);
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>10-Foot Home UI Scale ({Math.round(settings.uiScale * 100)}%)</strong>
                  <span>Scales Home menus, text, and cards for sitting 6–12 feet from your wall TV.</span>
                </div>
                <div className="slider-inline">
                  <input
                    type="range"
                    min={85}
                    max={130}
                    step={5}
                    value={Math.round(settings.uiScale * 100)}
                    onChange={(e) => {
                      const val = Number(e.target.value) / 100;
                      onUpdateSettings((prev) => ({ ...prev, uiScale: val }), false);
                    }}
                    className="tv-slider focusable"
                    aria-label="10-Foot Home UI Scale"
                  />
                </div>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Always Prefer Highest Resolution</strong>
                  <span>
                    Auto-selects maximum quality on YouTube (up to 4K60 HDR), Twitch (Source), and supported web players, while presenting full desktop Microsoft Edge identity for PlayReady 4K.
                  </span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.preferHighestQuality !== false ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onUpdateSettings((prev) => ({
                      ...prev,
                      preferHighestQuality: prev.preferHighestQuality === false,
                    }));
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Native 100% Pixel Zoom During Video</strong>
                  <span>
                    Keeps your enlarged menu zoom while browsing, then switches to native 1:1 pixels while full-viewport video plays so players never cap resolution to a zoomed viewport.
                  </span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.autoNativeVideoZoom !== false ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onUpdateSettings((prev) => ({
                      ...prev,
                      autoNativeVideoZoom: prev.autoNativeVideoZoom === false,
                    }));
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Default Streaming Website Zoom ({Math.round((settings.defaultStreamZoom || 1) * 100)}%)</strong>
                  <span>Scales Crave, Netflix, Disney+, and Apple TV+ menus on 4K TVs.</span>
                </div>
                <div className="segmented-pills">
                  {[1.0, 1.15, 1.25, 1.4].map((z) => (
                    <button
                      key={z}
                      type="button"
                      className={`seg-btn focusable ${Math.abs((settings.defaultStreamZoom || 1) - z) < 0.03 ? 'is-active' : ''}`}
                      onClick={() => {
                        playSelectSound();
                        onUpdateSettings((prev) => ({ ...prev, defaultStreamZoom: z }));
                      }}
                    >
                      {Math.round(z * 100)}%
                    </button>
                  ))}
                </div>
              </div>

              <div className="settings-row settings-row-col">
                <div className="settings-subhead-row">
                  <div>
                    <strong>Per-Service Web Zoom Overrides</strong>
                    <span>Fine-tune individual apps via Ctrl + / − while streaming or right-clicking any Home tile.</span>
                  </div>
                  {zoomOverrideEntries.length > 0 && (
                    <button
                      type="button"
                      className="glass-pill-btn focusable"
                      onClick={resetAllServiceZooms}
                    >
                      <RotateCcw size={14} />
                      <span>Reset All</span>
                    </button>
                  )}
                </div>

                {zoomOverrideEntries.length === 0 ? (
                  <div className="zoom-empty-hint">
                    All streaming services are currently using your {Math.round((settings.defaultStreamZoom || 1) * 100)}% default zoom.
                  </div>
                ) : (
                  <div className="zoom-overrides-list">
                    {zoomOverrideEntries.map(({ id, zoom, service }) => (
                      <div key={id} className="zoom-override-row">
                        <div className="account-info">
                          <span
                            className="hero-service-dot"
                            style={{ background: service?.glowColor || '#38BDF8' }}
                          />
                          <strong>{service?.name || id}</strong>
                        </div>
                        <div className="zoom-override-controls">
                          <button
                            type="button"
                            className="tile-zoom-btn focusable"
                            aria-label={`Decrease zoom for ${service?.name || id}`}
                            onClick={() => adjustPerServiceZoom(id, -0.05)}
                          >
                            <Minus size={14} />
                          </button>
                          <span className="tile-zoom-val">{Math.round(zoom * 100)}%</span>
                          <button
                            type="button"
                            className="tile-zoom-btn focusable"
                            aria-label={`Increase zoom for ${service?.name || id}`}
                            onClick={() => adjustPerServiceZoom(id, +0.05)}
                          >
                            <Plus size={14} />
                          </button>
                          <button
                            type="button"
                            className="glass-pill-btn focusable"
                            onClick={() => adjustPerServiceZoom(id, 0, true)}
                          >
                            Reset
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>
          </div>
        )}

        {section === 'audio' && (
          <div key="audio" className="settings-pane">
            <div className="settings-pane-header">
              <div>
                <div className="connected-title-row">
                  <h2>Aura TV Audio Output (App-Only)</h2>
                  <span className={audio.isAppRouted ? 'connected-count-pill' : 'monitor-pill'}>
                    {audio.isAppRouted ? 'App-Only Routed · Global Untouched' : 'Following Windows Default'}
                  </span>
                </div>
                <p>
                  Routes <strong>only Aura TV</strong> to your Wall HDMI TV or speakers. Your global Windows sound output (desk speakers, headphones, Discord, games) is never changed.
                </p>
              </div>
              <div className="settings-header-btns">
                <button
                  type="button"
                  className="glass-pill-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onEnterBlackout();
                  }}
                >
                  <Moon size={16} />
                  <span>OLED TV Sleep</span>
                </button>
                <button
                  type="button"
                  className="glass-pill-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onOpenWindowsSound();
                  }}
                >
                  <span>Windows Volume Mixer</span>
                  <ExternalLink size={15} />
                </button>
              </div>
            </div>

            {audio.devices.length > 0 && (
              <div className="settings-group">
                <div className="settings-row settings-row-col">
                  <strong>Output Device for Aura TV Only</strong>
                  <span>
                    Pick your HDMI Wall TV below to send only Aura TV&apos;s sound there, or choose Windows Default to follow your PC&apos;s current audio device.
                  </span>
                  <div className="audio-devices-grid">
                    {audio.devices.map((dev) => {
                      const isDef = Boolean(dev.isDefault);
                      return (
                        <button
                          key={dev.id || '__default__'}
                          type="button"
                          className={`audio-device-card focusable ${isDef ? 'is-active' : ''}`}
                          onClick={() => {
                            playSelectSound();
                            onSelectAudioDevice(dev.id, true);
                          }}
                        >
                          <Volume2 size={18} />
                          <span className="audio-device-label">{dev.name}</span>
                          {isDef && <Check size={16} />}
                        </button>
                      );
                    })}
                  </div>
                </div>
              </div>
            )}

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>
                    {audio.isAppRouted ? 'Aura TV Output Volume' : 'Output Volume'} ({audio.muted ? 'Muted' : `${audio.volumePercent}%`})
                  </strong>
                  <span>{audio.deviceName || 'Windows Default Audio'}</span>
                </div>
                <div className="slider-with-btn">
                  <input
                    type="range"
                    min={0}
                    max={100}
                    step={5}
                    value={audio.volumePercent}
                    onChange={(e) => onSetVolume(Number(e.target.value))}
                    className="tv-slider focusable"
                    aria-label="Master Volume"
                  />
                  <button
                    type="button"
                    className="glass-pill-btn focusable"
                    onClick={() => {
                      playSelectSound();
                      onToggleMute();
                    }}
                  >
                    {audio.muted ? <VolumeX size={18} /> : <Volume2 size={18} />}
                    <span>{audio.muted ? 'Unmute' : 'Mute'}</span>
                  </button>
                </div>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Keep Wall TV Display Awake</strong>
                  <span>Prevents Windows display sleep while Aura TV is open (automatically released during OLED Sleep, Tray Park, or when minimized).</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.keepAwake ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onUpdateSettings((prev) => ({ ...prev, keepAwake: !prev.keepAwake }));
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Auto-Pause &amp; Mute When Returning Home</strong>
                  <span>Pauses and mutes background streams immediately when you switch back to Home.</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.pauseBackgroundStreams ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onUpdateSettings((prev) => ({
                      ...prev,
                      pauseBackgroundStreams: !prev.pauseBackgroundStreams,
                    }));
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>tvOS Navigation Sound Effects</strong>
                  <span>Subtle tactile acoustic clicks when moving focus and launching tiles.</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.soundEffectsEnabled ? 'is-on' : ''}`}
                  onClick={() =>
                    onUpdateSettings((prev) => ({
                      ...prev,
                      soundEffectsEnabled: !prev.soundEffectsEnabled,
                    }))
                  }
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>
            </div>
          </div>
        )}

        {section === 'accounts' && (
          <div key="accounts" className="settings-pane">
            {/* Household Profiles Manager */}
            <div className="settings-pane-header">
              <div>
                <h2>Household Profiles</h2>
                <p>
                  Each profile keeps its own Top Dock pins, Up Next watchlist, and recent apps.
                </p>
              </div>
              <button
                type="button"
                className="hero-btn-primary focusable"
                onClick={openCreateProfile}
              >
                <UserPlus size={18} />
                <span>Add Profile</span>
              </button>
            </div>

            <div className="profiles-manager-grid">
              {settings.profiles.map((p) => {
                const isActive = p.id === settings.activeProfileId;
                const isArmedDelete = armedDeleteProfileId === p.id;
                const pinCount = (p.pinnedAppIds || settings.pinnedAppIds).length;
                const upNextCount = (p.upNext || []).length;

                return (
                  <div
                    key={p.id}
                    className={`profile-manager-card liquid-glass ${isActive ? 'is-active' : ''}`}
                  >
                    <div className="profile-card-head">
                      <span
                        className="profile-card-avatar"
                        style={{ background: p.accent, color: getContrastText(p.accent) }}
                      >
                        {p.initials}
                      </span>
                      <div className="profile-card-meta">
                        <div className="profile-card-title-row">
                          <strong>{p.name}</strong>
                          {isActive && <span className="store-badge-pin">Active</span>}
                        </div>
                        <span>
                          {pinCount} pinned · {upNextCount} Up Next
                        </span>
                      </div>
                    </div>

                    <div className="profile-card-actions">
                      {!isActive && (
                        <button
                          type="button"
                          className="store-btn-launch focusable"
                          onClick={() => {
                            playSelectSound();
                            onSwitchProfile(p.id);
                          }}
                        >
                          Switch
                        </button>
                      )}
                      <button
                        type="button"
                        className="store-btn-ghost focusable"
                        onClick={() => openEditProfile(p)}
                      >
                        <Edit3 size={14} />
                        <span>Edit</span>
                      </button>
                      {settings.profiles.length > 1 && (
                        <button
                          type="button"
                          className={`store-btn-danger focusable ${isArmedDelete ? 'is-armed' : ''}`}
                          onClick={() => deleteProfile(p)}
                        >
                          <Trash2 size={14} />
                          <span>{isArmedDelete ? 'Confirm?' : 'Delete'}</span>
                        </button>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>

            {/* Connected Streaming Accounts Hub */}
            <div className="settings-pane-header" style={{ marginTop: '0.6rem' }}>
              <div>
                <div className="connected-title-row">
                  <h2>Connected Streaming Accounts</h2>
                  <span className="connected-count-pill">
                    {connectedCount} of {enabledServices.length} Connected
                  </span>
                </div>
                <p>
                  Click <strong>Connect Account</strong> to sign in once inside a clean desktop window (password managers &amp; Ctrl+V supported). Aura TV automatically verifies your login, returns here, and opens straight into your library from Home.
                </p>
              </div>
              <button
                type="button"
                className={`store-btn-danger focusable ${confirmSignOutAll ? 'is-armed' : ''}`}
                onClick={() => {
                  if (!confirmSignOutAll) {
                    playSelectSound();
                    setConfirmSignOutAll(true);
                    return;
                  }
                  playBackSound();
                  setConfirmSignOutAll(false);
                  onSignOutAll();
                }}
              >
                <LogOut size={16} />
                <span>{confirmSignOutAll ? 'Confirm: Disconnect All?' : 'Disconnect All'}</span>
              </button>
            </div>

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>YouTube Leanback TV Interface (youtube.com/tv)</strong>
                  <span>
                    Uses Smart TV remote-friendly YouTube UI for D-pad &amp; Xbox gamepad navigation. Turn off for standard desktop YouTube.
                  </span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.youtubeTvMode ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onUpdateSettings((prev) => ({ ...prev, youtubeTvMode: !prev.youtubeTvMode }));
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>
            </div>

            <div className="accounts-list">
              {enabledServices.map((svc) => {
                const connected = Boolean(cookieStatuses[svc.id]);
                return (
                  <div key={svc.id} className="account-row">
                    <div className="account-info">
                      <span className="hero-service-dot" style={{ background: svc.glowColor }} />
                      <div>
                        <strong>{svc.name}</strong>
                        <span className={connected ? 'status-signed' : 'status-guest'}>
                          {connected
                            ? '✓ Connected — Opens straight into your library'
                            : 'Not Connected — Connect once in desktop sign-in window'}
                        </span>
                      </div>
                    </div>
                    <div className="account-actions">
                      {connected ? (
                        <>
                          <button
                            type="button"
                            className="store-btn-launch focusable"
                            onClick={() => onLaunchService(svc)}
                          >
                            Launch
                          </button>
                          <button
                            type="button"
                            className="glass-pill-btn focusable"
                            onClick={() => onConnectAccount(svc, true)}
                          >
                            Reconnect
                          </button>
                          <button
                            type="button"
                            className="store-btn-danger focusable"
                            onClick={() => onSignOutService(svc)}
                          >
                            Disconnect
                          </button>
                        </>
                      ) : (
                        <>
                          <button
                            type="button"
                            className="hero-btn-primary account-connect-btn focusable"
                            onClick={() => onConnectAccount(svc, false)}
                          >
                            <KeyRound size={15} />
                            <span>Connect Account</span>
                          </button>
                          <button
                            type="button"
                            className="glass-pill-btn focusable"
                            onClick={() => onLaunchService(svc)}
                          >
                            Open
                          </button>
                        </>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        )}

        {section === 'screensaver' && (
          <div key="screensaver" className="settings-pane">
            <div className="settings-pane-header">
              <div>
                <h2>Aerial Screensaver</h2>
                <p>Ambient slow-drifting Aerial scenes activate automatically when idle on Home (paused automatically during video streaming).</p>
              </div>
              <button
                type="button"
                className="hero-btn-primary focusable"
                onClick={() => {
                  playSelectSound();
                  onStartScreensaver();
                }}
              >
                <Sparkles size={18} />
                <span>Preview Aerials Now</span>
              </button>
            </div>

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>Start After Idle Time</strong>
                  <span>Automatically enters Aerial mode when idle on the Home Screen.</span>
                </div>
                <div className="segmented-pills">
                  {[0, 2, 5, 10, 15].map((mins) => (
                    <button
                      key={mins}
                      type="button"
                      className={`seg-btn focusable ${settings.screensaverTimeoutMinutes === mins ? 'is-active' : ''}`}
                      onClick={() => {
                        playSelectSound();
                        onUpdateSettings((prev) => ({ ...prev, screensaverTimeoutMinutes: mins }));
                      }}
                    >
                      {mins === 0 ? 'Never' : `${mins}m`}
                    </button>
                  ))}
                </div>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Aerial Theme Filter</strong>
                  <span>Choose which locations appear during your ambient screensaver.</span>
                </div>
                <div className="segmented-pills">
                  {AERIAL_CATEGORIES.map((c) => (
                    <button
                      key={c.id}
                      type="button"
                      className={`seg-btn focusable ${(settings.screensaverCategory || 'all') === c.id ? 'is-active' : ''}`}
                      onClick={() => {
                        playSelectSound();
                        onUpdateSettings((prev) => ({ ...prev, screensaverCategory: c.id }));
                      }}
                    >
                      {c.label}
                    </button>
                  ))}
                </div>
              </div>
            </div>

            <div className="aerial-gallery-grid">
              {AERIAL_SCENES.map((scene) => (
                <button
                  key={scene.id}
                  type="button"
                  className="aerial-preview-card focusable"
                  style={{ backgroundImage: `url(${scene.image})` }}
                  onClick={() => {
                    playSelectSound();
                    onStartScreensaver(scene.id);
                  }}
                >
                  <div className="continue-card-scrim" />
                  <div className="aerial-preview-label">
                    <strong>{scene.title}</strong>
                    <span>{scene.region}</span>
                  </div>
                </button>
              ))}
            </div>
          </div>
        )}

        {section === 'controls' && (
          <div key="controls" className="settings-pane">
            <div className="settings-pane-header">
              <div>
                <h2>Remote, Keyboard &amp; Xbox Controller</h2>
                <p>
                  Designed for wireless keyboards, air mice, media remotes, and Xbox / XInput-compatible controllers.
                </p>
              </div>
              <span className={`monitor-pill ${gamepadConnected ? 'is-live' : ''}`}>
                {gamepadConnected ? 'Xbox / XInput Controller Connected' : 'No XInput Controller Detected'}
              </span>
            </div>

            <div className="shortcuts-grid">
              <div className="shortcut-card liquid-glass focusable" tabIndex={0}>
                <h3>Keyboard, Mouse &amp; Media Remote</h3>
                <ul>
                  <li><kbd>Arrow Keys + Enter</kbd><span>Navigate tiles, tabs &amp; controls</span></li>
                  <li><kbd>Right-Click / Shift+F10</kbd><span>Tile quick menu (zoom, pin, sign-out)</span></li>
                  <li><kbd>Double-Tap Esc</kbd> / <kbd>Alt + Home</kbd><span>Return to Aura Home from any stream</span></li>
                  <li><kbd>Ctrl + Shift + C</kbd><span>Open Control Center (Audio, Sleep &amp; TV)</span></li>
                  <li><kbd>Ctrl + Shift + M</kbd><span>Move Aura TV to next Display / Wall TV</span></li>
                  <li><kbd>Ctrl + Shift + T</kbd><span>Park Aura TV quietly in System Tray</span></li>
                  <li><kbd>Ctrl + Tab</kbd><span>Open Apple TV App Switcher</span></li>
                  <li><kbd>Ctrl + / − / 0</kbd><span>Zoom active streaming website</span></li>
                  <li><kbd>F11</kbd> / <kbd>Alt + Enter</kbd><span>Toggle Borderless Fullscreen</span></li>
                  <li><kbd>Top Floating Pill</kbd><span>Always visible while browsing (Home · Controls · Exit)</span></li>
                  <li><kbd>Top Edge / Corners</kbd><span>Move mouse to top edge or top-right during video</span></li>
                  <li><kbd>Alt + F4</kbd><span>Exit Aura TV cleanly from anywhere</span></li>
                </ul>
              </div>

              <div className="shortcut-card liquid-glass focusable" tabIndex={0}>
                <h3>Xbox / XInput Controller</h3>
                <ul>
                  <li><kbd>D-Pad / Left Stick</kbd><span>10-foot navigation &amp; slider adjustment</span></li>
                  <li><kbd>A</kbd><span>Select / Launch App</span></li>
                  <li><kbd>B</kbd><span>Back / Close Drawer / Peek Stream Bar</span></li>
                  <li><kbd>Hold B (0.7s)</kbd> / <kbd>View</kbd><span>Return to Aura Home from any stream</span></li>
                  <li><kbd>Double-Tap View</kbd><span>Open App Switcher</span></li>
                  <li><kbd>Y</kbd> / <kbd>Menu</kbd><span>Open Control Center anywhere</span></li>
                  <li><kbd>X</kbd><span>Play / Pause active stream</span></li>
                  <li><kbd>LB / RB</kbd><span>Master Volume Down / Up</span></li>
                </ul>
              </div>
            </div>
          </div>
        )}

        {section === 'system' && (
          <div key="system" className="settings-pane">
            <div className="settings-pane-header">
              <div>
                <h2>System, Windows Startup &amp; DRM</h2>
                <p>Built on native Evergreen Microsoft Edge WebView2 for hardware PlayReady SL3000 &amp; Widevine playback.</p>
              </div>
            </div>

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>Launch Aura TV on Windows Sign-In</strong>
                  <span>Automatically starts Aura TV when you boot your PC (stored cleanly in HKCU Run).</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.launchAtStartup ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onSetStartup(!settings.launchAtStartup, settings.startInTray);
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>

              <div className="settings-row">
                <div>
                  <strong>Start Parked in System Tray (--tray)</strong>
                  <span>Starts silently in the tray with zero CPU/GPU usage until clicked or launched again.</span>
                </div>
                <button
                  type="button"
                  className={`tv-toggle focusable ${settings.startInTray ? 'is-on' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    const nextTray = !settings.startInTray;
                    if (settings.launchAtStartup) {
                      onSetStartup(true, nextTray);
                    } else {
                      onUpdateSettings((prev) => ({ ...prev, startInTray: nextTray }));
                    }
                  }}
                >
                  <span className="tv-toggle-knob" />
                </button>
              </div>
            </div>

            <div className="settings-group">
              <div className="settings-row">
                <div>
                  <strong>Memory Footprint &amp; Guard</strong>
                  <span>
                    {memoryStats
                      ? `Host: ${memoryStats.hostWorkingSetMb.toFixed(0)} MB · WebView2 (${memoryStats.webViewProcessCount} procs): ${memoryStats.webViewTotalMb.toFixed(0)} MB · Total: ${memoryStats.totalMb.toFixed(0)} MB · Warm Tabs: ${memoryStats.warmSessionCount} (${memoryStats.suspendedSessionCount} suspended) · System RAM: ${memoryStats.systemMemoryLoadPercent}%`
                      : 'Measuring Aura TV host & WebView2 memory usage…'}
                  </span>
                </div>
                <button
                  type="button"
                  className="glass-pill-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onFreeMemory();
                  }}
                >
                  <Zap size={16} />
                  <span>Free Memory Now</span>
                </button>
              </div>
              <div className="settings-row">
                <div>
                  <strong>PlayReady SL3000 (4K Hardware DRM)</strong>
                  <span>
                    {!mediaProbe.checked
                      ? 'Checking hardware Trusted Execution Environment…'
                      : mediaProbe.playReadySl3000
                        ? 'Hardware-secure PlayReady SL3000 active (Netflix & PlayReady 4K UHD capable on 4K HDCP 2.2 displays)'
                        : 'Software/SL2000 fallback detected on current display (move Aura TV onto an HDCP 2.2 HDMI TV for 4K PlayReady)'}
                  </span>
                </div>
                <span className={mediaProbe.playReadySl3000 ? 'status-signed-pill' : 'monitor-pill'}>
                  {mediaProbe.playReadySl3000 && <CheckCircle2 size={16} />}
                  <span>
                    {!mediaProbe.checked ? 'Checking…' : mediaProbe.playReadySl3000 ? 'SL3000 Active' : 'SL2000 / L3'}
                  </span>
                </span>
              </div>
              <div className="settings-row">
                <div>
                  <strong>Hardware 4K Video &amp; Audio Codecs</strong>
                  <span>
                    {!mediaProbe.checked
                      ? 'Inspecting GPU video decoder capabilities…'
                      : [
                          mediaProbe.hevc ? 'HEVC (H.265 4K)' : null,
                          mediaProbe.av1 ? 'AV1 (4K 10-bit)' : null,
                          mediaProbe.vp9 ? 'VP9 (4K60)' : null,
                          mediaProbe.atmos ? 'Dolby Digital+ (ec-3)' : null,
                          mediaProbe.hdr ? 'Windows HDR On' : 'SDR Output',
                        ]
                          .filter(Boolean)
                          .join(' · ')}
                  </span>
                </div>
                <span className="monitor-pill is-live">
                  {currentMonitor ? `${currentMonitor.width}×${currentMonitor.height} · ${currentMonitor.refreshRateHz}Hz` : 'GPU Decoders'}
                </span>
              </div>
              <div className="settings-row">
                <div>
                  <strong>Provider Account Quality Tip</strong>
                  <span>
                    For maximum bitrate on subscription plans, set Netflix Account → Playback Settings to <strong>High</strong> and Plex Web → Settings → Quality to <strong>Maximum</strong>.
                  </span>
                </div>
              </div>
              <div className="settings-row">
                <div>
                  <strong>WebView2 Engine Version</strong>
                  <span>{runtime.webView2Version || 'Evergreen Runtime'}</span>
                </div>
              </div>
              <div className="settings-row">
                <div>
                  <strong>Persistent Sign-In Profile Folder</strong>
                  <span className="mono-path">{runtime.profilePath}</span>
                </div>
              </div>
            </div>

            <div className="system-actions-row">
              <button
                type="button"
                className="glass-pill-btn focusable"
                onClick={() => {
                  playSelectSound();
                  onParkInTray();
                }}
              >
                <PanelBottomClose size={18} />
                <span>Park in System Tray</span>
              </button>

              <button
                type="button"
                className="glass-pill-btn focusable"
                onClick={() => {
                  playSelectSound();
                  onOpenDrmDiagnostics();
                }}
              >
                <ShieldCheck size={18} />
                <span>Open DRM Diagnostics (edge://media-internals)</span>
              </button>

              <button
                type="button"
                className={`store-btn-danger focusable ${confirmExit ? 'is-armed' : ''}`}
                onClick={() => {
                  if (!confirmExit) {
                    playSelectSound();
                    setConfirmExit(true);
                    return;
                  }
                  playBackSound();
                  onExitApp();
                }}
              >
                <Power size={18} />
                <span>{confirmExit ? 'Press Again to Exit Aura TV' : 'Exit Aura TV'}</span>
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Add / Edit Household Profile Modal */}
      {profileModalOpen && (
        <div className="modal-backdrop" onClick={() => setProfileModalOpen(false)}>
          <form
            className="modal-card liquid-glass-dark"
            data-focus-scope="active"
            onClick={(e) => e.stopPropagation()}
            onSubmit={saveProfile}
          >
            <div className="modal-header">
              <h2>{editingProfileId ? 'Edit Household Profile' : 'Add Household Profile'}</h2>
              <button
                type="button"
                className="cc-icon-btn focusable"
                onClick={() => setProfileModalOpen(false)}
                aria-label="Close modal"
              >
                <X size={20} />
              </button>
            </div>

            <div className="profile-preview-banner">
              <span
                className="profile-card-avatar profile-avatar-lg"
                style={{ background: profileAccent, color: getContrastText(profileAccent) }}
              >
                {(profileInitials.trim() || deriveInitials(profileName || 'TV')).slice(0, 2).toUpperCase()}
              </span>
              <div>
                <strong>{profileName.trim() || 'New Profile'}</strong>
                <span>Gets its own Top Dock pins &amp; Up Next queue</span>
              </div>
            </div>

            <div className="form-row-2">
              <label className="form-field">
                <span>Initials</span>
                <input
                  type="text"
                  className="focusable"
                  maxLength={2}
                  placeholder={deriveInitials(profileName || 'TV')}
                  value={profileInitials}
                  onChange={(e) => setProfileInitials(e.target.value.toUpperCase())}
                />
              </label>

              <label className="form-field">
                <span>Profile Name</span>
                <input
                  type="text"
                  className="focusable"
                  required
                  maxLength={24}
                  placeholder="e.g. Daniel, Movie Night, Kids"
                  value={profileName}
                  onChange={(e) => setProfileName(e.target.value)}
                />
              </label>
            </div>

            <div className="form-field">
              <span>Avatar Accent Color</span>
              <div className="color-swatches-row">
                {PROFILE_ACCENTS.map((hex) => (
                  <button
                    key={hex}
                    type="button"
                    className={`color-swatch focusable ${profileAccent === hex ? 'is-selected' : ''}`}
                    style={{ background: hex }}
                    onClick={() => {
                      playSelectSound();
                      setProfileAccent(hex);
                    }}
                    aria-label={hex}
                  />
                ))}
              </div>
            </div>

            <div className="modal-actions">
              <button
                type="button"
                className="glass-pill-btn focusable"
                onClick={() => setProfileModalOpen(false)}
              >
                Cancel
              </button>
              <button type="submit" className="hero-btn-primary focusable">
                {editingProfileId ? 'Save Profile' : 'Create Profile'}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
};
