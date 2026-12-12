import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { Engine } from '@babylonjs/core/Engines/engine'
import type { ArcRotateCamera } from '@babylonjs/core/Cameras/arcRotateCamera'
import { Scene } from '@babylonjs/core/scene'
import { Color3, Color4, Matrix, Vector3 } from '@babylonjs/core/Maths/math'
import { MeshBuilder } from '@babylonjs/core/Meshes/meshBuilder'
import { StandardMaterial } from '@babylonjs/core/Materials/standardMaterial'
import { DynamicTexture } from '@babylonjs/core/Materials/Textures/dynamicTexture'
import { Texture } from '@babylonjs/core/Materials/Textures/texture'
import { VertexBuffer } from '@babylonjs/core/Buffers/buffer'
import { Mesh } from '@babylonjs/core/Meshes/mesh'
import { VertexData } from '@babylonjs/core/Meshes/mesh.vertexData'
import '@babylonjs/core/Culling/ray'
import { MapGesture } from '../mapGestures'
import { createSpaceCamera, scaleCameraPan, stopCamera } from '../spaceCamera'
import { PlanetMapControls, type MapAction } from './PlanetMapControls'
import { globeCoordinate, globePoint, globeRayHit, wrapLongitude } from './planetProjection'
import { fixtureKinds, type Coordinate, type PlanetaryEntity, type PlanetaryRoutePlan, type PlanetaryWaypoint, type PlanetMapProps } from './planetary'
import { destinationCoordinate, sampleGreatCircleArc } from './terrestrialMapGeometry'
import { tileBounds, type TerrainView, type TerrainVisual, type TileAddress } from './terrainTiles'

const MAX_3D_MINOR_SEGMENTS = 6000

function projectTileVectorPoint(
  u: number,
  v: number,
  bounds: { west: number; east: number; north: number; south: number },
  polarRatio: number,
  lift: number,
): Vector3 {
  const p = globePoint({
    latitudeDegrees: bounds.north + v * (bounds.south - bounds.north),
    longitudeDegrees: bounds.west + u * (bounds.east - bounds.west),
  }, polarRatio, lift)
  return new Vector3(p.x, p.y, p.z)
}

function makeTerrainVectorLines(scene: Scene, visuals: TerrainVisual[], polarRatio: number): Mesh[] {
  const coastLines: Vector3[][] = []
  const riverLines: Vector3[][] = []
  const majorLines: Vector3[][] = []
  const minorLines: Vector3[][] = []
  let bathymetry = false

  for (const visual of visuals) {
    const bounds = tileBounds(visual.tile)
    const { vectors } = visual
    if (vectors.showCoastlines && vectors.coastlines.length > 0) {
      const segs = vectors.coastlines
      for (let i = 0; i < segs.length; i += 4) {
        coastLines.push([
          projectTileVectorPoint(segs[i], segs[i + 1], bounds, polarRatio, 0.0024),
          projectTileVectorPoint(segs[i + 2], segs[i + 3], bounds, polarRatio, 0.0024),
        ])
      }
    }
    if (vectors.showRivers && vectors.rivers.length > 0) {
      const minOrder = visual.tile.level >= 2 ? 1 : 2
      for (const river of vectors.rivers) {
        if (river.order < minOrder || river.points.length < 4) continue
        const poly: Vector3[] = []
        for (let p = 0; p < river.points.length; p += 2) {
          poly.push(projectTileVectorPoint(river.points[p], river.points[p + 1], bounds, polarRatio, 0.0026))
        }
        riverLines.push(poly)
      }
    }
    if (vectors.showContours) {
      bathymetry = vectors.bathymetry
      const majors = vectors.majorContours
      for (let i = 0; i < majors.length; i += 4) {
        majorLines.push([
          projectTileVectorPoint(majors[i], majors[i + 1], bounds, polarRatio, 0.0028),
          projectTileVectorPoint(majors[i + 2], majors[i + 3], bounds, polarRatio, 0.0028),
        ])
      }
      if (minorLines.length < MAX_3D_MINOR_SEGMENTS) {
        const minors = vectors.minorContours
        for (let i = 0; i < minors.length && minorLines.length < MAX_3D_MINOR_SEGMENTS; i += 4) {
          minorLines.push([
            projectTileVectorPoint(minors[i], minors[i + 1], bounds, polarRatio, 0.0025),
            projectTileVectorPoint(minors[i + 2], minors[i + 3], bounds, polarRatio, 0.0025),
          ])
        }
      }
    }
  }

  const meshes: Mesh[] = []
  const build = (name: string, lines: Vector3[][], hex: string, alpha = 1) => {
    if (lines.length === 0) return
    const system = MeshBuilder.CreateLineSystem(name, { lines, useVertexAlpha: false }, scene)
    system.isPickable = false
    system.color = Color3.FromHexString(hex)
    system.alpha = alpha
    meshes.push(system)
  }

  build('terrain-contours-minor', minorLines, bathymetry ? '#5c95c4' : '#bbaa86', 0.55)
  build('terrain-contours-major', majorLines, bathymetry ? '#96d8f5' : '#ede3c4', 0.86)
  build('terrain-coastlines', coastLines, '#a6daf0', 0.88)
  build('terrain-rivers', riverLines, '#6fd2f5', 0.92)
  return meshes
}

