import React, { useEffect, useState } from 'react';
import {
  Bookmark,
  Layers,
  Monitor,
  Moon,
  PanelBottomClose,
  Power,
  Search,
  Settings,
  Sparkles,
  Tv,
  WifiOff,
} from 'lucide-react';
import {
  ActiveSessionSummary,
  MonitorDescriptor,
  NavTab,
  NetworkStatus,
  ProfileEntry,
} from '../types';
import { playBackSound, playFocusTick, playSelectSound } from '../utils/sounds';

interface Props {
  activeTab: NavTab;
  onSelectTab: (tab: NavTab) => void;
  currentMonitor: MonitorDescriptor | null;
  activeSessions: ActiveSessionSummary[];
  activeProfile: ProfileEntry;
  network?: NetworkStatus;
  sleepRemainingMinutes?: number;
  onOpenControlCenter: () => void;
  onOpenAppSwitcher: () => void;
  onParkInTray: () => void;
  onExitApp: () => void;
}

const TABS: { id: NavTab; label: string; icon: React.ReactNode }[] = [
  { id: 'home', label: 'Home', icon: <Tv size={18} /> },
  { id: 'upnext', label: 'Up Next', icon: <Bookmark size={18} /> },
  { id: 'search', label: 'Search', icon: <Search size={18} /> },
  { id: 'services', label: 'Services', icon: <Sparkles size={18} /> },
  { id: 'settings', label: 'Settings', icon: <Settings size={18} /> },
];

export function getContrastText(hex: string): string {
  const clean = (hex || '#38BDF8').replace('#', '');
  if (clean.length !== 6) return '#08090E';
  const r = parseInt(clean.slice(0, 2), 16) / 255;
  const g = parseInt(clean.slice(2, 4), 16) / 255;
  const b = parseInt(clean.slice(4, 6), 16) / 255;
  const luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;
  return luminance < 0.45 ? '#FFFFFF' : '#08090E';
}

export const TopNavBar: React.FC<Props> = ({
  activeTab,
  onSelectTab,
  currentMonitor,
  activeSessions,
  activeProfile,
  network,
  sleepRemainingMinutes = 0,
  onOpenControlCenter,
  onOpenAppSwitcher,
  onParkInTray,
  onExitApp,
}) => {
  const [clock, setClock] = useState('');
  const [confirmExit, setConfirmExit] = useState(false);

  useEffect(() => {
    if (!confirmExit) return;
    const t = window.setTimeout(() => setConfirmExit(false), 4000);
    return () => window.clearTimeout(t);
  }, [confirmExit]);

  useEffect(() => {
    const update = () => {
      const next = new Date().toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
      setClock((prev) => (prev === next ? prev : next));
    };
    update();
    const id = window.setInterval(update, 10000);
    return () => window.clearInterval(id);
  }, []);

  const isOffline = network && !network.isOnline;

  return (
    <header className="top-nav-shell">
      <div className="brand-wordmark">
        <img src="./art/app_icon.jpg" alt="" className="brand-icon-img" />
        <span className="brand-title">Aura TV</span>
      </div>

      <nav className="top-nav-pills liquid-glass" aria-label="Primary">
        {TABS.map((tab) => {
          const isActive = activeTab === tab.id;
          return (
            <button
              key={tab.id}
              type="button"
              className={`nav-pill-btn focusable ${isActive ? 'is-active' : ''}`}
              data-nav="tab"
              onMouseEnter={() => playFocusTick()}
              onClick={() => {
                playSelectSound();
                onSelectTab(tab.id);
              }}
            >
              {tab.icon}
              <span>{tab.label}</span>
            </button>
          );
        })}
      </nav>

      <div className="top-nav-utilities">
        {isOffline && (
          <button
            type="button"
            className="util-pill util-pill-offline liquid-glass focusable"
            onClick={() => {
              playSelectSound();
              onOpenControlCenter();
            }}
            title="Network offline — open Control Center"
          >
            <WifiOff size={15} />
            <span>Offline</span>
          </button>
        )}

        {sleepRemainingMinutes > 0 && (
          <button
            type="button"
            className="util-pill util-pill-sleep liquid-glass focusable"
            onClick={() => {
              playSelectSound();
              onOpenControlCenter();
            }}
            title={`OLED Sleep Timer active (${sleepRemainingMinutes}m remaining)`}
          >
            <Moon size={15} />
            <span>{sleepRemainingMinutes}m</span>
          </button>
        )}

        {activeSessions.length > 0 && (
          <button
            type="button"
            className="util-pill liquid-glass focusable"
            onClick={() => {
              playSelectSound();
              onOpenAppSwitcher();
            }}
            title="App Switcher (Ctrl+Tab)"
          >
            <Layers size={16} />
            <span>{activeSessions.length}</span>
          </button>
        )}

        <button
          type="button"
          className="util-pill util-pill-main liquid-glass focusable"
          onClick={() => {
            playSelectSound();
            onOpenControlCenter();
          }}
          title="Control Center, Audio & HDMI Display Picker (Ctrl+Shift+C)"
        >
          <Monitor size={16} />
          {currentMonitor && (
            <>
              <span className="util-display-name">{currentMonitor.friendlyName}</span>
              <span className="util-sep" />
            </>
          )}
          <span className="util-clock">{clock}</span>
          <span
            className="util-avatar"
            style={{
              background: activeProfile.accent,
              color: getContrastText(activeProfile.accent),
            }}
          >
            {activeProfile.initials}
          </span>
        </button>

        <button
          type="button"
          className="util-icon-btn liquid-glass focusable"
          onClick={() => {
            playSelectSound();
            onParkInTray();
          }}
          title="Park Aura TV in System Tray (Ctrl+Shift+T)"
          aria-label="Park Aura TV in System Tray"
        >
          <PanelBottomClose size={16} />
        </button>

        <button
          type="button"
          className={`util-icon-btn util-exit-btn liquid-glass focusable ${confirmExit ? 'is-armed' : ''}`}
          onClick={() => {
            if (!confirmExit) {
              playSelectSound();
              setConfirmExit(true);
              return;
            }
            playBackSound();
            onExitApp();
          }}
          title={confirmExit ? 'Click again to exit Aura TV' : 'Exit Aura TV (Alt+F4)'}
          aria-label={confirmExit ? 'Confirm exit Aura TV' : 'Exit Aura TV'}
        >
          <Power size={16} />
          {confirmExit && <span>Exit?</span>}
        </button>
      </div>
    </header>
  );
};
