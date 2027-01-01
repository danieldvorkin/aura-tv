import React, { useEffect, useMemo, useRef, useState } from 'react';
import { ArrowLeft, ArrowRight, EyeOff, Pin, PinOff } from 'lucide-react';
import { StreamingService } from '../types';
import { ServiceArtwork } from './ServiceArtwork';
import { playFocusTick } from '../utils/sounds';

interface Props {
  service: StreamingService;
  isPinned: boolean;
  isRunning: boolean;
  isSignedIn: boolean;
  editMode: boolean;
  youtubeTvMode: boolean;
  onLaunch: (service: StreamingService) => void;
  onFocusService?: (service: StreamingService) => void;
  onContextMenuService?: (service: StreamingService, x: number, y: number, triggerEl: HTMLElement | null) => void;
  onTogglePin?: (serviceId: string) => void;
  onMoveOrder?: (serviceId: string, dir: -1 | 1) => void;
  onHide?: (serviceId: string) => void;
}

const applyTiltVars = (
  el: HTMLElement | null,
  rx: number,
  ry: number,
  px: number,
  py: number,
  mx: number,
  my: number
) => {
  if (!el) return;
  const s = el.style;
  s.setProperty('--rx', `${rx.toFixed(2)}deg`);
  s.setProperty('--ry', `${ry.toFixed(2)}deg`);
  s.setProperty('--px', px.toFixed(3));
  s.setProperty('--py', py.toFixed(3));
  s.setProperty('--mx', `${mx.toFixed(1)}%`);
  s.setProperty('--my', `${my.toFixed(1)}%`);
};