function makeOrderLines3d(
  scene: Scene,
  entities: readonly PlanetaryEntity[],
  selectedId: string,
  draftWaypoints: readonly PlanetaryWaypoint[] | undefined,
  draftPreview: PlanetaryRoutePlan | null | undefined,
  polarRatio: number,
  equatorialRadiusKm: number,
): Mesh[] {
  const activeLines: Vector3[][] = []
  const draftValidLines: Vector3[][] = []
  const draftInvalidLines: Vector3[][] = []

  const toVec3 = (coord: Coordinate, lift: number) => {
    const p = globePoint(coord, polarRatio, lift)
    return new Vector3(p.x, p.y, p.z)
  }

  for (const entity of entities) {
    const isAir = entity.kind === 'atmosphericCraft' || entity.kind === 'atmosphericVehicle' || entity.kind === 'cargoAircraft'
    const lift = isAir
      ? 0.012 + Math.min(0.03, Math.max(0, entity.heightKm) / Math.max(100, equatorialRadiusKm) * 2.5)
      : 0.008
    if (entity.activeRoute && entity.activeRoute.waypoints.length > 0) {
      const startIdx = Math.max(0, entity.activeRoute.nextWaypointIndex)
      let prev: Coordinate = entity
      for (let i = startIdx; i < entity.activeRoute.waypoints.length; i++) {
        const wp = entity.activeRoute.waypoints[i]
        const arc = sampleGreatCircleArc(prev, wp, 3.5)
        activeLines.push(arc.map((pt) => toVec3(pt, lift)))
        prev = wp
      }
    } else if (entity.directOrder) {
      const headingDeg = (entity.directOrder.orderedHeadingRadians * 180) / Math.PI
      const obs = entity.directOrder.obstacleLocation
      const endCoord: Coordinate = obs
        ? { latitudeDegrees: (obs.latitudeRadians * 180) / Math.PI, longitudeDegrees: (obs.longitudeRadians * 180) / Math.PI }
        : destinationCoordinate(entity, headingDeg, Math.max(20, Math.min(1200, (entity.directOrder.effectiveSpeedMps * 3600) / 1000)), equatorialRadiusKm)
      const arc = sampleGreatCircleArc(entity, endCoord, 3.5)
      activeLines.push(arc.map((pt) => toVec3(pt, lift)))
    }
  }

  const selectedEntity = entities.find((e) => e.id === selectedId)
  const previewWps = draftPreview && draftPreview.waypoints.length > 0 ? draftPreview.waypoints : draftWaypoints
  if (selectedEntity && previewWps && previewWps.length > 0) {
    const isAir = selectedEntity.kind === 'atmosphericCraft' || selectedEntity.kind === 'atmosphericVehicle' || selectedEntity.kind === 'cargoAircraft'
    const lift = isAir ? 0.018 : 0.011
    let prev: Coordinate = selectedEntity
    for (let i = 0; i < previewWps.length; i++) {
      const wp = previewWps[i]
      const seg = draftPreview?.segments[i]
      const valid = seg ? seg.isValid : (draftPreview ? draftPreview.isValid : true)
      const arc = sampleGreatCircleArc(prev, wp, 3.5).map((pt) => toVec3(pt, lift))
      if (valid) draftValidLines.push(arc)
      else draftInvalidLines.push(arc)
      prev = wp
    }
  }

  const meshes: Mesh[] = []
  const build = (name: string, lines: Vector3[][], hex: string, alpha = 1) => {
    if (lines.length === 0) return
    const system = MeshBuilder.CreateLineSystem(name, { lines, useVertexAlpha: false }, scene)
    system.isPickable = false
    system.color = Color3.FromHexString(hex)
    system.alpha = alpha
    system.renderingGroupId = 1
    meshes.push(system)
  }
  build('terrestrial-active-routes', activeLines, '#87f0ff', 0.92)
  build('terrestrial-draft-valid', draftValidLines, '#7ef2c8', 0.95)
  build('terrestrial-draft-invalid', draftInvalidLines, '#ff6b6b', 0.98)
  return meshes
}

