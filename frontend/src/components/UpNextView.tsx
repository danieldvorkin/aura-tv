import React, { useEffect, useRef, useState } from 'react';
import { Bookmark, Play, Plus, Trash2, X } from 'lucide-react';
import {
  ActiveSessionSummary,
  AppSettings,
  StreamingService,
  UpNextEntry,
} from '../types';
import { ART_CHOICES, resolveArtPath } from '../data/catalog';
import { focusFirstInScope } from '../utils/spatialNav';
import { playBackSound, playSelectSound } from '../utils/sounds';

interface Props {
  allServices: StreamingService[];
  settings: AppSettings;
  activeSessions: ActiveSessionSummary[];
  initialAddServiceId?: string | null;
  modalCloseSignal?: number;
  onClearInitialAdd: () => void;
  onLaunchService: (service: StreamingService) => void;
  onLaunchUrl: (service: StreamingService, url: string) => void;
  onResumeSession: (appId: string) => void;
  onUpdateSettings: (updater: (prev: AppSettings) => AppSettings) => void;
  onModalStateChange?: (open: boolean) => void;
}

export const UpNextView: React.FC<Props> = ({
  allServices,
  settings,
  activeSessions,
  initialAddServiceId,
  modalCloseSignal,
  onClearInitialAdd,
  onLaunchService,
  onLaunchUrl,
  onResumeSession,
  onUpdateSettings,
  onModalStateChange,
}) => {
  const [showAdd, setShowAdd] = useState(Boolean(initialAddServiceId));
  const [title, setTitle] = useState('');
  const [subtitle, setSubtitle] = useState('');
  const [serviceId, setServiceId] = useState(initialAddServiceId || 'appletv');
  const [directUrl, setDirectUrl] = useState('');
  const [artKey, setArtKey] = useState('hero_scifi');

  const prevCloseSignalRef = useRef(modalCloseSignal);
  const addBtnRef = useRef<HTMLButtonElement | null>(null);

  useEffect(() => {
    if (initialAddServiceId) {
      setServiceId(initialAddServiceId);
      setShowAdd(true);
    }
  }, [initialAddServiceId]);

  useEffect(() => {
    return () => {
      onClearInitialAdd();
      onModalStateChange?.(false);
    };
  }, []);

  useEffect(() => {
    onModalStateChange?.(showAdd);
    if (showAdd) {
      const t = window.setTimeout(() => focusFirstInScope('.modal-card input'), 40);
      return () => window.clearTimeout(t);
    }
  }, [showAdd, onModalStateChange]);

  useEffect(() => {
    if (modalCloseSignal !== prevCloseSignalRef.current) {
      prevCloseSignalRef.current = modalCloseSignal;
      if (showAdd) {
        setShowAdd(false);
        onClearInitialAdd();
        window.requestAnimationFrame(() => {
          if (!document.querySelector('[data-focus-scope="active"]')) {
            addBtnRef.current?.focus({ preventScroll: true });
          }
        });
      }
    }
  }, [modalCloseSignal, showAdd, onClearInitialAdd]);

  useEffect(() => {
    if (!showAdd) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        setShowAdd(false);
        onClearInitialAdd();
        window.requestAnimationFrame(() => addBtnRef.current?.focus({ preventScroll: true }));
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [showAdd, onClearInitialAdd]);

  const handleCloseModal = () => {
    setShowAdd(false);
    onClearInitialAdd();
    window.requestAnimationFrame(() => addBtnRef.current?.focus({ preventScroll: true }));
  };

  const handleSave = (e: React.FormEvent) => {
    e.preventDefault();
    if (!title.trim()) return;
    const svc = allServices.find((s) => s.id === serviceId);
    let normalizedUrl = directUrl.trim();
    if (normalizedUrl && !/^https?:\/\//i.test(normalizedUrl)) {
      normalizedUrl = `https://${normalizedUrl}`;
    }

    const entry: UpNextEntry = {
      id: `up-${Date.now()}`,
      title: title.trim(),
      subtitle: subtitle.trim() || svc?.name || 'Watchlist',
      serviceId,
      url: normalizedUrl || svc?.url || '',
      artKey,
      addedAt: new Date().toISOString(),
    };
    onUpdateSettings((prev) => ({
      ...prev,
      upNext: [entry, ...(prev.upNext || [])],
    }));
    playSelectSound();
    setTitle('');
    setSubtitle('');
    setDirectUrl('');
    handleCloseModal();
  };

  const removeItem = (id: string) => {
    playBackSound();
    const list = settings.upNext || [];
    const idx = list.findIndex((x) => x.id === id);
    const nextItem = list[idx + 1] || list[idx - 1];

    onUpdateSettings((prev) => ({
      ...prev,
      upNext: (prev.upNext || []).filter((x) => x.id !== id),
    }));

    window.requestAnimationFrame(() => {
      if (nextItem) {
        const el = document.querySelector<HTMLElement>(`[data-upnext-id="${nextItem.id}"] .watchlist-play-btn`);
        if (el) {
          el.focus({ preventScroll: true });
          return;
        }
      }
      addBtnRef.current?.focus({ preventScroll: true });
    });
  };

  const recentServices = (settings.recentAppIds || [])
    .map((id) => allServices.find((s) => s.id === id))
    .filter((s): s is StreamingService => Boolean(s))
    .slice(0, 6);

  return (
    <div className="page-container">
      <div className="page-header-row">
        <div>
          <h1 className="page-title">Up Next</h1>
          <p className="page-subtitle">
            One unified watchlist across Apple TV+, Netflix, Disney+, Crave, and custom apps. Tip: press “+ Up Next” in the top bar while watching any show to save it in one click.
          </p>
        </div>
        <button
          ref={addBtnRef}
          type="button"
          className="hero-btn-primary focusable"
          onClick={() => {
            playSelectSound();
            setShowAdd(true);
          }}
        >
          <Plus size={20} />
          <span>Add Show or Movie</span>
        </button>
      </div>

      {activeSessions.length > 0 && (
        <section className="page-section">
          <h2 className="shelf-title">Currently Open Streams</h2>
          <div className="continue-row">
            {activeSessions.map((s) => {
              const svc = allServices.find((x) => x.id === s.appId);
              return (
                <button
                  key={s.appId}
                  type="button"
                  className="continue-card focusable"
                  style={{ backgroundImage: `url(${svc?.heroArt || './art/hero_scifi.jpg'})` }}
                  onClick={() => onResumeSession(s.appId)}
                >
                  <div className="continue-card-scrim" />
                  <div className="continue-card-top">
                    <span className="tile-pill tile-pill-live">ACTIVE</span>
                    <span className="continue-service-tag">{s.name}</span>
                  </div>
                  <div className="continue-card-bottom">
                    <div className="continue-title">{s.pageTitle || s.name}</div>
                    <div className="continue-sub">Select to resume</div>
                  </div>
                </button>
              );
            })}
          </div>
        </section>
      )}

      <section className="page-section">
        <h2 className="shelf-title">Your Watchlist</h2>
        {settings.upNext.length === 0 ? (
          <div className="empty-glass-panel liquid-glass">
            <Bookmark size={38} />
            <h3>Your cross-service Up Next queue is empty</h3>
            <p>
              Save shows with one click from the floating bar while streaming, or add titles manually here to jump straight back into Apple TV+, Netflix, Disney+, or Crave.
            </p>
            <button
              type="button"
              className="hero-btn-primary focusable"
              onClick={() => setShowAdd(true)}
            >
              <Plus size={18} />
              <span>Add Your First Title</span>
            </button>
          </div>
        ) : (
          <div className="watchlist-grid">
            {settings.upNext.map((item) => {
              const svc = allServices.find((s) => s.id === item.serviceId);
              const label = svc?.name || 'Saved Link';
              return (
                <div
                  key={item.id}
                  data-upnext-id={item.id}
                  className="watchlist-card"
                  style={{ backgroundImage: `url(${resolveArtPath(item.artKey)})` }}
                >
                  <div className="continue-card-scrim" />
                  <div className="watchlist-card-top">
                    <span
                      className="continue-service-tag"
                      style={{ borderColor: `color-mix(in srgb, ${svc?.glowColor || '#38BDF8'} 55%, transparent)` }}
                    >
                      {label}
                    </span>
                    <button
                      type="button"
                      className="watchlist-del-btn focusable"
                      title="Remove from Up Next"
                      aria-label={`Remove ${item.title}`}
                      onClick={() => removeItem(item.id)}
                    >
                      <Trash2 size={16} />
                    </button>
                  </div>
                  <div className="watchlist-card-bottom">
                    <div className="continue-title">{item.title}</div>
                    <div className="continue-sub">{item.subtitle}</div>
                    <button
                      type="button"
                      className="watchlist-play-btn focusable"
                      onClick={() => {
                        if (svc) onLaunchUrl(svc, item.url || svc.url);
                        else if (item.url) {
                          onLaunchUrl(
                            {
                              ...allServices[0],
                              id: item.serviceId || 'custom',
                              name: label,
                              url: item.url,
                            },
                            item.url
                          );
                        }
                      }}
                    >
                      <Play size={16} fill="currentColor" />
                      <span>Watch on {label}</span>
                    </button>
                  </div>
                </div>
              );
            })}
          </div>
        )}
      </section>

      {recentServices.length > 0 && (
        <section className="page-section">
          <h2 className="shelf-title">Recently Opened Services</h2>
          <div className="recent-chips-row">
            {recentServices.map((svc) => (
              <button
                key={svc.id}
                type="button"
                className="recent-service-chip liquid-glass focusable"
                onClick={() => onLaunchService(svc)}
              >
                <span className="hero-service-dot" style={{ background: svc.glowColor }} />
                <span>{svc.name}</span>
              </button>
            ))}
          </div>
        </section>
      )}

      {showAdd && (
        <div className="modal-backdrop" onClick={handleCloseModal}>
          <form
            className="modal-card liquid-glass-dark"
            data-focus-scope="active"
            onClick={(e) => e.stopPropagation()}
            onSubmit={handleSave}
          >
            <div className="modal-header">
              <h2>Add to Up Next</h2>
              <button
                type="button"
                className="cc-icon-btn focusable"
                onClick={handleCloseModal}
                aria-label="Close modal"
              >
                <X size={20} />
              </button>
            </div>

            <label className="form-field">
              <span>Show or Movie Title</span>
              <input
                type="text"
                className="focusable"
                required
                placeholder="e.g. Severance, The Last of Us, Dune: Part Two"
                value={title}
                onChange={(e) => setTitle(e.target.value)}
              />
            </label>

            <div className="form-field">
              <span>Streaming Service</span>
              <div className="service-picker-row" role="radiogroup" aria-label="Streaming Service">
                {allServices.map((s) => {
                  const selected = serviceId === s.id;
                  return (
                    <button
                      key={s.id}
                      type="button"
                      role="radio"
                      aria-checked={selected}
                      className={`service-picker-chip focusable ${selected ? 'is-selected' : ''}`}
                      onClick={() => {
                        playSelectSound();
                        setServiceId(s.id);
                      }}
                    >
                      <span className="hero-service-dot" style={{ background: s.glowColor }} />
                      <span>{s.name}</span>
                    </button>
                  );
                })}
              </div>
            </div>

            <label className="form-field">
              <span>Episode / Note (Optional)</span>
              <input
                type="text"
                className="focusable"
                placeholder="e.g. Season 2 · Episode 4"
                value={subtitle}
                onChange={(e) => setSubtitle(e.target.value)}
              />
            </label>

            <label className="form-field">
              <span>Direct Show URL (Optional — defaults to service home)</span>
              <input
                type="text"
                className="focusable"
                placeholder="https://tv.apple.com/..."
                value={directUrl}
                onChange={(e) => setDirectUrl(e.target.value)}
              />
            </label>

            <div className="form-field">
              <span>Backdrop Theme</span>
              <div className="art-picker-row">
                {ART_CHOICES.map((choice) => (
                  <button
                    key={choice.key}
                    type="button"
                    className={`art-thumb-btn focusable ${artKey === choice.key ? 'is-selected' : ''}`}
                    style={{ backgroundImage: `url(${choice.src})` }}
                    onClick={() => setArtKey(choice.key)}
                    title={choice.label}
                    aria-label={choice.label}
                  />
                ))}
              </div>
            </div>

            <div className="modal-actions">
              <button type="button" className="glass-pill-btn focusable" onClick={handleCloseModal}>
                Cancel
              </button>
              <button type="submit" className="hero-btn-primary focusable">
                Save to Up Next
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
};
