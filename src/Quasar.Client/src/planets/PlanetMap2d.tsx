import { useEffect, useRef, useState } from 'react'
import { Application, Graphics } from 'pixi.js'
import { MapGesture, wheelPixels } from '../mapGestures'
import { PlanetMapControls, type MapAction } from './PlanetMapControls'
import { projectCoordinate, unprojectCoordinate, wrapLongitude } from './planetProjection'
import { fixtureKinds, type FixtureKind, type PlanetMapProps } from './planetary'

const markerColor = (kind: FixtureKind) => fixtureKinds.find((fixture) => fixture.kind === kind)?.color ?? 0xffffff

function drawMarker(graphics: Graphics, kind: FixtureKind, x: number, y: number, selected: boolean) {
  if (selected) graphics.circle(x, y, 13).stroke({ color: 0xf8ffff, width: 1.5 })
  if (kind === 'installation') graphics.rect(x - 5, y - 5, 10, 10)
  else if (kind === 'groundVehicle') graphics.circle(x, y, 6)
  else graphics.poly([x, y - 8, x + 7, y + 5, x - 7, y + 5])
  graphics.fill(markerColor(kind)).stroke({ color: 0x08131c, width: 1.5 })
}

export default function PlanetMap2d(props: PlanetMapProps) {
  const host = useRef<HTMLDivElement>(null)
  const current = useRef(props)
  const redraw = useRef(() => {})
  const action = useRef<(action: MapAction) => void>(() => {})
  const [error, setError] = useState(false)

  useEffect(() => {
    current.current = props
    redraw.current()
  }, [props])

  useEffect(() => {
    const element = host.current!
    const app = new Application()
    let disposed = false
    let destroy = () => {}
    const initialize = async () => {
      await app.init({ background: '#0a141d', antialias: true, resolution: Math.min(devicePixelRatio, 2),
        autoDensity: true, preference: 'webgl' })
      destroy = () => app.destroy({ removeView: true, releaseGlobalResources: false }, { children: true })
      if (disposed) {
        destroy()
        return
      }
      app.stop()
      const canvas = app.canvas
      canvas.setAttribute('aria-label', '2D planetary reference map')
      element.appendChild(canvas)
      const graphics = new Graphics()
      app.stage.addChild(graphics)
      const gesture = new MapGesture()
      const listeners = new AbortController()
      const { signal } = listeners
      let zoom = 1
      let panX = 0
      let panY = 0
      let markers: { id: string; x: number; y: number }[] = []
      const frame = () => {
        const { width, height } = app.screen
        const size = Math.max(1, Math.min(width - 28, (height - 60) * 2)) * zoom
        return { width, size, x: width / 2 + panX * size, y: height / 2 + panY * size }
      }

      const render = () => {
        if (document.hidden) return
        graphics.clear()
        const { width, size, x, y } = frame()
        const { entities, selectedId, target } = current.current
        markers = []
        for (let tile = -2; tile <= 2; tile++) {
          const cx = x + tile * size
          const left = cx - size / 2
          const top = y - size / 4
          if (left > width || left + size < 0) continue
          graphics.rect(left, top, size, size / 2).fill(0x152d3d).stroke({ color: 0x4b6a7c })
          for (let column = -5; column <= 5; column++) {
            const gx = cx + column * size / 12
            graphics.moveTo(gx, top).lineTo(gx, top + size / 2)
              .stroke({ color: column === 0 ? 0x6d9cae : 0x38596c, width: 1 })
          }
          for (let row = -2; row <= 2; row++) {
            const gy = y + row * size / 12
            graphics.moveTo(left, gy).lineTo(left + size, gy)
              .stroke({ color: row === 0 ? 0x6d9cae : 0x38596c, width: 1 })
          }
        }
        // Render symbols after all neighbouring tiles so seam markers remain selectable on both sides.
        for (let tile = -2; tile <= 2; tile++) {
          const cx = x + tile * size
          for (const entity of entities) {
            const point = projectCoordinate(entity)
            const sx = cx + point.x * size
            const sy = y + point.y * size
            if (sx < -15 || sx > width + 15) continue
            drawMarker(graphics, entity.kind, sx, sy, selectedId === entity.id)
            markers.push({ id: entity.id, x: sx, y: sy })
          }
          if (target) {
            const point = projectCoordinate(target)
            const sx = cx + point.x * size
            const sy = y + point.y * size
            graphics.moveTo(sx - 8, sy).lineTo(sx + 8, sy).moveTo(sx, sy - 8)
              .lineTo(sx, sy + 8).stroke({ color: 0xf0f6fa, width: 2 })
          }
        }
        app.render()
      }
      redraw.current = render

      const pan = (dx: number, dy: number) => {
        const { size } = frame()
        panX = wrapLongitude((panX + dx / size) * 360) / 360
        panY = Math.max(-0.25, Math.min(0.25, panY + dy / size))
      }
      const changeZoom = (factor: number) => { zoom = Math.max(1, Math.min(96, zoom * factor)) }
      action.current = (control) => {
        if (control === 'reset') {
          zoom = 1
          panX = panY = 0
        } else changeZoom(control === 'zoomIn' ? 1.4 : 1 / 1.4)
        render()
      }
      canvas.addEventListener('pointerdown', (event) => {
        if (event.button !== 0) return
        gesture.down(event.pointerId, event.clientX, event.clientY)
        canvas.setPointerCapture(event.pointerId)
      }, { signal })
      canvas.addEventListener('pointermove', (event) => {
        const before = [...gesture.pointers.values()]
        const previous = gesture.move(event.pointerId, event.clientX, event.clientY)
        if (!previous || !gesture.dragging) return
        const after = [...gesture.pointers.values()]
        if (before.length === 2 && after.length === 2) {
          const distance = (points: typeof before) => Math.hypot(points[0].x - points[1].x, points[0].y - points[1].y)
          const prior = distance(before)
          if (prior > 0) changeZoom(distance(after) / prior)
          pan((after[0].x + after[1].x - before[0].x - before[1].x) / 2,
            (after[0].y + after[1].y - before[0].y - before[1].y) / 2)
        } else if (!gesture.multiTouch) pan(event.clientX - previous.x, event.clientY - previous.y)
        render()
      }, { signal })
      canvas.addEventListener('pointerup', (event) => {
        if (!gesture.up(event.pointerId, event.clientX, event.clientY)) return
        const rect = canvas.getBoundingClientRect()
        const x = event.clientX - rect.left
        const y = event.clientY - rect.top
        const { choosingPoint, onSelect, onPoint } = current.current
        if (!choosingPoint) {
          let distance = 16
          let nearest = ''
          for (const marker of markers) {
            const candidate = Math.hypot(marker.x - x, marker.y - y)
            if (candidate < distance) {
              distance = candidate
              nearest = marker.id
            }
          }
          if (nearest) { onSelect(nearest); return }
        }
        const view = frame()
        const point = unprojectCoordinate((x - view.x) / view.size, (y - view.y) / view.size)
        if (point) onPoint(point)
      }, { signal })
      canvas.addEventListener('pointercancel', () => gesture.cancel(), { signal })
      canvas.addEventListener('lostpointercapture', (event) => {
        if (gesture.pointers.has(event.pointerId)) gesture.cancel()
      }, { signal })
      canvas.addEventListener('wheel', (event) => {
        event.preventDefault()
        changeZoom(Math.exp(-wheelPixels(event, canvas.clientHeight) * 0.001))
        render()
      }, { passive: false, signal })
      canvas.addEventListener('webglcontextlost', (event) => {
        event.preventDefault()
        setError(true)
      }, { signal })
      document.addEventListener('visibilitychange', () => { gesture.cancel(); render() }, { signal })
      window.addEventListener('blur', () => gesture.cancel(), { signal })
      const resize = () => {
        app.renderer.resize(Math.max(1, element.clientWidth), Math.max(1, element.clientHeight))
        render()
      }
      const observer = new ResizeObserver(resize)
      observer.observe(element)
      const destroyApp = destroy
      destroy = () => { listeners.abort(); observer.disconnect(); destroyApp() }
      resize()
    }
    void initialize().catch(() => { if (!disposed) setError(true) })
    return () => {
      disposed = true
      redraw.current = () => {}
      action.current = () => {}
      destroy()
    }
  }, [])

  return (
    <>
      <div className="map-canvas" ref={host} />
      {error ? <p className="map-error" role="alert">2D display unavailable. Use the coordinate form or switch to 3D.</p>
        : <PlanetMapControls action={(control) => action.current(control)} />}
    </>
  )
}
