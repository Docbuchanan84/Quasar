import {
  IDENTITY_FRAME_BASIS,
  KM_PER_AU,
  KM_PER_LIGHT_YEAR,
  KM_PER_PARSEC,
  ZERO_VEC3,
  clampKmPerCssPixel,
  createSolFrameBasis,
} from './precision.ts'
import {
  evaluateFrameTransition,
  resolveScaleBand,
  type CandidateSystemAnchor,
} from './scaleAndLod.ts'
import type { MapStarSystemItem, MapSystemData, MapSystemObject } from './mapDataTypes.ts'
import {
  objectRefKey,
  type GlobalObjectRef,
  type MapAnchor,
  type MapOverlayFlags,
  type MultiscaleCameraState,
  type Vec3,
} from './types.ts'

export const DEFAULT_OVERLAYS: MapOverlayFlags = Object.freeze({
  orbits: true,
  labels: true,
  courses: true,
  grid: true,
  belts: true,
  atmospheres: true,
  soi: false,
})

export const DEFAULT_ORIENTATION_3D = Object.freeze({
  alpha: Math.PI / 2,
  beta: Math.PI / 3,
})

export function createInitialCamera(options: {
  readonly lockToSingleSystem: boolean
  readonly systemId?: string
  readonly viewportMinPx?: number
}): MultiscaleCameraState {
  const minPx = Math.max(320, options.viewportMinPx ?? 720)
  if (options.lockToSingleSystem) {
    return {
      anchor: {
        kind: 'system',
        systemId: options.systemId ?? 'authored/sol',
        offsetKm: ZERO_VEC3,
      },
      kmPerCssPixel: clampKmPerCssPixel((10 * KM_PER_AU) / minPx),
      rendererMode: '2d',
      orientation3d: DEFAULT_ORIENTATION_3D,
      trackedRef: null,
      lockToSingleSystem: true,
      overlays: DEFAULT_OVERLAYS,
    }
  }
  return {
    anchor: {
      kind: 'galactic',
      position: { anchorParsecs: ZERO_VEC3, offsetKm: ZERO_VEC3 },
    },
    kmPerCssPixel: clampKmPerCssPixel((35 * KM_PER_LIGHT_YEAR) / minPx),
    rendererMode: '2d',
    orientation3d: DEFAULT_ORIENTATION_3D,
    trackedRef: null,
    lockToSingleSystem: false,
    overlays: DEFAULT_OVERLAYS,
  }
}

export function candidateSystemAnchors(
  systems: readonly MapStarSystemItem[],
  activeSystem: MapSystemData | null,
): CandidateSystemAnchor[] {
  const list: CandidateSystemAnchor[] = systems.map((sys) => {
    const frame =
      activeSystem && activeSystem.systemId === sys.systemId
        ? activeSystem.frame
        : sys.systemId === 'authored/sol'
          ? createSolFrameBasis()
          : { ...IDENTITY_FRAME_BASIS, anchorParsecs: sys.anchorParsecs }
    return {
      systemId: sys.systemId,
      sectorHint: sys.sectorHint,
      frame,
    }
  })
  if (activeSystem && !list.some((item) => item.systemId === activeSystem.systemId)) {
    list.push({
      systemId: activeSystem.systemId,
      sectorHint: { x: 0, y: 0, z: 0 },
      frame: activeSystem.frame,
    })
  }
  return list
}

