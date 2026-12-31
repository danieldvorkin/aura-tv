import React, { useEffect, useMemo, useRef, useState } from 'react';
import { Check, Edit3, Pin, Play, Plus, Trash2, Tv, X } from 'lucide-react';
import { AppSettings, CustomAppEntry, ServiceCategory, StreamingService } from '../types';
import { ServiceArtwork } from './ServiceArtwork';
import { focusFirstInScope } from '../utils/spatialNav';
import { playBackSound, playSelectSound } from '../utils/sounds';

interface Props {
  allServices: StreamingService[];
  settings: AppSettings;
  initialOpenCustomModal?: boolean;
  initialEditCustomId?: string | null;
  modalCloseSignal?: number;
  onClearInitialCustomModal: () => void;
  onClearInitialEditCustom?: () => void;
  onLaunchService: (service: StreamingService) => void;
  onUpdateSettings: (updater: (prev: AppSettings) => AppSettings) => void;
  onModalStateChange?: (open: boolean) => void;
}

const CATEGORIES: { id: 'all' | ServiceCategory; label: string }[] = [
  { id: 'all', label: 'All Services' },
  { id: 'essentials', label: 'Essentials' },
  { id: 'canadian', label: 'Canadian TV' },
  { id: 'sports', label: 'Live Sports' },
  { id: 'entertainment', label: 'Entertainment & Music' },
  { id: 'free', label: 'Free & Library' },
  { id: 'custom', label: 'Custom Apps' },
];

const CUSTOM_PRESETS: Omit<CustomAppEntry, 'id'>[] = [
  {
    name: 'Jellyfin',
    url: 'http://localhost:8096',
    primaryColor: '#AA5CC3',
    secondaryColor: '#130D1E',
    category: 'custom',
    monogram: 'JF',
  },
  {
    name: 'Emby',
    url: 'http://localhost:8096',
    primaryColor: '#52B54B',
    secondaryColor: '#0D1B10',
    category: 'custom',
    monogram: 'EM',
  },
  {
    name: 'Hoopla',
    url: 'https://www.hoopladigital.com/',
    primaryColor: '#38BDF8',
    secondaryColor: '#0A192F',
    category: 'custom',
    monogram: 'HP',
  },
  {
    name: 'Rakuten Viki',
    url: 'https://www.viki.com/',
    primaryColor: '#0C9BFF',
    secondaryColor: '#0A1628',
    category: 'custom',
    monogram: 'VK',
  },
  {
    name: 'Vimeo',
    url: 'https://vimeo.com/watch',
    primaryColor: '#1AB7EA',
    secondaryColor: '#0A1924',
    category: 'custom',
    monogram: 'VM',
  },
];

const ACCENTS = ['#38BDF8', '#E50914', '#A855F7', '#10B981', '#F59E0B', '#EC4899', '#6366F1'];

