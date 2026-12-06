import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Application, Container, Graphics, ImageSource, Sprite, Texture } from 'pixi.js'
import { MapGesture, wheelPixels } from '../mapGestures'
import { PlanetMapControls, type MapAction } from './PlanetMapControls'
import { projectCoordinate, unprojectCoordinate, wrapLongitude } from './planetProjection'
import { fixtureKinds, type FixtureKind, type PlanetaryEntity, type PlanetMapProps } from './planetary'
import { tileBounds, type TerrainVisual } from './terrainTiles'

const markerColor = (kind: FixtureKind) => fixtureKinds.find((fixture) => fixture.kind === kind)?.color ?? 0xffffff

function drawEntityFootprint(
  graphics: Graphics,
  entity: PlanetaryEntity,
  x: number,
  y: number,
  sizePx: number,
  equatorialRadiusKm: number,
  selected: boolean,
) {
  const region = entity.spatialRegion
  if (!region) return
  const cosLat = Math.max(0.08, Math.cos((entity.latitudeDegrees * Math.PI) / 180))
  const pxPerKmLat = sizePx / (Math.PI * Math.max(1, equatorialRadiusKm))
  const pxPerKmLon = pxPerKmLat / cosLat
  const halfLKm = region.lengthMetres / 2000
  const halfWKm = region.widthMetres / 2000
  const approxSpanPx = Math.hypot(halfLKm * pxPerKmLon, halfWKm * pxPerKmLat) * 2
  if (approxSpanPx < 4 && !selected) return

  const hRad = (region.headingDegrees * Math.PI) / 180
  const sinH = Math.sin(hRad)
  const cosH = Math.cos(hRad)
  // Forward = (+sinH east, +cosH north), Right = (+cosH east, -sinH north); screen Y is south-down (-north)
  const corners: [number, number][] = [
    [halfLKm, halfWKm],
    [halfLKm, -halfWKm],
    [-halfLKm, -halfWKm],
    [-halfLKm, halfWKm],
  ]
  const pts: number[] = []
  for (const [f, r] of corners) {
    const eastKm = f * sinH + r * cosH
    const northKm = f * cosH - r * sinH
    pts.push(x + eastKm * pxPerKmLon, y - northKm * pxPerKmLat)
  }
  const color = markerColor(entity.kind)
  const has3dOverlap = (entity.overlapping3dEntityIds?.length ?? 0) > 0
  graphics
    .poly(pts)
    .fill({ color, alpha: selected ? 0.24 : 0.14 })
    .stroke({ color: has3dOverlap ? 0xff9b54 : color, width: selected ? 1.8 : 1.2, alpha: 0.9 })
}