function shiftAnchorByKm(anchor: MapAnchor, dxKm: number, dyKm: number, dzKm: number): MapAnchor {
  if (anchor.kind === 'system') {
    return {
      ...anchor,
      offsetKm: {
        x: anchor.offsetKm.x + dxKm,
        y: anchor.offsetKm.y + dyKm,
        z: anchor.offsetKm.z + dzKm,
      },
    }
  }
  // Keep galactic offsetKm bounded by folding large parsec deltas back into anchorParsecs.
  const nextOffX = anchor.position.offsetKm.x + dxKm
  const nextOffY = anchor.position.offsetKm.y + dyKm
  const nextOffZ = anchor.position.offsetKm.z + dzKm
  const foldLimit = KM_PER_PARSEC * 0.25
  if (Math.abs(nextOffX) > foldLimit || Math.abs(nextOffY) > foldLimit || Math.abs(nextOffZ) > foldLimit) {
    const dPx = Math.trunc(nextOffX / KM_PER_PARSEC)
    const dPy = Math.trunc(nextOffY / KM_PER_PARSEC)
    const dPz = Math.trunc(nextOffZ / KM_PER_PARSEC)
    const remX = nextOffX - dPx * KM_PER_PARSEC
    const remY = nextOffY - dPy * KM_PER_PARSEC
    const remZ = nextOffZ - dPz * KM_PER_PARSEC
    // Fold fractional parsecs too when panning at galactic scales (> 1e11 km/px)
    if (Math.abs(remX) > foldLimit || Math.abs(remY) > foldLimit || Math.abs(remZ) > foldLimit) {
      return {
        kind: 'galactic',
        position: {
          anchorParsecs: {
            x: anchor.position.anchorParsecs.x + nextOffX / KM_PER_PARSEC,
            y: anchor.position.anchorParsecs.y + nextOffY / KM_PER_PARSEC,
            z: anchor.position.anchorParsecs.z + nextOffZ / KM_PER_PARSEC,
          },
          offsetKm: ZERO_VEC3,
        },
      }
    }
    return {
      kind: 'galactic',
      position: {
        anchorParsecs: {
          x: anchor.position.anchorParsecs.x + dPx,
          y: anchor.position.anchorParsecs.y + dPy,
          z: anchor.position.anchorParsecs.z + dPz,
        },
        offsetKm: { x: remX, y: remY, z: remZ },
      },
    }
  }
  return {
    kind: 'galactic',
    position: {
      anchorParsecs: anchor.position.anchorParsecs,
      offsetKm: { x: nextOffX, y: nextOffY, z: nextOffZ },
    },
  }
}

export function panCamera2d(
  camera: MultiscaleCameraState,
  deltaScreenX: number,
  deltaScreenY: number,
): MultiscaleCameraState {
  // Dragging right moves the camera focus left (-X); dragging down moves focus up (+Y world).
  const dxKm = -deltaScreenX * camera.kmPerCssPixel
  const dyKm = deltaScreenY * camera.kmPerCssPixel
  return {
    ...camera,
    anchor: shiftAnchorByKm(camera.anchor, dxKm, dyKm, 0),
    trackedRef: null,
  }
}

export function panCamera3dWorldKm(
  camera: MultiscaleCameraState,
  deltaWorldKm: Vec3,
): MultiscaleCameraState {
  return {
    ...camera,
    anchor: shiftAnchorByKm(camera.anchor, deltaWorldKm.x, deltaWorldKm.y, deltaWorldKm.z),
    trackedRef: null,
  }
}

export function zoomCameraAtPoint(
  camera: MultiscaleCameraState,
  requestedKmPerPx: number,
  pointerX: number,
  pointerY: number,
  viewportW: number,
  viewportH: number,
  systems: readonly MapStarSystemItem[],
  activeSystem: MapSystemData | null,
): MultiscaleCameraState {
  const nextKmPerPx = clampKmPerCssPixel(requestedKmPerPx)
  const dxPx = pointerX - viewportW / 2
  const dyPx = pointerY - viewportH / 2
  const deltaScale = camera.kmPerCssPixel - nextKmPerPx

  // Keep the physical point beneath the pointer stationary unless actively tracking an object.
  let anchor = camera.anchor
  if (!camera.trackedRef && Math.abs(deltaScale) > 0) {
    anchor = shiftAnchorByKm(anchor, dxPx * deltaScale, -dyPx * deltaScale, 0)
  }

  const viewSpanKm = nextKmPerPx * Math.min(Math.max(1, viewportW), Math.max(1, viewportH))
  const candidates = candidateSystemAnchors(systems, activeSystem)
  const transition = evaluateFrameTransition(anchor, viewSpanKm, candidates, camera.lockToSingleSystem)

  return {
    ...camera,
    anchor: transition.anchor,
    kmPerCssPixel: nextKmPerPx,
  }
}

export function zoomCameraCentered(
  camera: MultiscaleCameraState,
  factor: number,
  viewportW: number,
  viewportH: number,
  systems: readonly MapStarSystemItem[],
  activeSystem: MapSystemData | null,
): MultiscaleCameraState {
  return zoomCameraAtPoint(
    camera,
    camera.kmPerCssPixel * factor,
    viewportW / 2,
    viewportH / 2,
    viewportW,
    viewportH,
    systems,
    activeSystem,
  )
}

export type ZoomPresetGroup = 'Local & Planetary' | 'Star System' | 'Galactic'

export type ZoomPreset = {
  readonly id: string
  readonly label: string
  readonly group: ZoomPresetGroup
  readonly spanKm: number
}

