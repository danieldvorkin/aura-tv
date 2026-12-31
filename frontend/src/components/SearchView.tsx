import React, { useMemo, useRef, useState } from 'react';
import { ExternalLink, Globe, Search, X } from 'lucide-react';
import { StreamingService } from '../types';
import { ServiceArtwork } from './ServiceArtwork';
import { focusFirstInScope, setSpatialMode } from '../utils/spatialNav';
import { playSelectSound } from '../utils/sounds';

interface Props {
  allServices: StreamingService[];
  enabledAppIds: string[];
  onLaunchService: (service: StreamingService) => void;
  onLaunchSearch: (
    service: StreamingService,
    query: string,
    targetUrl: string,
    clipboardHint?: string,
    toastHint?: string
  ) => void;
}

const QUICK_PICKS = [
  'Severance',
  'The Last of Us',
  'Andor',
  'Stranger Things',
  'Fallout',
  'Formula 1',
  '4K Nature Documentary',
  'NHL Live',
];

export const SearchView: React.FC<Props> = ({
  allServices,
  enabledAppIds,
  onLaunchService,
  onLaunchSearch,
}) => {
  const [query, setQuery] = useState('');
  const inputRef = useRef<HTMLInputElement | null>(null);

  const activeServices = useMemo(() => {
    const enabled = new Set(enabledAppIds);
    return allServices.filter((s) => enabled.has(s.id));
  }, [allServices, enabledAppIds]);

  const matchingApps = useMemo(() => {
    const q = query.trim().toLowerCase();
    if (!q) return [];
    return activeServices.filter(
      (s) => s.name.toLowerCase().includes(q) || s.tagline.toLowerCase().includes(q)
    );
  }, [activeServices, query]);

  const launchServiceSearch = (service: StreamingService) => {
    const trimmed = query.trim();
    if (!trimmed) {
      onLaunchService(service);
      return;
    }

    playSelectSound();
    if (service.searchMode === 'direct' && service.searchUrl && service.searchUrl.includes('{q}')) {
      const targetUrl = service.searchUrl.replace('{q}', encodeURIComponent(trimmed));
      onLaunchSearch(service, trimmed, targetUrl);
    } else {
      const targetUrl = service.searchUrl || service.url;
      onLaunchSearch(
        service,
        trimmed,
        targetUrl,
        trimmed,
        `Copied "${trimmed}" to clipboard — paste (Ctrl+V) into ${service.name} search`
      );
    }
  };

  const launchJustWatch = () => {
    const trimmed = query.trim();
    if (!trimmed) return;
    playSelectSound();
    const jw: StreamingService = {
      id: 'justwatch',
      name: 'JustWatch Canada',
      url: `https://www.justwatch.com/ca/search?q=${encodeURIComponent(trimmed)}`,
      searchMode: 'direct',
      primaryColor: '#FBC500',
      secondaryColor: '#0B131E',
      tileBg: 'linear-gradient(145deg, #253447, #0B131E)',
      glowColor: '#FBC500',
      category: 'essentials',
      tagline: 'Find where any show or movie streams in Canada',
      heroArt: './art/hero_scifi.jpg',
      heroTitle: 'JustWatch',
      heroMeta: '',
      heroBadges: [],
      heroSynopsis: '',
    };
    onLaunchSearch(jw, trimmed, jw.url);
  };

  const focusFirstResultCard = () => {
    setSpatialMode(true);
    window.requestAnimationFrame(() => {
      focusFirstInScope('.search-service-card');
    });
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = query.trim();
    if (!trimmed) {
      focusFirstResultCard();
      return;
    }
    // Only auto-launch on an exact case-insensitive service name match; otherwise jump focus straight to service cards!
    const exactApp = activeServices.find(
      (s) => s.name.toLowerCase() === trimmed.toLowerCase()
    );
    if (exactApp) {
      onLaunchService(exactApp);
      return;
    }
    focusFirstResultCard();
  };

  return (
    <div className="page-container">
      <div className="search-hero-block">
        <h1 className="page-title">Universal Search</h1>
        <p className="page-subtitle">
          Type any movie, series, or live event and press Enter to jump straight to your streaming services below.
        </p>

        <form className="search-bar-shell liquid-glass" onSubmit={handleSubmit}>
          <Search size={24} className="search-bar-icon" />
          <input
            ref={inputRef}
            type="text"
            className="search-bar-input focusable"
            placeholder="Search movies, shows, sports, or apps…"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            autoFocus
          />
          {query && (
            <button
              type="button"
              className="search-clear-btn focusable"
              onClick={() => {
                setQuery('');
                inputRef.current?.focus();
              }}
              aria-label="Clear search"
            >
              <X size={20} />
            </button>
          )}
        </form>

        {!query.trim() && (
          <div className="quick-chips-row">
            {QUICK_PICKS.map((term) => (
              <button
                key={term}
                type="button"
                className="quick-chip liquid-glass focusable"
                onClick={() => {
                  playSelectSound();
                  setQuery(term);
                  focusFirstResultCard();
                }}
              >
                {term}
              </button>
            ))}
          </div>
        )}
      </div>

      {matchingApps.length > 0 && (
        <section className="page-section">
          <h2 className="shelf-title">Matching Streaming Apps</h2>
          <div className="search-services-grid">
            {matchingApps.map((svc) => (
              <button
                key={`match-${svc.id}`}
                type="button"
                className="search-service-card focusable"
                style={{ background: svc.tileBg }}
                onClick={() => onLaunchService(svc)}
              >
                <div className="search-card-logo">
                  <ServiceArtwork service={svc} compact />
                </div>
                <div className="search-card-meta">
                  <strong>Open {svc.name}</strong>
                  <span>{svc.tagline}</span>
                </div>
              </button>
            ))}
          </div>
        </section>
      )}

      <section className="page-section">
        <div className="shelf-header-row">
          <h2 className="shelf-title">
            {query.trim() ? `Search “${query.trim()}” on…` : 'Pick a Service to Search'}
          </h2>
          {query.trim() && (
            <button
              type="button"
              className="hero-btn-glass liquid-glass focusable"
              onClick={launchJustWatch}
            >
              <Globe size={18} />
              <span>Where to Stream in Canada (JustWatch)</span>
              <ExternalLink size={15} />
            </button>
          )}
        </div>

        <div className="search-services-grid">
          {activeServices.map((svc) => (
            <button
              key={svc.id}
              type="button"
              className="search-service-card focusable"
              style={{ background: svc.tileBg }}
              onClick={() => launchServiceSearch(svc)}
            >
              <div className="search-card-logo">
                <ServiceArtwork service={svc} compact />
              </div>
              <div className="search-card-meta">
                <strong>
                  {query.trim() ? `Search ${svc.name}` : svc.name}
                </strong>
                <span>
                  {svc.searchMode === 'direct'
                    ? 'Direct search results'
                    : 'Opens search + copies query'}
                </span>
              </div>
            </button>
          ))}
        </div>
      </section>
    </div>
  );
};
