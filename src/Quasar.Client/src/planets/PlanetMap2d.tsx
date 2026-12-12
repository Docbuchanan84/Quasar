import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Application, Container, Graphics, ImageSource, Sprite, Texture } from 'pixi.js'
import { MapGesture, wheelPixels } from '../mapGestures'
import { PlanetMapControls, type MapAction } from './PlanetMapControls'
import {
  clampMap2dPanY,
  computeMap2dFrame,
  MAP_2D_MAX_ZOOM,
  projectCoordinate,
  unprojectCoordinate,
  wrapLongitude,
} from './planetProjection'
import { fixtureKinds, type Coordinate, type FixtureKind, type PlanetaryEntity, type PlanetaryRoutePlan, type PlanetaryWaypoint, type PlanetMapProps } from './planetary'
import { destinationCoordinate, formatEntityTag, sampleGreatCircleArc, splitAntimeridianPolyline } from './terrestrialMapGeometry'
import { tileBounds, type TerrainVisual, type TileAddress } from './terrainTiles'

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
  const isBlocked = entity.operationalState === 'Blocked' || entity.operationalState === 'EnvironmentalLimit'
  if (has3dOverlap) graphics.circle(x, y, 11).stroke({ color: 0xff9b54, width: 1.4, alpha: 0.9 })
  if (isBlocked) graphics.circle(x, y, 12.5).stroke({ color: 0xff6b6b, width: 1.6, alpha: 0.95 })
  if (selected) graphics.circle(x, y, 14.5).stroke({ color: 0xf8ffff, width: 1.8 })

  const headingRad = ((entity.headingDegrees ?? 0) * Math.PI) / 180
  const sinH = Math.sin(headingRad)
  const cosH = Math.cos(headingRad)
  const isMobile = kind === 'cargoRover' || kind === 'cargoShip' || kind === 'cargoAircraft' || kind === 'tankCompany' || kind === 'navalShip' || kind === 'submarine' || kind === 'atmosphericCraft' || kind === 'groundVehicle' || kind === 'atmosphericVehicle'
  const speed = entity.currentSpeedMps ?? 0
  if (isMobile && (selected || speed > 0.25 || entity.operationalState === 'MovingDirect' || entity.operationalState === 'FollowingRoute')) {
    const vecLen = speed > 0.25 ? Math.min(28, 13 + Math.log1p(speed) * 3.2) : 13
    graphics
      .moveTo(x, y)
      .lineTo(x + sinH * vecLen, y - cosH * vecLen)
      .stroke({ color: selected ? 0xf8ffff : color, width: selected ? 1.8 : 1.3, alpha: 0.92 })
  }

  if (kind === 'surfaceFacility' || kind === 'installation') {
    graphics.rect(x - 5.5, y - 5.5, 11, 11).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'subterraneanFacility') {
    graphics.rect(x - 6, y - 6, 12, 12).stroke({ color, width: 1.6 })
    graphics.rect(x - 3.5, y - 3.5, 7, 7).fill(color).stroke({ color: 0x08131c, width: 1.2 })
  } else if (kind === 'cargoRover') {
    // Distinct civilian hauler hexagonal/container emblem
    graphics.roundRect(x - 7, y - 4.5, 14, 9, 2.5).fill(color).stroke({ color: 0x08131c, width: 1.5 })
    graphics.rect(x - 4, y - 2.2, 8, 4.4).stroke({ color: 0x08131c, width: 1.2 })
  } else if (kind === 'cargoShip') {
    // Civilian bulk freighter hull silhouette
    const rot = (dx: number, dy: number): [number, number] => [x + dx * cosH - dy * sinH, y + dx * sinH + dy * cosH]
    const pts = [rot(0, -9.5), rot(5, -4), rot(5, 7), rot(-5, 7), rot(-5, -4)].flat()
    graphics.poly(pts).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'cargoAircraft') {
    // Civilian wide-wing freighter aircraft chevron
    const rot = (dx: number, dy: number): [number, number] => [x + dx * cosH - dy * sinH, y + dx * sinH + dy * cosH]
    const pts = [rot(0, -8.5), rot(9, 2), rot(3, 2), rot(2.5, 7), rot(-2.5, 7), rot(-3, 2), rot(-9, 2)].flat()
    graphics.poly(pts).fill(color).stroke({ color: 0x08131c, width: 1.4 })
  } else if (kind === 'tankCompany') {
    // CMO armored NATO-inspired diamond/box emblem
    graphics.rect(x - 7, y - 5, 14, 10).fill(color).stroke({ color: 0x08131c, width: 1.5 })
    graphics.ellipse(x, y, 4.2, 2.5).stroke({ color: 0x08131c, width: 1.3 })
  } else if (kind === 'navalShip') {
    const rot = (dx: number, dy: number): [number, number] => [x + dx * cosH - dy * sinH, y + dx * sinH + dy * cosH]
    const pts = [rot(0, -8.5), rot(5.5, 5.5), rot(0, 3), rot(-5.5, 5.5)].flat()
    graphics.poly(pts).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'submarine') {
    graphics.roundRect(x - 7.5, y - 4, 15, 8, 4).fill(color).stroke({ color: 0x08131c, width: 1.5 })
    graphics.moveTo(x - 4, y + 6.5).lineTo(x + 4, y + 6.5).stroke({ color: 0x79c7f2, width: 1.4 })
    graphics.circle(x, y, 1.8).fill(0x08131c)
  } else if (kind === 'atmosphericCraft' || kind === 'atmosphericVehicle') {
    const rot = (dx: number, dy: number): [number, number] => [x + dx * cosH - dy * sinH, y + dx * sinH + dy * cosH]
    const pts = [rot(0, -9), rot(7.5, 5.5), rot(0, 2), rot(-7.5, 5.5)].flat()
    graphics.poly(pts).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else if (kind === 'groundVehicle') {
    graphics.circle(x, y, 6).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  } else {
    graphics.poly([x, y - 8, x + 7, y + 5, x - 7, y + 5]).fill(color).stroke({ color: 0x08131c, width: 1.5 })
  }
}

