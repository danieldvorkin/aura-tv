import React, { useEffect, useRef, useState } from 'react';
import { AERIAL_SCENES } from '../data/catalog';

interface Props {
  category: string;
  initialSceneId?: string | null;
  gamepadStepSignal?: { dir: -1 | 1; seq: number } | null;
  onDismiss: () => void;
}

export const AerialScreensaver: React.FC<Props> = ({
  category,
  initialSceneId,
  gamepadStepSignal,
  onDismiss,
}) => {
  const filteredScenes =
    category && category !== 'all'
      ? AERIAL_SCENES.filter((s) => s.category === category)
      : AERIAL_SCENES;

  // If user explicitly previewed a specific scene outside the active category filter, show all scenes so that scene opens!
  const initialInFiltered = !initialSceneId || filteredScenes.some((s) => s.id === initialSceneId);
  const activeList =
    initialInFiltered && filteredScenes.length > 0 ? filteredScenes : AERIAL_SCENES;

  const [index, setIndex] = useState(() => {
    if (initialSceneId) {
      const idx = activeList.findIndex((s) => s.id === initialSceneId);
      if (idx >= 0) return idx;
    }
    return 0;
  });
  const [timeStr, setTimeStr] = useState('');
  const [dateStr, setDateStr] = useState('');

  useEffect(() => {
    const updateTime = () => {
      const now = new Date();
      const tStr = now.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
      const dStr = now.toLocaleDateString([], { weekday: 'long', month: 'long', day: 'numeric' });
      setTimeStr((prev) => (prev === tStr ? prev : tStr));
      setDateStr((prev) => (prev === dStr ? prev : dStr));
    };
    updateTime();
    const t = window.setInterval(updateTime, 10000);
    return () => window.clearInterval(t);
  }, []);

  useEffect(() => {
    const id = window.setInterval(() => {
      setIndex((i) => (i + 1) % activeList.length);
    }, 24000);
    return () => window.clearInterval(id);
  }, [activeList.length]);

  const lastHandledSeqRef = useRef<number>(gamepadStepSignal?.seq ?? 0);

  useEffect(() => {
    if (!gamepadStepSignal || gamepadStepSignal.seq <= lastHandledSeqRef.current) return;
    lastHandledSeqRef.current = gamepadStepSignal.seq;
    setIndex((i) => (i + gamepadStepSignal.dir + activeList.length) % activeList.length);
  }, [gamepadStepSignal, activeList.length]);

  useEffect(() => {
    // Blur focused button underneath so pressing Space/Enter to wake never activates a hidden control!
    if (document.activeElement instanceof HTMLElement) {
      document.activeElement.blur();
    }

    let pendingWakeKey = false;
    const onKeyDown = (e: KeyboardEvent) => {
      e.preventDefault();
      e.stopImmediatePropagation();
      if (e.key === 'ArrowRight') {
        setIndex((i) => (i + 1) % activeList.length);
      } else if (e.key === 'ArrowLeft') {
        setIndex((i) => (i - 1 + activeList.length) % activeList.length);
      } else if (e.key === ' ' || e.key === 'Enter') {
        pendingWakeKey = true;
      } else {
        onDismiss();
      }
    };

    const onKeyUp = (e: KeyboardEvent) => {
      if (pendingWakeKey && (e.key === ' ' || e.key === 'Enter')) {
        e.preventDefault();
        e.stopImmediatePropagation();
        pendingWakeKey = false;
        onDismiss();
      }
    };

    window.addEventListener('keydown', onKeyDown, true);
    window.addEventListener('keyup', onKeyUp, true);
    return () => {
      window.removeEventListener('keydown', onKeyDown, true);
      window.removeEventListener('keyup', onKeyUp, true);
    };
  }, [activeList.length, onDismiss]);

  const currentIdx = index % activeList.length;
  const current = activeList[currentIdx];

  return (
    <div
      className="aerial-overlay"
      onClick={onDismiss}
      role="dialog"
      aria-label="Aerial Screensaver"
      data-focus-scope="active"
    >
      {activeList.map((scene, idx) => (
        <div
          key={scene.id}
          className={`aerial-slide ${idx === currentIdx ? 'is-visible' : ''}`}
          style={{ backgroundImage: `url(${scene.image})` }}
        />
      ))}
      <div className="aerial-vignette" />

      <div className="aerial-clock-block">
        <div className="aerial-clock">{timeStr}</div>
        <div className="aerial-date">{dateStr}</div>
      </div>

      <div className="aerial-caption">
        <div className="aerial-title">{current.title}</div>
        <div className="aerial-region">{current.region}</div>
        <div className="aerial-hint">Press ← / → for next Aerial · Click or press any key to wake</div>
      </div>
    </div>
  );
};
