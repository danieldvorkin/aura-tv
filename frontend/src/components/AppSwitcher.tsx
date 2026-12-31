import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Play, X } from 'lucide-react';
import { ActiveSessionSummary, StreamingService } from '../types';
import { ServiceArtwork } from './ServiceArtwork';
import { playBackSound, playFocusTick, playSelectSound } from '../utils/sounds';

interface Props {
  sessions: ActiveSessionSummary[];
  allServices: StreamingService[];
  gamepadActionSignal?: { action: string; seq: number } | null;
  onResume: (appId: string) => void;
  onCloseSession: (appId: string) => void;
  onDismiss: () => void;
}

export const AppSwitcher: React.FC<Props> = ({
  sessions,
  allServices,
  gamepadActionSignal,
  onResume,
  onCloseSession,
  onDismiss,
}) => {
  const [selectedIdx, setSelectedIdx] = useState(0);
  const [armedCloseAppId, setArmedCloseAppId] = useState<string | null>(null);
  const cardRefs = useRef<(HTMLDivElement | null)[]>([]);
  const closeBtnRef = useRef<HTMLButtonElement | null>(null);

  // Preserve & restore previous focus when App Switcher opens/closes
  useEffect(() => {
    const prevFocus = document.activeElement as HTMLElement | null;
    return () => {
      if (prevFocus && document.contains(prevFocus)) {
        prevFocus.focus({ preventScroll: true });
      }
    };
  }, []);

  useEffect(() => {
    if (selectedIdx >= sessions.length && sessions.length > 0) {
      setSelectedIdx(sessions.length - 1);
    }
  }, [sessions.length, selectedIdx]);

  // Keep DOM focus cleanly synced to selected card (or Close button when empty)
  useEffect(() => {
    if (sessions.length === 0) {
      closeBtnRef.current?.focus({ preventScroll: true });
      return;
    }
    const el = cardRefs.current[selectedIdx];
    if (el) {
      el.focus({ preventScroll: true });
      el.scrollIntoView({ behavior: 'smooth', inline: 'center', block: 'nearest' });
    }
    setArmedCloseAppId(null);
  }, [selectedIdx, sessions.length]);

  const handleCloseGesture = useCallback(
    (appId: string) => {
      // 2-step Up gesture (matching Apple TV) prevents accidental stream kill
      if (armedCloseAppId === appId) {
        playBackSound();
        setArmedCloseAppId(null);
        onCloseSession(appId);
      } else {
        playFocusTick();
        setArmedCloseAppId(appId);
      }
    },
    [armedCloseAppId, onCloseSession]
  );

  // Keep fresh refs so gamepad effect never reads stale state or replays stale mount-time signals
  const latestRef = useRef({ sessions, selectedIdx, armedCloseAppId, handleCloseGesture, onResume, onDismiss });
  latestRef.current = { sessions, selectedIdx, armedCloseAppId, handleCloseGesture, onResume, onDismiss };
  const lastHandledSeqRef = useRef<number>(gamepadActionSignal?.seq ?? 0);

  useEffect(() => {
    if (!gamepadActionSignal || gamepadActionSignal.seq <= lastHandledSeqRef.current) return;
    lastHandledSeqRef.current = gamepadActionSignal.seq;
    const { action } = gamepadActionSignal;
    const st = latestRef.current;
    if (action === 'Back') {
      playBackSound();
      st.onDismiss();
    } else if (action === 'Right' && st.sessions.length > 0) {
      playFocusTick();
      setSelectedIdx((i) => Math.min(st.sessions.length - 1, i + 1));
    } else if (action === 'Left' && st.sessions.length > 0) {
      playFocusTick();
      setSelectedIdx((i) => Math.max(0, i - 1));
    } else if (action === 'Down') {
      setArmedCloseAppId(null);
    } else if (action === 'Select' && st.sessions[st.selectedIdx]) {
      playSelectSound();
      st.onResume(st.sessions[st.selectedIdx].appId);
    } else if (action === 'Up' && st.sessions[st.selectedIdx]) {
      st.handleCloseGesture(st.sessions[st.selectedIdx].appId);
    }
  }, [gamepadActionSignal]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        onDismiss();
      } else if (e.key === 'Tab') {
        e.preventDefault();
        e.stopImmediatePropagation();
        if (sessions.length > 1) {
          playFocusTick();
          setSelectedIdx((i) => (i + (e.shiftKey ? -1 : 1) + sessions.length) % sessions.length);
        }
      } else if (e.key === 'ArrowRight' && sessions.length > 0) {
        e.preventDefault();
        e.stopImmediatePropagation();
        playFocusTick();
        setSelectedIdx((i) => Math.min(sessions.length - 1, i + 1));
      } else if (e.key === 'ArrowLeft' && sessions.length > 0) {
        e.preventDefault();
        e.stopImmediatePropagation();
        playFocusTick();
        setSelectedIdx((i) => Math.max(0, i - 1));
      } else if (e.key === 'ArrowDown') {
        e.preventDefault();
        e.stopImmediatePropagation();
        if (armedCloseAppId) {
          playFocusTick();
          setArmedCloseAppId(null);
        }
      } else if ((e.key === 'Enter' || e.key === ' ') && sessions[selectedIdx]) {
        e.preventDefault();
        e.stopImmediatePropagation();
        playSelectSound();
        onResume(sessions[selectedIdx].appId);
      } else if (e.key === 'ArrowUp' && sessions[selectedIdx]) {
        e.preventDefault();
        e.stopImmediatePropagation();
        handleCloseGesture(sessions[selectedIdx].appId);
      } else if (e.key === 'Delete' && sessions[selectedIdx]) {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        onCloseSession(sessions[selectedIdx].appId);
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [sessions, selectedIdx, armedCloseAppId, handleCloseGesture, onResume, onCloseSession, onDismiss]);

  return (
    <div className="switcher-backdrop" onClick={onDismiss}>
      <div
        className="switcher-container"
        data-focus-scope="active"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="switcher-header">
          <h2>App Switcher</h2>
          <button
            ref={closeBtnRef}
            type="button"
            className="glass-pill-btn focusable"
            onClick={() => {
              playBackSound();
              onDismiss();
            }}
          >
            <X size={18} />
            <span>Close</span>
          </button>
        </div>

        {sessions.length === 0 ? (
          <div className="switcher-empty liquid-glass">
            <p>No streaming apps are currently running in the background.</p>
            <span>Open Apple TV+, Netflix, Disney+, or Crave from Home and switch between them seamlessly.</span>
          </div>
        ) : (
          <div className="switcher-deck">
            {sessions.map((session, idx) => {
              const service = allServices.find((s) => s.id === session.appId);
              const isSelected = idx === selectedIdx;
              const isArmed = armedCloseAppId === session.appId;
              return (
                <div
                  key={session.appId}
                  ref={(el) => {
                    cardRefs.current[idx] = el;
                  }}
                  tabIndex={0}
                  className={`switcher-card focusable ${isSelected ? 'is-selected' : ''} ${isArmed ? 'is-armed-close' : ''}`}
                  onMouseEnter={() => {
                    if (selectedIdx !== idx) {
                      setSelectedIdx(idx);
                      playFocusTick();
                    }
                  }}
                  onClick={() => {
                    playSelectSound();
                    onResume(session.appId);
                  }}
                >
                  <div className="switcher-card-top">
                    <span className="switcher-dot" style={{ background: session.accentColor }} />
                    <span className="switcher-app-name">
                      {isArmed ? `Press ↑ again to close ${session.name} (↓ cancel)` : session.name}
                    </span>
                    <button
                      type="button"
                      className="switcher-kill-btn focusable"
                      title="Close app"
                      onClick={(e) => {
                        e.stopPropagation();
                        playBackSound();
                        onCloseSession(session.appId);
                      }}
                    >
                      <X size={16} />
                    </button>
                  </div>

                  <div
                    className="switcher-preview"
                    style={{
                      background: service?.tileBg || 'linear-gradient(145deg, #1b2236, #0a0c12)',
                    }}
                  >
                    {service && <ServiceArtwork service={service} />}
                    <div className="switcher-preview-overlay">
                      <span className="switcher-page-title">{session.pageTitle || session.name}</span>
                      <span className="switcher-resume-pill">
                        <Play size={14} fill="currentColor" /> Resume
                      </span>
                    </div>
                  </div>
                </div>
              );
            })}
          </div>
        )}

        <div className="switcher-hint">
          ← / → Select App · Enter / A Resume · ↑ Twice (or Del) Close · ↓ Cancel Close · Esc / B Back
        </div>
      </div>
    </div>
  );
};