export const ServicesStoreView: React.FC<Props> = ({
  allServices,
  settings,
  initialOpenCustomModal,
  initialEditCustomId,
  modalCloseSignal,
  onClearInitialCustomModal,
  onClearInitialEditCustom,
  onLaunchService,
  onUpdateSettings,
  onModalStateChange,
}) => {
  const [cat, setCat] = useState<'all' | ServiceCategory>('all');
  const [showCustomModal, setShowCustomModal] = useState(
    Boolean(initialOpenCustomModal || initialEditCustomId)
  );
  const [editingCustomId, setEditingCustomId] = useState<string | null>(initialEditCustomId || null);

  const [name, setName] = useState('');
  const [url, setUrl] = useState('');
  const [searchUrl, setSearchUrl] = useState('');
  const [primaryColor, setPrimaryColor] = useState('#38BDF8');
  const [monogram, setMonogram] = useState('');

  const prevCloseSignalRef = useRef(modalCloseSignal);
  const addBtnRef = useRef<HTMLButtonElement | null>(null);

  const populateForEdit = (customId: string) => {
    const found = (settings.customApps || []).find((c) => c.id === customId);
    if (!found) return;
    setEditingCustomId(found.id);
    setName(found.name);
    setUrl(found.url);
    setSearchUrl(found.searchUrl || '');
    setPrimaryColor(found.primaryColor || '#38BDF8');
    setMonogram(found.monogram || '');
    setShowCustomModal(true);
  };

  const openCreateModal = () => {
    setEditingCustomId(null);
    setName('');
    setUrl('');
    setSearchUrl('');
    setPrimaryColor('#38BDF8');
    setMonogram('');
    setShowCustomModal(true);
  };

  useEffect(() => {
    if (initialEditCustomId) {
      populateForEdit(initialEditCustomId);
    } else if (initialOpenCustomModal) {
      openCreateModal();
    }
  }, [initialOpenCustomModal, initialEditCustomId]);

  useEffect(() => {
    return () => {
      onClearInitialCustomModal();
      onClearInitialEditCustom?.();
      onModalStateChange?.(false);
    };
  }, []);

  useEffect(() => {
    onModalStateChange?.(showCustomModal);
    if (showCustomModal) {
      const t = window.setTimeout(() => focusFirstInScope('.modal-card input'), 40);
      return () => window.clearTimeout(t);
    }
  }, [showCustomModal, onModalStateChange]);

  useEffect(() => {
    if (modalCloseSignal !== prevCloseSignalRef.current) {
      prevCloseSignalRef.current = modalCloseSignal;
      if (showCustomModal) {
        setShowCustomModal(false);
        setEditingCustomId(null);
        onClearInitialCustomModal();
        onClearInitialEditCustom?.();
        window.requestAnimationFrame(() => {
          if (!document.querySelector('[data-focus-scope="active"]')) {
            addBtnRef.current?.focus({ preventScroll: true });
          }
        });
      }
    }
  }, [modalCloseSignal, showCustomModal, onClearInitialCustomModal, onClearInitialEditCustom]);

  useEffect(() => {
    if (!showCustomModal) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault();
        e.stopImmediatePropagation();
        playBackSound();
        setShowCustomModal(false);
        setEditingCustomId(null);
        onClearInitialCustomModal();
        onClearInitialEditCustom?.();
        window.requestAnimationFrame(() => addBtnRef.current?.focus({ preventScroll: true }));
      }
    };
    window.addEventListener('keydown', onKey, true);
    return () => window.removeEventListener('keydown', onKey, true);
  }, [showCustomModal, onClearInitialCustomModal, onClearInitialEditCustom]);

  const filtered = useMemo(() => {
    if (cat === 'all') return allServices;
    return allServices.filter((s) => s.category === cat);
  }, [allServices, cat]);

  const closeModal = () => {
    setShowCustomModal(false);
    setEditingCustomId(null);
    onClearInitialCustomModal();
    onClearInitialEditCustom?.();
    window.requestAnimationFrame(() => addBtnRef.current?.focus({ preventScroll: true }));
  };

  const toggleEnabled = (id: string) => {
    playSelectSound();
    onUpdateSettings((prev) => {
      const exists = prev.enabledAppIds.includes(id);
      if (exists) {
        if (prev.enabledAppIds.length <= 1) return prev;
        return {
          ...prev,
          enabledAppIds: prev.enabledAppIds.filter((x) => x !== id),
          pinnedAppIds: prev.pinnedAppIds.filter((x) => x !== id),
        };
      }
      return { ...prev, enabledAppIds: [...prev.enabledAppIds, id] };
    });
  };

  const togglePin = (id: string) => {
    playSelectSound();
    onUpdateSettings((prev) => {
      const enabled = prev.enabledAppIds.includes(id)
        ? prev.enabledAppIds
        : [...prev.enabledAppIds, id];
      const isPinned = prev.pinnedAppIds.includes(id);
      let nextPinned = prev.pinnedAppIds.filter((x) => x !== id);
      if (!isPinned) {
        if (nextPinned.length >= 6) nextPinned = nextPinned.slice(0, 5);
        nextPinned.push(id);
      } else if (nextPinned.length === 0) {
        return prev;
      }
      return { ...prev, enabledAppIds: enabled, pinnedAppIds: nextPinned };
    });
  };

  const deleteCustom = (id: string) => {
    playBackSound();
    const idx = filtered.findIndex((s) => s.id === id);
    const nextSvc = filtered[idx + 1] || filtered[idx - 1];

    onUpdateSettings((prev) => {
      const nextZooms = { ...(prev.serviceZoomLevels || {}) };
      delete nextZooms[id];
      return {
        ...prev,
        customApps: prev.customApps.filter((c) => c.id !== id),
        pinnedAppIds: prev.pinnedAppIds.filter((x) => x !== id),
        enabledAppIds: prev.enabledAppIds.filter((x) => x !== id),
        serviceZoomLevels: nextZooms,
      };
    });

    window.requestAnimationFrame(() => {
      if (nextSvc) {
        const el = document.querySelector<HTMLElement>(`[data-store-id="${nextSvc.id}"] .store-btn-launch`);
        if (el) {
          el.focus({ preventScroll: true });
          return;
        }
      }
      addBtnRef.current?.focus({ preventScroll: true });
    });
  };

  const saveCustomApp = (e: React.FormEvent) => {
    e.preventDefault();
    if (!name.trim() || !url.trim()) return;
    let normalized = url.trim();
    if (!/^https?:\/\//i.test(normalized)) normalized = `https://${normalized}`;

    let normalizedSearch = searchUrl.trim();
    if (normalizedSearch && !/^https?:\/\//i.test(normalizedSearch)) {
      normalizedSearch = `https://${normalizedSearch}`;
    }

    const cleanMono = (monogram.trim() || name.trim().slice(0, 2)).toUpperCase();

    if (editingCustomId) {
      // In-place update preserves app id, Top Dock pin, enabled status, and per-service zoom override!
      onUpdateSettings((prev) => ({
        ...prev,
        customApps: prev.customApps.map((c) =>
          c.id === editingCustomId
            ? {
                ...c,
                name: name.trim(),
                url: normalized,
                searchUrl: normalizedSearch || undefined,
                primaryColor,
                monogram: cleanMono,
              }
            : c
        ),
      }));
    } else {
      const id = `custom-${Date.now()}`;
      const entry: CustomAppEntry = {
        id,
        name: name.trim(),
        url: normalized,
        searchUrl: normalizedSearch || undefined,
        primaryColor,
        secondaryColor: '#0E1322',
        category: 'custom',
        monogram: cleanMono,
      };

      onUpdateSettings((prev) => ({
        ...prev,
        customApps: [...prev.customApps, entry],
        enabledAppIds: [...prev.enabledAppIds, id],
      }));
    }

    playSelectSound();
    setName('');
    setUrl('');
    setSearchUrl('');
    setMonogram('');
    closeModal();
  };

  return (
    <div className="page-container">
      <div className="page-header-row">
        <div>
          <h1 className="page-title">Streaming Services</h1>
          <p className="page-subtitle">
            Choose which services appear on your Home Screen, pin favourites to the Top Dock, or add and edit custom web streaming apps.
          </p>
        </div>
        <button
          ref={addBtnRef}
          type="button"
          className="hero-btn-primary focusable"
          onClick={() => {
            playSelectSound();
            openCreateModal();
          }}
        >
          <Plus size={20} />
          <span>Add Custom App</span>
        </button>
      </div>

      <div className="category-pills-row">
        {CATEGORIES.map((c) => (
          <button
            key={c.id}
            type="button"
            className={`glass-pill-btn focusable ${cat === c.id ? 'is-active-pill' : ''}`}
            onClick={() => {
              playSelectSound();
              setCat(c.id);
            }}
          >
            {c.label}
          </button>
        ))}
      </div>

      {filtered.length === 0 ? (
        <div className="empty-glass-panel liquid-glass">
          <Tv size={38} />
          <h3>No custom apps added yet</h3>
          <p>
            Add Jellyfin, Emby, Hoopla, Rakuten Viki, Vimeo, or any web streaming URL to launch it in fullscreen on your wall TV.
          </p>
          <button
            type="button"
            className="hero-btn-primary focusable"
            onClick={() => {
              playSelectSound();
              openCreateModal();
            }}
          >
            <Plus size={18} />
            <span>Add Custom App</span>
          </button>
        </div>
      ) : (
        <div className="store-grid">
          {filtered.map((svc) => {
            const isEnabled = settings.enabledAppIds.includes(svc.id);
            const isPinned = settings.pinnedAppIds.includes(svc.id);

            return (
              <div key={svc.id} data-store-id={svc.id} className="store-card liquid-glass">
                <div className="store-card-art" style={{ background: svc.tileBg }}>
                  <ServiceArtwork service={svc} compact />
                </div>

                <div className="store-card-body">
                  <div className="store-card-title-row">
                    <h3>{svc.name}</h3>
                    {isPinned && <span className="store-badge-pin">Top Dock</span>}
                  </div>
                  <p>{svc.tagline}</p>

                  <div className="store-card-actions">
                    <button
                      type="button"
                      className="store-btn-launch focusable"
                      onClick={() => onLaunchService(svc)}
                    >
                      <Play size={15} fill="currentColor" />
                      <span>Open</span>
                    </button>

                    <button
                      type="button"
                      className={`store-btn-ghost focusable ${isPinned ? 'is-on' : ''}`}
                      onClick={() => togglePin(svc.id)}
                      title="Pin to Top Dock"
                    >
                      <Pin size={15} />
                      <span>{isPinned ? 'Pinned' : 'Pin'}</span>
                    </button>

                    <button
                      type="button"
                      className={`store-btn-ghost focusable ${isEnabled ? 'is-on' : ''}`}
                      onClick={() => toggleEnabled(svc.id)}
                    >
                      {isEnabled ? <Check size={15} /> : <Plus size={15} />}
                      <span>{isEnabled ? 'On Home' : 'Add'}</span>
                    </button>

                    {svc.isCustom && (
                      <>
                        <button
                          type="button"
                          className="store-btn-ghost focusable"
                          onClick={() => {
                            playSelectSound();
                            populateForEdit(svc.id);
                          }}
                          title="Edit custom app"
                          aria-label={`Edit ${svc.name}`}
                        >
                          <Edit3 size={15} />
                        </button>
                        <button
                          type="button"
                          className="store-btn-danger focusable"
                          onClick={() => deleteCustom(svc.id)}
                          title="Delete custom app"
                          aria-label={`Delete ${svc.name}`}
                        >
                          <Trash2 size={15} />
                        </button>
                      </>
                    )}
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {showCustomModal && (
        <div className="modal-backdrop" onClick={closeModal}>
          <form
            className="modal-card liquid-glass-dark"
            data-focus-scope="active"
            onClick={(e) => e.stopPropagation()}
            onSubmit={saveCustomApp}
          >
            <div className="modal-header">
              <h2>{editingCustomId ? 'Edit Custom App' : 'Add Custom Streaming App'}</h2>
              <button
                type="button"
                className="cc-icon-btn focusable"
                onClick={closeModal}
                aria-label="Close modal"
              >
                <X size={20} />
              </button>
            </div>

            {!editingCustomId && (
              <div className="form-field">
                <span>Quick Presets</span>
                <div className="quick-chips-row">
                  {CUSTOM_PRESETS.map((p) => (
                    <button
                      key={p.name}
                      type="button"
                      className="quick-chip liquid-glass focusable"
                      onClick={() => {
                        playSelectSound();
                        setName(p.name);
                        setUrl(p.url);
                        setPrimaryColor(p.primaryColor);
                        setMonogram(p.monogram);
                      }}
                    >
                      {p.name}
                    </button>
                  ))}
                </div>
              </div>
            )}

            <label className="form-field">
              <span>App Name</span>
              <input
                type="text"
                className="focusable"
                required
                placeholder="e.g. Jellyfin, Emby, Hoopla, Viki"
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            </label>

            <label className="form-field">
              <span>Streaming URL</span>
              <input
                type="text"
                className="focusable"
                required
                placeholder="https://..."
                value={url}
                onChange={(e) => setUrl(e.target.value)}
              />
            </label>

            <div className="form-row-2">
              <label className="form-field">
                <span>Monogram</span>
                <input
                  type="text"
                  className="focusable"
                  maxLength={3}
                  placeholder="TV"
                  value={monogram}
                  onChange={(e) => setMonogram(e.target.value)}
                />
              </label>

              <label className="form-field">
                <span>Search URL (Optional, use {'{q}'})</span>
                <input
                  type="text"
                  className="focusable"
                  placeholder="https://site.com/search?q={q}"
                  value={searchUrl}
                  onChange={(e) => setSearchUrl(e.target.value)}
                />
              </label>
            </div>

            <div className="form-field">
              <span>Accent Glow Color</span>
              <div className="color-swatches-row">
                {ACCENTS.map((hex) => (
                  <button
                    key={hex}
                    type="button"
                    className={`color-swatch focusable ${primaryColor === hex ? 'is-selected' : ''}`}
                    style={{ background: hex }}
                    onClick={() => setPrimaryColor(hex)}
                    aria-label={hex}
                  />
                ))}
              </div>
            </div>

            <div className="modal-actions">
              <button
                type="button"
                className="glass-pill-btn focusable"
                onClick={closeModal}
              >
                Cancel
              </button>
              <button type="submit" className="hero-btn-primary focusable">
                {editingCustomId ? 'Save Changes' : 'Add to Aura TV'}
              </button>
            </div>
          </form>
        </div>
      )}
    </div>
  );
};