function drawArc2d(
  graphics: Graphics,
  from: Coordinate,
  to: Coordinate,
  cx: number,
  y: number,
  size: number,
  color: number,
  width: number,
  alpha: number,
  dashed = false,
) {
  const arc = sampleGreatCircleArc(from, to, 3.5)
  const chunks = splitAntimeridianPolyline(arc)
  for (const chunk of chunks) {
    if (chunk.length < 2) continue
    if (!dashed) {
      const p0 = projectCoordinate(chunk[0])
      graphics.moveTo(cx + p0.x * size, y + p0.y * size)
      for (let i = 1; i < chunk.length; i++) {
        const p = projectCoordinate(chunk[i])
        graphics.lineTo(cx + p.x * size, y + p.y * size)
      }
    } else {
      for (let i = 0; i < chunk.length - 1; i++) {
        const a = projectCoordinate(chunk[i])
        const b = projectCoordinate(chunk[i + 1])
        const ax = cx + a.x * size
        const ay = y + a.y * size
        const bx = cx + b.x * size
        const by = y + b.y * size
        const dist = Math.hypot(bx - ax, by - ay)
        if (dist < 1) continue
        const dashLen = 7
        const gapLen = 5
        const step = dashLen + gapLen
        for (let d = 0; d < dist; d += step) {
          const t0 = d / dist
          const t1 = Math.min(1, (d + dashLen) / dist)
          graphics.moveTo(ax + (bx - ax) * t0, ay + (by - ay) * t0)
          graphics.lineTo(ax + (bx - ax) * t1, ay + (by - ay) * t1)
        }
      }
    }
  }
  graphics.stroke({ color, width, alpha, cap: 'round', join: 'round' })
}

function drawWaypointMarker2d(
  graphics: Graphics,
  coord: Coordinate,
  cx: number,
  y: number,
  size: number,
  isUser: boolean,
  color: number,
) {
  const pt = projectCoordinate(coord)
  const wx = cx + pt.x * size
  const wy = y + pt.y * size
  if (isUser) {
    graphics.poly([wx, wy - 4.8, wx + 4.8, wy, wx, wy + 4.8, wx - 4.8, wy])
      .fill({ color: 0x0a141d, alpha: 0.9 })
      .stroke({ color, width: 1.6, alpha: 0.96 })
  } else {
    graphics.circle(wx, wy, 2.3).fill({ color, alpha: 0.9 })
  }
}

