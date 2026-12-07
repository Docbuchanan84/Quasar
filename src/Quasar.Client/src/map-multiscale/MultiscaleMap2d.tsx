import { useEffect, useRef, useState } from 'react'
import { Application, CanvasSource, Container, Graphics, GraphicsPath, Sprite, Text, Texture } from 'pixi.js'
import { courseColor, type LabObject } from '../lab.ts'
import { MapGesture, wheelPixels } from '../mapGestures.ts'
import { MapMotion } from '../mapMotion.ts'
import {
  PLANET_DISC_RADIUS_PX,
  getPlanetArt2dAlbedoCanvas,
  getPlanetArt2dRingCanvas,
  getPlanetTerminatorCanvas,
  subscribePlanetArtTextures,
} from '../planets/planetArtCanvas.ts'
import {
  buildPlanetArtSpec,
  computeDisplayPlanetSpinRadians,
  computeStarScreenAngle2d,
  planetArtCacheKey,
  type PlanetArtInput,
} from '../planets/planetArtModel.ts'
import { sampleVisibleBeltRocks } from './beltField.ts'
import { shipPlumeBlue, tacticalHeadingAngle } from '../shipMapMarker.ts'
import {
  committedHighlight,
  committedPattern,
  courseDashPaths,
  courseStrokeKind,
  previewPattern,
  visibleCourseSegments,
} from '../courseStrokes.ts'
import { panCamera2d, zoomCameraAtPoint } from './cameraActions.ts'
import {
  mapObjectColor,
  mapObjectPriority,
  sampleOrbitAdaptiveKm,
  sampleOrbitKm,
  spectralColor,
  toBodyLodInput,
  toLabObjectShim,
  type MapRendererProps,
} from './mapDataTypes.ts'
import {
  KM_PER_LIGHT_YEAR,
  KM_PER_PARSEC,
  ZERO_VEC3,
  clipPolylineToViewport,
  displacementGalacticKm,
  projectRelativeKmTo2dCss,
  subtractVec3,
} from './precision.ts'
import { clusterScreenMarkers, evaluateBodyLod, pickMarkersAtPoint } from './scaleAndLod.ts'
import { objectRefKey, type ScreenMarker, type Vec2 } from './types.ts'

function buildDashPath(paths: { x: number; y: number }[][]) {
  const path = new GraphicsPath()
  for (const points of paths) {
    path.moveTo(points[0].x, points[0].y)
    for (let i = 1; i < points.length; i++) path.lineTo(points[i].x, points[i].y)
  }
  return path
}

