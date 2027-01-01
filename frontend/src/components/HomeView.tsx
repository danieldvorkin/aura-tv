import React, { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import {
  Check,
  ChevronLeft,
  ChevronRight,
  Edit3,
  EyeOff,
  KeyRound,
  LogOut,
  Minus,
  Pin,
  PinOff,
  Play,
  Plus,
  RotateCcw,
  Sparkles,
  Tv,
  ZoomIn,
} from 'lucide-react';
import {
  ActiveSessionSummary,
  AppSettings,
  StreamingService,
  UpNextEntry,
} from '../types';
import { resolveArtPath } from '../data/catalog';
import { ParallaxTile } from './ParallaxTile';
import { focusFirstInScope } from '../utils/spatialNav';
import { playBackSound, playSelectSound } from '../utils/sounds';

interface Props {
  allServices: StreamingService[];
  settings: AppSettings;
  activeSessions: ActiveSessionSummary[];
  cookieStatuses: Record<string, boolean>;
  hasCheckedCookies: boolean;
  pauseCarousel: boolean;
  modalCloseSignal?: number;
  onLaunchService: (service: StreamingService) => void;
  onConnectAccount: (service: StreamingService, autoLaunchAfter?: boolean, isReconnect?: boolean) => void;
  onOpenConnectedAccounts: () => void;
  onLaunchUrl: (service: StreamingService, url: string, toastHint?: string) => void;
  onResumeSession: (appId: string) => void;
  onUpdateSettings: (updater: (prev: AppSettings) => AppSettings, immediate?: boolean) => void;
  onSignOutService: (service: StreamingService) => void;
  onEditCustomApp: (serviceId: string) => void;
  onOpenAddCustomApp: () => void;
  onOpenUpNextAdd: (defaultServiceId: string) => void;
  onStartScreensaver: () => void;
  onModalStateChange?: (open: boolean) => void;
  onNotify?: (message: string) => void;
}

interface TileMenuState {
  serviceId: string;
  x: number;
  y: number;
  triggerEl: HTMLElement | null;
}

export const HomeView: React.FC<Props> = ({
  allServices,
  settings,
  activeSessions,
  cookieStatuses,
  hasCheckedCookies,
  pauseCarousel,
  modalCloseSignal,
  onLaunchService,
  onConnectAccount,
  onOpenConnectedAccounts,
  onLaunchUrl,
  onResumeSession,
  onUpdateSettings,
  onSignOutService,
  onEditCustomApp,
  onOpenAddCustomApp,
  onOpenUpNextAdd,
  onStartScreensaver,
  onModalStateChange,
  onNotify,
}) => {
  const [editMode, setEditMode] = useState(false);
  const [tileMenu, setTileMenu] = useState<TileMenuState | null>(null);
  const tileMenuRef = useRef<HTMLDivElement | null>(null);
  const prevCloseSignalRef = useRef(modalCloseSignal);
  const prevProfileIdRef = useRef(settings.activeProfileId);
  const prevPauseRef = useRef(pauseCarousel);

  const enabledServices = useMemo(() => {
    const enabledSet = new Set(settings.enabledAppIds);
    return allServices.filter((s) => enabledSet.has(s.id));
  }, [allServices, settings.enabledAppIds]);

  // Respect user's exact pin list without silently backfilling unpinned apps (fallback only if 0 pinned)
  const pinnedServices = useMemo(() => {
    const map = new Map(enabledServices.map((s) => [s.id, s]));
    const pinned: StreamingService[] = [];
    for (const id of settings.pinnedAppIds) {
      const found = map.get(id);
      if (found && pinned.length < 6 && !pinned.some((p) => p.id === found.id)) {
        pinned.push(found);
      }
    }
    if (pinned.length === 0) {
      return enabledServices.slice(0, 6);
    }
    return pinned;
  }, [enabledServices, settings.pinnedAppIds]);

  const gridServices = useMemo(() => {
    const pinnedSet = new Set(pinnedServices.map((s) => s.id));
    return enabledServices.filter((s) => !pinnedSet.has(s.id));
  }, [enabledServices, pinnedServices]);

  const [focusedServiceId, setFocusedServiceId] = useState<string>(
    pinnedServices[0]?.id || 'appletv'
  );
  const lastManualFocusRef = useRef<number>(0);

  const heroService = useMemo(() => {
    return (
      enabledServices.find((s) => s.id === focusedServiceId) ||
      pinnedServices[0] ||
      allServices[0]
    );
  }, [enabledServices, focusedServiceId, pinnedServices, allServices]);

  // Reset edit mode & snap spotlight cleanly when switching household profile
  useEffect(() => {
    if (prevProfileIdRef.current !== settings.activeProfileId) {
      prevProfileIdRef.current = settings.activeProfileId;
      setEditMode(false);
      setTileMenu(null);
      if (pinnedServices[0]) {
        setFocusedServiceId(pinnedServices[0].id);
      }
    }
  }, [settings.activeProfileId, pinnedServices]);

  // Smooth two-layer hero art crossfade (no abrupt dark unmount flash)
  const [activeArt, setActiveArt] = useState(heroService.heroArt);
  const [prevArt, setPrevArt] = useState(heroService.heroArt);
  const [fadeKey, setFadeKey] = useState(0);

  useEffect(() => {
    if (heroService.heroArt !== activeArt) {
      setPrevArt(activeArt);
      setActiveArt(heroService.heroArt);
      setFadeKey((k) => k + 1);
    }
  }, [heroService.heroArt, activeArt]);

  // Auto-focus first Top Dock tile on mount AND whenever an overlay (e.g. FirstRunSetup) closes with focus on body
  useEffect(() => {
    const justResumed = prevPauseRef.current && !pauseCarousel;
    prevPauseRef.current = pauseCarousel;
    if (pauseCarousel) return;

    const t = window.setTimeout(() => {
      const ae = document.activeElement;
      if (!ae || ae === document.body || (justResumed && !document.body.contains(ae))) {
        focusFirstInScope('.tvos-top-dock [data-nav="tile"]');
      }
    }, justResumed ? 80 : 120);
    return () => window.clearTimeout(t);
  }, [pauseCarousel]);

  // Close context menu via modalCloseSignal (Gamepad B) and sync childModalOpen
  const closeTileMenu = useCallback((restoreFocus = true) => {
    setTileMenu((prev) => {
      if (restoreFocus && prev?.triggerEl && document.contains(prev.triggerEl)) {
        window.requestAnimationFrame(() => {
          if (!document.querySelector('[data-focus-scope="active"]')) {
            prev.triggerEl?.focus({ preventScroll: true });
          }
        });
      }
      return null;
    });
  }, []);

  useEffect(() => {
    onModalStateChange?.(Boolean(tileMenu));
    if (tileMenu) {
      const t = window.setTimeout(() => focusFirstInScope('.tile-context-menu .focusable'), 30);
      return () => window.clearTimeout(t);
    }
  }, [tileMenu, onModalStateChange]);

  useEffect(() => {
    return () => {
      onModalStateChange?.(false);
    };
  }, [onModalStateChange]);

  useEffect(() => {
    if (modalCloseSignal !== prevCloseSignalRef.current) {
      prevCloseSignalRef.current = modalCloseSignal;
      if (tileMenu) closeTileMenu(true);
    }
  }, [modalCloseSignal, tileMenu, closeTileMenu]);

  useEffect(() => {
    if (!tileMenu) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        closeTileMenu(true);
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [tileMenu, closeTileMenu]);

  // Clamp tile context menu accurately against its true rendered dimensions (handles 130% UI scale & 4K rem sizing)
  useLayoutEffect(() => {
    if (!tileMenu || !tileMenuRef.current) return;
    const rect = tileMenuRef.current.getBoundingClientRect();
    const clampedX = Math.max(16, Math.min(window.innerWidth - rect.width - 16, tileMenu.x));
    const clampedY = Math.max(16, Math.min(window.innerHeight - rect.height - 16, tileMenu.y));
    if (Math.abs(clampedX - tileMenu.x) > 1 || Math.abs(clampedY - tileMenu.y) > 1) {
      setTileMenu((prev) => (prev ? { ...prev, x: clampedX, y: clampedY } : prev));
    }
  }, [tileMenu]);

  // Gentle 12-second idle Top Shelf hero rotation across Top Dock services
  useEffect(() => {
    if (pauseCarousel || editMode || Boolean(tileMenu) || pinnedServices.length <= 1) return;
    const id = window.setInterval(() => {
      if (Date.now() - lastManualFocusRef.current < 11000) return;
      setFocusedServiceId((curId) => {
        const idx = pinnedServices.findIndex((s) => s.id === curId);
        const nextIdx = (idx < 0 ? 0 : idx + 1) % pinnedServices.length;
        return pinnedServices[nextIdx].id;
      });
    }, 12000);
    return () => window.clearInterval(id);
  }, [pauseCarousel, editMode, tileMenu, pinnedServices]);

  const runningSet = useMemo(
    () => new Set(activeSessions.map((s) => s.appId)),
    [activeSessions]
  );

  // Seamless account gating (waits for initial cookieStatuses so connected apps never flash/detour on cold start!)
  const handleSmartLaunch = useCallback(
    (service: StreamingService) => {
      if (
        hasCheckedCookies &&
        service.requiresSignIn &&
        !cookieStatuses[service.id] &&
        !runningSet.has(service.id)
      ) {
        onConnectAccount(service, true, false);
        return;
      }
      onLaunchService(service);
    },
    [hasCheckedCookies, cookieStatuses, runningSet, onConnectAccount, onLaunchService]
  );

  const handleFocusService = useCallback((service: StreamingService) => {
    lastManualFocusRef.current = Date.now();
    setFocusedServiceId(service.id);
  }, []);

  const cycleHero = (dir: -1 | 1) => {
    if (pinnedServices.length === 0) return;
    lastManualFocusRef.current = Date.now();
    const idx = pinnedServices.findIndex((s) => s.id === heroService.id);
    const nextIdx = (idx < 0 ? 0 : idx + dir + pinnedServices.length) % pinnedServices.length;
    setFocusedServiceId(pinnedServices[nextIdx].id);
  };

  const restoreTileFocusAfterMutation = useCallback((removedId: string, preferredList: StreamingService[]) => {
    const idx = preferredList.findIndex((s) => s.id === removedId);
    const fallback = preferredList[idx + 1] || preferredList[idx - 1];
    window.requestAnimationFrame(() => {
      if (fallback) {
        const el = document.querySelector<HTMLElement>(`[data-service-id="${fallback.id}"]`);
        if (el) {
          el.focus({ preventScroll: true });
          return;
        }
      }
      focusFirstInScope('.tvos-top-dock [data-nav="tile"]');
    });
  }, []);

  const togglePin = useCallback(
    (serviceId: string) => {
      const currentPinnedIds = pinnedServices.map((s) => s.id);
      const isCurrentlyInDock = currentPinnedIds.includes(serviceId);

      if (isCurrentlyInDock && currentPinnedIds.length <= 1) {
        playBackSound();
        onNotify?.('Keep at least one service pinned in your Top Dock');
        return;
      }

      playSelectSound();
      onUpdateSettings((prev) => {
        const nextPinned = isCurrentlyInDock
          ? currentPinnedIds.filter((id) => id !== serviceId)
          : [...currentPinnedIds.slice(0, 5), serviceId];
        return { ...prev, pinnedAppIds: nextPinned };
      });

      if (isCurrentlyInDock) {
        restoreTileFocusAfterMutation(serviceId, pinnedServices);
      }
    },
    [pinnedServices, onNotify, onUpdateSettings, restoreTileFocusAfterMutation]
  );

  const movePinnedOrder = useCallback(
    (serviceId: string, dir: -1 | 1) => {
      const list = pinnedServices.map((s) => s.id);
      const idx = list.indexOf(serviceId);
      if (idx === -1) return;
      const nextIdx = idx + dir;
      if (nextIdx < 0 || nextIdx >= list.length) return;
      [list[idx], list[nextIdx]] = [list[nextIdx], list[idx]];
      playSelectSound();
      onUpdateSettings((prev) => ({ ...prev, pinnedAppIds: list }));
    },
    [pinnedServices, onUpdateSettings]
  );

  const hideService = useCallback(
    (serviceId: string) => {
      if (enabledServices.length <= 1) {
        playBackSound();
        onNotify?.('Keep at least one streaming service on Home');
        return;
      }
      playBackSound();
      const isPinned = pinnedServices.some((p) => p.id === serviceId);
      onUpdateSettings((prev) => ({
        ...prev,
        pinnedAppIds: prev.pinnedAppIds.filter((id) => id !== serviceId),
        enabledAppIds: prev.enabledAppIds.filter((id) => id !== serviceId),
      }));
      restoreTileFocusAfterMutation(serviceId, isPinned ? pinnedServices : gridServices);
    },
    [enabledServices.length, pinnedServices, gridServices, onNotify, onUpdateSettings, restoreTileFocusAfterMutation]
  );

  const openTileContextMenu = useCallback(
    (
      service: StreamingService,
      clientX: number,
      clientY: number,
      triggerEl: HTMLElement | null
    ) => {
      playSelectSound();
      const rootFontPx = parseFloat(getComputedStyle(document.documentElement).fontSize) || 16;
      const estWidth = rootFontPx * 18.5;
      const estHeight = rootFontPx * 25;
      const x = Math.max(16, Math.min(window.innerWidth - estWidth - 16, clientX));
      const y = Math.max(16, Math.min(window.innerHeight - estHeight - 16, clientY));
      setTileMenu({ serviceId: service.id, x, y, triggerEl });
    },
    []
  );

  const adjustServiceZoom = (serviceId: string, delta: number, reset = false) => {
    playSelectSound();
    onUpdateSettings((prev) => {
      const nextMap = { ...(prev.serviceZoomLevels || {}) };
      if (reset) {
        delete nextMap[serviceId];
      } else {
        const cur = nextMap[serviceId] ?? prev.defaultStreamZoom ?? 1.0;
        const clamped = Math.round(Math.max(0.75, Math.min(1.75, cur + delta)) * 100) / 100;
        nextMap[serviceId] = clamped;
      }
      return { ...prev, serviceZoomLevels: nextMap };
    });
  };

  const menuService = tileMenu ? allServices.find((s) => s.id === tileMenu.serviceId) || null : null;
  const menuIsPinned = menuService ? pinnedServices.some((p) => p.id === menuService.id) : false;
  const menuIsRunning = menuService ? runningSet.has(menuService.id) : false;
  const menuZoom = menuService
    ? settings.serviceZoomLevels?.[menuService.id] ?? settings.defaultStreamZoom ?? 1.0
    : 1.0;
  const menuHasCustomZoom = Boolean(
    menuService && settings.serviceZoomLevels && menuService.id in settings.serviceZoomLevels
  );

  const upNextItems: UpNextEntry[] = settings.upNext || [];

  return (
    <div className="home-view">
      <div
        className="home-ambient-glow"
        style={{
          background: `radial-gradient(ellipse 68% 54% at 50% 24%, color-mix(in srgb, ${heroService.glowColor} 24%, transparent) 0%, transparent 74%)`,
        }}
      />

      {/* Full-Bleed Top Shelf Cinematic Hero Banner */}
      <section className="top-shelf">
        <div
          className="top-shelf-bg top-shelf-bg-prev"
          style={{ backgroundImage: `url(${prevArt})` }}
        />
        <div
          key={fadeKey}
          className="top-shelf-bg top-shelf-bg-active"
          style={{ backgroundImage: `url(${activeArt})` }}
        />
        <div className="top-shelf-scrim" />

        <div className="top-shelf-content">
          <div key={heroService.id} className="hero-copy-stage">
            <div className="hero-service-pill">
              <span
                className="hero-service-dot"
                style={{ background: heroService.glowColor }}
              />
              <span>{heroService.name}</span>
              {cookieStatuses[heroService.id] && (
                <span className="hero-signed-chip">Connected</span>
              )}
              {runningSet.has(heroService.id) && (
                <span className="hero-live-chip">Running</span>
              )}
            </div>

            <h1 className="hero-title">{heroService.heroTitle}</h1>

            <div className="hero-meta-row">
              <span className="hero-meta-text">{heroService.heroMeta}</span>
              <div className="hero-badges">
                {heroService.heroBadges.map((b) => (
                  <span key={b} className="hero-badge">
                    {b}
                  </span>
                ))}
              </div>
            </div>

            <p className="hero-synopsis">{heroService.heroSynopsis}</p>
          </div>

          <div className="hero-actions">
            {hasCheckedCookies &&
            heroService.requiresSignIn &&
            !cookieStatuses[heroService.id] &&
            !runningSet.has(heroService.id) ? (
              <>
                <button
                  type="button"
                  className="hero-btn-primary focusable"
                  onClick={() => onConnectAccount(heroService, true, false)}
                >
                  <KeyRound size={20} />
                  <span>Connect {heroService.name}</span>
                </button>
                <button
                  type="button"
                  className="hero-btn-glass liquid-glass focusable"
                  onClick={() => onLaunchService(heroService)}
                >
                  <Play size={18} fill="currentColor" />
                  <span>Open Fullscreen</span>
                </button>
              </>
            ) : (
              <button
                type="button"
                className="hero-btn-primary focusable"
                onClick={() => onLaunchService(heroService)}
              >
                <Play size={20} fill="currentColor" />
                <span>
                  {runningSet.has(heroService.id)
                    ? `Resume ${heroService.name}`
                    : `Open ${heroService.name}`}
                </span>
              </button>
            )}

            <button
              type="button"
              className="hero-btn-glass liquid-glass focusable"
              onClick={() => {
                playSelectSound();
                onOpenUpNextAdd(heroService.id);
              }}
            >
              <Plus size={20} />
              <span>Add to Up Next</span>
            </button>

            <button
              type="button"
              className="hero-btn-icon liquid-glass focusable"
              title="Launch Aerial Screensaver"
              aria-label="Launch Aerial Screensaver"
              onClick={() => {
                playSelectSound();
                onStartScreensaver();
              }}
            >
              <Sparkles size={20} />
            </button>

            <div className="hero-carousel-nav">
              <button
                type="button"
                className="hero-arrow-btn liquid-glass focusable"
                onClick={() => cycleHero(-1)}
                aria-label="Previous spotlight"
              >
                <ChevronLeft size={18} />
              </button>
              <div className="hero-dots" aria-hidden="true">
                {pinnedServices.map((s) => (
                  <span
                    key={s.id}
                    className={`hero-dot ${s.id === heroService.id ? 'is-active' : ''}`}
                    onClick={() => {
                      lastManualFocusRef.current = Date.now();
                      setFocusedServiceId(s.id);
                    }}
                  />
                ))}
              </div>
              <button
                type="button"
                className="hero-arrow-btn liquid-glass focusable"
                onClick={() => cycleHero(1)}
                aria-label="Next spotlight"
              >
                <ChevronRight size={18} />
              </button>
            </div>
          </div>
        </div>
      </section>

      {/* Main Scrollable Content Below Hero */}
      <div className="home-shelves">
        <section className="dock-section">
          <div className="shelf-header-row">
            <div className="shelf-title-group">
              <h2 className="shelf-title">Top Dock</h2>
              <span className="shelf-hint">
                {editMode
                  ? 'Use arrow controls above each tile to reorder, pin, or hide services'
                  : 'Select to launch · Right-click any tile for zoom, pin, or sign-out options'}
              </span>
            </div>
            <div className="shelf-header-actions">
              <button
                type="button"
                className="glass-pill-btn focusable"
                onClick={() => {
                  playSelectSound();
                  onOpenConnectedAccounts();
                }}
              >
                <KeyRound size={16} />
                <span>Connect Accounts</span>
              </button>
              <button
                type="button"
                className={`glass-pill-btn focusable ${editMode ? 'is-active-pill' : ''}`}
                onClick={() => {
                  playSelectSound();
                  setEditMode((v) => !v);
                }}
              >
                {editMode ? <Check size={16} /> : <Edit3 size={16} />}
                <span>{editMode ? 'Done Arranging' : 'Arrange Apps'}</span>
              </button>
            </div>
          </div>

          <div className="tvos-top-dock">
            <div className="tv-app-grid">
              {pinnedServices.map((service) => (
                <ParallaxTile
                  key={service.id}
                  service={service}
                  isPinned={true}
                  isRunning={runningSet.has(service.id)}
                  isSignedIn={Boolean(cookieStatuses[service.id])}
                  editMode={editMode}
                  youtubeTvMode={settings.youtubeTvMode}
                  onLaunch={handleSmartLaunch}
                  onFocusService={handleFocusService}
                  onContextMenuService={openTileContextMenu}
                  onTogglePin={togglePin}
                  onMoveOrder={movePinnedOrder}
                  onHide={hideService}
                />
              ))}
            </div>
          </div>
        </section>

        {(activeSessions.length > 0 || upNextItems.length > 0) && (
          <section className="shelf-section">
            <div className="shelf-header-row">
              <h2 className="shelf-title">Continue Watching &amp; Up Next</h2>
            </div>
            <div className="continue-row">
              {activeSessions.map((session) => {
                const svc = allServices.find((s) => s.id === session.appId);
                return (
                  <button
                    key={`run-${session.appId}`}
                    type="button"
                    className="continue-card focusable"
                    style={{
                      backgroundImage: `url(${svc?.heroArt || './art/hero_scifi.jpg'})`,
                    }}
                    onClick={() => onResumeSession(session.appId)}
                  >
                    <div className="continue-card-scrim" />
                    <div className="continue-card-top">
                      <span className="tile-pill tile-pill-live">PAUSED</span>
                      <span className="continue-service-tag">{session.name}</span>
                    </div>
                    <div className="continue-card-bottom">
                      <div className="continue-title">{session.pageTitle || session.name}</div>
                      <div className="continue-sub">Select to resume</div>
                    </div>
                  </button>
                );
              })}

              {upNextItems.slice(0, 6).map((item) => {
                const svc = allServices.find((s) => s.id === item.serviceId);
                return (
                  <button
                    key={item.id}
                    type="button"
                    className="continue-card focusable"
                    style={{
                      backgroundImage: `url(${resolveArtPath(item.artKey)})`,
                    }}
                    onClick={() => {
                      if (svc) onLaunchUrl(svc, item.url || svc.url);
                      else if (item.url) {
                        onLaunchUrl(
                          {
                            ...allServices[0],
                            id: item.serviceId || 'custom',
                            name: item.subtitle || 'Streaming',
                            url: item.url,
                          },
                          item.url
                        );
                      }
                    }}
                  >
                    <div className="continue-card-scrim" />
                    <div className="continue-card-top">
                      <span
                        className="continue-service-tag"
                        style={{ borderColor: `color-mix(in srgb, ${svc?.glowColor || '#38BDF8'} 55%, transparent)` }}
                      >
                        {svc?.name || 'Saved Link'}
                      </span>
                    </div>
                    <div className="continue-card-bottom">
                      <div className="continue-title">{item.title}</div>
                      <div className="continue-sub">{item.subtitle || 'Up Next'}</div>
                    </div>
                  </button>
                );
              })}
            </div>
          </section>
        )}

        <section className="shelf-section">
          <div className="shelf-header-row">
            <div className="shelf-title-group">
              <h2 className="shelf-title">More Streaming Apps</h2>
              <span className="shelf-hint">
                Canadian sports, anime, personal media servers &amp; free live TV
              </span>
            </div>
            <button
              type="button"
              className="glass-pill-btn focusable"
              onClick={() => {
                playSelectSound();
                onOpenAddCustomApp();
              }}
            >
              <Plus size={16} />
              <span>Add Custom App</span>
            </button>
          </div>

          <div className="tv-app-grid">
            {gridServices.map((service) => (
              <ParallaxTile
                key={service.id}
                service={service}
                isPinned={false}
                isRunning={runningSet.has(service.id)}
                isSignedIn={Boolean(cookieStatuses[service.id])}
                editMode={editMode}
                youtubeTvMode={settings.youtubeTvMode}
                onLaunch={handleSmartLaunch}
                onFocusService={handleFocusService}
                onContextMenuService={openTileContextMenu}
                onTogglePin={togglePin}
                onHide={hideService}
              />
            ))}

            <div className="tv-tile-wrap">
              <button
                type="button"
                className="tv-tile tv-tile-add focusable"
                onClick={() => {
                  playSelectSound();
                  onOpenAddCustomApp();
                }}
              >
                <div className="add-tile-inner">
                  <Tv size={32} />
                  <span>Add Custom App</span>
                </div>
              </button>
              <div className="tv-tile-label">Add Service or URL</div>
            </div>
          </div>
        </section>
      </div>

      {/* Right-Click / Context-Key Frosted Tile Quick Menu */}
      {tileMenu && menuService && (
        <div
          className="tile-menu-backdrop"
          onClick={() => closeTileMenu(true)}
          onContextMenu={(e) => {
            e.preventDefault();
            closeTileMenu(true);
          }}
        >
          <div
            ref={tileMenuRef}
            className="tile-context-menu liquid-glass-dark"
            data-focus-scope="active"
            role="menu"
            aria-label={`${menuService.name} quick actions`}
            style={{ left: `${tileMenu.x}px`, top: `${tileMenu.y}px` }}
            onClick={(e) => e.stopPropagation()}
          >
            <div className="tile-menu-header">
              <span className="hero-service-dot" style={{ background: menuService.glowColor }} />
              <strong>{menuService.name}</strong>
              {cookieStatuses[menuService.id] && <span className="tile-menu-badge">Connected</span>}
            </div>

            <button
              type="button"
              className="tile-menu-item focusable"
              onClick={() => {
                closeTileMenu(false);
                onLaunchService(menuService);
              }}
            >
              <Play size={16} fill="currentColor" />
              <span>{menuIsRunning ? `Resume ${menuService.name}` : `Open ${menuService.name} Fullscreen`}</span>
            </button>

            <button
              type="button"
              className="tile-menu-item focusable"
              onClick={() => {
                closeTileMenu(false);
                onConnectAccount(menuService, false, Boolean(cookieStatuses[menuService.id]));
              }}
            >
              <KeyRound size={16} />
              <span>{cookieStatuses[menuService.id] ? 'Reconnect Account' : 'Connect Account (Windowed)'}</span>
            </button>

            <button
              type="button"
              className="tile-menu-item focusable"
              onClick={() => {
                const targetId = menuService.id;
                closeTileMenu(false);
                togglePin(targetId);
                window.requestAnimationFrame(() => {
                  const movedTile = document.querySelector<HTMLElement>(`[data-service-id="${targetId}"]`);
                  movedTile?.focus({ preventScroll: true });
                });
              }}
            >
              {menuIsPinned ? <PinOff size={16} /> : <Pin size={16} />}
              <span>{menuIsPinned ? 'Unpin from Top Dock' : 'Pin to Top Dock'}</span>
            </button>

            <button
              type="button"
              className="tile-menu-item focusable"
              onClick={() => {
                closeTileMenu(false);
                playSelectSound();
                onOpenUpNextAdd(menuService.id);
              }}
            >
              <Plus size={16} />
              <span>Add Show to Up Next</span>
            </button>

            <div className="tile-menu-zoom-row">
              <div className="tile-menu-zoom-label">
                <ZoomIn size={15} />
                <span>Web Zoom</span>
              </div>
              <div className="tile-menu-zoom-controls">
                <button
                  type="button"
                  className="tile-zoom-btn focusable"
                  aria-label="Decrease service zoom"
                  onClick={() => adjustServiceZoom(menuService.id, -0.05)}
                >
                  <Minus size={14} />
                </button>
                <span className="tile-zoom-val">{Math.round(menuZoom * 100)}%</span>
                <button
                  type="button"
                  className="tile-zoom-btn focusable"
                  aria-label="Increase service zoom"
                  onClick={() => adjustServiceZoom(menuService.id, +0.05)}
                >
                  <Plus size={14} />
                </button>
                {menuHasCustomZoom && (
                  <button
                    type="button"
                    className="tile-zoom-btn focusable"
                    title="Reset to default zoom"
                    aria-label="Reset zoom to default"
                    onClick={() => adjustServiceZoom(menuService.id, 0, true)}
                  >
                    <RotateCcw size={13} />
                  </button>
                )}
              </div>
            </div>

            {menuService.isCustom && (
              <button
                type="button"
                className="tile-menu-item focusable"
                onClick={() => {
                  closeTileMenu(false);
                  playSelectSound();
                  onEditCustomApp(menuService.id);
                }}
              >
                <Edit3 size={16} />
                <span>Edit Custom App</span>
              </button>
            )}

            <div className="tile-menu-divider" />

            <button
              type="button"
              className="tile-menu-item tile-menu-danger focusable"
              onClick={() => {
                closeTileMenu(true);
                playBackSound();
                onSignOutService(menuService);
              }}
            >
              <LogOut size={16} />
              <span>Clear Session &amp; Sign Out</span>
            </button>

            <button
              type="button"
              className="tile-menu-item tile-menu-danger focusable"
              onClick={() => {
                closeTileMenu(false);
                hideService(menuService.id);
              }}
            >
              <EyeOff size={16} />
              <span>Hide from Home</span>
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
