/**
 * Scopes iOS Safari pinch-zoom prevention strictly to interactive map and
 * viewport surfaces (and their floating HUD controls) so map pan/pinch gestures
 * never leak into browser page zoom, while preserving native browser zoom on
 * text inspectors, tables, and reading panels (respecting accessibility).
 */
const MAP_SURFACE_SELECTOR = [
  '.map-canvas',
  '.planet-map-frame',
  '.planet-camera-controls',
  '.planet-map-toolbar',
  '.multiscale-map-shell',
  '.multiscale-canvas-host',
  '.multiscale-top-hud',
  '.galaxy-viewport',
  '.gs-viewport-wrap',
  '.gs-viewport-hud',
].join(', ')

let installed = false

function isInsideMapSurface(target: EventTarget | null): boolean {
  if (!(target instanceof Element)) return false
  return target.closest(MAP_SURFACE_SELECTOR) !== null
}

function touchesIncludeMapSurface(touches: TouchList): boolean {
  for (let i = 0; i < touches.length; i++) {
    if (isInsideMapSurface(touches[i].target)) return true
  }
  return false
}

export function installMobileZoomGuard(): void {
  if (installed || typeof document === 'undefined') return
  installed = true

  const preventMapGesture = (event: Event) => {
    if (event.cancelable && isInsideMapSurface(event.target)) {
      event.preventDefault()
    }
  }

  // Safari proprietary pinch-zoom events only when interacting with map viewports/HUDs
  document.addEventListener('gesturestart', preventMapGesture, { passive: false })
  document.addEventListener('gesturechange', preventMapGesture, { passive: false })
  document.addEventListener('gestureend', preventMapGesture, { passive: false })

  // Prevent browser viewport pinch-zoom on 2+ finger moves touching a map surface
  const preventMapMultiTouchZoom = (event: TouchEvent) => {
    if (event.touches.length >= 2 && event.cancelable && touchesIncludeMapSurface(event.touches)) {
      event.preventDefault()
    }
  }
  document.addEventListener('touchmove', preventMapMultiTouchZoom, { passive: false })
}