export default function MultiscaleMap2d(props: MapRendererProps) {
  const hostRef = useRef<HTMLDivElement>(null)
  const propsRef = useRef(props)
  const redrawRef = useRef<() => void>(() => {})
  const [error, setError] = useState('')

  useEffect(() => {
    propsRef.current = props
    redrawRef.current()
  }, [props])

  useEffect(() => {
    const element = hostRef.current!
    let disposed = false
    const app = new Application()
    let cleanup = () => {}

    void (async () => {
      await app.init({
        background: '#09131c',
        resizeTo: element,
        antialias: true,
        resolution: Math.min(devicePixelRatio, 2),
        autoDensity: true,
        preference: 'webgl',
      })
      if (disposed) {
        app.destroy({ removeView: true, releaseGlobalResources: false }, { children: true })
        return
      }

      element.appendChild(app.canvas)
      app.stop()
      app.canvas.setAttribute(
        'aria-label',
        'Multiscale 2D tactical and galactic map. Drag to pan, wheel or pinch to zoom, tap objects to inspect.',
      )

      const root = new Container()
      const gridLayer = new Graphics()
      const beltLayer = new Graphics()
      const orbitLayer = new Graphics()
      const courseLayer = new Graphics()
      const dashLayer = new Graphics()
      const bodySpriteLayer = new Container()
      const markerLayer = new Graphics()
      const labelLayer = new Container()
      root.addChild(gridLayer, beltLayer, orbitLayer, courseLayer, dashLayer, bodySpriteLayer, markerLayer, labelLayer)
      app.stage.addChild(root)

      const labelPool = new Map<string, Text>()
      const bodySpritePool = new Map<
        string,
        {
          container: Container
          ringSprite: Sprite | null
          ringTexture: Texture | null
          sprite: Sprite
          shadow: Sprite | null
          texture: Texture
          artKey: string
          emissive: boolean
          rotationPeriodHours: number
          tidallyLocked: boolean
          seed: number
        }
      >()
      let cachedBodySystemId: string | null = null
      let terminatorAtmoTexture: Texture | null = null
      let terminatorAirlessTexture: Texture | null = null
      const orbitSampleCache = new Map<string, ReturnType<typeof sampleOrbitKm>>()
      const motion = new MapMotion()
      let cachedObjectsRef: NonNullable<MapRendererProps['activeSystem']>['objects'] | null = null
      let cachedShims: LabObject[] = []
      const gesture = new MapGesture()
      const pointers = gesture.pointers
      const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')

      function getTerminatorTexture(atmospheric: boolean): Texture | null {
        if (atmospheric) {
          if (!terminatorAtmoTexture) {
            const c = getPlanetTerminatorCanvas(true)
            if (c) terminatorAtmoTexture = new Texture({ source: new CanvasSource({ resource: c }) })
          }
          return terminatorAtmoTexture
        }
        if (!terminatorAirlessTexture) {
          const c = getPlanetTerminatorCanvas(false)
          if (c) terminatorAirlessTexture = new Texture({ source: new CanvasSource({ resource: c }) })
        }
        return terminatorAirlessTexture
      }

      function clearBodySprites() {
        for (const entry of bodySpritePool.values()) {
          bodySpriteLayer.removeChild(entry.container)
          entry.container.destroy({ children: true, texture: false })
          entry.texture.destroy(true)
          entry.ringTexture?.destroy(true)
        }
        bodySpritePool.clear()
      }

      function getBodyVisual(objectKey: string, art: PlanetArtInput, includeAtmosphere: boolean) {
        const artKey = `${planetArtCacheKey(art)}|${includeAtmosphere ? 1 : 0}`
        const existing = bodySpritePool.get(objectKey)
        if (existing && existing.artKey === artKey) {
          existing.container.visible = true
          return existing
        }
        const canvas = getPlanetArt2dAlbedoCanvas(art, includeAtmosphere)
        if (!canvas) return null
        if (existing) {
          bodySpriteLayer.removeChild(existing.container)
          existing.container.destroy({ children: true, texture: false })
          existing.texture.destroy(true)
          existing.ringTexture?.destroy(true)
          bodySpritePool.delete(objectKey)
        }
        const spec = buildPlanetArtSpec(art)
        const container = new Container()

        let ringSprite: Sprite | null = null
        let ringTexture: Texture | null = null
        if (spec.ring) {
          const ringCanvas = getPlanetArt2dRingCanvas(spec.ring, spec.obliquityRad)
          if (ringCanvas) {
            ringTexture = new Texture({ source: new CanvasSource({ resource: ringCanvas }) })
            ringSprite = new Sprite(ringTexture)
            ringSprite.anchor.set(0.5)
            container.addChild(ringSprite)
          }
        }

        const texture = new Texture({ source: new CanvasSource({ resource: canvas }) })
        const sprite = new Sprite(texture)
        sprite.anchor.set(0.5)
        container.addChild(sprite)

        let shadow: Sprite | null = null
        if (art.kind !== 'star') {
          const termTex = getTerminatorTexture(includeAtmosphere && spec.atmosphereStrength > 0.14)
          if (termTex) {
            shadow = new Sprite(termTex)
            shadow.anchor.set(0.5)
            shadow.alpha = spec.fissureEmissive ? 0.72 : 1
            container.addChild(shadow)
          }
        }

        bodySpriteLayer.addChild(container)
        const created = {
          container,
          ringSprite,
          ringTexture,
          sprite,
          shadow,
          texture,
          artKey,
          emissive: spec.fissureEmissive,
          rotationPeriodHours: spec.rotationPeriodHours,
          tidallyLocked: spec.tidallyLocked,
          seed: spec.seed,
        }
        bodySpritePool.set(objectKey, created)
        return created
      }

      let lastMarkers: ScreenMarker[] = []
      let animatedCourses: { preview: boolean; segments: ReturnType<typeof visibleCourseSegments> }[] = []
      let visibleOnPage = true
      let contextLost = false
      let animationFrame = 0
      let lastDashPaint = -Infinity

      const canDraw = () => !document.hidden && visibleOnPage && !contextLost
      const canAnimate = () =>
        canDraw() && !reducedMotion.matches && (motion.moving || motion.timeAdvancing || animatedCourses.length > 0)

      function getLabel(key: string, color: string): Text {
        let label = labelPool.get(key)
        if (!label) {
          label = new Text({
            text: '',
            style: {
              fontFamily: 'monospace',
              fontSize: 11,
              fill: color,
              lineHeight: 14,
            },
          })
          labelPool.set(key, label)
          labelLayer.addChild(label)
        }
        label.style.fill = color
        label.visible = true
        return label
      }

      function paintDashes(now: number) {
        lastDashPaint = now
        dashLayer.clear()
        for (const course of animatedCourses) {
          if (!course.preview && reducedMotion.matches) continue
          if (!course.segments.length) continue
          const pattern = course.preview ? previewPattern : committedPattern
          const offset = reducedMotion.matches
            ? 0
            : ((now / 1000) * pattern.speed) % (pattern.length + pattern.gap)
          const dashes = courseDashPaths(course.segments, pattern.length, pattern.gap, offset)
          if (!dashes.length) continue
          const path = buildDashPath(dashes)
          if (course.preview) {
            dashLayer.path(path).stroke({ color: '#624922', alpha: 0.65, width: 4.5, cap: 'round', join: 'round' })
          }
          dashLayer.path(path).stroke({
            color: course.preview ? courseColor('preview') : committedHighlight,
            alpha: course.preview ? 1 : 0.85,
            width: course.preview ? 2.2 : 1.7,
            cap: 'round',
            join: 'round',
          })
        }
      }

      function draw() {
        const { camera, systems, activeSystem, selectedRef, interstellarUnit } = propsRef.current
        const now = performance.now()
        const width = app.screen.width
        const height = app.screen.height
        if (width <= 0 || height <= 0) return

        if (activeSystem) {
          if (activeSystem.objects !== cachedObjectsRef) {
            cachedObjectsRef = activeSystem.objects
            cachedShims = activeSystem.objects.map(toLabObjectShim)
          }
          motion.sync(cachedShims, activeSystem.elapsedTicks, activeSystem.advancing && canDraw() && !reducedMotion.matches, now)
        }
        if (!canDraw()) {
          syncAnimation()
          return
        }

        gridLayer.clear()
        beltLayer.clear()
        orbitLayer.clear()
        courseLayer.clear()
        dashLayer.clear()
        markerLayer.clear()
        for (const entry of bodySpritePool.values()) entry.container.visible = false
        for (const label of labelPool.values()) label.visible = false
        animatedCourses = []
        lastMarkers = []

        const currentSystemId = camera.anchor.kind === 'system' ? (activeSystem?.systemId ?? null) : null
        if (cachedBodySystemId !== currentSystemId) {
          clearBodySprites()
          cachedBodySystemId = currentSystemId
        }

        const selectedKey = selectedRef ? objectRefKey(selectedRef) : null
        const trackedKey = camera.trackedRef ? objectRefKey(camera.trackedRef) : null
        const kmPerPx = camera.kmPerCssPixel

        if (camera.anchor.kind === 'galactic') {
          const camPos = camera.anchor.position

          // Galactic reference rings around Sol
          if (camera.overlays.grid) {
            const solRel = displacementGalacticKm(
              { anchorParsecs: ZERO_VEC3, offsetKm: ZERO_VEC3 },
              camPos,
            )
            const solPt = projectRelativeKmTo2dCss(solRel, kmPerPx, width, height)
            const unitKm = interstellarUnit === 'pc' ? KM_PER_PARSEC : KM_PER_LIGHT_YEAR
            const stepUnits = [5, 10, 25, 50, 100, 250]
            for (const u of stepUnits) {
              const rPx = (u * unitKm) / kmPerPx
              if (rPx < 24 || rPx > Math.max(width, height) * 4) continue
              if (solPt.x + rPx >= -64 && solPt.x - rPx <= width + 64 && solPt.y + rPx >= -64 && solPt.y - rPx <= height + 64) {
                gridLayer.circle(solPt.x, solPt.y, rPx).stroke({ color: '#1b3142', width: 1 })
              }
            }
            if (solPt.x >= -20 && solPt.x <= width + 20 && solPt.y >= -20 && solPt.y <= height + 20) {
              gridLayer.moveTo(solPt.x - 10, solPt.y).lineTo(solPt.x + 10, solPt.y).stroke({ color: '#3b586e', width: 1 })
              gridLayer.moveTo(solPt.x, solPt.y - 10).lineTo(solPt.x, solPt.y + 10).stroke({ color: '#3b586e', width: 1 })
            }
          }

          const rawMarkers: ScreenMarker[] = []
          const systemByKey = new Map<string, (typeof systems)[number]>()

          for (const sys of systems) {
            const relKm = displacementGalacticKm(
              { anchorParsecs: sys.anchorParsecs, offsetKm: ZERO_VEC3 },
              camPos,
            )
            const pt = projectRelativeKmTo2dCss(relKm, kmPerPx, width, height)
            if (pt.x < -30 || pt.x > width + 30 || pt.y < -30 || pt.y > height + 30) continue
            const ref = { kind: 'system' as const, systemId: sys.systemId, sectorHint: sys.sectorHint }
            const key = objectRefKey(ref)
            systemByKey.set(key, sys)
            const hasAssets = (sys.spacecraftCount ?? 0) > 0 || (sys.terrestrialCount ?? 0) > 0
            const priority = (key === selectedKey ? 5 : 0) + (sys.isAuthored ? 4 : 0) + (hasAssets ? 3 : 0) + (sys.isActive ? 2 : 1)
            rawMarkers.push({
              ref,
              label: sys.displayName,
              screenX: pt.x,
              screenY: pt.y,
              depth: 0,
              priority,
            })
          }

          lastMarkers = rawMarkers
          const clusters = clusterScreenMarkers(rawMarkers, 12)
          const showAllLabels = camera.overlays.labels && clusters.length <= 36

          for (const cluster of clusters) {
            const pKey = objectRefKey(cluster.primary.ref)
            const sys = systemByKey.get(pKey)
            if (!sys) continue
            const isSelected = cluster.members.some((m) => objectRefKey(m.ref) === selectedKey)
            const hasWet = cluster.members.some((m) => (systemByKey.get(objectRefKey(m.ref))?.wetWorldCount ?? 0) > 0)
            const hasActive = cluster.members.some((m) => systemByKey.get(objectRefKey(m.ref))?.isActive)
            let clusterShips = 0
            let clusterTerrestrial = 0
            for (const m of cluster.members) {
              const memberSys = systemByKey.get(objectRefKey(m.ref))
              if (!memberSys) continue
              clusterShips += memberSys.spacecraftCount ?? 0
              clusterTerrestrial += memberSys.terrestrialCount ?? 0
            }
            const hasAssets = clusterShips > 0 || clusterTerrestrial > 0
            const color = spectralColor(sys.spectralClass, sys.isAuthored)
            const r = sys.isAuthored ? 6 : 4.2
            const { centerX: px, centerY: py } = cluster

            if (hasWet) markerLayer.circle(px, py, r + 3).stroke({ color: '#5d9df0', width: 1.4, alpha: 0.8 })
            if (hasActive || hasAssets) markerLayer.circle(px, py, r + 6).stroke({ color: '#87e4bd', width: 1.4, alpha: 0.9 })
            if (isSelected) markerLayer.circle(px, py, r + 9.5).stroke({ color: '#ffffff', width: 1.6 })
            markerLayer.circle(px, py, r).fill(color)

            // Presence icons on stars hosting orbital starships (emerald chevron) and/or surface units (amber diamond)
            if (clusterShips > 0) {
              const bx = px - r - 7
              const by = py - r - 4
              markerLayer
                .poly([bx, by - 4.5, bx + 4, by + 3.5, bx, by + 1.5, bx - 4, by + 3.5])
                .fill('#87e4bd')
                .stroke({ color: '#07131c', width: 1.2 })
            }
            if (clusterTerrestrial > 0) {
              const bx = px + r + 5
              const by = py - r - 4
              markerLayer
                .poly([bx, by - 4.2, bx + 4.2, by, bx, by + 4.2, bx - 4.2, by])
                .fill('#efc46b')
                .stroke({ color: '#07131c', width: 1.2 })
            }

            const extra = cluster.members.length - 1
            const assetTag =
              hasAssets
                ? ` ${clusterShips > 0 ? `▲${clusterShips}` : ''}${clusterShips > 0 && clusterTerrestrial > 0 ? ' ' : ''}${clusterTerrestrial > 0 ? `◆${clusterTerrestrial}` : ''}`
                : ''
            if (camera.overlays.labels && (showAllLabels || isSelected || sys.isAuthored || hasActive || hasAssets || extra > 0)) {
              const label = getLabel(`sys:${pKey}`, isSelected ? '#ffffff' : hasAssets ? '#e8f7ff' : color)
              label.text = extra > 0 ? `${sys.displayName} +${extra}${assetTag}` : `${sys.displayName}${assetTag}`
              label.position.set(Math.max(4, Math.min(px + r + 9, width - 140)), py - 7)
            }
          }
        } else if (activeSystem && activeSystem.systemId === camera.anchor.systemId) {
          const originKm = camera.anchor.offsetKm
          const positionByLocalId = new Map<string, { x: number; y: number; z: number }>()
          const objByLocalId = new Map<string, (typeof activeSystem.objects)[number]>()

          const displayedTicks = motion.displayedTicks()
          const timeBlend = motion.timeBlendState()
          for (let i = 0; i < activeSystem.objects.length; i++) {
            const obj = activeSystem.objects[i]
            objByLocalId.set(obj.localId, obj)
            const pos = motion.position(cachedShims[i])
            positionByLocalId.set(obj.localId, pos)
          }

          const selectedLocalId =
            selectedRef && 'systemId' in selectedRef && selectedRef.systemId === activeSystem.systemId
              ? selectedRef.kind === 'body'
                ? selectedRef.bodyId
                : selectedRef.kind === 'spacecraft'
                  ? selectedRef.spacecraftId
                  : selectedRef.kind === 'installation'
                    ? selectedRef.installationId
                    : null
              : null
          const trackedLocalId =
            camera.trackedRef && 'systemId' in camera.trackedRef && camera.trackedRef.systemId === activeSystem.systemId
              ? camera.trackedRef.kind === 'body'
                ? camera.trackedRef.bodyId
                : camera.trackedRef.kind === 'spacecraft'
                  ? camera.trackedRef.spacecraftId
                  : camera.trackedRef.kind === 'installation'
                    ? camera.trackedRef.installationId
                    : null
              : null

          // Subtle local grid crosshairs at system origin
          if (camera.overlays.grid) {
            const oPt = projectRelativeKmTo2dCss(subtractVec3(ZERO_VEC3, originKm), kmPerPx, width, height)
            if (oPt.x >= -20 && oPt.x <= width + 20 && oPt.y >= -20 && oPt.y <= height + 20) {
              gridLayer.circle(oPt.x, oPt.y, 4).stroke({ color: '#4c6578', width: 1 })
            }
          }

          // Asteroid / Kuiper belts (abstract orbital bands + zoomed-in procedural floaty rocks)
          if (camera.overlays.belts && activeSystem.belts.length > 0) {
            const starPos = activeSystem.primaryBodyId
              ? positionByLocalId.get(activeSystem.primaryBodyId) ?? ZERO_VEC3
              : ZERO_VEC3
            const starPt = projectRelativeKmTo2dCss(subtractVec3(starPos, originKm), kmPerPx, width, height)
            const halfWindowKm = (Math.max(width, height) * 0.65) * kmPerPx
            for (const belt of activeSystem.belts) {
              const rIn = belt.innerRadiusKm / kmPerPx
              const rOut = belt.outerRadiusKm / kmPerPx
              const icy = belt.kind.toLowerCase().includes('kuiper') || belt.kind.toLowerCase().includes('icy')
              const bandColor = icy ? '#6ba3c7' : '#6c7c8c'
              if (rOut >= 8 && rIn <= Math.max(width, height) * 6) {
                const midR = (rIn + rOut) / 2
                const bandW = Math.max(1.5, Math.min(48, rOut - rIn))
                if (starPt.x + rOut >= -64 && starPt.x - rOut <= width + 64 && starPt.y + rOut >= -64 && starPt.y - rOut <= height + 64) {
                  beltLayer.circle(starPt.x, starPt.y, midR).stroke({ color: bandColor, alpha: 0.2, width: bandW })
                }
              }

              // Procedural floaty rocks fade in cleanly when zoomed in near or inside the belt
              const bandWidthPx = rOut - rIn
              if (bandWidthPx >= 24) {
                const rockFade = Math.min(1, (bandWidthPx - 24) / 70)
                const rocks = sampleVisibleBeltRocks(belt, starPos, originKm, halfWindowKm, 160)
                for (const rock of rocks) {
                  const rPt = projectRelativeKmTo2dCss(
                    { x: rock.xKm - originKm.x, y: rock.yKm - originKm.y, z: 0 },
                    kmPerPx,
                    width,
                    height,
                  )
                  if (rPt.x < -12 || rPt.x > width + 12 || rPt.y < -12 || rPt.y > height + 12) continue
                  const rr = Math.max(1.1, Math.min(4.8, (1.2 + rock.sizeFactor * 1.9) * (0.65 + rockFade * 0.45)))
                  const fillCol = rock.icy ? '#b8d7ea' : '#a8a299'
                  if (rr < 1.8) {
                    beltLayer.circle(rPt.x, rPt.y, rr).fill({ color: fillCol, alpha: 0.65 * rockFade })
                  } else {
                    const c0 = rock.spinRad
                    const pts: number[] = []
                    for (let v = 0; v < 5; v++) {
                      const a = c0 + (v * Math.PI * 2) / 5
                      const lobe = v % 2 === 0 ? rock.aspectX : rock.aspectY
                      pts.push(rPt.x + Math.cos(a) * rr * lobe, rPt.y + Math.sin(a) * rr * lobe)
                    }
                    beltLayer.poly(pts).fill({ color: fillCol, alpha: 0.78 * rockFade })
                  }
                }
              }
            }
          }

          // Orbit guides clipped in float64 before PixiJS Graphics upload (adaptive arc at deep zoom eliminates chord sagitta)
          if (camera.overlays.orbits) {
            const viewRadiusKm = Math.max(1, Math.hypot(width, height) * 0.55 * kmPerPx)
            for (const obj of activeSystem.objects) {
              if (!obj.orbit) continue
              const lod = evaluateBodyLod(toBodyLodInput(obj), activeSystem.primaryBodyId, kmPerPx, selectedLocalId, trackedLocalId)
              if (!lod.orbitVisible) continue
              const parentPos = obj.parentId ? positionByLocalId.get(obj.parentId) ?? ZERO_VEC3 : ZERO_VEC3
              const radiusPx = obj.orbit.semiMajorAxisKm / Math.max(1e-9, kmPerPx)
              let sampled: ReturnType<typeof sampleOrbitKm>
              if (radiusPx <= 600) {
                const rawN = Math.ceil(Math.PI * Math.sqrt(Math.max(1, radiusPx) / 0.5))
                const segs = Math.max(96, Math.min(360, Math.ceil(rawN / 32) * 32))
                const cacheKey = `${activeSystem.systemId}:${obj.localId}:${obj.orbit.semiMajorAxisKm}:${obj.orbit.eccentricity}:${obj.orbit.inclinationRadians}:${segs}`
                const cached = orbitSampleCache.get(cacheKey)
                if (cached) {
                  sampled = cached
                } else {
                  sampled = sampleOrbitKm(obj.orbit, segs)
                  if (orbitSampleCache.size > 512) orbitSampleCache.clear()
                  orbitSampleCache.set(cacheKey, sampled)
                }
              } else {
                const adaptive = sampleOrbitAdaptiveKm(obj.orbit, parentPos, originKm, viewRadiusKm, kmPerPx, true)
                if (!adaptive.visible || adaptive.points.length < 2) continue
                sampled = adaptive.points
              }
              const projected: Vec2[] = sampled.map((pt) =>
                projectRelativeKmTo2dCss(
                  {
                    x: parentPos.x + pt.x - originKm.x,
                    y: parentPos.y + pt.y - originKm.y,
                    z: parentPos.z + pt.z - originKm.z,
                  },
                  kmPerPx,
                  width,
                  height,
                ),
              )
              const strips = clipPolylineToViewport(projected, width, height, 64)
              for (const strip of strips) {
                orbitLayer.moveTo(strip[0].x, strip[0].y)
                for (let i = 1; i < strip.length; i++) orbitLayer.lineTo(strip[i].x, strip[i].y)
              }
              if (strips.length > 0) {
                orbitLayer.stroke({
                  color: obj.localId === selectedLocalId ? '#5e88a8' : '#2e485c',
                  width: obj.localId === selectedLocalId ? 1.4 : 1,
                })
              }
            }
          }

          // Course trajectories & markers (clipped in float64 for deep-zoom stability)
          if (camera.overlays.courses) {
            for (const course of activeSystem.courses) {
              const kind = courseStrokeKind(course)
              const color = courseColor(kind)
              const pts = course.trajectory.points
              if (pts.length >= 2) {
                const projected = pts.map(({ positionKm }) =>
                  projectRelativeKmTo2dCss(subtractVec3(positionKm, originKm), kmPerPx, width, height),
                )
                if (kind === 'preview' || kind === 'committed') {
                  const segs = visibleCourseSegments(projected, width, height)
                  if (segs.length > 0) {
                    animatedCourses.push({ preview: kind === 'preview', segments: segs })
                  }
                }
                if (kind !== 'preview') {
                  const strips = clipPolylineToViewport(projected, width, height, 64)
                  for (const strip of strips) {
                    courseLayer.moveTo(strip[0].x, strip[0].y)
                    for (let i = 1; i < strip.length; i++) courseLayer.lineTo(strip[i].x, strip[i].y)
                  }
                  if (strips.length > 0) {
                    if (kind === 'committed') {
                      courseLayer.stroke({ color: '#245b4c', alpha: 0.7, width: 5, cap: 'round', join: 'round' })
                    }
                    courseLayer.stroke({
                      color,
                      width: kind === 'committed' || kind === 'forecast' ? 2.5 : 1.5,
                      cap: 'round',
                      join: 'round',
                    })
                  }
                }
              }

              if (course.kind === 'forecast') {
                for (const sample of pts) {
                  if (!course.transitionTicks?.has(sample.atTicks)) continue
                  const p = projectRelativeKmTo2dCss(subtractVec3(sample.positionKm, originKm), kmPerPx, width, height)
                  if (p.x >= -24 && p.x <= width + 24 && p.y >= -24 && p.y <= height + 24) {
                    courseLayer.circle(p.x, p.y, 6).stroke({ color, width: 2 })
                  }
                }
                continue
              }

              const dep = pts[0]?.positionKm
              const arr = pts.at(-1)?.positionKm
              if (dep && arr) {
                const d = projectRelativeKmTo2dCss(subtractVec3(dep, originKm), kmPerPx, width, height)
                const a = projectRelativeKmTo2dCss(subtractVec3(arr, originKm), kmPerPx, width, height)
                if (d.x >= -24 && d.x <= width + 24 && d.y >= -24 && d.y <= height + 24) {
                  courseLayer.rect(d.x - 5, d.y - 5, 10, 10).stroke({ color, width: 2 })
                }
                if (a.x >= -30 && a.x <= width + 30 && a.y >= -30 && a.y <= height + 30) {
                  courseLayer
                    .poly([a.x, a.y - 11, a.x + 11, a.y, a.x, a.y + 11, a.x - 11, a.y])
                    .stroke({ color, width: 2 })
                  courseLayer.circle(a.x, a.y, 16).stroke({ color, width: 1 })
                }
              }
            }
          }

          // Visible objects -> procedural/authored planet art sprites (scaled smoothly to true scale) + star-lit day/night terminator
          const rawMarkers: ScreenMarker[] = []
          const objByKey = new Map<string, (typeof activeSystem.objects)[number]>()
          const visualRadiusByKey = new Map<string, number>()
          const starPosKm = activeSystem.primaryBodyId
            ? (positionByLocalId.get(activeSystem.primaryBodyId) ?? ZERO_VEC3)
            : ZERO_VEC3

          for (const obj of activeSystem.objects) {
            const lod = evaluateBodyLod(toBodyLodInput(obj), activeSystem.primaryBodyId, kmPerPx, selectedLocalId, trackedLocalId)
            if (!lod.visible) continue
            const pos = positionByLocalId.get(obj.localId) ?? obj.positionKm
            const rel = subtractVec3(pos, originKm)
            const pt = projectRelativeKmTo2dCss(rel, kmPerPx, width, height)
            const color = mapObjectColor(obj)
            const key = objectRefKey(obj.ref)
            objByKey.set(key, obj)

            const isCelestial =
              obj.kind === 'star' || obj.kind === 'planet' || obj.kind === 'moon' || obj.kind === 'small-body'
            const symbolicR = obj.kind === 'star' ? 11.5 : obj.kind === 'planet' ? 8.5 : obj.kind === 'moon' ? 5.5 : 5
            const visualDiscR = isCelestial && lod.renderTrueScale ? lod.projectedRadiusPx : symbolicR
            visualRadiusByKey.set(key, visualDiscR)

            // Celestial body rendering: shared planet/star art sprite + real-time star-relative day/night terminator
            let spriteDrawn = false
            if (isCelestial) {
              const spritePad = visualDiscR * 2.1 + 16
              const inBounds =
                pt.x + spritePad >= 0 &&
                pt.x - spritePad <= width &&
                pt.y + spritePad >= 0 &&
                pt.y - spritePad <= height
              if (inBounds) {
                if (visualDiscR <= 520) {
                  const artInput: PlanetArtInput = obj.art ?? {
                    id: obj.localId,
                    name: obj.name,
                    kind: obj.kind,
                    systemId: activeSystem.systemId,
                    radiusKm: obj.radiusKm,
                  }
                  const visual = getBodyVisual(key, artInput, camera.overlays.atmospheres)
                  if (visual) {
                    const scale = visualDiscR / PLANET_DISC_RADIUS_PX
                    visual.container.position.set(pt.x, pt.y)
                    visual.container.scale.set(scale)
                    if (obj.kind !== 'star') {
                      const spinRad = visual.tidallyLocked
                        ? (computeStarScreenAngle2d(pos, obj.parentId ? (positionByLocalId.get(obj.parentId) ?? starPosKm) : starPosKm) ?? 0)
                        : -computeDisplayPlanetSpinRadians(displayedTicks, visual.rotationPeriodHours, visual.seed, timeBlend)
                      visual.sprite.rotation = spinRad
                    } else {
                      visual.sprite.rotation = 0
                    }
                    if (visual.shadow) {
                      const sunAngle = computeStarScreenAngle2d(pos, starPosKm)
                      if (sunAngle !== null) {
                        visual.shadow.visible = true
                        visual.shadow.rotation = sunAngle
                      } else {
                        visual.shadow.visible = false
                      }
                    }
                    spriteDrawn = true
                  }
                } else if (lod.renderTrueScale) {
                  // Sample visible planetary horizon limb arc in float64 when rPx is huge (e.g. LEO)
                  const rPx = lod.projectedRadiusPx
                  const distPx = Math.hypot(width / 2 - pt.x, height / 2 - pt.y)
                  if (Math.abs(distPx - rPx) < Math.hypot(width, height) * 1.2) {
                    const baseAngle = Math.atan2(height / 2 - pt.y, width / 2 - pt.x)
                    const halfSpan = Math.min(Math.PI, (Math.hypot(width, height) * 1.1) / rPx)
                    const arcPts: Vec2[] = []
                    for (let i = 0; i <= 48; i++) {
                      const a = baseAngle - halfSpan + (2 * halfSpan * i) / 48
                      arcPts.push({ x: pt.x + Math.cos(a) * rPx, y: pt.y + Math.sin(a) * rPx })
                    }
                    const clipped = clipPolylineToViewport(arcPts, width, height, 64)
                    for (const strip of clipped) {
                      markerLayer.moveTo(strip[0].x, strip[0].y)
                      for (let i = 1; i < strip.length; i++) markerLayer.lineTo(strip[i].x, strip[i].y)
                    }
                    if (clipped.length > 0) markerLayer.stroke({ color, width: 2.2 })
                  }
                }
              }
            }

            if (pt.x < -30 || pt.x > width + 30 || pt.y < -30 || pt.y > height + 30) continue

            const isSelected = key === selectedKey
            const isTracked = key === trackedKey
            rawMarkers.push({
              ref: obj.ref,
              label: obj.name,
              screenX: pt.x,
              screenY: pt.y,
              depth: 0,
              priority: mapObjectPriority(obj.kind) + (isSelected ? 10 : 0) + (isTracked ? 5 : 0),
            })

            if (obj.kind === 'spacecraft') {
              const angle = tacticalHeadingAngle(obj.mapHeading)
              if (angle !== null) {
                const cos = Math.cos(angle)
                const sin = Math.sin(angle)
                const rot = (lx: number, ly: number): [number, number] => [
                  pt.x + lx * cos - ly * sin,
                  pt.y + lx * sin + ly * cos,
                ]
                if (obj.mapThrusting) {
                  const p1 = rot(-4, 4), p2 = rot(4, 4), p3 = rot(0, 17)
                  markerLayer.poly([...p1, ...p2, ...p3]).fill(shipPlumeBlue)
                }
                const h1 = rot(0, -9), h2 = rot(8, 7), h3 = rot(0, 3), h4 = rot(-8, 7)
                markerLayer.poly([...h1, ...h2, ...h3, ...h4]).fill(color)
              } else {
                if (obj.mapThrusting) markerLayer.circle(pt.x, pt.y, 8).stroke({ color: shipPlumeBlue, width: 2 })
                markerLayer.circle(pt.x, pt.y, 4.5).fill(color)
              }
            } else if (obj.kind === 'station') {
              markerLayer.rect(pt.x - 5, pt.y - 5, 10, 10).stroke({ color, width: 2 })
            } else if (!spriteDrawn && !lod.renderTrueScale) {
              const r = obj.kind === 'star' ? 9.5 : obj.kind === 'planet' ? 6.5 : 4.5
              markerLayer.circle(pt.x, pt.y, r).fill({ color, alpha: 0.25 }).stroke({ color, width: 2 })
            }

            if (isCelestial && (obj.terrestrialCount ?? 0) > 0 && visualDiscR < 420) {
              const offset = Math.max(9, visualDiscR * 0.72 + 5)
              const bx = pt.x + offset
              const by = pt.y - offset
              markerLayer
                .poly([bx, by - 4.8, bx + 4.8, by, bx, by + 4.8, bx - 4.8, by])
                .fill('#efc46b')
                .stroke({ color: '#07131c', width: 1.4 })
            }

            if (isSelected) {
              const ringR =
                isCelestial && visualDiscR < 520 ? Math.max(visualDiscR + 5, 16) : 18
              if (ringR < 560) {
                markerLayer.circle(pt.x, pt.y, ringR).stroke({ color: '#ffffff', width: 1.6 })
              }
            }
            if (isTracked) {
              const trackR =
                isCelestial && visualDiscR < 520 ? Math.max(visualDiscR + 9, 21) : 22
              if (trackR < 560) {
                markerLayer.circle(pt.x, pt.y, trackR).stroke({ color: '#69e2f4', width: 1.2, alpha: 0.9 })
              }
            }
          }

          lastMarkers = rawMarkers
          const clusters = clusterScreenMarkers(rawMarkers, 14)
          if (camera.overlays.labels) {
            for (const cluster of clusters) {
              const primaryKey = objectRefKey(cluster.primary.ref)
              const obj = objByKey.get(primaryKey)
              if (!obj) continue
              const pos = positionByLocalId.get(obj.localId) ?? obj.positionKm
              const extra = cluster.members.length - 1
              const color = primaryKey === selectedKey ? '#ffffff' : mapObjectColor(obj)
              const label = getLabel(`obj:${primaryKey}`, color)
              const zHint = Math.abs(pos.z) >= 1_000 ? `\nZ ${(pos.z / 1_000).toFixed(0)}k km` : ''
              const terrBadge = (obj.terrestrialCount ?? 0) > 0 ? ` ◆${obj.terrestrialCount}` : ''
              label.text = extra > 0 ? `${obj.name}${terrBadge} (+${extra})` : `${obj.name}${terrBadge}${zHint}`
              const visualR = visualRadiusByKey.get(primaryKey) ?? 8
              const xOffset = visualR < 260 ? Math.max(14, visualR + 9) : 14
              label.position.set(
                Math.max(4, Math.min(cluster.centerX + xOffset, width - 120)),
                Math.max(4, Math.min(height - 32, obj.kind === 'planet' ? cluster.centerY - 24 : cluster.centerY - 7)),
              )
            }
          }
        }

        paintDashes(now)
        syncAnimation()
        app.render()
      }

      function animate(now: number) {
        animationFrame = 0
        if (!canAnimate()) return
        const moved = motion.step(now)
        const repaintDashes = animatedCourses.length > 0 && now - lastDashPaint >= 38
        if (moved) {
          draw()
        } else if (repaintDashes) {
          paintDashes(now)
          app.render()
        }
        syncAnimation()
      }

      function syncAnimation() {
        if (canAnimate()) {
          if (!animationFrame) animationFrame = requestAnimationFrame(animate)
        } else if (animationFrame) {
          cancelAnimationFrame(animationFrame)
          animationFrame = 0
        }
      }

      const down = (e: PointerEvent) => {
        if (e.button !== 0) return
        app.canvas.setPointerCapture(e.pointerId)
        gesture.down(e.pointerId, e.clientX, e.clientY)
      }

      const move = (e: PointerEvent) => {
        const before = [...pointers.values()]
        const previous = gesture.move(e.pointerId, e.clientX, e.clientY)
        if (!previous || !gesture.dragging) return
        const { camera, systems, activeSystem, onCameraChange } = propsRef.current
        if (pointers.size === 2) {
          const [a, b] = before
          const [c, d] = [...pointers.values()]
          const oldDist = Math.hypot(a.x - b.x, a.y - b.y)
          const newDist = Math.hypot(c.x - d.x, c.y - d.y)
          const rect = app.canvas.getBoundingClientRect()
          let next = camera
          if (oldDist > 0 && newDist > 0) {
            const midX = (a.x + b.x) / 2 - rect.left
            const midY = (a.y + b.y) / 2 - rect.top
            next = zoomCameraAtPoint(
              next,
              next.kmPerCssPixel * (oldDist / newDist),
              midX,
              midY,
              app.screen.width,
              app.screen.height,
              systems,
              activeSystem,
            )
          }
          const panDx = (c.x + d.x - a.x - b.x) / 2
          const panDy = (c.y + d.y - a.y - b.y) / 2
          next = panCamera2d(next, panDx, panDy)
          onCameraChange(next)
        } else if (pointers.size === 1 && !gesture.multiTouch) {
          onCameraChange(panCamera2d(camera, e.clientX - previous.x, e.clientY - previous.y))
        }
      }

      const up = (e: PointerEvent) => {
        if (gesture.up(e.pointerId, e.clientX, e.clientY) && e.button === 0) {
          const rect = app.canvas.getBoundingClientRect()
          const x = e.clientX - rect.left
          const y = e.clientY - rect.top
          const pick = pickMarkersAtPoint(lastMarkers, x, y)
          if (pick.kind === 'single') {
            propsRef.current.onSelect(pick.target.ref)
          } else if (pick.kind === 'ambiguous') {
            propsRef.current.onAmbiguousPick(
              pick.candidates.map((c) => ({ ref: c.ref, label: c.label })),
              pick.screenX,
              pick.screenY,
            )
          }
        }
        if (app.canvas.hasPointerCapture(e.pointerId)) {
          app.canvas.releasePointerCapture(e.pointerId)
        }
      }

      const cancel = (e: Event) => {
        if (e.type === 'lostpointercapture' && !pointers.has((e as PointerEvent).pointerId)) return
        gesture.cancel()
      }

      const wheel = (e: WheelEvent) => {
        e.preventDefault()
        const rect = app.canvas.getBoundingClientRect()
        const factor = Math.exp(wheelPixels(e, element.clientHeight) * 0.0012)
        const { camera, systems, activeSystem, onCameraChange } = propsRef.current
        onCameraChange(
          zoomCameraAtPoint(
            camera,
            camera.kmPerCssPixel * factor,
            e.clientX - rect.left,
            e.clientY - rect.top,
            app.screen.width,
            app.screen.height,
            systems,
            activeSystem,
          ),
        )
      }

      const lost = (e: Event) => {
        e.preventDefault()
        contextLost = true
        syncAnimation()
        setError('2D map graphics context lost. Switch views or reload to recover.')
      }

      app.canvas.addEventListener('pointerdown', down)
      app.canvas.addEventListener('pointermove', move)
      app.canvas.addEventListener('pointerup', up)
      app.canvas.addEventListener('pointercancel', cancel)
      app.canvas.addEventListener('lostpointercapture', cancel)
      window.addEventListener('blur', cancel)
      app.canvas.addEventListener('wheel', wheel, { passive: false })
      app.canvas.addEventListener('webglcontextlost', lost)

      redrawRef.current = draw
      const resize = new ResizeObserver(() => {
        app.resize()
        propsRef.current.onViewportResize?.(app.screen.width, app.screen.height)
        redrawRef.current()
      })
      resize.observe(element)
      const visibility = () => redrawRef.current()
      const intersection = new IntersectionObserver(([entry]) => {
        visibleOnPage = entry.isIntersecting
        redrawRef.current()
      })
      intersection.observe(element)
      document.addEventListener('visibilitychange', visibility)
      reducedMotion.addEventListener('change', visibility)
      const unsubscribeArt = subscribePlanetArtTextures(() => {
        clearBodySprites()
        redrawRef.current()
      })

      propsRef.current.onViewportResize?.(app.screen.width, app.screen.height)
      draw()

      cleanup = () => {
        redrawRef.current = () => {}
        unsubscribeArt()
        clearBodySprites()
        terminatorAtmoTexture?.destroy(true)
        terminatorAtmoTexture = null
        terminatorAirlessTexture?.destroy(true)
        terminatorAirlessTexture = null
        cancelAnimationFrame(animationFrame)
        intersection.disconnect()
        reducedMotion.removeEventListener('change', visibility)
        resize.disconnect()
        document.removeEventListener('visibilitychange', visibility)
        app.canvas.removeEventListener('pointerdown', down)
        app.canvas.removeEventListener('pointermove', move)
        app.canvas.removeEventListener('pointerup', up)
        app.canvas.removeEventListener('pointercancel', cancel)
        app.canvas.removeEventListener('lostpointercapture', cancel)
        window.removeEventListener('blur', cancel)
        app.canvas.removeEventListener('wheel', wheel)
        app.canvas.removeEventListener('webglcontextlost', lost)
        app.destroy({ removeView: true, releaseGlobalResources: false }, { children: true })
      }
    })().catch(() => {
      if (!disposed) setError('2D map graphics unavailable. Try switching to 3D or use the object navigator.')
    })

    return () => {
      disposed = true
      cleanup()
    }
  }, [])

  return (
    <div className="multiscale-canvas-host" ref={hostRef}>
      {error && (
        <p className="map-error" role="alert">
          {error}
        </p>
      )}
    </div>
  )
}