function globeTexturePatch(scene: Scene, tile: TileAddress, name: string, texture: Texture,
  polarRatio: number, lift: number) {
  const bounds = tileBounds(tile)
  const mesh = new Mesh(name, scene)
  const material = new StandardMaterial(name, scene)
  material.disableLighting = true
  material.backFaceCulling = false
  material.diffuseColor = Color3.Black()
  material.specularColor = Color3.Black()
  material.emissiveColor = Color3.Black()
  texture.wrapU = texture.wrapV = Texture.CLAMP_ADDRESSMODE
  material.emissiveTexture = texture
  if (texture.hasAlpha) {
    material.diffuseTexture = texture
    material.useAlphaFromDiffuseTexture = true
  }
  mesh.material = material
  mesh.isPickable = false

  const positions: number[] = []
  const indices: number[] = []
  const uvs: number[] = []
  // The overlay follows the reference figure and stays above the globe's chordal mesh.
  const divisions = Math.max(2, Math.ceil((bounds.east - bounds.west) / 3))
  for (let row = 0; row <= divisions; row++) {
    const v = row / divisions
    for (let column = 0; column <= divisions; column++) {
      const u = column / divisions
      const point = globePoint({
        latitudeDegrees: bounds.north + v * (bounds.south - bounds.north),
        longitudeDegrees: bounds.west + u * (bounds.east - bounds.west),
      }, polarRatio, lift)
      positions.push(point.x, point.y, point.z)
      uvs.push(u, v)
      if (column < divisions && row < divisions) {
        const topLeft = row * (divisions + 1) + column
        const bottomLeft = topLeft + divisions + 1
        indices.push(topLeft, bottomLeft, topLeft + 1, topLeft + 1, bottomLeft, bottomLeft + 1)
      }
    }
  }
  const data = new VertexData()
  data.positions = positions
  data.indices = indices
  data.uvs = uvs
  data.applyToMesh(mesh)
  return mesh
}

function makeTerrainPatch(scene: Scene, visual: TerrainVisual, polarRatio: number) {
  const name = `terrain-${visual.tile.level}-${visual.tile.x}-${visual.tile.y}`
  const texture = new DynamicTexture(name, visual.canvas, scene, false, Texture.BILINEAR_SAMPLINGMODE)
  texture.hasAlpha = true
  texture.update(false)
  return globeTexturePatch(scene, visual.tile, name, texture, polarRatio, 0.001)
}