function drawEntityOrders2d(
  graphics: Graphics,
  entity: PlanetaryEntity,
  selected: boolean,
  cx: number,
  y: number,
  size: number,
  equatorialRadiusKm: number,
) {
  const color = selected ? 0x87f0ff : markerColor(entity.kind)
  const alpha = selected ? 0.92 : 0.48
  const lineWidth = selected ? 2.1 : 1.25

  if (entity.activeRoute && entity.activeRoute.waypoints.length > 0) {
    const startIdx = Math.max(0, entity.activeRoute.nextWaypointIndex)
    let prev: Coordinate = entity
    for (let i = startIdx; i < entity.activeRoute.waypoints.length; i++) {
      const wp = entity.activeRoute.waypoints[i]
      drawArc2d(graphics, prev, wp, cx, y, size, color, lineWidth, alpha, false)
      if (selected) {
        drawWaypointMarker2d(graphics, wp, cx, y, size, wp.isUserWaypoint, wp.isUserWaypoint ? 0x87f0ff : 0xf2d179)
      }
      prev = wp
    }
  } else if (entity.directOrder) {
    const headingDeg = (entity.directOrder.orderedHeadingRadians * 180) / Math.PI
    const obs = entity.directOrder.obstacleLocation
    const endCoord: Coordinate = obs
      ? { latitudeDegrees: (obs.latitudeRadians * 180) / Math.PI, longitudeDegrees: (obs.longitudeRadians * 180) / Math.PI }
      : destinationCoordinate(entity, headingDeg, Math.max(20, Math.min(1200, (entity.directOrder.effectiveSpeedMps * 3600) / 1000)), equatorialRadiusKm)
    drawArc2d(graphics, entity, endCoord, cx, y, size, color, lineWidth, alpha, true)
    if (obs) {
      const pt = projectCoordinate(endCoord)
      const ox = cx + pt.x * size
      const oy = y + pt.y * size
      graphics.moveTo(ox - 5, oy - 5).lineTo(ox + 5, oy + 5).moveTo(ox + 5, oy - 5).lineTo(ox - 5, oy + 5)
        .stroke({ color: 0xff8552, width: 2 })
    }
  }
}

function drawDraftPreview2d(
  graphics: Graphics,
  origin: Coordinate,
  draftWaypoints: readonly PlanetaryWaypoint[] | undefined,
  draftPreview: PlanetaryRoutePlan | null | undefined,
  cx: number,
  y: number,
  size: number,
) {
  const waypoints = draftPreview && draftPreview.waypoints.length > 0 ? draftPreview.waypoints : draftWaypoints
  if (!waypoints || waypoints.length === 0) return

  let prev: Coordinate = origin
  for (let i = 0; i < waypoints.length; i++) {
    const wp = waypoints[i]
    const seg = draftPreview?.segments[i]
    const valid = seg ? seg.isValid : (draftPreview ? draftPreview.isValid : true)
    const segColor = valid ? (wp.isUserWaypoint ? 0x7ef2c8 : 0xf4cf76) : 0xff6b6b
    drawArc2d(graphics, prev, wp, cx, y, size, segColor, valid ? 2.2 : 2.5, 0.96, true)
    drawWaypointMarker2d(graphics, wp, cx, y, size, wp.isUserWaypoint, segColor)
    prev = wp
  }

  if (draftPreview && !draftPreview.isValid
    && draftPreview.blockingLatitudeDegrees != null && draftPreview.blockingLongitudeDegrees != null) {
    const pt = projectCoordinate({
      latitudeDegrees: draftPreview.blockingLatitudeDegrees,
      longitudeDegrees: draftPreview.blockingLongitudeDegrees,
    })
    const bx = cx + pt.x * size
    const by = y + pt.y * size
    graphics.circle(bx, by, 7).stroke({ color: 0xff5a5a, width: 1.8 })
    graphics.moveTo(bx - 5, by - 5).lineTo(bx + 5, by + 5).moveTo(bx + 5, by - 5).lineTo(bx - 5, by + 5)
      .stroke({ color: 0xff5a5a, width: 2 })
  }
}

const MAX_CONTOUR_LABELS = 18
const MAX_TOTAL_LABELS = 36

