import { useEffect, useRef, useState } from 'react'
import { Engine } from '@babylonjs/core/Engines/engine'
import { Scene } from '@babylonjs/core/scene'
import { Vector2, Vector3, Color3, Color4, Matrix, Quaternion } from '@babylonjs/core/Maths/math'
import { MeshBuilder } from '@babylonjs/core/Meshes/meshBuilder'
import { TransformNode } from '@babylonjs/core/Meshes/transformNode'
import { GreasedLineMesh } from '@babylonjs/core/Meshes/GreasedLine/greasedLineMesh'
import { GreasedLineSimpleMaterial } from '@babylonjs/core/Materials/GreasedLine/greasedLineSimpleMaterial'
import { StandardMaterial } from '@babylonjs/core/Materials/standardMaterial'
import type { Mesh } from '@babylonjs/core/Meshes/mesh'
import type { LinesMesh } from '@babylonjs/core/Meshes/linesMesh'
import '@babylonjs/core/Culling/ray'
import { MapGesture } from './mapGestures'
import {
  createSpaceCamera,
  frameCamera,
  scaleCameraPan,
  stopCamera,
} from './spaceCamera'
import {
  courseColor,
  objectColor,
  type CourseLayer,
  type LabObject,
  type MapProps,
  type Position,
} from './lab'
import { focusRadius, mapScale, orbitPath, showObject, toMapPosition } from './mapCoordinates'
import { MapMotion } from './mapMotion'
import MapScaleBar from './MapScaleBar'
import { shipPlumeBlue } from './shipMapMarker'
import { committedHighlight, committedPattern, courseStrokeKind, previewPattern, projectedDashCount } from './courseStrokes'

const shipHullHeight = 0.2
const shipHullWidth = 0.12
const shipPlumeLength = 0.18