function visibleTerrain(scene: Scene, camera: ArcRotateCamera, width: number, height: number, polarRatio: number): TerrainView {
  const distance = Math.hypot(camera.position.x, camera.position.y, camera.position.z / polarRatio)
  const fullMapPixels = Math.PI * height / (Math.max(0.02, distance - 1) * Math.tan(camera.fov / 2))
  const identity = Matrix.Identity()
  const points = [0, 0.5, 1].flatMap((v) => [0, 0.5, 1].map((u) => {
    const ray = scene.createPickingRay(u * width, v * height, identity, camera)
    const hit = globeRayHit(ray.origin, ray.direction, polarRatio)
    return hit ? globeCoordinate(hit.point, polarRatio) : null
  }))
  if (points.every((point) => point !== null)) {
    const centerLongitude = points[4].longitudeDegrees
    const offsets = points.map((point) => wrapLongitude(point.longitudeDegrees - centerLongitude))
    const westOffset = Math.min(...offsets), eastOffset = Math.max(...offsets)
    const north = Math.max(...points.map((point) => point.latitudeDegrees))
    const south = Math.min(...points.map((point) => point.latitudeDegrees))
    const margin = 0.25 + 0.12 * Math.max(eastOffset - westOffset, north - south)
    return { fullMapPixels, bounds: { west: westOffset + centerLongitude - margin, east: eastOffset + centerLongitude + margin,
      north: Math.min(90, north + margin), south: Math.max(-90, south - margin) } }
  }
  const eye = globeCoordinate(camera.position, polarRatio)
  const angle = Math.acos(1 / Math.max(1, distance)) * 180 / Math.PI + 3
  const touchesPole = Math.abs(eye.latitudeDegrees) + angle >= 90
  const extent = touchesPole ? 180 : Math.asin(Math.min(1,
    Math.sin(angle * Math.PI / 180) / Math.cos(eye.latitudeDegrees * Math.PI / 180))) * 180 / Math.PI
  return { fullMapPixels, bounds: { west: eye.longitudeDegrees - extent, east: eye.longitudeDegrees + extent,
    north: Math.min(90, eye.latitudeDegrees + angle), south: Math.max(-90, eye.latitudeDegrees - angle) } }
}