const LOCAL_AND_SYSTEM_ZOOM_PRESETS: readonly ZoomPreset[] = Object.freeze([
  { id: '10km', label: '10 km · Close Tactical', group: 'Local & Planetary', spanKm: 10 },
  { id: '250km', label: '250 km · Tactical', group: 'Local & Planetary', spanKm: 250 },
  { id: '5000km', label: '5,000 km · Close Orbit', group: 'Local & Planetary', spanKm: 5_000 },
  { id: '50000km', label: '50,000 km · Planet', group: 'Local & Planetary', spanKm: 50_000 },
  { id: '500000km', label: '500,000 km · Planet & Moons', group: 'Local & Planetary', spanKm: 500_000 },
  { id: '5000000km', label: '5M km · Moon System', group: 'Local & Planetary', spanKm: 5_000_000 },
  { id: '0.5au', label: '0.5 AU · Inner System', group: 'Star System', spanKm: 0.5 * KM_PER_AU },
  { id: '2au', label: '2 AU · Habitable Zone', group: 'Star System', spanKm: 2 * KM_PER_AU },
  { id: '10au', label: '10 AU · Mid System', group: 'Star System', spanKm: 10 * KM_PER_AU },
  { id: '50au', label: '50 AU · Outer System', group: 'Star System', spanKm: 50 * KM_PER_AU },
  { id: '250au', label: '250 AU · Outer Rim', group: 'Star System', spanKm: 250 * KM_PER_AU },
])

const GALACTIC_LY_ZOOM_PRESETS: readonly ZoomPreset[] = Object.freeze([
  { id: '10ly', label: '10 ly · Local Stars', group: 'Galactic', spanKm: 10 * KM_PER_LIGHT_YEAR },
  { id: '50ly', label: '50 ly · Local Sector', group: 'Galactic', spanKm: 50 * KM_PER_LIGHT_YEAR },
  { id: '250ly', label: '250 ly · Region', group: 'Galactic', spanKm: 250 * KM_PER_LIGHT_YEAR },
  { id: '1000ly', label: '1,000 ly · Galactic Wide', group: 'Galactic', spanKm: 1_000 * KM_PER_LIGHT_YEAR },
])

const GALACTIC_PC_ZOOM_PRESETS: readonly ZoomPreset[] = Object.freeze([
  { id: '3pc', label: '3 pc · Local Stars', group: 'Galactic', spanKm: 3 * KM_PER_PARSEC },
  { id: '15pc', label: '15 pc · Local Sector', group: 'Galactic', spanKm: 15 * KM_PER_PARSEC },
  { id: '75pc', label: '75 pc · Region', group: 'Galactic', spanKm: 75 * KM_PER_PARSEC },
  { id: '300pc', label: '300 pc · Galactic Wide', group: 'Galactic', spanKm: 300 * KM_PER_PARSEC },
])

export function getZoomPresets(options: {
  readonly includeGalactic: boolean
  readonly interstellarUnit: 'ly' | 'pc'
}): readonly ZoomPreset[] {
  if (!options.includeGalactic) return LOCAL_AND_SYSTEM_ZOOM_PRESETS
  const galactic = options.interstellarUnit === 'pc' ? GALACTIC_PC_ZOOM_PRESETS : GALACTIC_LY_ZOOM_PRESETS
  return [...LOCAL_AND_SYSTEM_ZOOM_PRESETS, ...galactic]
}

export function findMatchingZoomPreset(
  viewSpanKm: number,
  presets: readonly ZoomPreset[],
): ZoomPreset | null {
  if (!Number.isFinite(viewSpanKm) || viewSpanKm <= 0) return null
  for (const preset of presets) {
    if (Math.abs(Math.log(viewSpanKm / preset.spanKm)) < 0.03) {
      return preset
    }
  }
  return null
}

/**
 * Sets camera zoom directly to a target viewport span (km across the shorter viewport axis)
 * while preserving the current focus point and applying normal Galactic <-> System frame transitions.
 */
export function setCameraViewSpan(
  camera: MultiscaleCameraState,
  targetSpanKm: number,
  viewportW: number,
  viewportH: number,
  systems: readonly MapStarSystemItem[],
  activeSystem: MapSystemData | null,
): MultiscaleCameraState {
  if (!Number.isFinite(targetSpanKm) || targetSpanKm <= 0) return camera
  const minDim = Math.max(240, Math.min(viewportW, viewportH))
  const next = zoomCameraAtPoint(
    camera,
    targetSpanKm / minDim,
    viewportW / 2,
    viewportH / 2,
    viewportW,
    viewportH,
    systems,
    activeSystem,
  )
  // Release a system-local tracked reference if jumping out to galactic scale.
  if (next.anchor.kind === 'galactic' && next.trackedRef !== null) {
    return { ...next, trackedRef: null }
  }
  return next
}