function drawTileVectors(
  vg: Graphics,
  visuals: TerrainVisual[],
  left: number,
  top: number,
  size: number,
  width: number,
  height: number,
  equatorialRadiusKm: number,
  labelCandidates: Array<{ x: number; y: number; text: string; bathymetry: boolean }>,
) {
  const halfSize = size * 0.5
  const margin = 24
  const pxPerKmEq = size / (2 * Math.PI * Math.max(1, equatorialRadiusKm))

  // Batch passes across all visible tiles for minimum PixiJS GPU draw calls:
  // 1. Minor contours
  let drewMinor = false
  let minorBathymetry = false
  for (let v = 0; v < visuals.length; v++) {
    const { tile, vectors } = visuals[v]
    if (!vectors.showContours || vectors.minorContours.length === 0) continue
    const b = tileBounds(tile)
    const tx = left + ((b.west + 180) / 360) * size
    const ty = top + ((90 - b.north) / 180) * halfSize
    const tw = ((b.east - b.west) / 360) * size
    const th = ((b.north - b.south) / 180) * halfSize
    if (tx + tw < -margin || tx > width + margin || ty + th < -margin || ty > height + margin) continue
    minorBathymetry = vectors.bathymetry
    const segs = vectors.minorContours
    for (let i = 0; i < segs.length; i += 4) {
      const x1 = tx + segs[i] * tw
      const y1 = ty + segs[i + 1] * th
      const x2 = tx + segs[i + 2] * tw
      const y2 = ty + segs[i + 3] * th
      if ((x1 < -margin && x2 < -margin) || (x1 > width + margin && x2 > width + margin)
        || (y1 < -margin && y2 < -margin) || (y1 > height + margin && y2 > height + margin)) continue
      vg.moveTo(x1, y1).lineTo(x2, y2)
      drewMinor = true
    }
  }
  if (drewMinor) {
    vg.stroke({ color: minorBathymetry ? 0x5c95c4 : 0xbbaa86, alpha: 0.5, width: 0.75 })
  }

  // 2. Major contours + collect screen-space DOM label candidates
  let drewMajor = false
  let majorBathymetry = false
  for (let v = 0; v < visuals.length; v++) {
    const { tile, vectors } = visuals[v]
    if (!vectors.showContours) continue
    const b = tileBounds(tile)
    const tx = left + ((b.west + 180) / 360) * size
    const ty = top + ((90 - b.north) / 180) * halfSize
    const tw = ((b.east - b.west) / 360) * size
    const th = ((b.north - b.south) / 180) * halfSize
    if (tx + tw < -margin || tx > width + margin || ty + th < -margin || ty > height + margin) continue
    majorBathymetry = vectors.bathymetry
    const segs = vectors.majorContours
    for (let i = 0; i < segs.length; i += 4) {
      const x1 = tx + segs[i] * tw
      const y1 = ty + segs[i + 1] * th
      const x2 = tx + segs[i + 2] * tw
      const y2 = ty + segs[i + 3] * th
      if ((x1 < -margin && x2 < -margin) || (x1 > width + margin && x2 > width + margin)
        || (y1 < -margin && y2 < -margin) || (y1 > height + margin && y2 > height + margin)) continue
      vg.moveTo(x1, y1).lineTo(x2, y2)
      drewMajor = true
    }
    if (tw >= 72) {
      for (let l = 0; l < vectors.labels.length; l++) {
        const lbl = vectors.labels[l]
        const lx = tx + lbl.x * tw
        const ly = ty + lbl.y * th
        const inControlSafeZone = lx < 210 && ly > height - 62
        if (!inControlSafeZone && lx >= 36 && lx <= width - 36 && ly >= 16 && ly <= height - 16) {
          labelCandidates.push({ x: lx, y: ly, text: lbl.text, bathymetry: vectors.bathymetry })
        }
      }
    }
  }
  if (drewMajor) {
    vg.stroke({ color: majorBathymetry ? 0x96d8f5 : 0xede3c4, alpha: 0.84, width: 1.35 })
  }

  // 3. Ever-scaling vector coastlines & lake shorelines (subtle contrast halo + crisp shoreline hairline)
  let drewCoast = false
  for (let v = 0; v < visuals.length; v++) {
    const { tile, vectors } = visuals[v]
    if (!vectors.showCoastlines || vectors.coastlines.length === 0) continue
    const b = tileBounds(tile)
    const tx = left + ((b.west + 180) / 360) * size
    const ty = top + ((90 - b.north) / 180) * halfSize
    const tw = ((b.east - b.west) / 360) * size
    const th = ((b.north - b.south) / 180) * halfSize
    if (tx + tw < -margin || tx > width + margin || ty + th < -margin || ty > height + margin) continue
    const segs = vectors.coastlines
    for (let i = 0; i < segs.length; i += 4) {
      const x1 = tx + segs[i] * tw
      const y1 = ty + segs[i + 1] * th
      const x2 = tx + segs[i + 2] * tw
      const y2 = ty + segs[i + 3] * th
      if ((x1 < -margin && x2 < -margin) || (x1 > width + margin && x2 > width + margin)
        || (y1 < -margin && y2 < -margin) || (y1 > height + margin && y2 > height + margin)) continue
      vg.moveTo(x1, y1).lineTo(x2, y2)
      drewCoast = true
    }
  }
  if (drewCoast) {
    vg.stroke({ color: 0xa6daf0, alpha: 0.84, width: 1.25 })
  }

  // 4. Multi-order vector rivers scaled to physical river width (with legible hairline floor when zoomed out),
  //    quantized into compact 0.5px width bins and stroked with round caps/joins for smooth natural curves.
  const minVisibleOrder = size >= 1500 ? 1 : size >= 760 ? 2 : 3
  const riverBins = new Map<number, { width: number; color: number; alpha: number; paths: Array<{ tx: number; ty: number; tw: number; th: number; pts: Float32Array }> }>()
  for (let v = 0; v < visuals.length; v++) {
    const { tile, vectors } = visuals[v]
    if (!vectors.showRivers || vectors.rivers.length === 0) continue
    const b = tileBounds(tile)
    const tx = left + ((b.west + 180) / 360) * size
    const ty = top + ((90 - b.north) / 180) * halfSize
    const tw = ((b.east - b.west) / 360) * size
    const th = ((b.north - b.south) / 180) * halfSize
    if (tx + tw < -margin || tx > width + margin || ty + th < -margin || ty > height + margin) continue
    const midLatRad = ((b.north + b.south) * 0.5 * Math.PI) / 180
    const pxPerKm = pxPerKmEq / Math.max(0.28, Math.cos(midLatRad))
    for (let r = 0; r < vectors.rivers.length; r++) {
      const river = vectors.rivers[r]
      const order = Math.min(5, Math.max(1, river.order))
      if (order < minVisibleOrder || river.points.length < 4) continue
      const minPx = 0.65 + order * 0.25
      const physicalPx = river.widthKm * pxPerKm
      const strokeWidth = Math.max(minPx, Math.min(24, physicalPx))
      const binWidth = Math.round(strokeWidth * 2) / 2
      const isMajor = order >= 3
      const key = binWidth * 10 + (isMajor ? 1 : 0)
      let bucket = riverBins.get(key)
      if (!bucket) {
        bucket = {
          width: binWidth,
          color: isMajor ? 0x5dc4e8 : 0x58b2d6,
          alpha: Math.min(0.95, 0.72 + order * 0.05),
          paths: [],
        }
        riverBins.set(key, bucket)
      }
      bucket.paths.push({ tx, ty, tw, th, pts: river.points })
    }
  }
  for (const bucket of riverBins.values()) {
    for (let i = 0; i < bucket.paths.length; i++) {
      const { tx, ty, tw, th, pts } = bucket.paths[i]
      vg.moveTo(tx + pts[0] * tw, ty + pts[1] * th)
      for (let p = 2; p < pts.length; p += 2) {
        vg.lineTo(tx + pts[p] * tw, ty + pts[p + 1] * th)
      }
    }
    vg.stroke({ color: bucket.color, alpha: bucket.alpha, width: bucket.width, cap: 'round', join: 'round' })
  }
}

