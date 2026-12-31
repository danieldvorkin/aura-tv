import React, { useEffect, useState } from 'react';
import { Check, Monitor, Tv, Volume2 } from 'lucide-react';
import { AppSettings, AudioState, MonitorDescriptor } from '../types';
import { focusFirstInScope } from '../utils/spatialNav';
import { playSelectSound } from '../utils/sounds';

interface Props {
  monitors: MonitorDescriptor[];
  currentMonitor: MonitorDescriptor | null;
  audio: AudioState;
  settings: AppSettings;
  onComplete: (choice: {
    displayDeviceName: string;
    audioDeviceId: string;
    autoSwitchAudio: boolean;
    defaultStreamZoom: number;
  }) => void;
  onSkip: () => void;
}

export const FirstRunSetup: React.FC<Props> = ({
  monitors,
  currentMonitor,
  audio,
  settings,
  onComplete,
  onSkip,
}) => {
  // Auto-prefer an external / HDMI display on true first run, or pre-fill saved config when re-opened from Settings
  const recommendedDisplay =
    monitors.find((m) => m.isHdmi && !m.isPrimary) ||
    monitors.find((m) => !m.isPrimary) ||
    currentMonitor ||
    monitors[0];

  const initialDisplay =
    (settings.hasCompletedSetup &&
      monitors.find((m) => m.deviceName === settings.targetDisplayDeviceName)?.deviceName) ||
    (settings.hasCompletedSetup && currentMonitor?.deviceName) ||
    recommendedDisplay?.deviceName ||
    '';

  const initialAudio =
    (settings.hasCompletedSetup &&
      settings.preferredAudioDeviceId &&
      audio.devices.find((d) => d.id === settings.preferredAudioDeviceId)?.id) ||
    '';

  const [selectedDisplay, setSelectedDisplay] = useState(initialDisplay);
  const [selectedAudio, setSelectedAudio] = useState(initialAudio);

  const chosenMon = monitors.find((m) => m.deviceName === selectedDisplay) || recommendedDisplay;
  const recommendedZoom =
    chosenMon && chosenMon.width >= 3840 && chosenMon.dpiScale <= 1.25 ? 1.25 : 1.0;
  const [streamZoom, setStreamZoom] = useState<number>(
    settings.hasCompletedSetup && settings.defaultStreamZoom
      ? settings.defaultStreamZoom
      : recommendedZoom
  );

  useEffect(() => {
    const prevFocus = document.activeElement as HTMLElement | null;
    const t = window.setTimeout(() => focusFirstInScope('.setup-start-btn'), 60);
    return () => {
      window.clearTimeout(t);
      if (prevFocus && document.contains(prevFocus)) {
        prevFocus.focus({ preventScroll: true });
      }
    };
  }, []);

  return (
    <div className="modal-backdrop">
      <div className="modal-card setup-modal liquid-glass-dark" data-focus-scope="active">
        <div className="setup-hero-head">
          <div className="setup-icon-ring">
            <Tv size={28} />
          </div>
          <div>
            <h2>{settings.hasCompletedSetup ? 'TV & Audio Setup Wizard' : 'Welcome to Aura TV'}</h2>
            <p>
              Pick your Wall HDMI TV and audio output once — Aura TV will remember your living-room setup automatically.
            </p>
          </div>
        </div>

        {/* Step 1: Target Wall TV */}
        <div className="setup-block">
          <div className="cc-label">1. TARGET WALL TV / DISPLAY</div>
          <div className="setup-options-grid">
            {monitors.map((mon) => {
              const active = selectedDisplay === mon.deviceName;
              const isRec = recommendedDisplay?.deviceName === mon.deviceName && monitors.length > 1;
              return (
                <button
                  key={mon.deviceName}
                  type="button"
                  className={`setup-choice-card focusable ${active ? 'is-active' : ''}`}
                  onClick={() => {
                    playSelectSound();
                    setSelectedDisplay(mon.deviceName);
                    if (mon.width >= 3840 && mon.dpiScale <= 1.25) setStreamZoom(1.25);
                    else setStreamZoom(1.0);
                  }}
                >
                  <div className="setup-choice-top">
                    <Monitor size={20} />
                    {isRec && <span className="store-badge-pin">Recommended TV</span>}
                    {active && <Check size={18} className="setup-check" />}
                  </div>
                  <strong>{mon.friendlyName}</strong>
                  <span>
                    {mon.width} × {mon.height} · {mon.refreshRateHz}Hz · {mon.isHdmi ? 'HDMI' : mon.isPrimary ? 'Primary' : 'External'}
                  </span>
                </button>
              );
            })}
          </div>
        </div>

        {/* Step 2: App-Only Audio Output */}
        {audio.devices.length > 0 && (
          <div className="setup-block">
            <div className="cc-label">2. AURA TV AUDIO OUTPUT (APP-ONLY — GLOBAL WINDOWS SOUND STAYS UNTOUCHED)</div>
            <div className="setup-audio-list">
              {audio.devices.map((dev) => {
                const active = selectedAudio === dev.id;
                return (
                  <button
                    key={dev.id || '__default__'}
                    type="button"
                    className={`setup-audio-row focusable ${active ? 'is-active' : ''}`}
                    onClick={() => {
                      playSelectSound();
                      setSelectedAudio(dev.id);
                    }}
                  >
                    <Volume2 size={18} />
                    <span>{dev.name}</span>
                    {active && <Check size={18} />}
                  </button>
                );
              })}
            </div>
          </div>
        )}

        {/* Step 3: Streaming Website Zoom */}
        <div className="setup-block">
          <div className="cc-label">3. STREAMING WEBSITE ZOOM (FOR 10-FOOT VIEWING)</div>
          <div className="segmented-pills">
            {[1.0, 1.15, 1.25, 1.4].map((z) => (
              <button
                key={z}
                type="button"
                className={`seg-btn focusable ${Math.abs(streamZoom - z) < 0.03 ? 'is-active' : ''}`}
                onClick={() => {
                  playSelectSound();
                  setStreamZoom(z);
                }}
              >
                {Math.round(z * 100)}%{z === 1.0 ? ' (1080p)' : z === 1.25 ? ' (4K TV)' : ''}
              </button>
            ))}
          </div>
        </div>

        <div className="modal-actions">
          <button
            type="button"
            className="glass-pill-btn focusable"
            onClick={() => {
              playSelectSound();
              onSkip();
            }}
          >
            {settings.hasCompletedSetup ? 'Cancel' : 'Skip for Now'}
          </button>
          <button
            type="button"
            className="hero-btn-primary setup-start-btn focusable"
            onClick={() => {
              playSelectSound();
              onComplete({
                displayDeviceName: selectedDisplay,
                audioDeviceId: selectedAudio,
                autoSwitchAudio: Boolean(selectedAudio),
                defaultStreamZoom: streamZoom,
              });
            }}
          >
            {settings.hasCompletedSetup ? 'Apply Setup' : 'Launch on Selected TV'}
          </button>
        </div>
      </div>
    </div>
  );
};
