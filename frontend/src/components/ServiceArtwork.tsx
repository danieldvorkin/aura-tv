import React, { useId } from 'react';
import { StreamingService } from '../types';

interface Props {
  service: StreamingService;
  compact?: boolean;
  youtubeTvMode?: boolean;
}

const ServiceArtworkInner: React.FC<Props> = ({ service, compact = false, youtubeTvMode = false }) => {
  const uid = useId().replace(/:/g, '');

  switch (service.id) {
    case 'appletv':
      return (
        <div className="art-brand art-appletv">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`atv-${uid}`} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#FFFFFF" />
                <stop offset="100%" stopColor="#D4D8E2" />
              </linearGradient>
            </defs>
            <rect
              x="36"
              y="22"
              width="46"
              height="46"
              rx="13"
              fill="rgba(255,255,255,0.14)"
              stroke={`url(#atv-${uid})`}
              strokeWidth="2.8"
            />
            <polygon points="53,35 70,45 53,55" fill={`url(#atv-${uid})`} />
            <text
              x="95"
              y="62"
              fill={`url(#atv-${uid})`}
              fontFamily="SF Pro Display, Segoe UI Variable Display, Segoe UI, sans-serif"
              fontSize="52"
              fontWeight="600"
              letterSpacing="-1.8"
            >
              tv+
            </text>
          </svg>
        </div>
      );

    case 'netflix':
      return (
        <div className="art-brand art-netflix">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`nfx-${uid}`} x1="0" y1="0" x2="0" y2="1">
                <stop offset="0%" stopColor="#FF1F2B" />
                <stop offset="100%" stopColor="#C20711" />
              </linearGradient>
            </defs>
            <text
              x="120"
              y="62"
              textAnchor="middle"
              fill={`url(#nfx-${uid})`}
              fontFamily="Impact, Haettenschweiler, Arial Narrow Bold, Segoe UI Variable Display, sans-serif"
              fontSize="52"
              fontWeight="900"
              letterSpacing="4.5"
            >
              NETFLIX
            </text>
          </svg>
        </div>
      );

    case 'disneyplus':
      return (
        <div className="art-brand art-disney">
          <svg viewBox="0 0 240 104" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`dis-${uid}`} x1="0" y1="0" x2="1" y2="0">
                <stop offset="0%" stopColor="#02D6E8" stopOpacity="0.18" />
                <stop offset="55%" stopColor="#6AF3FF" stopOpacity="0.96" />
                <stop offset="100%" stopColor="#FFFFFF" stopOpacity="1" />
              </linearGradient>
            </defs>
            <path d="M 30 42 Q 116 4 202 42" fill="none" stroke={`url(#dis-${uid})`} strokeWidth="4.2" strokeLinecap="round" />
            <text
              x="98"
              y="76"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="Georgia, Cambria, Times New Roman, serif"
              fontSize="42"
              fontWeight="700"
              fontStyle="italic"
              letterSpacing="0.5"
            >
              Disney
            </text>
            <text
              x="184"
              y="74"
              textAnchor="middle"
              fill="#46EEFF"
              fontFamily="Segoe UI Variable Display, sans-serif"
              fontSize="44"
              fontWeight="700"
            >
              +
            </text>
          </svg>
        </div>
      );

    case 'crave':
      return (
        <div className="art-brand art-crave">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`crv-${uid}`} x1="0" y1="0" x2="1" y2="1">
                <stop offset="0%" stopColor="#6CE0FF" />
                <stop offset="55%" stopColor="#01A8ED" />
                <stop offset="100%" stopColor="#FFFFFF" />
              </linearGradient>
            </defs>
            <text
              x="120"
              y="59"
              textAnchor="middle"
              fill={`url(#crv-${uid})`}
              fontFamily="SF Pro Display, Segoe UI Variable Display, Segoe UI, sans-serif"
              fontSize="48"
              fontWeight="800"
              letterSpacing="2.8"
            >
              CRAVE
            </text>
            <rect x="62" y="69" width="116" height="3.8" rx="2" fill="#01A8ED" opacity="0.9" />
          </svg>
        </div>
      );

    case 'primevideo':
      return (
        <div className="art-brand art-prime">
          <svg viewBox="0 0 240 96" className="art-svg" aria-hidden="true">
            <text
              x="120"
              y="48"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="36"
              fontWeight="700"
              letterSpacing="-0.5"
            >
              prime video
            </text>
            <path d="M 64 62 Q 120 84 176 62" fill="none" stroke="#00A8E1" strokeWidth="5.2" strokeLinecap="round" />
            <path d="M 168 58 L 178 62 L 171 71" fill="none" stroke="#00A8E1" strokeWidth="4.2" strokeLinecap="round" strokeLinejoin="round" />
          </svg>
        </div>
      );

    case 'youtube':
      return (
        <div className="art-brand art-youtube">
          <svg viewBox="0 0 240 96" className="art-svg" aria-hidden="true">
            <rect x="24" y="24" width="66" height="46" rx="13" fill="#FF0033" />
            <polygon points="50,36 70,47 50,58" fill="#FFFFFF" />
            <text
              x="102"
              y="58"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="31"
              fontWeight="700"
              letterSpacing="-0.8"
            >
              YouTube
            </text>
            {youtubeTvMode && !compact && (
              <g>
                <rect x="190" y="14" width="34" height="18" rx="5" fill="#FF0033" />
                <text x="207" y="27" textAnchor="middle" fill="#FFFFFF" fontSize="11" fontWeight="800" fontFamily="Segoe UI, sans-serif">
                  TV
                </text>
              </g>
            )}
          </svg>
        </div>
      );

    case 'max':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <text
              x="110"
              y="62"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="58"
              fontWeight="800"
              letterSpacing="-1.5"
            >
              max
            </text>
            <rect x="64" y="70" width="92" height="3" rx="1.5" fill="rgba(255,255,255,0.45)" />
          </svg>
        </div>
      );

    case 'paramountplus':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 98" className="art-svg" aria-hidden="true">
            <path d="M 74 40 A 46 34 0 0 1 166 40" fill="none" stroke="#93C5FD" strokeWidth="2.5" strokeDasharray="3 8" strokeLinecap="round" />
            <polygon points="120,22 144,50 96,50" fill="rgba(255,255,255,0.22)" stroke="#FFFFFF" strokeWidth="2" />
            <text
              x="120"
              y="81"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="Georgia, serif"
              fontSize="26"
              fontWeight="700"
              fontStyle="italic"
            >
              Paramount+
            </text>
          </svg>
        </div>
      );

    case 'crunchyroll':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 264 90" className="art-svg" aria-hidden="true">
            <circle cx="36" cy="45" r="18" fill="#FF5E00" />
            <circle cx="41" cy="45" r="11" fill="#18191E" />
            <circle cx="38" cy="41" r="4" fill="#FF5E00" />
            <text
              x="64"
              y="55"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="28"
              fontWeight="700"
              letterSpacing="-0.5"
            >
              Crunchyroll
            </text>
          </svg>
        </div>
      );

    case 'plex':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <text
              x="92"
              y="60"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="48"
              fontWeight="800"
              letterSpacing="-1.5"
            >
              plex
            </text>
            <polygon points="146,28 168,45 146,62 156,45" fill="#E5A00D" />
          </svg>
        </div>
      );

    case 'spotify':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <circle cx="48" cy="45" r="20" fill="#1ED760" />
            <path d="M 38 40 Q 48 36 59 41" fill="none" stroke="#0B0D0E" strokeWidth="3" strokeLinecap="round" />
            <path d="M 40 46 Q 48 43 57 47" fill="none" stroke="#0B0D0E" strokeWidth="2.6" strokeLinecap="round" />
            <path d="M 42 52 Q 48 50 55 53" fill="none" stroke="#0B0D0E" strokeWidth="2.2" strokeLinecap="round" />
            <text
              x="80"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="35"
              fontWeight="700"
              letterSpacing="-0.8"
            >
              Spotify
            </text>
          </svg>
        </div>
      );

    case 'twitch':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <rect x="30" y="25" width="34" height="34" rx="6" fill="#9146FF" />
            <rect x="42" y="34" width="4" height="12" rx="1.5" fill="#FFFFFF" />
            <rect x="52" y="34" width="4" height="12" rx="1.5" fill="#FFFFFF" />
            <text
              x="76"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="38"
              fontWeight="800"
              letterSpacing="-1"
            >
              twitch
            </text>
          </svg>
        </div>
      );

    case 'cbcgem':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <polygon points="48,24 64,45 48,66 32,45" fill="#EC1B2D" />
            <polygon points="48,32 56,45 48,58 40,45" fill="#FF6B77" opacity="0.65" />
            <text
              x="76"
              y="55"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="32"
              fontWeight="800"
              letterSpacing="-0.5"
            >
              CBC Gem
            </text>
          </svg>
        </div>
      );

    case 'sportsnet':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 292 90" className="art-svg" aria-hidden="true">
            <rect x="16" y="24" width="52" height="40" rx="9" fill="#C8102E" />
            <text x="42" y="53" textAnchor="middle" fill="#FFFFFF" fontSize="25" fontWeight="900" fontFamily="Segoe UI, sans-serif">
              SN
            </text>
            <text
              x="80"
              y="54"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="24"
              fontWeight="800"
              letterSpacing="0.4"
            >
              SPORTSNET+
            </text>
          </svg>
        </div>
      );

    case 'tsn':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <text
              x="110"
              y="62"
              textAnchor="middle"
              fill="#EF3E33"
              fontFamily="Segoe UI Variable Display, Impact, sans-serif"
              fontSize="54"
              fontWeight="900"
              fontStyle="italic"
              letterSpacing="2"
            >
              TSN
            </text>
            <rect x="52" y="68" width="116" height="4" rx="2" fill="#FFFFFF" opacity="0.85" />
          </svg>
        </div>
      );

    case 'tubi':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <text
              x="110"
              y="62"
              textAnchor="middle"
              fill="#FFFF13"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="56"
              fontWeight="900"
              letterSpacing="-1.5"
            >
              tubi
            </text>
          </svg>
        </div>
      );

    case 'plutotv':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <text
              x="100"
              y="58"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="42"
              fontWeight="800"
              letterSpacing="-1"
            >
              pluto
            </text>
            <rect x="160" y="29" width="44" height="32" rx="8" fill="#FFF200" />
            <text x="182" y="52" textAnchor="middle" fill="#121212" fontSize="22" fontWeight="900" fontFamily="Segoe UI, sans-serif">
              tv
            </text>
          </svg>
        </div>
      );

    case 'stacktv':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 250 90" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`stk-${uid}`} x1="0" y1="0" x2="1" y2="1">
                <stop offset="0%" stopColor="#FF5BA3" />
                <stop offset="100%" stopColor="#A855F7" />
              </linearGradient>
            </defs>
            <rect x="16" y="25" width="32" height="9" rx="4.5" fill={`url(#stk-${uid})`} />
            <rect x="20" y="39" width="32" height="9" rx="4.5" fill="#FFFFFF" opacity="0.95" />
            <rect x="16" y="53" width="32" height="9" rx="4.5" fill="#38BDF8" />
            <text
              x="62"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="35"
              fontWeight="900"
              letterSpacing="1"
            >
              STACK
              <tspan fill="#FF5BA3" fontWeight="800">TV</tspan>
            </text>
          </svg>
        </div>
      );

    case 'citytvplus':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 246 90" className="art-svg" aria-hidden="true">
            <text
              x="104"
              y="58"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="43"
              fontWeight="800"
              letterSpacing="-1.2"
            >
              Citytv
            </text>
            <text
              x="184"
              y="56"
              textAnchor="middle"
              fill="#00B4F0"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="46"
              fontWeight="800"
            >
              +
            </text>
            <rect x="46" y="67" width="142" height="3.5" rx="1.8" fill="#00B4F0" opacity="0.9" />
          </svg>
        </div>
      );

    case 'toutv':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 254 90" className="art-svg" aria-hidden="true">
            <rect x="20" y="29" width="44" height="32" rx="8" fill="#FF4B2B" />
            <text x="42" y="51" textAnchor="middle" fill="#FFFFFF" fontSize="19" fontWeight="900" fontFamily="Segoe UI, sans-serif">
              ICI
            </text>
            <text
              x="76"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="36"
              fontWeight="800"
              letterSpacing="0.6"
            >
              TOU.TV
            </text>
          </svg>
        </div>
      );

    case 'dazn':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <rect x="52" y="18" width="116" height="54" rx="10" fill="none" stroke="#F8F81B" strokeWidth="4" />
            <text
              x="110"
              y="56"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="34"
              fontWeight="900"
              letterSpacing="3"
            >
              DAZN
            </text>
          </svg>
        </div>
      );

    case 'fubo':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <text
              x="110"
              y="60"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="52"
              fontWeight="900"
              letterSpacing="-1.5"
            >
              fubo
            </text>
            <rect x="64" y="68" width="92" height="4.5" rx="2.2" fill="#FF5B22" />
          </svg>
        </div>
      );

    case 'f1tv':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <text
              x="80"
              y="60"
              textAnchor="middle"
              fill="#E10600"
              fontFamily="Segoe UI Variable Display, Impact, sans-serif"
              fontSize="52"
              fontWeight="900"
              fontStyle="italic"
              letterSpacing="-1"
            >
              F1
            </text>
            <rect x="122" y="25" width="58" height="38" rx="9" fill="#FFFFFF" />
            <text x="151" y="53" textAnchor="middle" fill="#121218" fontSize="27" fontWeight="900" fontFamily="Segoe UI, sans-serif">
              TV
            </text>
          </svg>
        </div>
      );

    case 'nba':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 250 90" className="art-svg" aria-hidden="true">
            <rect x="38" y="22" width="44" height="46" rx="10" fill="#1D428A" />
            <rect x="60" y="22" width="22" height="46" rx="6" fill="#C8102E" />
            <circle cx="60" cy="45" r="9" fill="#FFFFFF" opacity="0.92" />
            <text
              x="96"
              y="52"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="36"
              fontWeight="900"
              letterSpacing="1"
            >
              NBA
            </text>
            <text
              x="98"
              y="68"
              fill="#93C5FD"
              fontFamily="Segoe UI, sans-serif"
              fontSize="12"
              fontWeight="800"
              letterSpacing="2.2"
            >
              LEAGUE PASS
            </text>
          </svg>
        </div>
      );

    case 'mlb':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <rect x="28" y="25" width="58" height="38" rx="9" fill="#041E42" stroke="#FFFFFF" strokeWidth="2.4" />
            <rect x="57" y="27" width="27" height="34" rx="6" fill="#BF0D3E" />
            <circle cx="57" cy="44" r="6" fill="#FFFFFF" />
            <text
              x="100"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="34"
              fontWeight="900"
              letterSpacing="0.6"
            >
              MLB.TV
            </text>
          </svg>
        </div>
      );

    case 'discoveryplus':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 264 90" className="art-svg" aria-hidden="true">
            <circle cx="38" cy="45" r="16" fill="#2175D9" />
            <circle cx="42" cy="42" r="9" fill="#38BDF8" opacity="0.7" />
            <text
              x="64"
              y="55"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="31"
              fontWeight="700"
              letterSpacing="-0.5"
            >
              discovery
              <tspan fill="#38BDF8" fontSize="36" fontWeight="800">+</tspan>
            </text>
          </svg>
        </div>
      );

    case 'amcplus':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <rect x="38" y="21" width="114" height="48" rx="9" fill="#00E5A0" />
            <text
              x="95"
              y="56"
              textAnchor="middle"
              fill="#071316"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="38"
              fontWeight="900"
              letterSpacing="1"
            >
              amc
            </text>
            <text
              x="176"
              y="59"
              textAnchor="middle"
              fill="#00E5A0"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="48"
              fontWeight="800"
            >
              +
            </text>
          </svg>
        </div>
      );

    case 'britbox':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 246 90" className="art-svg" aria-hidden="true">
            <text
              x="123"
              y="58"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="42"
              fontWeight="800"
              letterSpacing="-1"
            >
              Brit
              <tspan fill="#00C2D1">Box</tspan>
            </text>
            <rect x="64" y="67" width="118" height="3.5" rx="1.8" fill="#00C2D1" opacity="0.85" />
          </svg>
        </div>
      );

    case 'hayu':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 220 90" className="art-svg" aria-hidden="true">
            <defs>
              <linearGradient id={`hyu-${uid}`} x1="0" y1="0" x2="1" y2="1">
                <stop offset="0%" stopColor="#FF7AE5" />
                <stop offset="100%" stopColor="#FF2FB9" />
              </linearGradient>
            </defs>
            <text
              x="110"
              y="62"
              textAnchor="middle"
              fill={`url(#hyu-${uid})`}
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="54"
              fontWeight="800"
              letterSpacing="-1.5"
            >
              hayu
            </text>
          </svg>
        </div>
      );

    case 'shudder':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 250 90" className="art-svg" aria-hidden="true">
            <text
              x="125"
              y="58"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="Impact, Haettenschweiler, Segoe UI Variable Display, sans-serif"
              fontSize="42"
              fontWeight="900"
              letterSpacing="4"
            >
              SHUDDER
            </text>
            <rect x="44" y="66" width="162" height="3.5" rx="1.8" fill="#E11D48" />
          </svg>
        </div>
      );

    case 'mubi':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <circle cx="36" cy="36" r="5" fill="#FFFFFF" />
            <circle cx="50" cy="36" r="5" fill="#FFFFFF" />
            <circle cx="36" cy="52" r="5" fill="#FFFFFF" />
            <circle cx="50" cy="52" r="5" fill="#3B82F6" />
            <text
              x="72"
              y="58"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="42"
              fontWeight="800"
              letterSpacing="3"
            >
              MUBI
            </text>
          </svg>
        </div>
      );

    case 'criterion':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 254 90" className="art-svg" aria-hidden="true">
            <path d="M 52 27 A 18 18 0 1 0 52 63" fill="none" stroke="#FFFFFF" strokeWidth="4.5" strokeLinecap="round" />
            <text
              x="72"
              y="46"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="24"
              fontWeight="800"
              letterSpacing="2.4"
            >
              CRITERION
            </text>
            <text
              x="73"
              y="64"
              fill="rgba(255,255,255,0.68)"
              fontFamily="Segoe UI, sans-serif"
              fontSize="13"
              fontWeight="700"
              letterSpacing="3.4"
            >
              CHANNEL
            </text>
          </svg>
        </div>
      );

    case 'acorntv':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <circle cx="44" cy="45" r="16" fill="#84CC16" />
            <path d="M 32 40 Q 44 26 56 40 Z" fill="#172710" />
            <text
              x="70"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="35"
              fontWeight="800"
              letterSpacing="-0.5"
            >
              Acorn
              <tspan fill="#84CC16" fontSize="24" fontWeight="900"> TV</tspan>
            </text>
          </svg>
        </div>
      );

    case 'dropout':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 240 90" className="art-svg" aria-hidden="true">
            <rect x="26" y="22" width="188" height="46" rx="11" fill="#FACC15" />
            <text
              x="120"
              y="55"
              textAnchor="middle"
              fill="#14110A"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="31"
              fontWeight="900"
              letterSpacing="2.2"
            >
              DROPOUT
            </text>
          </svg>
        </div>
      );

    case 'nebula':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 236 90" className="art-svg" aria-hidden="true">
            <polygon points="46,24 52,39 67,45 52,51 46,66 40,51 25,45 40,39" fill="#38BDF8" />
            <text
              x="78"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="38"
              fontWeight="800"
              letterSpacing="-0.6"
            >
              Nebula
            </text>
          </svg>
        </div>
      );

    case 'applemusic':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 250 90" className="art-svg" aria-hidden="true">
            <rect x="44" y="22" width="46" height="46" rx="13" fill="#FA243C" />
            <path d="M 62 54 V 35 L 78 31 V 50" fill="none" stroke="#FFFFFF" strokeWidth="3.2" strokeLinecap="round" strokeLinejoin="round" />
            <circle cx="58" cy="54" r="4.5" fill="#FFFFFF" />
            <circle cx="74" cy="50" r="4.5" fill="#FFFFFF" />
            <text
              x="104"
              y="56"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="36"
              fontWeight="700"
              letterSpacing="-0.8"
            >
              Music
            </text>
          </svg>
        </div>
      );

    case 'kanopy':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <text
              x="115"
              y="59"
              textAnchor="middle"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="44"
              fontWeight="800"
              letterSpacing="-1"
            >
              <tspan fill="#F59E0B">k</tspan>anopy
            </text>
          </svg>
        </div>
      );

    case 'nfb':
      return (
        <div className="art-brand">
          <svg viewBox="0 0 230 90" className="art-svg" aria-hidden="true">
            <circle cx="54" cy="45" r="19" fill="none" stroke="#22C55E" strokeWidth="4" />
            <circle cx="54" cy="45" r="6" fill="#22C55E" />
            <text
              x="86"
              y="58"
              fill="#FFFFFF"
              fontFamily="SF Pro Display, Segoe UI Variable Display, sans-serif"
              fontSize="42"
              fontWeight="900"
              letterSpacing="2"
            >
              NFB
            </text>
          </svg>
        </div>
      );

    default:
      return (
        <div className="art-brand art-custom">
          <div className="art-custom-badge" style={{ borderColor: service.primaryColor }}>
            <span>{service.monogram || service.name.slice(0, 2).toUpperCase()}</span>
          </div>
          {!compact && <div className="art-custom-name">{service.name}</div>}
        </div>
      );
  }
};

export const ServiceArtwork = React.memo(ServiceArtworkInner);
