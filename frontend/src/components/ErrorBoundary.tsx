import React from 'react';
import { AlertTriangle, Home, Power, RotateCcw } from 'lucide-react';
import { postToHost, subscribeHostEvents } from '../bridge/nativeBridge';
import { moveSpatialFocus, SpatialDirection } from '../utils/spatialNav';

interface Props {
  children: React.ReactNode;
  resetKey?: string | number;
  label?: string;
  standalone?: boolean;
  overlay?: boolean;
  onResetHome?: () => void;
}

interface State {
  hasError: boolean;
  message: string;
  isChunkError: boolean;
}

function isDynamicImportError(error: Error | null | undefined): boolean {
  const msg = `${error?.name || ''} ${error?.message || ''}`.toLowerCase();
  return (
    msg.includes('chunkloaderror') ||
    msg.includes('dynamically imported module') ||
    msg.includes('importing a module script failed') ||
    msg.includes('loading chunk')
  );
}

export class ErrorBoundary extends React.Component<Props, State> {
  private unsubHost: (() => void) | null = null;
  private keyListenerAttached = false;

  state: State = {
    hasError: false,
    message: '',
    isChunkError: false,
  };

  static getDerivedStateFromError(error: Error): State {
    return {
      hasError: true,
      message: error?.message || 'An unexpected interface error occurred.',
      isChunkError: isDynamicImportError(error),
    };
  }

  componentDidCatch(error: Error, info: React.ErrorInfo): void {
    console.error('[Aura TV ErrorBoundary]', error, info.componentStack);
  }

  componentDidMount(): void {
    if (this.state.hasError) this.attachRecoveryNavigation();
  }

  componentDidUpdate(prevProps: Props, prevState: State): void {
    if (this.state.hasError && prevProps.resetKey !== this.props.resetKey) {
      this.setState({ hasError: false, message: '', isChunkError: false });
      return;
    }
    if (!prevState.hasError && this.state.hasError) {
      this.attachRecoveryNavigation();
    } else if (prevState.hasError && !this.state.hasError) {
      this.detachRecoveryNavigation();
    }
  }

  componentWillUnmount(): void {
    this.detachRecoveryNavigation();
  }

  private onKeyDown = (e: KeyboardEvent) => {
    if (e.key === 'ArrowLeft' || e.key === 'ArrowRight' || e.key === 'ArrowUp' || e.key === 'ArrowDown') {
      e.preventDefault();
      e.stopImmediatePropagation();
      moveSpatialFocus(e.key.replace('Arrow', '') as SpatialDirection);
    } else if (e.key === 'Escape') {
      e.preventDefault();
      e.stopImmediatePropagation();
      this.handleReturnHome();
    }
  };

  private attachRecoveryNavigation(): void {
    // Capture-phase Arrow/Escape handling (with stopImmediatePropagation) safely covers standalone & overlay boundaries
    // without double-firing alongside <App />'s bubble-phase keydown listener.
    if ((this.props.standalone || this.props.overlay) && !this.keyListenerAttached) {
      window.addEventListener('keydown', this.onKeyDown, true);
      this.keyListenerAttached = true;
    }
    // Only subscribe to host gamepad IPC when <App /> itself is unmounted (standalone root boundary).
    if (this.props.standalone && !this.unsubHost) {
      this.unsubHost = subscribeHostEvents((msg) => {
        if (msg.type !== 'gamepad') return;
        const action = msg.payload.action;
        if (action === 'Up' || action === 'Down' || action === 'Left' || action === 'Right') {
          moveSpatialFocus(action as SpatialDirection);
        } else if (action === 'Select') {
          const el = document.activeElement as HTMLElement | null;
          if (el && el.classList.contains('focusable')) el.click();
        } else if (action === 'Back') {
          this.handleReturnHome();
        }
      });
    }
  }

  private detachRecoveryNavigation(): void {
    if (this.keyListenerAttached) {
      window.removeEventListener('keydown', this.onKeyDown, true);
      this.keyListenerAttached = false;
    }
    if (this.unsubHost) {
      this.unsubHost();
      this.unsubHost = null;
    }
  }

  private handleRetry = () => {
    // React.lazy caches rejected dynamic import promises permanently — reload cleanly to recover!
    if (this.state.isChunkError) {
      window.location.reload();
      return;
    }
    this.setState({ hasError: false, message: '', isChunkError: false });
  };

  private handleReturnHome = () => {
    this.setState({ hasError: false, message: '', isChunkError: false });
    if (this.props.onResetHome) {
      this.props.onResetHome();
    } else {
      window.location.reload();
    }
  };

  private handleExit = () => {
    postToHost('exitApp');
  };

  render(): React.ReactNode {
    if (!this.state.hasError) {
      return this.props.children;
    }

    return (
      <div
        className={`error-boundary-shell ${this.props.overlay ? 'is-overlay' : ''}`}
        role="alertdialog"
        aria-label="Aura TV Recovery"
      >
        <div className="error-boundary-card liquid-glass-dark" data-focus-scope="active">
          <div className="error-boundary-icon">
            <AlertTriangle size={30} />
          </div>
          <h2>{this.props.label ? `${this.props.label} paused to recover` : 'Aura TV paused to recover'}</h2>
          <p>
            Something went wrong while rendering this screen. Your streaming sessions and sign-in
            cookies remain intact.
          </p>
          {this.state.message && (
            <div className="error-boundary-detail">{this.state.message}</div>
          )}
          <div className="error-boundary-actions">
            <button
              type="button"
              className="hero-btn-primary focusable"
              autoFocus
              onClick={this.handleRetry}
            >
              <RotateCcw size={18} />
              <span>{this.state.isChunkError ? 'Reload UI' : 'Retry'}</span>
            </button>
            <button
              type="button"
              className="glass-pill-btn focusable"
              onClick={this.handleReturnHome}
            >
              <Home size={18} />
              <span>{this.props.onResetHome ? 'Back to Home' : 'Reload Home'}</span>
            </button>
            <button
              type="button"
              className="store-btn-danger focusable"
              onClick={this.handleExit}
            >
              <Power size={18} />
              <span>Exit Aura TV</span>
            </button>
          </div>
        </div>
      </div>
    );
  }
}