export default function PlanetMap3d(props: PlanetMapProps) {
  const host = useRef<HTMLDivElement>(null)
  const current = useRef(props)
  const sync = useRef(() => {})
  const action = useRef<(action: MapAction) => void>(() => {})
  const [error, setError] = useState(false)
  const [kilometresPerPixel, setKilometresPerPixel] = useState(0)
  const { datum, textureUrl } = props

  useLayoutEffect(() => {
    current.current = props
  }, [props])

  useEffect(() => {
    sync.current()
  }, [props])

  useEffect(() => {
    const element = host.current!
    const canvas = document.createElement('canvas')
    canvas.setAttribute('aria-label', '3D planetary reference globe')
    element.appendChild(canvas)
    const listeners = new AbortController()
    const { signal } = listeners
    let engine: Engine | undefined
    let observer: ResizeObserver | undefined
    try {
      engine = new Engine(canvas, true, { preserveDrawingBuffer: false })
      const renderer = engine
      renderer.setHardwareScalingLevel(1)
      const scene = new Scene(renderer)
      scene.useRightHandedSystem = true
      scene.clearColor = new Color4(0.039, 0.078, 0.114, 1)
      const gesture = new MapGesture()
      const camera = createSpaceCamera(scene, gesture)
      camera.lowerRadiusLimit = 1.12
      camera.upperRadiusLimit = 24
      camera.minZ = 0.003
      camera.maxZ = 64
      const reset = () => {
        const aspect = Math.max(0.35, element.clientWidth / Math.max(1, element.clientHeight))
        const radius = 3.4 * Math.max(1, 0.9 / aspect)
        camera.setTarget(Vector3.Zero())
        camera.setPosition(new Vector3(radius, 0, 0))
      }
      reset()

      const material = (name: string, color: number) => {
        const item = new StandardMaterial(name, scene)
        item.disableLighting = true
        item.emissiveColor = Color3.FromInts(color >> 16, (color >> 8) & 255, color & 255)
        return item
      }
      const polarRatio = datum.polarRadiusKm / datum.equatorialRadiusKm
      const globe = MeshBuilder.CreateSphere('reference-ellipsoid', { diameter: 2, segments: 64 }, scene)
      // Turn Babylon's Y-up sphere so its texture seam is at ±180° longitude and north is +Z.
      globe.bakeTransformIntoVertices(Matrix.RotationX(Math.PI / 2).multiply(Matrix.RotationZ(Math.PI)))
      globe.scaling.z = polarRatio
      const uv = globe.getVerticesData(VertexBuffer.UVKind)!
      for (let i = 1; i < uv.length; i += 2) {
        // Stretching the sphere changes the relationship between mesh latitude and geodetic latitude.
        const colatitude = uv[i] * Math.PI
        uv[i] = Math.atan2(polarRatio * Math.sin(colatitude), Math.cos(colatitude)) / Math.PI
      }
      globe.setVerticesData(VertexBuffer.UVKind, uv)
      const surface = material('reference-surface', 0x193546)
      globe.material = surface
      globe.isPickable = false
      if (textureUrl) {
        const texture = new Texture(textureUrl, scene, {
          invertY: false,
          onLoad: () => {
            if (signal.aborted) return
            surface.emissiveColor = Color3.Black()
            surface.emissiveTexture = texture
          },
          onError: () => texture.dispose(),
        })
        texture.wrapV = Texture.CLAMP_ADDRESSMODE
      }

      const gridLines: Vector3[][] = []
      const gridPoint = (latitudeDegrees: number, longitudeDegrees: number) => {
        const point = globePoint({ latitudeDegrees, longitudeDegrees }, polarRatio, 0.002)
        return new Vector3(point.x, point.y, point.z)
      }
      for (let latitude = -60; latitude <= 60; latitude += 30)
        gridLines.push(Array.from({ length: 73 }, (_, i) => gridPoint(latitude, i * 5 - 180)))
      for (let longitude = -180; longitude < 180; longitude += 30)
        gridLines.push(Array.from({ length: 37 }, (_, i) => gridPoint(i * 5 - 90, longitude)))
      const grid = MeshBuilder.CreateLineSystem('coordinate-grid', { lines: gridLines, useVertexAlpha: false }, scene)
      grid.isPickable = false
      grid.color = Color3.FromHexString('#587e93')
      grid.renderingGroupId = 1
      scene.setRenderingAutoClearDepthStencil(1, false)

      const markers = new Map<string, Mesh>()
      const materials = new Map(fixtureKinds.map((fixture) => [fixture.kind, material(fixture.kind, fixture.color)]))
      const highlight = material('selected-fixture', 0xe6f9ff)
      const target = MeshBuilder.CreateSphere('picked-coordinate', { diameter: 0.042, segments: 8 }, scene)
      target.material = material('picked-coordinate', 0xf0f6fa)
      target.isPickable = false
      target.renderingGroupId = 1
      let terrainMeshes: Mesh[] = []
      let terrainVectorMeshes: Mesh[] = []
      let orderLineMeshes: Mesh[] = []
      let activeVisuals: TerrainVisual[] | undefined
      let activeCanvases: HTMLCanvasElement[] = []
      const imagery = new Map<string, Mesh>()
      let imageryPlan: PlanetMapProps['terrain']['imagery'] | undefined
      const syncImagery = (plan: PlanetMapProps['terrain']['imagery']) => {
        if (plan === imageryPlan) return
        imageryPlan = plan
        const activeUrls = new Set(plan.map((tile) => tile.url))
        for (const [url, patch] of imagery) {
          if (activeUrls.has(url)) continue
          imagery.delete(url)
          patch.dispose(false, true)
        }
        for (const { address, url } of plan) {
          if (imagery.has(url)) continue
          let patch: Mesh | undefined
          const texture = new Texture(url, scene, {
            invertY: false, noMipmap: true, samplingMode: Texture.BILINEAR_SAMPLINGMODE,
            onLoad: () => { if (patch && !patch.isDisposed()) patch.setEnabled(true) },
          })
          patch = globeTexturePatch(scene, address, `imagery-${address.x}-${address.y}`, texture, polarRatio, 0.0005)
          patch.setEnabled(texture.isReady())
          imagery.set(url, patch)
        }
      }
      const syncMarkers = () => {
        const { entities, selectedId, target: point, terrain, draftWaypoints, draftPreview } = current.current
        syncImagery(terrain.imagery)
        if (terrain.visuals !== activeVisuals) {
          activeVisuals = terrain.visuals
          const sameRasters = activeVisuals.length === activeCanvases.length
            && activeVisuals.every((item, idx) => item.canvas === activeCanvases[idx])
          if (!sameRasters) {
            activeCanvases = activeVisuals.map((item) => item.canvas)
            for (const patch of terrainMeshes) patch.dispose(false, true)
            terrainMeshes = activeVisuals.map((visual) => makeTerrainPatch(scene, visual, polarRatio))
          }
          for (const lineMesh of terrainVectorMeshes) lineMesh.dispose(false, true)
          terrainVectorMeshes = makeTerrainVectorLines(scene, activeVisuals, polarRatio)
        }
        for (const lineMesh of orderLineMeshes) lineMesh.dispose(false, true)
        orderLineMeshes = makeOrderLines3d(scene, entities, selectedId, draftWaypoints, draftPreview, polarRatio, datum.equatorialRadiusKm)
        const ids = new Set(entities.map((entity) => entity.id))
        for (const [id, marker] of markers) {
          if (!ids.has(id)) { marker.dispose(); markers.delete(id) }
        }
        for (const entity of entities) {
          let marker = markers.get(entity.id)
          if (!marker) {
            if (entity.kind === 'installation' || entity.kind === 'surfaceFacility' || entity.kind === 'subterraneanFacility') {
              marker = MeshBuilder.CreateBox(entity.id, { size: entity.kind === 'subterraneanFacility' ? 0.058 : 0.068 }, scene)
            } else if (entity.kind === 'atmosphericCraft' || entity.kind === 'atmosphericVehicle' || entity.kind === 'cargoAircraft') {
              marker = MeshBuilder.CreatePolyhedron(entity.id, { type: 0, size: 0.044 }, scene)
            } else if (entity.kind === 'cargoRover') {
              marker = MeshBuilder.CreateBox(entity.id, { width: 0.056, height: 0.036, depth: 0.044 }, scene)
            } else if (entity.kind === 'cargoShip') {
              marker = MeshBuilder.CreateBox(entity.id, { width: 0.042, height: 0.094, depth: 0.036 }, scene)
            } else if (entity.kind === 'tankCompany') {
              marker = MeshBuilder.CreatePolyhedron(entity.id, { type: 1, size: 0.044 }, scene)
            } else if (entity.kind === 'navalShip') {
              marker = MeshBuilder.CreateBox(entity.id, { width: 0.036, height: 0.082, depth: 0.036 }, scene)
            } else if (entity.kind === 'submarine') {
              marker = MeshBuilder.CreateCylinder(entity.id, { diameter: 0.034, height: 0.074, tessellation: 8 }, scene)
            } else {
              marker = MeshBuilder.CreateSphere(entity.id, { diameter: 0.07, segments: 8 }, scene)
            }
            marker.metadata = { entityId: entity.id }
            marker.renderingGroupId = 1
            markers.set(entity.id, marker)
          }
          const selected = selectedId === entity.id
          marker.material = selected ? highlight : materials.get(entity.kind) ?? highlight
          marker.scaling.setAll(selected ? 1.25 : 1)
          const { x, y, z } = entity.bodyFixedState.positionKm
          const isAir = entity.kind === 'atmosphericCraft' || entity.kind === 'atmosphericVehicle' || entity.kind === 'cargoAircraft'
          // Lift enlarged markers by a display-only offset so they stay clear of the grid;
          // aircraft get a subtle additional atmospheric elevation band without looking orbital.
          const displayLift = isAir ? 0.052 + Math.min(0.025, Math.max(0, entity.heightKm) * 0.0008) : 0.04
          const scale = 1 / datum.equatorialRadiusKm + displayLift / Math.max(1e-6, Math.hypot(x, y, z))
          marker.position.set(x * scale, y * scale, z * scale)
        }
        target.setEnabled(!!point)
        if (point) {
          const position = globePoint(point, polarRatio, 0.009)
          target.position.set(position.x, position.y, position.z)
        }
      }
      sync.current = syncMarkers
      syncMarkers()

      const down = (event: PointerEvent) => {
        if (event.button > 2) return
        gesture.down(event.pointerId, event.clientX, event.clientY)
        stopCamera(camera)
      }
      const move = (event: PointerEvent) => {
        gesture.move(event.pointerId, event.clientX, event.clientY)
        scaleCameraPan(camera, element.clientHeight)
      }
      const up = (event: PointerEvent) => {
        if (gesture.up(event.pointerId, event.clientX, event.clientY) && event.button === 0) {
          const bounds = canvas.getBoundingClientRect()
          const ray = scene.createPickingRay(event.clientX - bounds.left, event.clientY - bounds.top, Matrix.Identity(), camera)
          const hit = globeRayHit(ray.origin, ray.direction, polarRatio)
          const { choosingPoint, onSelect, onPoint } = current.current
          if (!choosingPoint) {
            const marker = scene.pickWithRay(ray, (mesh) => !!mesh.metadata?.entityId)
            if (marker?.hit && (!hit || marker.distance <= hit.distance)) {
              onSelect(marker.pickedMesh!.metadata.entityId)
              return
            }
          }
          if (hit) onPoint(globeCoordinate(hit.point, polarRatio))
        }
        if (gesture.multiTouch) stopCamera(camera)
      }
      const cancel = () => { gesture.cancel(); stopCamera(camera) }
      canvas.addEventListener('pointerdown', down, { capture: true, signal })
      canvas.addEventListener('pointermove', move, { capture: true, signal })
      canvas.addEventListener('pointerup', up, { capture: true, signal })
      canvas.addEventListener('pointercancel', cancel, { capture: true, signal })
      canvas.addEventListener('lostpointercapture', (event) => {
        if (gesture.pointers.has(event.pointerId)) cancel()
      }, { signal })
      canvas.addEventListener('contextmenu', (event) => event.preventDefault(), { signal })
      let contextLost = false
      canvas.addEventListener('webglcontextlost', (event) => {
        event.preventDefault()
        contextLost = true
        renderer.stopRenderLoop()
        setError(true)
      }, { signal })
      window.addEventListener('blur', cancel, { signal })
      camera.attachControl(canvas, false)
      action.current = (control) => {
        stopCamera(camera)
        if (control === 'reset') reset()
        else camera.radius = Math.max(1.12, Math.min(24, camera.radius * (control === 'zoomIn' ? 0.75 : 1 / 0.75)))
      }
      let lastTerrainView = -Infinity
      let lastTerrainCamera = ''
      let lastKilometresPerPixel = 0
      let lastFocus: Coordinate | undefined
      const renderScene = () => {
        const { focusCoordinate } = current.current
        if (focusCoordinate && focusCoordinate !== lastFocus) {
          lastFocus = focusCoordinate
          stopCamera(camera)
          const radius = camera.radius
          const point = globePoint(focusCoordinate, polarRatio)
          const direction = new Vector3(point.x, point.y, point.z).normalize()
          camera.setTarget(Vector3.Zero())
          camera.setPosition(direction.scale(radius))
        }
        scene.render()
        const width = canvas.clientWidth
        // Camera-space Z is negative in front of this right-handed camera. The
        // ellipsoid's extent along that axis gives its nearest screen-parallel plane.
        const view = camera.getViewMatrix().m
        const surfaceDepth = -view[14] - Math.hypot(view[2], view[6], view[10] * polarRatio)
        const projection = camera.getProjectionMatrix().m
        const scale = width > 0 && surfaceDepth > camera.minZ
          ? 2 * surfaceDepth * datum.equatorialRadiusKm / (projection[0] * width)
          : 0
        if (scale !== lastKilometresPerPixel) {
          lastKilometresPerPixel = scale
          setKilometresPerPixel(scale)
        }
        const { terrain } = current.current
        const now = performance.now()
        if (terrain.enabled && now - lastTerrainView >= 120) {
          lastTerrainView = now
          const signature = `${camera.alpha}:${camera.beta}:${camera.radius}:${camera.target.x}:${camera.target.y}:${camera.target.z}:${width}:${canvas.clientHeight}`
          if (lastTerrainCamera !== signature) {
            lastTerrainCamera = signature
            terrain.reportView(visibleTerrain(scene, camera, width, canvas.clientHeight, polarRatio))
          }
        }
        if (!terrain.enabled) lastTerrainCamera = ''
      }
      const visibility = () => {
        if (document.hidden) { cancel(); renderer.stopRenderLoop(renderScene) }
        else if (!contextLost) renderer.runRenderLoop(renderScene)
      }
      document.addEventListener('visibilitychange', visibility, { signal })
      observer = new ResizeObserver(() => renderer.resize())
      observer.observe(element)
      visibility()
    } catch {
      listeners.abort()
      observer?.disconnect()
      engine?.dispose()
      engine = undefined
      // The renderer can fail synchronously when a device cannot create a WebGL context.
      // oxlint-disable-next-line react/set-state-in-effect
      setError(true)
    }
    return () => {
      sync.current = () => {}
      action.current = () => {}
      listeners.abort()
      observer?.disconnect()
      engine?.dispose()
      canvas.remove()
    }
  }, [datum, textureUrl])

  return (
    <>
      <div className="map-canvas" ref={host} />
      {error ? <p className="map-error" role="alert">3D display unavailable. Use the coordinate form or switch to 2D.</p>
        : <PlanetMapControls action={(control) => action.current(control)}
            kilometresPerPixel={kilometresPerPixel} />}
    </>
  )
}
