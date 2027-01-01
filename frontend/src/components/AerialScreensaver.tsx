import React, { useCallback, useEffect, useRef, useState } from 'react';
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

  const [slideState, setSlideState] = useState<{
    index: number;
    prevIndex: number | null;
    transitionSeq: number;
  }>(() => {
    let startIdx = 0;
    if (initialSceneId) {
      const idx = activeList.findIndex((s) => s.id === initialSceneId);
      if (idx >= 0) startIdx = idx;
    }
    return { index: startIdx, prevIndex: null, transitionSeq: 0 };
  });
  const [timeStr, setTimeStr] = useState('');
  const [dateStr, setDateStr] = useState('');

  // Pure state update (StrictMode-safe): no side effects inside state updater!
  const stepScene = useCallback(
    (delta: number) => {
      if (activeList.length <= 1) return;
      setSlideState((cur) => {
        const curNorm = ((cur.index % activeList.length) + activeList.length) % activeList.length;
        const next = (curNorm + delta + activeList.length) % activeList.length;
        return {
          index: next,
          prevIndex: curNorm,
          transitionSeq: cur.transitionSeq + 1,
        };
      });
    },
    [activeList.length]
  );

  // Release outgoing backdrop GPU texture cleanly after 1.8s crossfade completes
  useEffect(() => {
    if (slideState.prevIndex === null) return;
    const t = window.setTimeout(() => {
      setSlideState((cur) => (cur.prevIndex === null ? cur : { ...cur, prevIndex: null }));
    }, 1900);
    return () => window.clearTimeout(t);
  }, [slideState.transitionSeq, slideState.prevIndex]);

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
      stepScene(1);
    }, 24000);
    return () => window.clearInterval(id);
  }, [stepScene]);

  const lastHandledSeqRef = useRef<number>(gamepadStepSignal?.seq ?? 0);

  useEffect(() => {
    if (!gamepadStepSignal || gamepadStepSignal.seq <= lastHandledSeqRef.current) return;
    lastHandledSeqRef.current = gamepadStepSignal.seq;
    stepScene(gamepadStepSignal.dir);
  }, [gamepadStepSignal, stepScene]);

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
        stepScene(1);
      } else if (e.key === 'ArrowLeft') {
        stepScene(-1);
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
  }, [stepScene, onDismiss]);

  const currentIdx = ((slideState.index % activeList.length) + activeList.length) % activeList.length;
  const current = activeList[currentIdx];
  const outgoing =
    slideState.prevIndex !== null &&
    slideState.prevIndex !== currentIdx &&
    slideState.prevIndex < activeList.length
      ? activeList[slideState.prevIndex]
      : null;

  return (
    <div
      className="aerial-overlay"
      onClick={onDismiss}
      role="dialog"
      aria-label="Aerial Screensaver"
      data-focus-scope="active"
    >
      {outgoing && (
        <div
          key={`out-${outgoing.id}`}
          className="aerial-slide is-outgoing"
          style={{ backgroundImage: `url(${outgoing.image})` }}
        />
      )}
      <div
        key={`cur-${current.id}-${slideState.transitionSeq}`}
        className={`aerial-slide is-visible ${slideState.transitionSeq > 0 ? 'is-incoming' : ''}`}
        style={{ backgroundImage: `url(${current.image})` }}
      />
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
