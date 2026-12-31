import React, { useEffect, useState } from 'react';
import {
  Check,
  Clock,
  ExternalLink,
  Layers,
  Maximize2,
  Minimize2,
  Monitor,
  Moon,
  Network,
  PanelBottomClose,
  Power,
  Settings,
  Sparkles,
  Volume2,
  VolumeX,
  Wifi,
  WifiOff,
  X,
} from 'lucide-react';
import {
  ActiveSessionSummary,
  AppSettings,
  AudioState,
  MonitorDescriptor,
  NetworkStatus,
} from '../types';
import { getContrastText } from './TopNavBar';
import { focusFirstInScope } from '../utils/spatialNav';
import { playBackSound, playSelectSound } from '../utils/sounds';

interface Props {
  monitors: MonitorDescriptor[];
  currentMonitor: MonitorDescriptor | null;
  isFullscreen: boolean;
  audio: AudioState;
  network?: NetworkStatus;
  sleepRemainingMinutes: number;
  settings: AppSettings;
  activeSessions: ActiveSessionSummary[];
  onClose: () => void;
  onMoveDisplay: (deviceName: string) => void;
  onToggleFullscreen: () => void;
  onSetVolume: (vol: number) => void;
  onToggleMute: () => void;
  onSelectAudioDevice: (deviceId: string) => void;
  onOpenWindowsSound: () => void;
  onSwitchProfile: (profileId: string) => void;
  onManageProfiles: () => void;
  onSetSleepTimer: (minutes: number) => void;
  onStartScreensaver: () => void;
  onEnterBlackout: () => void;
  onParkInTray: () => void;
  onOpenSettings: () => void;
  onOpenAppSwitcher: () => void;
  onResumeSession: (appId: string) => void;
  onExitApp: () => void;
}

const SLEEP_PRESETS = [
  { minutes: 0, label: 'Off' },
  { minutes: 15, label: '15m' },
  { minutes: 30, label: '30m' },
  { minutes: 60, label: '60m' },
  { minutes: 90, label: '90m' },
  { minutes: 120, label: '2h' },
];