export default function SpaceMap(props: MapProps) {
  const host = useRef<HTMLDivElement>(null),
    current = useRef(props)
  const controls = useRef<(action: string) => void>(() => {})
  const [error, setError] = useState('')
  const [kilometresPerPixel, setKilometresPerPixel] = useState(0)
  useEffect(() => {
    current.current = props
  }, [props])
  useEffect(() => {
    const element = host.current!,
      canvas = document.createElement('canvas')
    element.appendChild(canvas)
    canvas.setAttribute(
      'aria-label',
      'Three-dimensional system map. Drag to orbit; right, middle, or Ctrl-drag to pan. Touch: one finger orbits, two pan; pinch or wheel zooms.',
    )
    let cleanup = () => {}
    try {
      const engine = new Engine(canvas, true, {
        preserveDrawingBuffer: false,
        stencil: true,
      })
      // Keep one backing pixel per CSS pixel on phones as well as desktop.
      engine.setHardwareScalingLevel(1)
      const scene = new Scene(engine)
      scene.useRightHandedSystem = true
      scene.clearColor = new Color4(0.035, 0.075, 0.11, 1)
      const gesture = new MapGesture()
      const camera = createSpaceCamera(scene, gesture)
      let focusedId: string | null = null
      let origin = Vector3.Zero()
      const configureRange = () => {
        const solar = current.current.objects.some((o) => o.orbit)
        camera.lowerRadiusLimit = solar ? .015 : .4
        camera.upperRadiusLimit = solar ? 30000 : 30
        camera.minZ = solar ? .0001 : .01
        camera.maxZ = solar ? 50000 : 10000
        return solar
      }
      const down = (e: PointerEvent) => {
        if (e.button > 2) return
        gesture.down(e.pointerId, e.clientX, e.clientY)
        if (gesture.multiTouch || e.button !== 0 || e.ctrlKey) focusedId = null
        // Switching to two fingers must not retain one-finger orbit momentum.
        stopCamera(camera)
      }
      const move = (e: PointerEvent) => {
        gesture.move(e.pointerId, e.clientX, e.clientY)
        scaleCameraPan(camera, element.clientHeight)
      }
      const up = (e: PointerEvent) => {
        if (gesture.up(e.pointerId, e.clientX, e.clientY) && e.button === 0) {
          const rect = canvas.getBoundingClientRect()
          const pick = scene.pick(e.clientX - rect.left, e.clientY - rect.top)
          const id = pick?.pickedMesh?.metadata?.objectId
          if (id) current.current.onSelect(id)
        }
        if (gesture.multiTouch) stopCamera(camera)
      }
      const cancel = (e: Event) => {
        if (
          e.type === 'lostpointercapture' &&
          !gesture.pointers.has((e as PointerEvent).pointerId)
        )
          return
        gesture.cancel()
        stopCamera(camera)
      }
      const contextMenu = (e: Event) => e.preventDefault()
      // Capture tracks intent before Babylon consumes input; Babylon still moves the camera.
      canvas.addEventListener('pointerdown', down, true)
      canvas.addEventListener('pointermove', move, true)
      canvas.addEventListener('pointerup', up, true)
      canvas.addEventListener('pointercancel', cancel, true)
      canvas.addEventListener('lostpointercapture', cancel)
      canvas.addEventListener('contextmenu', contextMenu)
      window.addEventListener('blur', cancel)
      camera.attachControl(canvas, false)
      const meshes = new Map<string, Mesh>(),
        labels = new Map<string, HTMLSpanElement>()
      const shipMarkers = new Map<string, { plume: Mesh; dot: Mesh }>()
      const heading = Vector3.Zero()
      const plumeMaterial = new StandardMaterial('spacecraft-plume', scene)
      plumeMaterial.emissiveColor = Color3.FromHexString(shipPlumeBlue)
      plumeMaterial.disableLighting = true
      const motion = new MapMotion()
      const discardMotion = () => {
        const { objects, elapsedTicks } = current.current
        motion.sync(objects, elapsedTicks, false, performance.now())
      }
      const setPoint = (point: Vector3, position: Position) => point.set(
        position.x * mapScale - origin.x,
        position.y * mapScale - origin.y,
        position.z * mapScale - origin.z,
      )
      const syncShipHeading = (object: LabObject, mesh: Mesh) => {
        const marker = shipMarkers.get(object.id)
        if (!marker) return
        const direction = object.mapHeading
        const length = direction ? Math.hypot(direction.x, direction.y, direction.z) : 0
        const facing = !!direction && Number.isFinite(length) && length > 0
        mesh.isVisible = facing
        marker.dot.isVisible = !facing
        marker.plume.setEnabled(facing && object.mapThrusting === true)
        if (facing) {
          heading.set(direction.x, direction.y, direction.z).normalizeFromLength(length)
          // Babylon's cone points along local +Y. Rotate it in Quasar's world XYZ,
          // so camera orbit and an end-on view preserve the physical direction.
          Quaternion.FromUnitVectorsToRef(Vector3.UpReadOnly, heading, mesh.rotationQuaternion!)
        }
      }
      const syncObjects = (objects: MapProps['objects']) => {
        const ids = new Set(objects.map((o) => o.id))
        for (const [id, mesh] of meshes) {
          if (!ids.has(id)) {
            mesh.material?.dispose()
            mesh.dispose()
            meshes.delete(id)
            shipMarkers.delete(id)
            labels.get(id)?.remove()
            labels.delete(id)
          }
        }
        for (const object of objects) {
          const existing = meshes.get(object.id)
          if (existing) {
            syncShipHeading(object, existing)
            labels.get(object.id)!.textContent = object.name
            continue
          }
          const mesh =
            object.kind === 'spacecraft'
              ? MeshBuilder.CreateCylinder(
                  object.id,
                  {
                    diameterTop: 0,
                    diameterBottom: shipHullWidth,
                    height: shipHullHeight,
                    tessellation: 4,
                  },
                  scene,
                )
              : object.kind === 'station'
                ? MeshBuilder.CreateBox(object.id, { size: .12 }, scene)
                : MeshBuilder.CreateSphere(
                  object.id,
                  {
                    diameter: object.kind === 'star' ? 0.22 : 0.15,
                    segments: 12,
                  },
                  scene,
                )
          const material = new StandardMaterial(`${object.id}-symbol`, scene)
          material.emissiveColor = Color3.FromHexString(
            objectColor(object),
          )
          material.disableLighting = true
          mesh.material = material
          mesh.metadata = { objectId: object.id }
          meshes.set(object.id, mesh)
          if (object.kind === 'spacecraft') {
            mesh.rotationQuaternion = Quaternion.Identity()
            const plume = MeshBuilder.CreateCylinder(`${object.id}-plume`, {
              diameterTop: 0, diameterBottom: shipHullWidth * 1.2,
              height: shipPlumeLength, tessellation: 6,
            }, scene)
            plume.parent = mesh
            plume.rotation.x = Math.PI
            plume.position.y = -(shipHullHeight + shipPlumeLength) / 2
            plume.material = plumeMaterial
            plume.isPickable = false

            // An absent heading uses a centered pickable dot, without inventing a nose direction.
            const dot = MeshBuilder.CreateSphere(`${object.id}-direction-unavailable`, {
              diameter: shipHullWidth, segments: 8,
            }, scene)
            dot.parent = mesh
            dot.material = material
            dot.metadata = mesh.metadata
            shipMarkers.set(object.id, { plume, dot })
            syncShipHeading(object, mesh)
          }
          // Screen-space labels remain legible on phones without a GUI package or texture per name.
          const label = document.createElement('span')
          label.className = 'space-label'
          label.textContent = object.name
          label.style.color = objectColor(object)
          label.setAttribute('aria-hidden', 'true')
          element.appendChild(label)
          labels.set(object.id, label)
        }
      }
      syncObjects(current.current.objects)
      let lastObjects = current.current.objects
      let byId = new Map(lastObjects.map((object) => [object.id, object]))
      const guides = new Map<string, LinesMesh>()
      let lastGuideCatalogue = ''
      const syncGuides = (objects: MapProps['objects']) => {
        const key = JSON.stringify(objects.map((o) => [o.id, o.orbit]))
        if (key === lastGuideCatalogue) return
        lastGuideCatalogue = key
        for (const guide of guides.values()) guide.dispose()
        guides.clear()
        for (const object of objects) {
          const points = orbitPath(object).map((p) => new Vector3(p.x * mapScale, p.y * mapScale, p.z * mapScale))
          if (!points.length) continue
          const guide = MeshBuilder.CreateLines(`${object.id}-orbit`, { points }, scene)
          guide.color = Color3.FromHexString('#345065')
          guide.isPickable = false
          guides.set(object.id, guide)
        }
      }
      syncGuides(lastObjects)
      const routeRoot = new TransformNode('course-layers', scene)
      const routeOrigin = Vector3.Zero()
      let rebaseRoutes = false
      let routes: Mesh[] = []
      // Reuse material/shader instances as moving forecasts replace their sampled points.
      const routeMaterials = new Map<string, GreasedLineSimpleMaterial>()
      let routePatterns: { mesh: Mesh; material: GreasedLineSimpleMaterial; length: number; preview: boolean }[] = []
      let routeResolution = new Vector2()
      let visibleOnPage = true
      const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')
      const intersection = new IntersectionObserver(([entry]) => {
        visibleOnPage = entry.isIntersecting
        if (!visibleOnPage) discardMotion()
      })
      intersection.observe(element)
      let lastCourses: CourseLayer[] | null = null
      let lastLabelObjects: MapProps['objects'] | null = null
      let lastLabelSelection: string | undefined
      let lastLabelFocus: string | null = null
      let lastView = -1,
        lastProjection = -1
      let lastWidth = 0,
        lastHeight = 0
      let lastKilometresPerPixel = 0
      controls.current = (action) => {
        if (action === 'reset') {
          focusedId = null
          rebaseRoutes = true
          origin = Vector3.Zero()
          frameCamera(camera, Vector3.Zero(), true)
          if (configureRange()) camera.radius = 5400 / Math.tan(camera.fov / 2) *
            Math.max(1, element.clientHeight / Math.max(1, element.clientWidth))
        } else if (action === 'focus') {
          const selected = current.current.objects.find(
            (o) => o.id === current.current.selectedId,
          )
          if (selected) {
            focusedId = selected.id
            rebaseRoutes = true
            const p = toMapPosition(motion.position(selected))
            origin = new Vector3(p.x, p.y, p.z)
            frameCamera(camera, Vector3.Zero())
            if (configureRange()) camera.radius = Math.min(camera.upperRadiusLimit!,
              Math.max(camera.lowerRadiusLimit!, focusRadius(current.current.objects, selected.id) *
              mapScale * 1.2 / Math.tan(camera.fov / 2) *
              Math.max(1, element.clientHeight / Math.max(1, element.clientWidth))))
          }
        } else if (action === 'in' || action === 'out') {
          stopCamera(camera)
          camera.radius = Math.max(
            camera.lowerRadiusLimit!,
            Math.min(
              camera.upperRadiusLimit!,
              camera.radius * (action === 'in' ? 0.8 : 1.25),
            ),
          )
        }
      }
      controls.current('reset')
      const render = () => {
        if (document.hidden) return
        const { objects, selectedId, courses, references, advancing, elapsedTicks } = current.current
        const now = performance.now()
        const animatePaths = !reducedMotion.matches && visibleOnPage
        motion.sync(objects, elapsedTicks, advancing && animatePaths, now)
        const positionsChanged = motion.step(now)
        const objectsChanged = objects !== lastObjects
        if (objectsChanged) {
          syncObjects(objects)
          syncGuides(objects)
          byId = new Map(objects.map((object) => [object.id, object]))
          if (objects.find((o) => o.kind === 'star')?.id !== lastObjects.find((o) => o.kind === 'star')?.id)
            controls.current('reset')
          lastObjects = objects
        }
        const focused = focusedId ? byId.get(focusedId) : undefined
        // Follow a moving focused object without changing orbit angles or zoom.
        // Pan/two-finger navigation releases follow; selection never moves the view.
        if (focused) {
          const p = toMapPosition(motion.position(focused))
          origin.set(p.x, p.y, p.z)
          camera.target.setAll(0)
        }
        const span = camera.radius * Math.tan(camera.fov / 2) * 2 / mapScale
        const visible = (object: MapProps['objects'][number]) => showObject(object, selectedId, focusedId, span)
        const height = element.clientHeight
        scaleCameraPan(camera, height)
        for (const object of objects) {
          const mesh = meshes.get(object.id)!
          setPoint(mesh.position, motion.position(object))
          mesh.setEnabled(visible(object))
          const selected = object.id === selectedId
          mesh.showBoundingBox = selected && mesh.isVisible
          const shipDot = shipMarkers.get(object.id)?.dot
          if (shipDot) shipDot.showBoundingBox = selected && shipDot.isVisible
          // Maintain readable symbols as the camera moves; sizes are presentation only.
          const size = Math.max(
            0.001,
            ((Vector3.Distance(camera.position, mesh.position) / 8) * 600) /
              height,
          )
          mesh.scaling.setAll(size)
        }
        for (const object of objects) {
          const guide = guides.get(object.id)
          if (!guide) continue
          const parent = object.parentId ? byId.get(object.parentId) : undefined
          if (parent) setPoint(guide.position, motion.position(parent))
          else origin.negateToRef(guide.position)
          guide.setEnabled(references && visible(object))
        }
        // Translate the existing course geometry as the focus moves. Rebase on
        // deliberate camera changes or large shifts to preserve deep-zoom precision.
        if (courses !== lastCourses || rebaseRoutes ||
          (objectsChanged && Vector3.DistanceSquared(routeOrigin, origin) > 32 ** 2)) {
          routeOrigin.copyFrom(origin)
          rebaseRoutes = false
          for (const mesh of routes) {
            if (!(mesh.material instanceof GreasedLineSimpleMaterial)) mesh.material?.dispose()
            mesh.dispose()
          }
          routes = []
          routePatterns = []
          lastCourses = courses
          for (const [courseIndex, course] of courses.entries()) {
            const points = course.trajectory.points.map((sample) =>
              setPoint(new Vector3(), sample.positionKm),
            )
            if (points.length < 2) continue
            const kind = courseStrokeKind(course)
            const color = Color3.FromHexString(courseColor(kind))
            if (kind === 'preview' || kind === 'committed') {
              const preview = kind === 'preview'
              const distinct = points.filter((p, i) => !i || !p.equals(points[i - 1]))
              const length = distinct.slice(1).reduce((sum, p, i) => sum + Vector3.Distance(distinct[i], p), 0)
              if (length > 0) {
                const pattern = preview ? previewPattern : committedPattern
                const widths = new Array<number>(distinct.length * 2).fill(1)
                addStroke(preview ? '#594322' : '#245b4c', preview ? 4 : 4.5, 0, preview)
                addStroke(courseColor(kind), preview ? 2.2 : 2.5, -1, preview)
                if (!preview) addStroke(committedHighlight, 1.6, -2, true)

                function addStroke(hex: string, width: number, zOffset: number, dashed: boolean) {
                  const key = `${kind}-${courseIndex}-${zOffset}`
                  let material = routeMaterials.get(key)
                  if (!material) {
                    // Use Babylon's simple line material directly to keep PBR out of the map bundle.
                    material = new GreasedLineSimpleMaterial(key, scene, {
                      cameraFacing: true,
                      sizeAttenuation: true,
                      // The shader expands each side in half-screen units.
                      width: width * 2,
                      color: Color3.FromHexString(hex),
                      useDash: dashed,
                      dashRatio: pattern.gap / (pattern.length + pattern.gap),
                    })
                    material.zOffset = zOffset
                    routeMaterials.set(key, material)
                  }
                  const mesh = new GreasedLineMesh(`${kind}-trajectory`, scene, { points: distinct, widths })
                  mesh.material = material
                  mesh.isPickable = false
                  routes.push(mesh)
                  if (dashed) routePatterns.push({ mesh, material, length, preview })
                }
              }
            } else {
              const line = MeshBuilder.CreateLines(`${kind}-trajectory`, { points }, scene)
              line.color = color
              line.isPickable = false
              routes.push(line)
            }
            if (course.kind === 'forecast') {
              for (const [index, sample] of course.trajectory.points.entries()) {
                if (!course.transitionTicks?.has(sample.atTicks)) continue
                const radius = .14
                const mark = MeshBuilder.CreateLines('forecast-gravity-handoff', {
                  points: [new Vector3(-radius, 0, 0), new Vector3(0, radius, 0), new Vector3(radius, 0, 0),
                    new Vector3(0, -radius, 0), new Vector3(-radius, 0, 0)],
                }, scene)
                mark.position.copyFrom(points[index])
                mark.color = color
                mark.isPickable = false
                routes.push(mark)
              }
              continue
            }
            for (const [phase, position] of [
              ['departure', points[0]],
              ['arrival', points.at(-1)!],
              ['flyby', points[course.trajectory.points.findIndex((sample) => sample.atTicks === course.trajectory.flyby?.atTicks)]],
            ] as const) {
              if (!position) continue
              const marker =
                phase !== 'arrival'
                  ? MeshBuilder.CreateBox(
                      `${course.kind}-${phase}`,
                      { size: 0.1 },
                      scene,
                    )
                  : MeshBuilder.CreateLines(
                      `${course.kind}-${phase}-future-destination`,
                      {
                        points: [
                          new Vector3(0.2, 0, 0),
                          new Vector3(0, 0.2, 0),
                          new Vector3(-0.2, 0, 0),
                          new Vector3(0, -0.2, 0),
                          new Vector3(0.2, 0, 0),
                          new Vector3(0, 0, 0.2),
                          new Vector3(-0.2, 0, 0),
                          new Vector3(0, 0, -0.2),
                          new Vector3(0.2, 0, 0),
                        ],
                      },
                      scene,
                    )
              marker.position.copyFrom(position)
              marker.isPickable = false
              if (phase === 'arrival') {
                const arrivalMarker = marker as LinesMesh
                arrivalMarker.color = color
                routes.push(marker)
                continue
              }
              const material = new StandardMaterial(
                `${course.kind}-${phase}-material`,
                scene,
              )
              material.emissiveColor = color
              material.disableLighting = true
              material.wireframe = true
              marker.material = material
              routes.push(marker)
            }
          }
          for (const mesh of routes) mesh.parent = routeRoot
        }
        routeOrigin.subtractToRef(origin, routeRoot.position)
        const renderWidth = engine.getRenderWidth(), renderHeight = engine.getRenderHeight()
        if (routeResolution.x !== renderWidth || routeResolution.y !== renderHeight) {
          routeResolution = new Vector2(renderWidth, renderHeight)
          for (const material of routeMaterials.values()) material.resolution = routeResolution
        }
        const routePixelsPerUnit = renderHeight / (2 * camera.radius * Math.tan(camera.fov / 2))
        const seconds = now / 1000
        for (const { mesh, material, length, preview } of routePatterns) {
          const pattern = preview ? previewPattern : committedPattern
          const period = pattern.length + pattern.gap
          const count = projectedDashCount(length * routePixelsPerUnit, period)
          if (!preview) mesh.setEnabled(animatePaths && count !== null)
          // At extreme scales keep an unbroken preview instead of an unreadable dash pattern.
          if (material.useDash !== (count !== null)) material.useDash = count !== null
          if (count === null) continue
          if (material.dashCount !== count) material.dashCount = count
          material.dashOffset = animatePaths ? -(seconds * pattern.speed % period) / (period * count) : 0
        }
        scene.render()
        const viewport = camera.viewport.toGlobal(
          engine.getRenderWidth(),
          engine.getRenderHeight(),
        )
        const viewVersion = camera.getViewMatrix().updateFlag
        const projection = camera.getProjectionMatrix()
        const projectionVersion = projection.updateFlag
        const width = element.clientWidth
        if (
          !positionsChanged &&
          objects === lastLabelObjects &&
          selectedId === lastLabelSelection &&
          focusedId === lastLabelFocus &&
          viewVersion === lastView &&
          projectionVersion === lastProjection &&
          width === lastWidth &&
          height === lastHeight
        )
          return
        lastLabelObjects = objects
        lastLabelSelection = selectedId
        lastLabelFocus = focusedId
        lastView = viewVersion
        lastProjection = projectionVersion
        lastWidth = width
        lastHeight = height
        // Perspective scale on the screen-parallel plane through the camera target.
        // Use CSS pixels, independent of Babylon's hardware render resolution.
        const scale = width > 0
          ? 2 * camera.radius / (projection.m[0] * width * mapScale)
          : 0
        if (scale !== lastKilometresPerPixel) {
          lastKilometresPerPixel = scale
          setKilometresPerPixel(scale)
        }
        // Read layout once before writing labels; interleaving reads/writes per object forces repeated layout.
        const identity = Matrix.Identity()
        for (const object of objects) {
          const projected = Vector3.Project(
            meshes.get(object.id)!.position,
            identity,
            scene.getTransformMatrix(),
            viewport,
          )
          const label = labels.get(object.id)!
          const x = (projected.x * width) / engine.getRenderWidth()
          const y = (projected.y * height) / engine.getRenderHeight()
          label.hidden =
            !visible(object) ||
            projected.z < 0 ||
            projected.z > 1 ||
            x < 0 ||
            x > width ||
            y < 0 ||
            y > height
          label.style.left = `${Math.max(4, Math.min(width - 110, x + 14))}px`
          label.style.top = `${Math.max(4, Math.min(height - 60, y + (object.kind === 'planet' ? -26 : 16)))}px`
        }
      }
      const visibility = () => {
        if (document.hidden) {
          discardMotion()
          cancel(new Event('visibilitychange'))
          engine.stopRenderLoop(render)
        } else engine.runRenderLoop(render)
      }
      const resize = new ResizeObserver(() => engine.resize())
      resize.observe(element)
      const lost = (e: Event) => {
        e.preventDefault()
        setError('3D graphics context lost. Switch views to reload.')
      }
      canvas.addEventListener('webglcontextlost', lost)
      document.addEventListener('visibilitychange', visibility)
      engine.runRenderLoop(render)
      cleanup = () => {
        intersection.disconnect()
        canvas.removeEventListener('pointerdown', down, true)
        canvas.removeEventListener('pointermove', move, true)
        canvas.removeEventListener('pointerup', up, true)
        canvas.removeEventListener('pointercancel', cancel, true)
        canvas.removeEventListener('lostpointercapture', cancel)
        canvas.removeEventListener('contextmenu', contextMenu)
        window.removeEventListener('blur', cancel)
        resize.disconnect()
        document.removeEventListener('visibilitychange', visibility)
        canvas.removeEventListener('webglcontextlost', lost)
        engine.stopRenderLoop()
        scene.dispose()
        engine.dispose()
        for (const label of labels.values()) label.remove()
      }
    } catch {
      // Engine creation can fail on devices without WebGL; report after effect setup finishes.
      queueMicrotask(() =>
        setError(
          '3D graphics unavailable. Switch to 2D or use the object list.',
        ),
      )
    }
    return () => {
      cleanup()
      canvas.remove()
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
        Drag to orbit · right/middle/Ctrl-drag or two fingers to pan ·
        wheel/pinch to zoom
      </p>
      <div className="map-hud">
        {!error && <MapScaleBar kilometresPerPixel={kilometresPerPixel} reference="at focus depth" />}
        <div className="camera-controls" aria-label="3D camera controls">
          {[
            ['in', '+'],
            ['out', '−'],
            ['focus', 'Focus Selected'],
            ['reset', 'Reset View'],
          ].map(([action, label]) => (
            <button
              key={action}
              aria-label={
                action === 'reset'
                  ? 'Reset View'
                  : action === 'focus'
                    ? 'Focus Selected Object'
                    : action === 'in'
                      ? 'Zoom in'
                      : 'Zoom out'
              }
              disabled={
                action === 'focus' &&
                !props.objects.some((o) => o.id === props.selectedId)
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