export default function PlanetMap2d(props: PlanetMapProps) {
  const host = useRef<HTMLDivElement>(null)
  const labelLayer = useRef<HTMLDivElement>(null)
  const current = useRef(props)
  const redraw = useRef(() => {})
  const action = useRef<(action: MapAction) => void>(() => {})
  const [error, setError] = useState(false)
  const [kilometresPerPixel, setKilometresPerPixel] = useState(0)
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
      const staticLayer = new Container()
      const imageryLayer = new Container()
      const imageryGroups: Container[] = []
      const terrainLayer = new Container()
      const vectorGraphics = new Graphics()
      const graphics = new Graphics()
      const terrainGroups: Container[] = []
      app.stage.addChild(surfaceGraphics, staticLayer, imageryLayer, terrainLayer, vectorGraphics, graphics)

      // Reusable pool of DOM spans for Retina-crisp screen-space contour labels (zero React renders during pan/zoom).
      const labelPool: HTMLSpanElement[] = []
      if (labelLayer.current) {
        labelLayer.current.textContent = ''
        for (let i = 0; i < MAX_TOTAL_LABELS; i++) {
          const span = document.createElement('span')
          span.className = 'map-contour-label'
          span.style.display = 'none'
          labelLayer.current.appendChild(span)
          labelPool.push(span)
        }
      }

      let activeVisuals: TerrainVisual[] | undefined
      let activeCanvases: HTMLCanvasElement[] = []
      let terrainTextures: Texture[] = []
      const tileSprite = (tile: TileAddress, texture: Texture) => {
        const bounds = tileBounds(tile)
        const sprite = new Sprite(texture)
        sprite.position.set((bounds.west + 180) / 360, (90 - bounds.north) / 360)
        sprite.width = (bounds.east - bounds.west) / 360
        sprite.height = (bounds.north - bounds.south) / 360
        return sprite
      }
      const populateTerrainGroup = (group: Container, visuals: TerrainVisual[], textures: Texture[]) => {
        for (const child of group.removeChildren()) child.destroy()
        visuals.forEach(({ tile }, index) => group.addChild(tileSprite(tile, textures[index])))
      }
      type ImageryEntry = { address: TileAddress; image: HTMLImageElement; texture?: Texture; sprites: Sprite[] }
      const imagery = new Map<string, ImageryEntry>()
      let imageryPlan: PlanetMapProps['terrain']['imagery'] | undefined
      const syncImagery = (plan: PlanetMapProps['terrain']['imagery']) => {
        if (plan === imageryPlan) return
        imageryPlan = plan
        const activeUrls = new Set(plan.map((tile) => tile.url))
        for (const [url, item] of imagery) {
          if (activeUrls.has(url)) continue
          imagery.delete(url)
          for (const sprite of item.sprites) sprite.destroy()
          item.texture?.destroy(true)
          if (!item.texture) item.image.removeAttribute('src')
        }
        for (const { address, url } of plan) {
          if (imagery.has(url)) continue
          const image = new Image()
          const entry: ImageryEntry = { address, image, sprites: [] }
          imagery.set(url, entry)
          image.src = url
          void image.decode().then(() => {
            if (disposed || imagery.get(url) !== entry) return
            entry.texture = new Texture({ source: new ImageSource({ resource: image }) })
            render()
          }, () => { /* Keep the overview on a failed detail tile. */ })
        }
      }
      const ensureCopyPool = (count: number) => {
        while (terrainGroups.length < count) {
          const group = new Container()
          if (activeVisuals && terrainTextures.length === activeVisuals.length) {
            populateTerrainGroup(group, activeVisuals, terrainTextures)
          }
          terrainGroups.push(group)
          terrainLayer.addChild(group)
        }
        while (imageryGroups.length < count) {
          const group = new Container()
          imageryGroups.push(group)
          imageryLayer.addChild(group)
        }
        for (const item of imagery.values()) {
          if (!item.texture) continue
          while (item.sprites.length < imageryGroups.length) {
            const sprite = tileSprite(item.address, item.texture)
            imageryGroups[item.sprites.length].addChild(sprite)
            item.sprites.push(sprite)
          }
        }
        if (texture) {
          while (tiles.length < count) {
            const sprite = new Sprite(texture)
            tiles.push(sprite)
            staticLayer.addChild(sprite)
          }
        }
      }
      const syncTerrain = (visuals: TerrainVisual[]) => {
        if (visuals === activeVisuals) return
        activeVisuals = visuals
        // Reuse GPU textures whenever only contour vectors changed (same raster canvas references).
        const sameRasters = visuals.length === activeCanvases.length
          && visuals.every((item, idx) => item.canvas === activeCanvases[idx])
        if (sameRasters) return
        activeCanvases = visuals.map((item) => item.canvas)
        for (const group of terrainGroups) for (const child of group.removeChildren()) child.destroy()
        for (const item of terrainTextures) item.destroy(true)
        terrainTextures = visuals.map(({ canvas }) => Texture.from(canvas, true))
        for (const group of terrainGroups) populateTerrainGroup(group, visuals, terrainTextures)
      }
      const gesture = new MapGesture()
      const listeners = new AbortController()
      const { signal } = listeners
      let zoom = 1
      let panX = 0
      let panY = 0
      let minimumPanLimit = 0
      let lastFocus: Coordinate | undefined
      let lastTerrainView = ''
      let lastKilometresPerPixel = 0
      let markers: { id: string; x: number; y: number }[] = []
      const frame = () => {
        const { width, height } = app.screen
        return computeMap2dFrame(width, height, zoom, panX, panY, minimumPanLimit)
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
        vectorGraphics.clear()
        graphics.clear()
        const { focusCoordinate } = current.current
        if (focusCoordinate && focusCoordinate !== lastFocus) {
          lastFocus = focusCoordinate
          const point = projectCoordinate(focusCoordinate)
          panX = -point.x
          panY = -point.y
          // Allow room beyond the pole when needed to center a unit at the current zoom.
          minimumPanLimit = Math.abs(panY)
        }
        const view = frame()
        const { width, height, size, x, y, minCopy, maxCopy } = view
        const { datum, entities, selectedId, target, terrain } = current.current
        // The equirectangular frame covers 2π radians of longitude across its full width.
        const latitude = 2 * Math.PI * (y - height / 2) / size
        const cosLatitude = Math.cos(latitude)
        const polarRatio = datum.polarRadiusKm / datum.equatorialRadiusKm
        const parallelRadiusKm = datum.equatorialRadiusKm * cosLatitude
          / Math.hypot(cosLatitude, polarRatio * Math.sin(latitude))
        const scale = 2 * Math.PI * parallelRadiusKm / size
        if (scale !== lastKilometresPerPixel) {
          lastKilometresPerPixel = scale
          setKilometresPerPixel(scale)
        }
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
        syncImagery(terrain.imagery)
        const copyCount = maxCopy - minCopy + 1
        ensureCopyPool(copyCount)
        for (let i = copyCount; i < terrainGroups.length; i++) terrainGroups[i].visible = false
        for (let i = copyCount; i < imageryGroups.length; i++) imageryGroups[i].visible = false
        for (let i = copyCount; i < tiles.length; i++) tiles[i].visible = false
        markers = []
        const labelCandidates: Array<{ x: number; y: number; text: string; bathymetry: boolean }> = []
        for (let idx = 0; idx < copyCount; idx++) {
          const copy = minCopy + idx
          const cx = x + copy * size
          const left = cx - size / 2
          const top = y - size / 4
          const bottom = top + size / 2
          const visible = left <= width && left + size >= 0
          const surface = tiles[idx]
          for (const group of [terrainGroups[idx], imageryGroups[idx]]) {
            group.visible = visible
            if (visible) {
              group.position.set(left, top)
              group.scale.set(size)
            }
          }
          if (surface) {
            surface.visible = visible
            surface.position.set(left, top)
            surface.width = size
            surface.height = size / 2
          }
          if (!visible) continue
          surfaceGraphics.rect(left, top, size, size / 2).fill(0x152d3d)
          if (terrain.visuals.length > 0) {
            drawTileVectors(
              vectorGraphics,
              terrain.visuals,
              left,
              top,
              size,
              width,
              height,
              current.current.datum.equatorialRadiusKm,
              labelCandidates,
            )
          }
          // Draw north/south pole edges only so east-west wrapping across ±180° is seamless.
          graphics.moveTo(left, top).lineTo(left + size, top).stroke({ color: 0x7195a8, width: 1 })
          graphics.moveTo(left, bottom).lineTo(left + size, bottom).stroke({ color: 0x7195a8, width: 1 })
          for (let column = -6; column <= 5; column++) {
            const gx = cx + column * size / 12
            gridLine(gx, top, gx, bottom, column === 0)
          }
          for (let row = -2; row <= 2; row++) {
            const gy = y + row * size / 12
            gridLine(left, gy, left + size, gy, row === 0)
          }
        }
        // Update pooled screen-space DOM contour labels with greedy de-overlap (zero layout thrash).
        let placed = 0
        const placedCoords: Array<{ x: number; y: number }> = []
        for (let c = 0; c < labelCandidates.length && placed < MAX_CONTOUR_LABELS; c++) {
          const cand = labelCandidates[c]
          let overlaps = false
          for (let p = 0; p < placedCoords.length; p++) {
            if (Math.abs(placedCoords[p].x - cand.x) < 74 && Math.abs(placedCoords[p].y - cand.y) < 22) {
              overlaps = true
              break
            }
          }
          if (overlaps) continue
          const span = labelPool[placed]
          span.textContent = cand.text
          span.dataset.mode = cand.bathymetry ? 'bathymetry' : 'elevation'
          span.style.transform = `translate3d(${Math.round(cand.x)}px, ${Math.round(cand.y)}px, 0) translate(-50%, -50%)`
          span.style.display = 'block'
          placedCoords.push({ x: cand.x, y: cand.y })
          placed++
        }
        for (let i = placed; i < labelPool.length; i++) {
          labelPool[i].style.display = 'none'
        }
        // Render committed routes, draft previews, and unit symbols after neighboring copies so seam markers remain selectable.
        const { draftWaypoints, draftPreview } = current.current
        const selectedEntity = entities.find((e) => e.id === selectedId)
        for (let copy = minCopy; copy <= maxCopy; copy++) {
          const cx = x + copy * size
          for (const entity of entities) {
            drawEntityOrders2d(graphics, entity, selectedId === entity.id, cx, y, size, current.current.datum.equatorialRadiusKm)
          }
          if (selectedEntity && (draftWaypoints?.length || draftPreview?.waypoints.length)) {
            drawDraftPreview2d(graphics, selectedEntity, draftWaypoints, draftPreview, cx, y, size)
          }
          for (const entity of entities) {
            const point = projectCoordinate(entity)
            const sx = cx + point.x * size
            const sy = y + point.y * size
            if (sx < -40 || sx > width + 40) continue
            drawEntityFootprint(graphics, entity, sx, sy, size, current.current.datum.equatorialRadiusKm, selectedId === entity.id)
            drawMarker(graphics, entity, sx, sy, selectedId === entity.id)
            markers.push({ id: entity.id, x: sx, y: sy })
            if ((selectedId === entity.id || entities.length <= 16) && placed < labelPool.length && sx >= 28 && sx <= width - 28 && sy >= 24 && sy <= height - 24) {
              const tag = formatEntityTag(entity)
              if (tag) {
                const span = labelPool[placed]
                span.textContent = tag
                span.dataset.mode = selectedId === entity.id ? 'unit-selected' : 'unit'
                span.style.transform = `translate3d(${Math.round(sx)}px, ${Math.round(sy - 16)}px, 0) translate(-50%, -100%)`
                span.style.display = 'block'
                placed++
              }
            }
          }
          if (target) {
            const point = projectCoordinate(target)
            const sx = cx + point.x * size
            const sy = y + point.y * size
            if (sx >= -20 && sx <= width + 20) {
              graphics.moveTo(sx - 8, sy).lineTo(sx + 8, sy).moveTo(sx, sy - 8)
                .lineTo(sx, sy + 8).stroke({ color: 0xf0f6fa, width: 2 })
            }
          }
        }
        for (let i = placed; i < labelPool.length; i++) {
          labelPool[i].style.display = 'none'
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
          render()
        }, () => { /* The reference grid remains usable if imagery is unavailable. */ })
      }

      const pan = (dx: number, dy: number) => {
        const view = frame()
        panX = wrapLongitude((panX + dx / view.size) * 360) / 360
        panY = clampMap2dPanY(panY + dy / view.size, view.height, view.size, minimumPanLimit)
      }
      const changeZoom = (factor: number, anchorX?: number, anchorY?: number) => {
        const before = frame()
        const mx = anchorX ?? before.width / 2
        const my = anchorY ?? before.height / 2
        const u = (mx - before.x) / before.size
        const v = (my - before.y) / before.size
        zoom = Math.max(before.minZoom, Math.min(MAP_2D_MAX_ZOOM, zoom * factor))
        const nextSize = before.fillSize * zoom
        panX = wrapLongitude(((mx - before.width / 2) / nextSize - u) * 360) / 360
        panY = clampMap2dPanY((my - before.height / 2) / nextSize - v, before.height, nextSize, minimumPanLimit)
      }
      action.current = (control) => {
        if (control === 'reset') {
          zoom = 1
          panX = panY = minimumPanLimit = 0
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
          const rect = canvas.getBoundingClientRect()
          const beforeMidX = (before[0].x + before[1].x) / 2
          const beforeMidY = (before[0].y + before[1].y) / 2
          const afterMidX = (after[0].x + after[1].x) / 2
          const afterMidY = (after[0].y + after[1].y) / 2
          pan(afterMidX - beforeMidX, afterMidY - beforeMidY)
          const distance = (points: typeof before) => Math.hypot(points[0].x - points[1].x, points[0].y - points[1].y)
          const prior = distance(before)
          if (prior > 0) changeZoom(distance(after) / prior, afterMidX - rect.left, afterMidY - rect.top)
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
        const rect = canvas.getBoundingClientRect()
        changeZoom(
          Math.exp(-wheelPixels(event, canvas.clientHeight) * 0.001),
          event.clientX - rect.left,
          event.clientY - rect.top,
        )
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
        const view = frame()
        zoom = Math.max(view.minZoom, Math.min(MAP_2D_MAX_ZOOM, zoom))
        panY = clampMap2dPanY(panY, view.height, view.size, minimumPanLimit)
        render()
      }
      const observer = new ResizeObserver(resize)
      observer.observe(element)
      const destroyApp = destroy
      destroy = () => {
        listeners.abort()
        observer.disconnect()
        syncImagery([])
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
      <div className="map-contour-labels" ref={labelLayer} aria-hidden="true" />
      {error ? <p className="map-error" role="alert">2D display unavailable. Use the coordinate form or switch to 3D.</p>
        : <PlanetMapControls action={(control) => action.current(control)}
            kilometresPerPixel={kilometresPerPixel} />}
    </>
  )
}
