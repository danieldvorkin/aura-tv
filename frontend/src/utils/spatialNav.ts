import { playFocusTick } from './sounds';

export type SpatialDirection = 'Up' | 'Down' | 'Left' | 'Right';

interface FocusCandidate {
  el: HTMLElement;
  rect: DOMRect;
}

/**
 * Toggles .nav-spatial on <html> so Xbox/XInput gamepad & keyboard focus rings are ALWAYS visible
 * (even when Chromium suppresses :focus-visible on programmatic el.focus() from postMessage).
 */
export function setSpatialMode(active: boolean): void {
  document.documentElement.classList.toggle('nav-spatial', active);
}

function getActiveScopeRoot(): ParentNode {
  const scopes = document.querySelectorAll<HTMLElement>('[data-focus-scope="active"]');
  if (scopes.length > 0) {
    return scopes[scopes.length - 1];
  }
  return document;
}

function measureVisibleRect(el: HTMLElement): DOMRect | null {
  if (el.offsetParent === null && getComputedStyle(el).position !== 'fixed') return null;
  const rect = el.getBoundingClientRect();
  return rect.width > 4 && rect.height > 4 ? rect : null;
}

function getFocusableCandidates(scopeRoot: ParentNode): FocusCandidate[] {
  const nodes = scopeRoot.querySelectorAll<HTMLElement>('.focusable');
  const results: FocusCandidate[] = [];
  for (let i = 0; i < nodes.length; i++) {
    const el = nodes[i];
    if (el.hasAttribute('disabled')) continue;
    const rect = measureVisibleRect(el);
    if (rect) results.push({ el, rect });
  }
  return results;
}

export function focusFirstInScope(preferredSelector?: string): boolean {
  const scope = getActiveScopeRoot();
  if (preferredSelector) {
    const preferred = scope.querySelector<HTMLElement>(preferredSelector);
    if (preferred && !preferred.hasAttribute('disabled') && measureVisibleRect(preferred)) {
      preferred.focus({ preventScroll: true });
      preferred.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
      return true;
    }
  }
  const candidates = getFocusableCandidates(scope);
  if (candidates.length === 0) return false;
  const first = (candidates.find((c) => c.el.dataset.nav === 'tile') || candidates[0]).el;
  first.focus({ preventScroll: true });
  first.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  return true;
}

export function moveSpatialFocus(dir: SpatialDirection): boolean {
  setSpatialMode(true);

  const scope = getActiveScopeRoot();
  const candidates = getFocusableCandidates(scope);
  if (candidates.length === 0) return false;

  const active = document.activeElement as HTMLElement | null;
  const activeCand = active ? candidates.find((c) => c.el === active) : undefined;

  if (!active || !activeCand) {
    // If activeElement is inside the scope (e.g. a text input), still navigate directionally from its rect
    const anchorRect =
      active && (scope === document || (scope as HTMLElement).contains(active))
        ? measureVisibleRect(active)
        : null;

    if (!anchorRect) {
      const first = (candidates.find((c) => c.el.dataset.nav === 'tile') || candidates[0]).el;
      first.focus({ preventScroll: true });
      first.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
      playFocusTick();
      return true;
    }

    const picked = pickWithRegionPriority(scope, anchorRect, candidates, active, dir);
    if (picked) {
      picked.focus({ preventScroll: true });
      picked.scrollIntoView({ behavior: 'smooth', block: 'nearest', inline: 'nearest' });
      playFocusTick();
      return true;
    }
    return false;
  }

  const best = pickWithRegionPriority(scope, activeCand.rect, candidates, active, dir);

  if (best) {
    best.focus({ preventScroll: true });
    best.scrollIntoView({ behavior: 'smooth', block: 'nearest', inline: 'nearest' });
    playFocusTick();
    return true;
  }
  return false;
}

/**
 * Prevents the fixed .top-nav-shell from hijacking ArrowUp when scrolling down inside .aura-main:
 * while navigating Up inside .aura-main, prefer candidates still inside .aura-main first and only
 * escape to .top-nav-shell when no candidate exists above the current element inside .aura-main.
 */
function pickWithRegionPriority(
  scope: ParentNode,
  cur: DOMRect,
  candidates: FocusCandidate[],
  active: HTMLElement | null,
  dir: SpatialDirection
): HTMLElement | null {
  if (scope === document && dir === 'Up' && active?.closest('.aura-main')) {
    const mainCandidates = candidates.filter((c) => Boolean(c.el.closest('.aura-main')));
    const inMainBest = pickNearest(cur, mainCandidates, active, dir);
    if (inMainBest) return inMainBest;
  }
  return pickNearest(cur, candidates, active, dir);
}

function pickNearest(
  cur: DOMRect,
  candidates: FocusCandidate[],
  active: HTMLElement | null,
  dir: SpatialDirection
): HTMLElement | null {
  const cx = cur.left + cur.width / 2;
  const cy = cur.top + cur.height / 2;

  let best: HTMLElement | null = null;
  let bestScore = Number.POSITIVE_INFINITY;

  for (let i = 0; i < candidates.length; i++) {
    const { el, rect: r } = candidates[i];
    if (el === active) continue;
    const tx = r.left + r.width / 2;
    const ty = r.top + r.height / 2;
    const dx = tx - cx;
    const dy = ty - cy;

    let primary = 0;
    let secondary = 0;
    let overlapsCrossAxis = false;

    if (dir === 'Right') {
      if (dx <= 8) continue;
      primary = Math.max(0, r.left - cur.right) + dx * 0.25;
      overlapsCrossAxis = r.bottom > cur.top && r.top < cur.bottom;
      secondary = overlapsCrossAxis ? Math.abs(dy) * 0.35 : Math.abs(dy);
    } else if (dir === 'Left') {
      if (dx >= -8) continue;
      primary = Math.max(0, cur.left - r.right) + Math.abs(dx) * 0.25;
      overlapsCrossAxis = r.bottom > cur.top && r.top < cur.bottom;
      secondary = overlapsCrossAxis ? Math.abs(dy) * 0.35 : Math.abs(dy);
    } else if (dir === 'Down') {
      if (dy <= 8) continue;
      primary = Math.max(0, r.top - cur.bottom) + dy * 0.30;
      overlapsCrossAxis = r.right > cur.left && r.left < cur.right;
      secondary = overlapsCrossAxis ? Math.abs(dx) * 0.25 : Math.abs(dx);
    } else {
      if (dy >= -8) continue;
      primary = Math.max(0, cur.top - r.bottom) + Math.abs(dy) * 0.30;
      overlapsCrossAxis = r.right > cur.left && r.left < cur.right;
      secondary = overlapsCrossAxis ? Math.abs(dx) * 0.25 : Math.abs(dx);
    }

    // Penalize non-overlapping perpendicular displacement moderately so Hero & TopNav are always reachable
    const weight = overlapsCrossAxis ? 1.0 : 1.75;
    const score = primary + secondary * weight;
    if (score < bestScore) {
      bestScore = score;
      best = el;
    }
  }

  return best;
}