export const ControlCenter: React.FC<Props> = ({
  monitors,
  currentMonitor,
  isFullscreen,
  audio,
  network,
  sleepRemainingMinutes,
  settings,
  activeSessions,
  onClose,
  onMoveDisplay,
  onToggleFullscreen,
  onSetVolume,
  onToggleMute,
  onSelectAudioDevice,
  onOpenWindowsSound,
  onSwitchProfile,
  onManageProfiles,
  onSetSleepTimer,
  onStartScreensaver,
  onEnterBlackout,
  onParkInTray,
  onOpenSettings,
  onOpenAppSwitcher,
  onResumeSession,
  onExitApp,
}) => {
  const [timeStr, setTimeStr] = useState('');
  const [dateStr, setDateStr] = useState('');
  const [confirmExit, setConfirmExit] = useState(false);
  const [selectedSleepPreset, setSelectedSleepPreset] = useState<number | null>(null);

  useEffect(() => {
    if (sleepRemainingMinutes <= 0) setSelectedSleepPreset(null);
  }, [sleepRemainingMinutes]);

  useEffect(() => {
    const prevFocus = document.activeElement as HTMLElement | null;
    const t = window.setTimeout(() => focusFirstInScope('.cc-profile-chip.is-active, .cc-small-pill'), 40);
    return () => {
      window.clearTimeout(t);
      if (prevFocus && document.contains(prevFocus)) {
        prevFocus.focus({ preventScroll: true });
      }
    };
  }, []);

  useEffect(() => {
    if (!confirmExit) return;
    const t = window.setTimeout(() => setConfirmExit(false), 4000);
    return () => window.clearTimeout(t);
  }, [confirmExit]);

  useEffect(() => {
    const upd = () => {
      const d = new Date();
      const tStr = d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
      const dStr = d.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
      setTimeStr((p) => (p === tStr ? p : tStr));
      setDateStr((p) => (p === dStr ? p : dStr));
    };
    upd();
    const id = window.setInterval(upd, 10000);
    return () => window.clearInterval(id);
  }, []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        onClose();
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [onClose]);

  const isOnline = network ? network.isOnline : true;
  const netLabel = !isOnline
    ? 'Offline'
    : network?.type === 'wifi'
      ? network.adapterName || 'Wi-Fi'
      : 'Ethernet';

  return (
    <div className="cc-backdrop" onClick={onClose}>
      <aside
        className="cc-drawer liquid-glass-dark"
        data-focus-scope="active"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="cc-header">
          <div>
            <div className="cc-clock">{timeStr}</div>
            <div className="cc-date-row">
              <span className="cc-date">{dateStr}</span>
              <span className={`cc-net-pill ${isOnline ? 'is-online' : 'is-offline'}`}>
                {!isOnline ? (
                  <WifiOff size={13} />
                ) : network?.type === 'wifi' ? (
                  <Wifi size={13} />
                ) : (
                  <Network size={13} />
                )}
                <span>{netLabel}</span>
              </span>
            </div>
          </div>
          <button
            type="button"
            className="cc-icon-btn focusable"
            onClick={() => {
              playBackSound();
              onClose();
            }}
            aria-label="Close Control Center"
          >
            <X size={20} />
          </button>
        </div>

        {/* Household Profiles (Per-profile Top Dock & Up Next) */}
        <div className="cc-section">
          <div className="cc-section-head">
            <div className="cc-label">HOUSEHOLD PROFILE</div>
            <button
              type="button"
              className="cc-inline-link focusable"
              onClick={() => {
                playSelectSound();
                onClose();
                onManageProfiles();
              }}
            >
              Manage
            </button>
          </div>
          <div className="cc-profiles-row">
            {settings.profiles.map((p) => {
              const active = p.id === settings.activeProfileId;
              return (
                <button
                  key={p.id}
                  type="button"
                  className={`cc-profile-chip focusable ${active ? 'is-active' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onSwitchProfile(p.id);
                  }}
                >
                  <span
                    className="cc-avatar"
                    style={{ background: p.accent, color: getContrastText(p.accent) }}
                  >
                    {p.initials}
                  </span>
                  <span>{p.name}</span>
                </button>
              );
            })}
          </div>
        </div>

        {/* App-Only Audio Volume & Output Switcher */}
        <div className="cc-card">
          <div className="cc-card-row">
            <div className="cc-audio-head">
              <div className="cc-label">
                {audio.isAppRouted ? 'AURA TV AUDIO · APP-ONLY' : 'AURA TV AUDIO OUTPUT'}
              </div>
              <div className="cc-device-name">{audio.deviceName || 'Windows Default'}</div>
            </div>
            <button
              type="button"
              className="cc-small-pill focusable"
              onClick={() => {
                playSelectSound();
                onToggleMute();
              }}
            >
              {audio.muted ? <VolumeX size={16} /> : <Volume2 size={16} />}
              <span>{audio.muted ? 'Muted' : `${audio.volumePercent}%`}</span>
            </button>
          </div>
          <input
            type="range"
            min={0}
            max={100}
            step={5}
            value={audio.volumePercent}
            onChange={(e) => onSetVolume(Number(e.target.value))}
            className="tv-slider focusable"
            aria-label="Aura TV Audio Volume"
          />

          {audio.devices.length > 1 && (
            <div className="cc-audio-devices">
              {audio.devices.map((dev) => {
                const isDef = Boolean(dev.isDefault);
                return (
                  <button
                    key={dev.id || '__default__'}
                    type="button"
                    className={`cc-audio-dev-btn focusable ${isDef ? 'is-active' : ''}`}
                    onClick={() => {
                      playSelectSound();
                      onSelectAudioDevice(dev.id);
                    }}
                  >
                    <span className="cc-audio-dev-name">{dev.name}</span>
                    {isDef && <Check size={15} />}
                  </button>
                );
              })}
            </div>
          )}

          <button
            type="button"
            className="cc-link-btn focusable"
            onClick={() => {
              playSelectSound();
              onOpenWindowsSound();
            }}
          >
            <span>Windows Volume Mixer</span>
            <ExternalLink size={14} />
          </button>
        </div>

        {/* Sleep Timer Card */}
        <div className="cc-card">
          <div className="cc-card-row">
            <div className="cc-sleep-title">
              <Clock size={14} />
              <span className="cc-label">OLED SLEEP TIMER</span>
            </div>
            <span className={`cc-sleep-badge ${sleepRemainingMinutes > 0 ? 'is-active' : ''}`}>
              {sleepRemainingMinutes > 0 ? `Sleeps in ${sleepRemainingMinutes}m` : 'Off'}
            </span>
          </div>
          <div className="cc-sleep-grid">
            {SLEEP_PRESETS.map((preset) => {
              const isSelected =
                preset.minutes === 0
                  ? sleepRemainingMinutes <= 0
                  : sleepRemainingMinutes > 0 && selectedSleepPreset === preset.minutes;
              return (
                <button
                  key={preset.minutes}
                  type="button"
                  className={`cc-sleep-btn focusable ${isSelected ? 'is-active' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    setSelectedSleepPreset(preset.minutes > 0 ? preset.minutes : null);
                    onSetSleepTimer(preset.minutes);
                  }}
                >
                  {preset.label}
                </button>
              );
            })}
          </div>
        </div>

        {/* HDMI TV / Display Target Picker */}
        <div className="cc-section">
          <div className="cc-label">DISPLAY &amp; WALL TV</div>
          <div className="cc-stack">
            {monitors.map((mon) => {
              const active = currentMonitor?.deviceName === mon.deviceName;
              return (
                <button
                  key={mon.deviceName}
                  type="button"
                  className={`cc-display-btn focusable ${active ? 'is-active' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    onMoveDisplay(mon.deviceName);
                  }}
                >
                  <Monitor size={18} />
                  <div className="cc-display-info">
                    <div className="cc-display-title">
                      {mon.friendlyName} {active && <span className="cc-active-tag">Active</span>}
                    </div>
                    <div className="cc-display-sub">
                      {mon.width} × {mon.height} · {mon.refreshRateHz}Hz · {mon.isHdmi ? 'HDMI' : mon.isPrimary ? 'Primary' : 'External'}
                    </div>
                  </div>
                </button>
              );
            })}
          </div>
        </div>

        {/* Running Apps */}
        {activeSessions.length > 0 && (
          <div className="cc-section">
            <div className="cc-label">RUNNING STREAMING APPS</div>
            <div className="cc-stack">
              {activeSessions.map((s) => (
                <button
                  key={s.appId}
                  type="button"
                  className="cc-session-btn focusable"
                  onClick={() => {
                    playSelectSound();
                    onClose();
                    onResumeSession(s.appId);
                  }}
                >
                  <span className="switcher-dot" style={{ background: s.accentColor }} />
                  <span className="cc-session-name">{s.name}</span>
                  <span className="cc-session-sub">{s.pageTitle}</span>
                </button>
              ))}
            </div>
          </div>
        )}

        {/* Quick Control Tiles */}
        <div className="cc-quick-grid">
          <button
            type="button"
            className="cc-tile focusable"
            onClick={() => {
              playSelectSound();
              onClose();
              onStartScreensaver();
            }}
          >
            <Sparkles size={20} />
            <span>Aerials</span>
          </button>

          <button
            type="button"
            className="cc-tile focusable"
            onClick={() => {
              playSelectSound();
              onClose();
              onEnterBlackout();
            }}
          >
            <Moon size={20} />
            <span>OLED Sleep</span>
          </button>

          <button
            type="button"
            className="cc-tile focusable"
            onClick={() => {
              playSelectSound();
              onToggleFullscreen();
            }}
          >
            {isFullscreen ? <Minimize2 size={20} /> : <Maximize2 size={20} />}
            <span>{isFullscreen ? 'Windowed' : 'Fullscreen'}</span>
          </button>

          <button
            type="button"
            className="cc-tile focusable"
            onClick={() => {
              playSelectSound();
              onClose();
              onParkInTray();
            }}
            title="Minimize to Windows System Tray (Ctrl+Shift+T)"
          >
            <PanelBottomClose size={20} />
            <span>Park in Tray</span>
          </button>

          <button
            type="button"
            className={`cc-tile focusable ${activeSessions.length === 0 ? 'cc-tile-wide' : ''}`}
            onClick={() => {
              playSelectSound();
              onClose();
              onOpenSettings();
            }}
          >
            <Settings size={20} />
            <span>Settings</span>
          </button>

          {activeSessions.length > 0 && (
            <button
              type="button"
              className="cc-tile focusable"
              onClick={() => {
                playSelectSound();
                onClose();
                onOpenAppSwitcher();
              }}
            >
              <Layers size={20} />
              <span>Switcher ({activeSessions.length})</span>
            </button>
          )}
        </div>

        <button
          type="button"
          className={`cc-exit-btn focusable ${confirmExit ? 'is-armed' : ''}`}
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
      </aside>
    </div>
  );
};
