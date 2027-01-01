import { ActiveSessionSummary, AppSettings, AudioState, MemorySnapshot, NetworkStatus, SystemState } from '../types';
import { DEFAULT_SETTINGS } from '../data/catalog';

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (message: unknown) => void;
        addEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void;
        removeEventListener: (type: 'message', listener: (event: { data: unknown }) => void) => void;
      };
    };
  }
}

export type HostEventMessage =
  | { type: 'systemState'; payload: SystemState }
  | { type: 'audioState'; payload: AudioState }
  | { type: 'networkState'; payload: NetworkStatus }
  | { type: 'memoryState'; payload: MemorySnapshot }
  | { type: 'streamMode'; payload: { active: boolean } }
  | { type: 'activeSessions'; payload: ActiveSessionSummary[] }
  | { type: 'cookieStatuses'; payload: Record<string, boolean> }
  | { type: 'serviceSignedOut'; payload: { appId: string } }
  | { type: 'gamepad'; payload: { action: string } }
  | { type: 'toggleControlCenter'; payload: Record<string, never> }
  | { type: 'openAppSwitcher'; payload: Record<string, never> }
  | { type: 'goHome'; payload: Record<string, never> };

export function isNativeHost(): boolean {
  return Boolean(window.chrome?.webview?.postMessage);
}

export function postToHost(type: string, payload: Record<string, unknown> = {}): void {
  if (window.chrome?.webview?.postMessage) {
    window.chrome.webview.postMessage({ type, payload });
  }
}

export function subscribeHostEvents(handler: (msg: HostEventMessage) => void): () => void {
  if (!window.chrome?.webview?.addEventListener) {
    return () => {};
  }
  const listener = (event: { data: unknown }) => {
    try {
      const data = typeof event.data === 'string' ? JSON.parse(event.data) : event.data;
      if (data && typeof data === 'object' && 'type' in data) {
        handler(data as HostEventMessage);
      }
    } catch {
      // Ignore malformed host message
    }
  };
  window.chrome.webview.addEventListener('message', listener);
  return () => window.chrome?.webview?.removeEventListener('message', listener);
}

export function createInitialState(): SystemState {
  // When running inside native WebView2 host, keep display/audio blank until first systemState IPC arrives (no fake flash!)
  if (isNativeHost()) {
    return {
      monitors: [],
      currentMonitor: null,
      isFullscreen: true,
      audio: {
        defaultDeviceId: '',
        deviceName: '',
        globalDefaultDeviceId: '',
        globalDefaultDeviceName: '',
        isAppRouted: false,
        volumePercent: 50,
        muted: false,
        devices: [],
      },
      network: {
        isOnline: true,
        type: 'ethernet',
        adapterName: '',
      },
      sleepTimerEndsAtUtc: null,
      settings: { ...DEFAULT_SETTINGS, hasCompletedSetup: true },
      activeSessions: [],
      gamepadConnected: false,
      runtime: {
        appVersion: '1.6.0',
        webView2Version: '',
        profilePath: '',
        drmEngine: 'Microsoft Edge WebView2 (PlayReady + Widevine)',
      },
    };
  }

  return {
    monitors: [
      {
        id: '\\\\.\\DISPLAY1',
        deviceName: '\\\\.\\DISPLAY1',
        friendlyName: 'PC Monitor (Primary)',
        isHdmi: false,
        x: 0,
        y: 0,
        width: 2560,
        height: 1440,
        workX: 0,
        workY: 0,
        workWidth: 2560,
        workHeight: 1400,
        refreshRateHz: 144,
        isPrimary: true,
        dpiScale: 1.0,
        index: 1,
      },
      {
        id: '\\\\.\\DISPLAY2',
        deviceName: '\\\\.\\DISPLAY2',
        friendlyName: 'Living Room HDMI TV',
        isHdmi: true,
        x: 2560,
        y: 0,
        width: 3840,
        height: 2160,
        workX: 2560,
        workY: 0,
        workWidth: 3840,
        workHeight: 2160,
        refreshRateHz: 60,
        isPrimary: false,
        dpiScale: 1.5,
        index: 2,
      },
    ],
    currentMonitor: {
      id: '\\\\.\\DISPLAY1',
      deviceName: '\\\\.\\DISPLAY1',
      friendlyName: 'PC Monitor (Primary)',
      isHdmi: false,
      x: 0,
      y: 0,
      width: 2560,
      height: 1440,
      workX: 0,
      workY: 0,
      workWidth: 2560,
      workHeight: 1400,
      refreshRateHz: 144,
      isPrimary: true,
      dpiScale: 1.0,
      index: 1,
    },
    isFullscreen: false,
      audio: {
        defaultDeviceId: '',
        deviceName: 'Windows Default (Desk Audio Interface)',
        globalDefaultDeviceId: 'desk',
        globalDefaultDeviceName: 'Desk Audio Interface',
        isAppRouted: false,
        volumePercent: 65,
        muted: false,
        devices: [
          { id: '', name: 'Windows Default (Desk Audio Interface)', isDefault: true },
          { id: 'hdmi', name: 'Living Room HDMI TV Audio', isDefault: false },
          { id: 'desk', name: 'Desk Audio Interface', isDefault: false },
        ],
      },
      network: {
        isOnline: typeof navigator !== 'undefined' ? navigator.onLine : true,
        type: typeof navigator !== 'undefined' && !navigator.onLine ? 'offline' : 'ethernet',
        adapterName: 'Ethernet',
      },
      sleepTimerEndsAtUtc: null,
      settings: { ...DEFAULT_SETTINGS, hasCompletedSetup: true },
      activeSessions: [],
      gamepadConnected: false,
      runtime: {
        appVersion: '1.6.0',
        webView2Version: 'Browser Preview',
        profilePath: '%LOCALAPPDATA%\\AuraTV\\WebView2Profile',
        drmEngine: 'Microsoft Edge WebView2 (PlayReady + Widevine)',
      },
  };
}

export function saveSettingsToHost(settings: AppSettings): void {
  postToHost('saveSettings', settings as unknown as Record<string, unknown>);
}
