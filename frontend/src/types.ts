export interface MonitorDescriptor {
  id: string;
  deviceName: string;
  friendlyName: string;
  monitorDevicePath?: string;
  isHdmi?: boolean;
  x: number;
  y: number;
  width: number;
  height: number;
  workX: number;
  workY: number;
  workWidth: number;
  workHeight: number;
  refreshRateHz: number;
  isPrimary: boolean;
  dpiScale: number;
  index: number;
}

export interface NetworkStatus {
  isOnline: boolean;
  type: 'ethernet' | 'wifi' | 'offline';
  adapterName: string;
}

export interface AudioDeviceEntry {
  id: string;
  name: string;
  isDefault?: boolean;
}

export interface AudioState {
  defaultDeviceId?: string;
  deviceName: string;
  globalDefaultDeviceId?: string;
  globalDefaultDeviceName?: string;
  isAppRouted?: boolean;
  volumePercent: number;
  muted: boolean;
  devices: AudioDeviceEntry[];
}

export interface CustomAppEntry {
  id: string;
  name: string;
  url: string;
  searchUrl?: string;
  primaryColor: string;
  secondaryColor: string;
  category: string;
  monogram: string;
}

export interface UpNextEntry {
  id: string;
  title: string;
  subtitle: string;
  serviceId: string;
  url: string;
  artKey: string;
  addedAt: string;
}

export interface ProfileEntry {
  id: string;
  name: string;
  initials: string;
  accent: string;
  pinnedAppIds?: string[];
  upNext?: UpNextEntry[];
  recentAppIds?: string[];
}

export interface AppSettings {
  targetDisplayDeviceName?: string | null;
  targetDisplayDevicePath?: string | null;
  targetDisplayFriendlyName?: string | null;
  preferredAudioDeviceId?: string | null;
  autoSwitchAudioToTv: boolean;
  hasCompletedSetup: boolean;
  hasSeenStreamTip: boolean;
  catalogVersion?: number;
  launchFullscreen: boolean;
  launchAtStartup: boolean;
  startInTray: boolean;
  keepAwake: boolean;
  uiScale: number;
  defaultStreamZoom: number;
  preferHighestQuality?: boolean;
  autoNativeVideoZoom?: boolean;
  serviceZoomLevels: Record<string, number>;
  connectedAccountsUtc?: Record<string, string>;
  screensaverTimeoutMinutes: number;
  screensaverCategory: string;
  soundEffectsEnabled: boolean;
  youtubeTvMode: boolean;
  pauseBackgroundStreams: boolean;
  activeProfileId: string;
  pinnedAppIds: string[];
  enabledAppIds: string[];
  customApps: CustomAppEntry[];
  upNext: UpNextEntry[];
  recentAppIds: string[];
  profiles: ProfileEntry[];
}

export interface ActiveSessionSummary {
  appId: string;
  name: string;
  pageTitle: string;
  url: string;
  accentColor: string;
  isCurrent: boolean;
}

export interface RuntimeInfo {
  appVersion: string;
  webView2Version: string;
  profilePath: string;
  drmEngine: string;
}

export interface MemorySnapshot {
  hostWorkingSetMb: number;
  webViewTotalMb: number;
  totalMb: number;
  webViewProcessCount: number;
  systemMemoryLoadPercent: number;
  warmSessionCount: number;
  suspendedSessionCount: number;
}

export interface SystemState {
  monitors: MonitorDescriptor[];
  currentMonitor: MonitorDescriptor | null;
  isFullscreen: boolean;
  audio: AudioState;
  network?: NetworkStatus;
  sleepTimerEndsAtUtc?: string | null;
  settings: AppSettings;
  activeSessions: ActiveSessionSummary[];
  gamepadConnected: boolean;
  runtime: RuntimeInfo;
}

export type ServiceCategory = 'essentials' | 'canadian' | 'sports' | 'entertainment' | 'free' | 'custom';

export interface StreamingService {
  id: string;
  name: string;
  url: string;
  searchUrl?: string;
  searchMode: 'direct' | 'spa';
  primaryColor: string;
  secondaryColor: string;
  tileBg: string;
  glowColor: string;
  category: ServiceCategory;
  tagline: string;
  heroArt: string;
  heroTitle: string;
  heroMeta: string;
  heroBadges: string[];
  heroSynopsis: string;
  requiresSignIn?: boolean;
  isCustom?: boolean;
  monogram?: string;
}

export interface AerialScene {
  id: string;
  title: string;
  region: string;
  category: 'space' | 'coast' | 'mountains' | 'city';
  image: string;
}

export type NavTab = 'home' | 'upnext' | 'search' | 'services' | 'settings';