function drawMarker(graphics: Graphics, entity: PlanetaryEntity, x: number, y: number, selected: boolean) {
  const { kind } = entity
  const color = markerColor(kind)
  const has3dOverlap = (entity.overlapping3dEntityIds?.length ?? 0) > 0
  if (has3dOverlap) graphics.circle(x, y, 11).stroke({ color: 0xff9b54, width: 1.4, alpha: 0.9 })
  if (selected) graphics.circle(x, y, 13.5).stroke({ color: 0xf8ffff, width: 1.6 })

  if (kind === 'surfaceFacility' || kind === 'installation') {
    graphics.rect(x - 5.5, y - 5.5, 11, 11).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'subterraneanFacility') {
    graphics.rect(x - 6, y - 6, 12, 12).stroke({ color, width: 1.6 })
    graphics.rect(x - 3.5, y - 3.5, 7, 7).fill(color).stroke({ color: 0x08131c, width: 1.2 })
  } else if (kind === 'tankCompany') {
    graphics.poly([x, y - 7.5, x + 7.5, y, x, y + 7.5, x - 7.5, y]).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'navalShip') {
    graphics.poly([x, y - 8, x + 6, y + 6, x, y + 3, x - 6, y + 6]).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'submarine') {
    graphics.roundRect(x - 7, y - 4, 14, 8, 4).fill(color).stroke({ color: 0x08131c, width: 1.5 })
    graphics.circle(x, y, 2).fill(0x08131c)
  } else if (kind === 'groundVehicle') {
    graphics.circle(x, y, 6).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else {
    graphics.poly([x, y - 8, x + 7, y + 5, x - 7, y + 5]).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  }
}

export default function PlanetMap2d(props: PlanetMapProps) {
  const host = useRef<HTMLDivElement>(null)
  const current = useRef(props)
  const redraw = useRef(() => {})
  const action = useRef<(action: MapAction) => void>(() => {})
  const [error, setError] = useState(false)
  const { textureUrl } = props

  useLayoutEffect(() => {
    current.current = props
  }, [props])

  useEffect(() => {
    redraw.current()
  }, [props])

  useEffect(() => {
    const element = host.current!
    const app = new Application()
    let disposed = false
    let destroy = () => {}
    let texture: Texture | undefined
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
      const tiles: Sprite[] = []
      const surfaceGraphics = new Graphics()
      const graphics = new Graphics()
      const terrainGroups = Array.from({ length: 5 }, () => new Container())
      app.stage.addChild(surfaceGraphics, ...terrainGroups, graphics)
      let activeVisuals: TerrainVisual[] | undefined
      let terrainTextures: Texture[] = []
      const syncTerrain = (visuals: TerrainVisual[]) => {
        if (visuals === activeVisuals) return
        activeVisuals = visuals
        for (const group of terrainGroups) for (const child of group.removeChildren()) child.destroy()
        for (const item of terrainTextures) item.destroy(true)
        terrainTextures = visuals.map(({ canvas }) => Texture.from(canvas, true))
        for (const group of terrainGroups) {
          visuals.forEach(({ tile }, index) => {
            const bounds = tileBounds(tile)
            const sprite = new Sprite(terrainTextures[index])
            sprite.position.set((bounds.west + 180) / 360, (90 - bounds.north) / 360)
            sprite.width = (bounds.east - bounds.west) / 360
            sprite.height = (bounds.north - bounds.south) / 360
            group.addChild(sprite)
          })
        }
      }
      const gesture = new MapGesture()
      const listeners = new AbortController()
      const { signal } = listeners
      let zoom = 1
      let panX = 0
      let panY = 0
      let lastTerrainView = ''
      let markers: { id: string; x: number; y: number }[] = []
      const frame = () => {
        const { width, height } = app.screen
        const size = Math.max(1, Math.min(width - 28, (height - 60) * 2)) * zoom
        return { width, height, size, x: width / 2 + panX * size, y: height / 2 + panY * size }
      }

      // A dark outline keeps the grid readable on ice and desert as well as ocean.
      const gridLine = (fromX: number, fromY: number, toX: number, toY: number, major: boolean) => {
        graphics.moveTo(fromX, fromY).lineTo(toX, toY)
          .stroke({ color: 0x0a141d, alpha: 0.55, width: 3 })
        graphics.moveTo(fromX, fromY).lineTo(toX, toY)
          .stroke({ color: 0xa0c5d6, alpha: major ? 0.85 : 0.5, width: 1 })
      }

      const render = () => {
        if (document.hidden) return
        surfaceGraphics.clear()
        graphics.clear()
        const { width, height, size, x, y } = frame()
        const { entities, selectedId, target, terrain } = current.current
        const viewKey = terrain.enabled ? `${width}:${height}:${size}:${x}:${y}` : ''
        if (viewKey !== lastTerrainView) {
          lastTerrainView = viewKey
          if (terrain.enabled) terrain.reportView({
            bounds: { west: (-x - 30) * 360 / size, east: (width - x + 30) * 360 / size,
              north: Math.min(90, (y + 30) * 360 / size), south: Math.max(-90, (y - height - 30) * 360 / size) },
            fullMapPixels: size,
          })
        }
        syncTerrain(terrain.visuals)
        markers = []
        for (let tile = -2; tile <= 2; tile++) {
          const cx = x + tile * size
          const left = cx - size / 2
          const top = y - size / 4
          const visible = left <= width && left + size >= 0
          const surface = tiles[tile + 2]
          const overlay = terrainGroups[tile + 2]
          overlay.visible = visible
          if (visible) {
            overlay.position.set(left, top)
            overlay.scale.set(size)
          }
          if (surface) {
            surface.visible = visible
            surface.position.set(left, top)
            surface.width = size
            surface.height = size / 2
          }
          if (!visible) continue
          surfaceGraphics.rect(left, top, size, size / 2).fill(0x152d3d)
          graphics.rect(left, top, size, size / 2).stroke({ color: 0x7195a8 })
          for (let column = -5; column <= 5; column++) {
            const gx = cx + column * size / 12
            gridLine(gx, top, gx, top + size / 2, column === 0)
          }
          for (let row = -2; row <= 2; row++) {
            const gy = y + row * size / 12
            gridLine(left, gy, left + size, gy, row === 0)
          }
        }
        // Render symbols after all neighbouring tiles so seam markers remain selectable on both sides.
        for (let tile = -2; tile <= 2; tile++) {
          const cx = x + tile * size
          for (const entity of entities) {
            const point = projectCoordinate(entity)
            const sx = cx + point.x * size
            const sy = y + point.y * size
            if (sx < -40 || sx > width + 40) continue
            drawEntityFootprint(graphics, entity, sx, sy, size, current.current.datum.equatorialRadiusKm, selectedId === entity.id)
            drawMarker(graphics, entity, sx, sy, selectedId === entity.id)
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
      if (textureUrl) {
        const image = new Image()
        image.src = textureUrl
        void image.decode().then(() => {
          if (disposed) return
          texture = new Texture({ source: new ImageSource({ resource: image, autoGenerateMipmaps: true }) })
          for (let i = 0; i < 5; i++) {
            const sprite = new Sprite(texture)
            tiles.push(sprite)
            app.stage.addChildAt(sprite, i + 1)
          }
          render()
        }, () => { /* The reference grid remains usable if imagery is unavailable. */ })
      }

      const pan = (dx: number, dy: number) => {
        const { size } = frame()
        panX = wrapLongitude((panX + dx / size) * 360) / 360
        panY = Math.max(-0.25, Math.min(0.25, panY + dy / size))
      }
      const changeZoom = (factor: number) => { zoom = Math.max(1, Math.min(2048, zoom * factor)) }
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
      destroy = () => {
        listeners.abort()
        observer.disconnect()
        destroyApp()
        for (const item of terrainTextures) item.destroy(true)
      }
      resize()
    }
    void initialize().catch(() => { if (!disposed) setError(true) })
    return () => {
      disposed = true
      redraw.current = () => {}
      action.current = () => {}
      destroy()
      texture?.destroy(true)
    }
  }, [textureUrl])

  return (
    <>
      <div className="map-canvas" ref={host} />
      {error ? <p className="map-error" role="alert">2D display unavailable. Use the coordinate form or switch to 3D.</p>
        : <PlanetMapControls action={(control) => action.current(control)} />}
    </>
  )
}