function focusRadiusKmForObject(target: MapSystemObject, all: readonly MapSystemObject[]): number {
  const children = all.filter((o) => o.parentId === target.localId)
  let maxChildApo = 0
  for (const child of children) {
    if (child.orbit) {
      maxChildApo = Math.max(maxChildApo, child.orbit.semiMajorAxisKm * (1 + child.orbit.eccentricity))
    }
  }
  if (maxChildApo > 0) return maxChildApo * 1.35
  if (target.kind === 'spacecraft') return 25 // ~50 km tactical span, easy to zoom down to metres
  if (target.kind === 'station') return 50
  if (target.radiusKm > 0) return Math.max(target.radiusKm * 6, 5_000)
  return 20_000
}

export function focusObjectCamera(
  camera: MultiscaleCameraState,
  targetRef: GlobalObjectRef,
  systems: readonly MapStarSystemItem[],
  activeSystem: MapSystemData | null,
  viewportW: number,
  viewportH: number,
  track: boolean,
): MultiscaleCameraState {
  const minDim = Math.max(240, Math.min(viewportW, viewportH))

  if (targetRef.kind === 'system') {
    const sys = systems.find((s) => s.systemId === targetRef.systemId)
    const spanKm = activeSystem?.systemId === targetRef.systemId ? computeSystemSpanKm(activeSystem) : 12 * KM_PER_AU
    return {
      ...camera,
      anchor: {
        kind: 'system',
        systemId: targetRef.systemId,
        sectorHint: targetRef.sectorHint ?? sys?.sectorHint,
        offsetKm: ZERO_VEC3,
      },
      kmPerCssPixel: clampKmPerCssPixel(spanKm / minDim),
      trackedRef: track ? targetRef : null,
    }
  }

  if (targetRef.kind === 'region') {
    if (camera.lockToSingleSystem) return camera
    return {
      ...camera,
      anchor: { kind: 'galactic', position: { anchorParsecs: ZERO_VEC3, offsetKm: ZERO_VEC3 } },
      kmPerCssPixel: clampKmPerCssPixel((40 * KM_PER_LIGHT_YEAR) / minDim),
      trackedRef: null,
    }
  }

  if (activeSystem) {
    const targetKey = objectRefKey(targetRef)
    const match = activeSystem.objects.find((o) => objectRefKey(o.ref) === targetKey)
    if (match) {
      const radiusKm = focusRadiusKmForObject(match, activeSystem.objects)
      return {
        ...camera,
        anchor: {
          kind: 'system',
          systemId: activeSystem.systemId,
          sectorHint: camera.anchor.kind === 'system' ? camera.anchor.sectorHint : undefined,
          offsetKm: match.positionKm,
        },
        kmPerCssPixel: clampKmPerCssPixel((radiusKm * 2.4) / minDim),
        trackedRef: track ? targetRef : null,
      }
    }
    if (targetRef.kind === 'belt') {
      const belt = activeSystem.belts.find((b) => b.id === targetRef.beltId)
      if (belt) {
        return {
          ...camera,
          anchor: { kind: 'system', systemId: activeSystem.systemId, offsetKm: ZERO_VEC3 },
          kmPerCssPixel: clampKmPerCssPixel((belt.outerRadiusKm * 2.5) / minDim),
          trackedRef: null,
        }
      }
    }
  }

  // Fallback when object lives in another system not yet loaded as activeSystem: jump into that system.
  if ('systemId' in targetRef && targetRef.systemId) {
    const sys = systems.find((s) => s.systemId === targetRef.systemId)
    return {
      ...camera,
      anchor: {
        kind: 'system',
        systemId: targetRef.systemId,
        sectorHint: sys?.sectorHint,
        offsetKm: ZERO_VEC3,
      },
      kmPerCssPixel: clampKmPerCssPixel((10 * KM_PER_AU) / minDim),
      trackedRef: track ? targetRef : null,
    }
  }

  return camera
}

