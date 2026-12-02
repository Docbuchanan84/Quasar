import { useEffect, useRef, useState } from 'react'
import { Application, Container, Graphics, GraphicsPath, Text } from 'pixi.js'
import { MapGesture, wheelPixels } from './mapGestures'
import { courseColor, objectColor, type LabObject, type MapProps } from './lab'
import { MapMotion } from './mapMotion'
import { focusRadius, mapScale, orbitPath, showObject } from './mapCoordinates'
import MapScaleBar from './MapScaleBar'
import { shipPlumeBlue, tacticalHeadingAngle } from './shipMapMarker'
import { committedHighlight, committedPattern, courseDashPaths, courseStrokeKind, previewPattern, visibleCourseSegments } from './courseStrokes'

function coursePath(paths: { x: number; y: number }[][]) {
  const path = new GraphicsPath()
  for (const points of paths) {
    path.moveTo(points[0].x, points[0].y)
    for (const { x, y } of points.slice(1)) path.lineTo(x, y)
  }
  return path
}

export default function SystemMap(props: MapProps) {
  const host = useRef<HTMLDivElement>(null)
  const current = useRef(props)
  const controls = useRef<(action: string) => void>(() => {})
  const redraw = useRef<() => void>(() => {})
  const [error, setError] = useState('')
  const [kilometresPerPixel, setKilometresPerPixel] = useState(0)
  useEffect(() => {
    current.current = props
    redraw.current()
  }, [props])
  useEffect(() => {
    const element = host.current!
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
        // An older StrictMode/lazy initialization can finish after its replacement.
        // Boolean true also releases Pixi's global pools, invalidating the active map's batches.
        app.destroy({ removeView: true, releaseGlobalResources: false }, { children: true })
        return
      }
      element.appendChild(app.canvas)
      app.stop()
      app.canvas.setAttribute(
        'aria-label',
        'Tactical system map. Drag to pan, pinch to zoom. Select objects here or in the object list.',
      )
      const scene = new Container()
      app.stage.addChild(scene)
      let zoom = 100,
        panX = 0,
        panY = 0
      let lastZoom = 0
      let focusedId: string | null = null
      let origin = { x: 0, y: 0, z: 0 }
      const guides = new Container()
      const fixedGuides = new Graphics()
      guides.addChild(fixedGuides)
      const orbitGuides = new Map<string, { shape: Graphics; geometry: string; parent?: LabObject }>()
      const lines = new Graphics()
      const motionLines = new Graphics()
      const courseMarkers = new Graphics()
      scene.addChild(guides, lines, motionLines, courseMarkers)
      const symbols = new Map<string, {
        marker: Graphics; label: Text; kind: string; selected: boolean; shown: boolean
        hasHeading: boolean; thrusting: boolean
      }>()
      const motion = new MapMotion()
      let courseOrigin = origin
      let dashX = 0, dashY = 0
      const gesture = new MapGesture()
      const pointers = gesture.pointers
      const clampZoom = (value: number) => Math.max(.008, Math.min(20000, value))
      // Keep the world point beneath the cursor/finger midpoint stationary.
      const zoomAt = (value: number, clientX: number, clientY: number) => {
        const rect = app.canvas.getBoundingClientRect()
        const x = clientX - rect.left - app.screen.width / 2
        const y = clientY - rect.top - app.screen.height / 2
        const ratio = clampZoom(value) / zoom
        panX = x - (x - panX) * ratio
        panY = y - (y - panY) * ratio
        zoom = clampZoom(value)
      }
      const screen = (x: number, y: number) => ({
        x: app.screen.width / 2 + panX + (x - origin.x) * mapScale * zoom,
        y: app.screen.height / 2 + panY - (y - origin.y) * mapScale * zoom,
      })
      const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')
      let visibleOnPage = true
      let contextLost = false
      let animationFrame = 0
      let lastPaint = -Infinity
      let animatedCourses: {
        preview: boolean
        points: { x: number; y: number }[]
        segments?: ReturnType<typeof visibleCourseSegments>
      }[] = []
      let visibleDashes = false
      const canDraw = () => !document.hidden && visibleOnPage && !contextLost
      const canAnimate = () => canDraw() && !reducedMotion.matches
        && (motion.moving || visibleDashes)
      function paintMotion(now: number) {
        lastPaint = now
        visibleDashes = false
        const shifted = lines.x !== dashX || lines.y !== dashY
        dashX = lines.x
        dashY = lines.y
        motionLines.clear()
        motionLines.position.set(0, 0)
        for (const course of animatedCourses) {
          const { preview, points } = course
          if (!preview && reducedMotion.matches) continue
          if (shifted || !course.segments) {
            const projected = dashX || dashY ? points.map(({ x, y }) => ({ x: x + dashX, y: y + dashY })) : points
            course.segments = visibleCourseSegments(projected, app.screen.width, app.screen.height)
          }
          const { segments } = course
          if (!segments.length) continue
          visibleDashes = true
          const pattern = preview ? previewPattern : committedPattern
          const offset = reducedMotion.matches ? 0 : (now / 1000 * pattern.speed) % (pattern.length + pattern.gap)
          const dashes = courseDashPaths(segments, pattern.length, pattern.gap, offset)
          if (!dashes.length) continue
          const path = coursePath(dashes)
          if (preview) motionLines.path(path).stroke({ color: '#624922', alpha: .65, width: 4.5, cap: 'round', join: 'round' })
          motionLines.path(path).stroke({
            color: preview ? courseColor('preview') : committedHighlight,
            alpha: preview ? 1 : .8,
            width: preview ? 2.2 : 1.7,
            cap: 'round',
            join: 'round',
          })
        }
      }
      function followFocus() {
        const focused = current.current.objects.find((object) => object.id === focusedId)
        if (focused) origin = { ...motion.position(focused) }
      }
      function positionScene() {
        const x = (courseOrigin.x - origin.x) * mapScale * zoom,
          y = (origin.y - courseOrigin.y) * mapScale * zoom
        lines.position.set(x, y)
        courseMarkers.position.set(x, y)
        motionLines.position.set(x - dashX, y - dashY)
        if (guides.visible) {
          const fixed = screen(0, 0)
          fixedGuides.position.set(fixed.x, fixed.y)
          for (const { shape, parent } of orbitGuides.values()) {
            if (!shape.visible) continue
            const position = parent && motion.position(parent)
            const p = screen(position?.x ?? 0, position?.y ?? 0)
            shape.position.set(p.x, p.y)
          }
        }
        for (const object of current.current.objects) {
          const symbol = symbols.get(object.id)
          if (!symbol) continue
          const { marker, label, shown } = symbol
          const position = motion.position(object)
          const p = screen(position.x, position.y)
          marker.position.set(p.x, p.y)
          marker.visible = shown && p.x >= -25 && p.y >= -25 &&
            p.x <= app.screen.width + 25 && p.y <= app.screen.height + 25
          label.visible = marker.visible
          if (!marker.visible) continue
          label.text = `${object.name}\nZ ${(position.z / 1000).toFixed(0)}k km`
          label.position.set(
            Math.max(4, Math.min(p.x + 15, app.screen.width - 115)),
            object.kind === 'planet' ? p.y - 40 : p.y + 16,
          )
        }
      }
      function animate(now: number) {
        animationFrame = 0
        if (!canAnimate()) return
        const moved = motion.step(now)
        if (moved) {
          followFocus()
          positionScene()
        }
        const repaintDashes = animatedCourses.length > 0
          && (now - lastPaint >= 38 || (moved && !motion.moving))
        if (repaintDashes) paintMotion(now)
        if (moved || repaintDashes) app.render()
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
      let catalogueRoot: string | undefined
      function draw() {
        const { objects, selectedId, courses, references, advancing, elapsedTicks } = current.current
        const now = performance.now()
        const allowed = canDraw() && !reducedMotion.matches
        motion.sync(objects, elapsedTicks, advancing && allowed, now)
        if (!canDraw()) {
          syncAnimation()
          return
        }
        const root = objects.find((o) => o.kind === 'star')?.id
        if (root !== catalogueRoot) {
          catalogueRoot = root
          controls.current('reset')
          return
        }
        followFocus()
        courseOrigin = origin
        if (zoom !== lastZoom) {
          lastZoom = zoom
          setKilometresPerPixel(1 / (mapScale * zoom))
        }
        const span = Math.min(app.screen.width, app.screen.height) / (mapScale * zoom)
        const visible = (object: LabObject) => showObject(object, selectedId, focusedId, span)
        const byId = new Map(objects.map((object) => [object.id, object]))
        lines.clear()
        courseMarkers.clear()
        animatedCourses = []
        guides.visible = references
        for (const [id, { shape }] of orbitGuides) {
          if (byId.has(id)) continue
          shape.destroy()
          orbitGuides.delete(id)
        }
        if (references) {
          fixedGuides.clear()
          if (!objects.some((o) => o.orbit)) for (let n = -6; n <= 6; n++) {
            const spacing = 1e6 * mapScale * zoom
            fixedGuides
              .moveTo(n * spacing, 6 * spacing)
              .lineTo(n * spacing, -6 * spacing)
              .moveTo(-6 * spacing, -n * spacing)
              .lineTo(6 * spacing, -n * spacing)
              .stroke({ color: '#203443', width: 1 })
          }
          fixedGuides.circle(0, 0, 3).stroke({ color: '#526778' })
          for (const object of objects) {
            let guide = orbitGuides.get(object.id)
            if ((!object.orbit && object.kind !== 'planet') || !visible(object)) {
              if (guide) guide.shape.visible = false
              continue
            }
            if (!guide) {
              guide = { shape: new Graphics(), geometry: '' }
              orbitGuides.set(object.id, guide)
              guides.addChild(guide.shape)
            }
            guide.shape.visible = true
            guide.parent = object.parentId ? byId.get(object.parentId) : undefined
            const geometry = `${zoom}:${JSON.stringify(object.orbit ?? object.position)}`
            if (guide.geometry === geometry) continue
            guide.geometry = geometry
            guide.shape.clear()
            const path = orbitPath(object)
            if (!path.length) continue
            for (const [i, point] of path.entries()) {
              const x = point.x * mapScale * zoom, y = -point.y * mapScale * zoom
              if (i === 0) guide.shape.moveTo(x, y)
              else guide.shape.lineTo(x, y)
            }
            guide.shape.stroke({ color: '#345065', width: 1 })
          }
        }
        for (const course of courses) {
          const kind = courseStrokeKind(course)
          const color = courseColor(kind)
          const points = course.trajectory.points
          if (points.length >= 2) {
            const projected = points.map(({ positionKm }) => screen(positionKm.x, positionKm.y))
            if (kind === 'preview' || kind === 'committed')
              animatedCourses.push({ preview: kind === 'preview', points: projected })
            if (kind !== 'preview') {
              const path = coursePath([projected])
              if (kind === 'committed') lines.path(path).stroke({ color: '#245b4c', alpha: .7, width: 5, cap: 'round', join: 'round' })
              lines.path(path).stroke({ color, width: kind === 'committed' || kind === 'forecast' ? 2.5 : 1.5, cap: 'round', join: 'round' })
            }
          }
          if (course.kind === 'forecast') {
            for (const sample of points) {
              if (!course.transitionTicks?.has(sample.atTicks)) continue
              const p = screen(sample.positionKm.x, sample.positionKm.y)
              courseMarkers.circle(p.x, p.y, 6).stroke({ color, width: 2 })
            }
            continue
          }
          const encounter = points.find((sample) => sample.atTicks === course.trajectory.flyby?.atTicks)
          if (encounter) {
            const p = screen(encounter.positionKm.x, encounter.positionKm.y)
            courseMarkers.circle(p.x, p.y, 9).stroke({ color, width: 2 })
          }
          const departure = points[0]?.positionKm,
            arrival = points.at(-1)?.positionKm
          if (departure && arrival) {
            const d = screen(departure.x, departure.y),
              a = screen(arrival.x, arrival.y)
            courseMarkers.rect(d.x - 5, d.y - 5, 10, 10).stroke({ color, width: 2 })
            courseMarkers
              .poly([
                a.x,
                a.y - 12,
                a.x + 12,
                a.y,
                a.x,
                a.y + 12,
                a.x - 12,
                a.y,
              ])
              .stroke({ color, width: 2 })
            courseMarkers.circle(a.x, a.y, 18).stroke({ color, width: 1 })
          }
        }
        for (const [id, symbol] of symbols) {
          if (!byId.has(id)) {
            symbol.marker.destroy()
            symbol.label.destroy()
            symbols.delete(id)
          }
        }
        for (const object of objects) {
          const color = objectColor(object.kind)
          let symbol = symbols.get(object.id)
          if (!symbol) {
            symbol = {
              marker: new Graphics(),
              label: new Text({
                text: '',
                style: {
                  fontFamily: 'monospace',
                  fontSize: 11,
                  fill: color,
                  lineHeight: 15,
                },
              }),
              kind: '',
              selected: false,
              shown: false,
              hasHeading: false,
              thrusting: false,
            }
            symbols.set(object.id, symbol)
            scene.addChild(symbol.marker, symbol.label)
          }
          const selected = object.id === selectedId
          const spacecraft = object.kind === 'spacecraft'
          const angle = spacecraft ? tacticalHeadingAngle(object.mapHeading) : null
          const hasHeading = angle !== null
          const thrusting = spacecraft && object.mapThrusting === true
          const { marker, label } = symbol
          symbol.shown = visible(object)
          marker.rotation = angle ?? 0
          if (symbol.kind === object.kind && symbol.selected === selected
              && symbol.hasHeading === hasHeading && symbol.thrusting === thrusting) continue
          symbol.kind = object.kind
          symbol.selected = selected
          symbol.hasHeading = hasHeading
          symbol.thrusting = thrusting
          label.style.fill = color
          marker.clear()
          if (spacecraft) {
            if (hasHeading) {
              if (thrusting) {
                marker.poly([-4, 4, 4, 4, 0, 17]).fill(shipPlumeBlue)
                marker.poly([-1.8, 4, 1.8, 4, 0, 11]).fill('#9ee8ff')
              }
              marker.poly([0, -9, 8, 7, 0, 3, -8, 7]).fill(color)
            } else {
              if (thrusting) marker.circle(0, 0, 8).stroke({ color: shipPlumeBlue, width: 2 })
              marker.circle(0, 0, 4).fill(color)
            }
          } else if (object.kind === 'station')
            marker.rect(-5, -5, 10, 10).stroke({ color, width: 2 })
          else
            marker.circle(0, 0, object.kind === 'star' ? 10 : 7)
              .stroke({ color, width: 2 })
              .fill({ color, alpha: 0.2 })
          if (selected)
            marker.circle(0, 0, 18).stroke({ color: '#ffffff', width: 1.5 })
        }
        positionScene()
        paintMotion(now)
        syncAnimation()
        app.render()
      }
      controls.current = (action) => {
        if (action === 'reset') {
          focusedId = null
          origin = { x: 0, y: 0, z: 0 }
          zoom = current.current.objects.some((o) => o.orbit)
            ? clampZoom(Math.min(element.clientWidth, element.clientHeight) / 10000)
            : Math.min(element.clientWidth / 6, 110)
          panX = panY = 0
        } else if (action === 'focus') {
          const selected = current.current.objects.find((o) => o.id === current.current.selectedId)
          if (selected) {
            focusedId = selected.id
            panX = panY = 0
            zoom = clampZoom(Math.min(element.clientWidth, element.clientHeight) /
              (2.4 * mapScale * focusRadius(current.current.objects, selected.id)))
          }
        } else if (action === 'in') zoom = clampZoom(zoom * 1.3)
        else if (action === 'out') zoom = clampZoom(zoom / 1.3)
        draw()
      }
      controls.current('reset')
      const down = (e: PointerEvent) => {
        if (e.button !== 0) return
        app.canvas.setPointerCapture(e.pointerId)
        gesture.down(e.pointerId, e.clientX, e.clientY)
      }
      const move = (e: PointerEvent) => {
        const before = [...pointers.values()]
        const previous = gesture.move(e.pointerId, e.clientX, e.clientY)
        if (!previous || !gesture.dragging) return
        focusedId = null
        if (pointers.size === 2) {
          const [a, b] = before,
            [c, d] = [...pointers.values()]
          const oldDistance = Math.hypot(a.x - b.x, a.y - b.y)
          const distance = Math.hypot(c.x - d.x, c.y - d.y)
          if (oldDistance > 0 && distance > 0)
            zoomAt(
              (zoom * distance) / oldDistance,
              (a.x + b.x) / 2,
              (a.y + b.y) / 2,
            )
          panX += (c.x + d.x - a.x - b.x) / 2
          panY += (c.y + d.y - a.y - b.y) / 2
        } else if (pointers.size === 1 && !gesture.multiTouch) {
          panX += e.clientX - previous.x
          panY += e.clientY - previous.y
        }
        draw()
      }
      const up = (e: PointerEvent) => {
        if (gesture.up(e.pointerId, e.clientX, e.clientY) && e.button === 0) {
          const rect = app.canvas.getBoundingClientRect(),
            x = e.clientX - rect.left,
            y = e.clientY - rect.top
          let nearest: string | null = null,
            distance = 28
          for (const object of current.current.objects) {
            const marker = symbols.get(object.id)?.marker
            if (!marker?.visible) continue
            const d = Math.hypot(x - marker.x, y - marker.y)
            if (d < distance) {
              nearest = object.id
              distance = d
            }
          }
          if (nearest) current.current.onSelect(nearest)
        }
        if (app.canvas.hasPointerCapture(e.pointerId))
          app.canvas.releasePointerCapture(e.pointerId)
      }
      const cancel = (e: Event) => {
        if (
          e.type === 'lostpointercapture' &&
          !pointers.has((e as PointerEvent).pointerId)
        )
          return
        gesture.cancel()
      }
      const wheel = (e: WheelEvent) => {
        e.preventDefault()
        zoomAt(
          zoom * Math.exp(-wheelPixels(e, element.clientHeight) * 0.001),
          e.clientX,
          e.clientY,
        )
        draw()
      }
      const lost = (e: Event) => {
        e.preventDefault()
        contextLost = true
        syncAnimation()
        setError('Map graphics context lost. Switch views to reload.')
      }
      app.canvas.addEventListener('pointerdown', down)
      app.canvas.addEventListener('pointermove', move)
      app.canvas.addEventListener('pointerup', up)
      app.canvas.addEventListener('pointercancel', cancel)
      app.canvas.addEventListener('lostpointercapture', cancel)
      window.addEventListener('blur', cancel)
      app.canvas.addEventListener('wheel', wheel, { passive: false })
      app.canvas.addEventListener('webglcontextlost', lost)
      redraw.current = draw
      const resize = new ResizeObserver(() => {
        app.resize()
        redraw.current()
      })
      resize.observe(element)
      const visibility = () => redraw.current()
      const intersection = new IntersectionObserver(([entry]) => {
        visibleOnPage = entry.isIntersecting
        redraw.current()
      })
      intersection.observe(element)
      document.addEventListener('visibilitychange', visibility)
      reducedMotion.addEventListener('change', visibility)
      cleanup = () => {
        redraw.current = () => {}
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
      redraw.current()
    })().catch(() => {
      if (!disposed)
        setError('2D graphics unavailable. Use the object list or try 3D.')
    })
    return () => {
      disposed = true
      cleanup()
    }
  }, [])
  return (
    <>
      <div className="map-canvas" ref={host} />
      {error && (
        <p className="map-error" role="alert">
          {error}
        </p>
      )}
      <p className="map-gestures">
        Drag or swipe to pan · wheel or pinch to zoom
      </p>
      <div className="map-hud">
        {!error && <MapScaleBar kilometresPerPixel={kilometresPerPixel} />}
        <div className="camera-controls" aria-label="2D camera controls">
          {[
            ['in', '+'],
            ['out', '−'],
            ['reset', 'Reset View'],
            ['focus', 'Focus Selected'],
          ].map(([action, label]) => (
            <button
              key={action}
              aria-label={
                action === 'reset' || action === 'focus'
                  ? label
                  : action === 'in'
                    ? 'Zoom in'
                    : 'Zoom out'
              }
              onClick={() => controls.current(action)}
            >
              {label}
            </button>
          ))}
        </div>
      </div>
    </>
  )
}