const ParallaxTileInner: React.FC<Props> = ({
  service,
  isPinned,
  isRunning,
  isSignedIn,
  editMode,
  youtubeTvMode,
  onLaunch,
  onFocusService,
  onContextMenuService,
  onTogglePin,
  onMoveOrder,
  onHide,
}) => {
  const tileRef = useRef<HTMLButtonElement | null>(null);
  const rectRef = useRef<DOMRect | null>(null);
  const rafRef = useRef<number | null>(null);
  const pendingTiltRef = useRef<{ rx: number; ry: number; px: number; py: number; mx: number; my: number } | null>(null);
  const hoveredRef = useRef(false);
  const kbFocusedRef = useRef(false);

  const [hovered, setHovered] = useState(false);
  const [kbFocused, setKbFocused] = useState(false);

  const isActive = hovered || kbFocused;

  const baseTileStyle = useMemo(
    () =>
      ({
        background: service.tileBg,
        '--glow': service.glowColor,
      }) as React.CSSProperties,
    [service.tileBg, service.glowColor]
  );

  const ambientStyle = useMemo(
    () => ({
      background: `radial-gradient(circle at 50% 18%, color-mix(in srgb, ${service.glowColor} 26%, transparent) 0%, transparent 72%)`,
    }),
    [service.glowColor]
  );

  useEffect(() => {
    if (!hovered) return;
    const invalidateRect = () => {
      rectRef.current = null;
    };
    window.addEventListener('scroll', invalidateRect, { passive: true, capture: true });
    window.addEventListener('resize', invalidateRect, { passive: true });
    return () => {
      window.removeEventListener('scroll', invalidateRect, true);
      window.removeEventListener('resize', invalidateRect);
    };
  }, [hovered]);

  useEffect(() => {
    return () => {
      if (rafRef.current !== null) {
        window.cancelAnimationFrame(rafRef.current);
        rafRef.current = null;
      }
    };
  }, []);

  const cancelPendingTilt = () => {
    if (rafRef.current !== null) {
      window.cancelAnimationFrame(rafRef.current);
      rafRef.current = null;
    }
    pendingTiltRef.current = null;
  };

  const handleMouseMove = (e: React.MouseEvent<HTMLButtonElement>) => {
    const el = tileRef.current;
    if (!el) return;
    let rect = rectRef.current;
    if (!rect || rect.width <= 0 || rect.height <= 0) {
      rect = el.getBoundingClientRect();
      rectRef.current = rect;
    }
    if (rect.width <= 0 || rect.height <= 0) return;

    const x = (e.clientX - rect.left) / rect.width;
    const y = (e.clientY - rect.top) / rect.height;
    const px = Math.max(-1, Math.min(1, (x - 0.5) * 2));
    const py = Math.max(-1, Math.min(1, (y - 0.5) * 2));
    const ry = px * 9;
    const rx = -py * 7.5;
    const mx = Math.max(0, Math.min(100, x * 100));
    const my = Math.max(0, Math.min(100, y * 100));
    pendingTiltRef.current = { rx, ry, px, py, mx, my };

    if (rafRef.current === null) {
      rafRef.current = window.requestAnimationFrame(() => {
        rafRef.current = null;
        const next = pendingTiltRef.current;
        if (next && tileRef.current) {
          applyTiltVars(tileRef.current, next.rx, next.ry, next.px, next.py, next.mx, next.my);
        }
      });
    }
  };

  const handleMouseEnter = () => {
    if (!hoveredRef.current && !kbFocusedRef.current) playFocusTick();
    hoveredRef.current = true;
    setHovered(true);
    const el = tileRef.current;
    if (el) {
      rectRef.current = el.getBoundingClientRect();
      applyTiltVars(el, 3, 0, 0, -0.25, 50, 16);
    }
    onFocusService?.(service);
  };

  const handleMouseLeave = () => {
    hoveredRef.current = false;
    rectRef.current = null;
    cancelPendingTilt();
    setHovered(false);
    if (kbFocusedRef.current) {
      applyTiltVars(tileRef.current, 3, 0, 0, -0.25, 50, 16);
    } else {
      applyTiltVars(tileRef.current, 0, 0, 0, 0, 50, 18);
    }
  };

  const handleFocus = () => {
    kbFocusedRef.current = true;
    setKbFocused(true);
    applyTiltVars(tileRef.current, 3, 0, 0, -0.25, 50, 16);
    onFocusService?.(service);
  };

  const handleBlur = () => {
    kbFocusedRef.current = false;
    setKbFocused(false);
    if (!hoveredRef.current) {
      cancelPendingTilt();
      applyTiltVars(tileRef.current, 0, 0, 0, 0, 50, 18);
    }
  };

  const openContextMenuAt = (x: number, y: number) => {
    if (!onContextMenuService || editMode) return;
    onContextMenuService(service, x, y, tileRef.current);
  };

  const handleContextMenu = (e: React.MouseEvent<HTMLButtonElement>) => {
    if (!onContextMenuService || editMode) return;
    e.preventDefault();
    openContextMenuAt(e.clientX, e.clientY);
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>) => {
    if (!onContextMenuService || editMode) return;
    if (e.key === 'ContextMenu' || (e.shiftKey && e.key === 'F10')) {
      e.preventDefault();
      const rect = tileRef.current?.getBoundingClientRect();
      if (rect) {
        openContextMenuAt(rect.left + rect.width * 0.5, rect.top + rect.height * 0.5);
      }
    }
  };

  return (
    <div className={`tv-tile-wrap ${isActive ? 'is-focused' : ''} ${editMode ? 'is-editing' : ''}`}>
      <button
        ref={tileRef}
        type="button"
        className="tv-tile focusable"
        data-nav="tile"
        data-service-id={service.id}
        style={baseTileStyle}
        onMouseMove={handleMouseMove}
        onMouseEnter={handleMouseEnter}
        onMouseLeave={handleMouseLeave}
        onFocus={handleFocus}
        onBlur={handleBlur}
        onContextMenu={handleContextMenu}
        onKeyDown={handleKeyDown}
        onClick={() => {
          if (!editMode) onLaunch(service);
        }}
      >
        <div className="tv-tile-ambient" style={ambientStyle} />

        <div className="tv-tile-logo">
          <ServiceArtwork service={service} youtubeTvMode={youtubeTvMode} />
        </div>

        <div className="tv-tile-sheen" />

        <div className="tv-tile-badges">
          {isRunning && <span className="tile-pill tile-pill-live">LIVE</span>}
          {!isRunning && isSignedIn && <span className="tile-dot-signed" title="Signed in" />}
        </div>
      </button>

      {editMode && (
        <div className="tile-edit-controls">
          {onMoveOrder && (
            <button
              type="button"
              className="tile-edit-btn focusable"
              title="Move Left"
              aria-label={`Move ${service.name} left`}
              onClick={(e) => {
                e.stopPropagation();
                onMoveOrder(service.id, -1);
              }}
            >
              <ArrowLeft size={15} />
            </button>
          )}
          {onTogglePin && (
            <button
              type="button"
              className="tile-edit-btn focusable"
              title={isPinned ? 'Unpin from Top Dock' : 'Pin to Top Dock'}
              aria-label={isPinned ? `Unpin ${service.name}` : `Pin ${service.name}`}
              onClick={(e) => {
                e.stopPropagation();
                onTogglePin(service.id);
              }}
            >
              {isPinned ? <PinOff size={15} /> : <Pin size={15} />}
            </button>
          )}
          {onMoveOrder && (
            <button
              type="button"
              className="tile-edit-btn focusable"
              title="Move Right"
              aria-label={`Move ${service.name} right`}
              onClick={(e) => {
                e.stopPropagation();
                onMoveOrder(service.id, 1);
              }}
            >
              <ArrowRight size={15} />
            </button>
          )}
          {onHide && (
            <button
              type="button"
              className="tile-edit-btn tile-edit-danger focusable"
              title="Hide from Home"
              aria-label={`Hide ${service.name}`}
              onClick={(e) => {
                e.stopPropagation();
                onHide(service.id);
              }}
            >
              <EyeOff size={15} />
            </button>
          )}
        </div>
      )}

      <div className="tv-tile-label">{service.name}</div>
    </div>
  );
};

export const ParallaxTile = React.memo(ParallaxTileInner);
