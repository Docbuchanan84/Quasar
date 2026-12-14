/**
 * Prevents iOS Safari from accidentally zooming the entire browser UI during
 * map pan/pinch gestures or stray multi-touch taps near map edges and HUD
 * overlays. Single-finger page scrolling and our maps' PointerEvent-driven
 * pan/pinch handlers remain completely unaffected.
 */
let installed = false

export function installMobileZoomGuard(): void {
  if (installed || typeof document === 'undefined') return
  installed = true

  const preventGesture = (event: Event) => {
    if (event.cancelable) {
      event.preventDefault()
    }
  }

  // Safari proprietary pinch-zoom gesture events (iOS Safari ignores user-scalable=no)
  document.addEventListener('gesturestart', preventGesture, { passive: false })
  document.addEventListener('gesturechange', preventGesture, { passive: false })
  document.addEventListener('gestureend', preventGesture, { passive: false })

  // Prevent browser viewport pinch-zoom on 2+ finger moves while preserving 1-finger scroll
  const preventMultiTouchZoom = (event: TouchEvent) => {
    if (event.touches.length >= 2 && event.cancelable) {
      event.preventDefault()
    }
  }
  document.addEventListener('touchmove', preventMultiTouchZoom, { passive: false })
}