export function computeSystemSpanKm(system: MapSystemData): number {
  let maxDist = 0
  for (const obj of system.objects) {
    const d = Math.hypot(obj.positionKm.x, obj.positionKm.y, obj.positionKm.z)
    if (d > maxDist) maxDist = d
    if (obj.orbit && obj.parentId === system.primaryBodyId) {
      const apo = obj.orbit.semiMajorAxisKm * (1 + obj.orbit.eccentricity)
      if (apo > maxDist) maxDist = apo
    }
  }
  for (const belt of system.belts) {
    if (belt.outerRadiusKm > maxDist) maxDist = belt.outerRadiusKm
  }
  return Math.max(4_000_000, Math.min(80 * KM_PER_AU, maxDist * 2.4 || 8 * KM_PER_AU))
}

export function resetCameraForScope(
  camera: MultiscaleCameraState,
  activeSystem: MapSystemData | null,
  systems: readonly MapStarSystemItem[],
  viewportW: number,
  viewportH: number,
): MultiscaleCameraState {
  const minDim = Math.max(240, Math.min(viewportW, viewportH))
  if (camera.anchor.kind === 'galactic' && !camera.lockToSingleSystem) {
    let maxPc = 12
    for (const s of systems) {
      const d = Math.hypot(s.anchorParsecs.x, s.anchorParsecs.y, s.anchorParsecs.z)
      if (d > maxPc) maxPc = d
    }
    return {
      ...camera,
      anchor: { kind: 'galactic', position: { anchorParsecs: ZERO_VEC3, offsetKm: ZERO_VEC3 } },
      kmPerCssPixel: clampKmPerCssPixel((Math.min(maxPc, 120) * 2.3 * KM_PER_PARSEC) / minDim),
      orientation3d: DEFAULT_ORIENTATION_3D,
      trackedRef: null,
    }
  }
  const spanKm = activeSystem ? computeSystemSpanKm(activeSystem) : 10 * KM_PER_AU
  return {
    ...camera,
    anchor: {
      kind: 'system',
      systemId: activeSystem?.systemId ?? (camera.anchor.kind === 'system' ? camera.anchor.systemId : 'authored/sol'),
      sectorHint: camera.anchor.kind === 'system' ? camera.anchor.sectorHint : undefined,
      offsetKm: ZERO_VEC3,
    },
    kmPerCssPixel: clampKmPerCssPixel(spanKm / minDim),
    orientation3d: DEFAULT_ORIENTATION_3D,
    trackedRef: null,
  }
}

export function applyTrackedAnchor(
  camera: MultiscaleCameraState,
  activeSystem: MapSystemData | null,
): MultiscaleCameraState {
  if (!camera.trackedRef || !activeSystem || camera.anchor.kind !== 'system') return camera
  const key = objectRefKey(camera.trackedRef)
  const obj = activeSystem.objects.find((o) => objectRefKey(o.ref) === key)
  if (!obj) return camera
  const cur = camera.anchor.offsetKm
  if (cur.x === obj.positionKm.x && cur.y === obj.positionKm.y && cur.z === obj.positionKm.z) {
    return camera
  }
  return {
    ...camera,
    anchor: {
      ...camera.anchor,
      offsetKm: obj.positionKm,
    },
  }
}

export function formatLocationAndScale(
  camera: MultiscaleCameraState,
  activeSystem: MapSystemData | null,
  systems: readonly MapStarSystemItem[],
  viewportMinPx: number,
  interstellarUnit: 'ly' | 'pc',
): { readonly location: string; readonly bandLabel: string } {
  const spanKm = camera.kmPerCssPixel * Math.max(240, viewportMinPx)
  const band = resolveScaleBand(spanKm)
  const bandLabels = {
    galactic: 'Galactic',
    'interstellar-approach': 'Interstellar',
    system: 'System',
    planetary: 'Planetary',
    'local-tactical': 'Local Tactical',
  } as const

  if (camera.anchor.kind === 'galactic') {
    const p = camera.anchor.position.anchorParsecs
    const distPc = Math.hypot(p.x, p.y, p.z)
    const distText =
      distPc < 0.05
        ? 'Sol Sector'
        : interstellarUnit === 'pc'
          ? `${distPc.toFixed(1)} pc from Sol`
          : `${(distPc * (KM_PER_PARSEC / KM_PER_LIGHT_YEAR)).toFixed(1)} ly from Sol`
    return {
      location: distText,
      bandLabel: bandLabels[band],
    }
  }

  const systemId = camera.anchor.systemId
  const sysName =
    activeSystem?.systemId === systemId
      ? activeSystem.displayName
      : systems.find((s) => s.systemId === systemId)?.displayName ?? systemId
  return {
    location: sysName,
    bandLabel: bandLabels[band],
  }
}
