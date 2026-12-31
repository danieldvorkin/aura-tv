import React, { useRef, useState } from 'react';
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

export const ParallaxTile: React.FC<Props> = ({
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
  const [tilt, setTilt] = useState({ rx: 0, ry: 0, px: 0, py: 0, mx: 50, my: 18 });
  const [hovered, setHovered] = useState(false);
  const [kbFocused, setKbFocused] = useState(false);

  const isActive = hovered || kbFocused;

  const handleMouseMove = (e: React.MouseEvent<HTMLButtonElement>) => {
    const el = tileRef.current;
    if (!el) return;
    const rect = el.getBoundingClientRect();
    const x = (e.clientX - rect.left) / rect.width;
    const y = (e.clientY - rect.top) / rect.height;
    const px = Math.max(-1, Math.min(1, (x - 0.5) * 2));
    const py = Math.max(-1, Math.min(1, (y - 0.5) * 2));
    const ry = px * 9;
    const rx = -py * 7.5;
    setTilt({ rx, ry, px, py, mx: x * 100, my: y * 100 });
  };

  const handleMouseEnter = () => {
    if (!isActive) playFocusTick();
    setHovered(true);
    setTilt((t) => ({ ...t, rx: 3, ry: 0, px: 0, py: -0.25, mx: 50, my: 16 }));
    onFocusService?.(service);
  };

  const handleMouseLeave = () => {
    setHovered(false);
    if (!kbFocused) setTilt({ rx: 0, ry: 0, px: 0, py: 0, mx: 50, my: 18 });
  };

  const handleFocus = () => {
    setKbFocused(true);
    setTilt({ rx: 3, ry: 0, px: 0, py: -0.25, mx: 50, my: 16 });
    onFocusService?.(service);
  };

  const handleBlur = () => {
    setKbFocused(false);
    if (!hovered) setTilt({ rx: 0, ry: 0, px: 0, py: 0, mx: 50, my: 18 });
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
        style={
          {
            background: service.tileBg,
            '--rx': `${tilt.rx.toFixed(2)}deg`,
            '--ry': `${tilt.ry.toFixed(2)}deg`,
            '--px': tilt.px.toFixed(3),
            '--py': tilt.py.toFixed(3),
            '--mx': `${tilt.mx.toFixed(1)}%`,
            '--my': `${tilt.my.toFixed(1)}%`,
            '--glow': service.glowColor,
          } as React.CSSProperties
        }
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
        <div
          className="tv-tile-ambient"
          style={{
            background: `radial-gradient(circle at 50% 18%, color-mix(in srgb, ${service.glowColor} 26%, transparent) 0%, transparent 72%)`,
          }}
        />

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
