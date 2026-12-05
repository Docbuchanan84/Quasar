import {
  KM_PER_AU,
  KM_PER_LIGHT_YEAR,
  KM_PER_PARSEC,
  METRES_PER_KM,
  displacementGalacticKm,
  galacticPointToSystemKm,
  systemPointToGalactic,
} from './precision.ts'
import {
  objectRefKey,
  type GalacticPosition,
  type MapAnchor,
  type MapPickResult,
  type MarkerCluster,
  type ScaleBandId,
  type ScreenMarker,
  type SectorAddress,
  type SystemFrameBasis,
} from './types.ts'

export type MultiscaleRuler = {
  readonly label: string
  readonly value: number
  readonly unit: 'pc' | 'ly' | 'AU' | 'km' | 'm'
  readonly widthPx: number
}

const DEFAULT_MAX_BAR_WIDTH_PX = 140
const numberFormat = new Intl.NumberFormat('en-US', { maximumFractionDigits: 3 })

/**
 * Adaptive 1-2-5 multiscale ruler covering galactic parsecs/light-years down to metres.
 * Extends `mapRuler.ts` continuously across all 5 scale bands.
 */
export function formatMultiscaleRuler(
  kmPerCssPixel: number,
  options?: { readonly maxBarWidthPx?: number; readonly interstellarUnit?: 'ly' | 'pc' },
): MultiscaleRuler | null {
  const maxWidth = options?.maxBarWidthPx ?? DEFAULT_MAX_BAR_WIDTH_PX
  const maxKm = maxWidth * kmPerCssPixel
  if (!Number.isFinite(maxKm) || maxKm <= 0) return null

  const interstellarUnit = options?.interstellarUnit ?? 'ly'
  let unit: MultiscaleRuler['unit']
  let kmPerUnit: number

  if (interstellarUnit === 'pc' && maxKm >= 0.5 * KM_PER_PARSEC) {
    unit = 'pc'
    kmPerUnit = KM_PER_PARSEC
  } else if (maxKm >= 0.5 * KM_PER_LIGHT_YEAR) {
    unit = interstellarUnit === 'pc' ? 'pc' : 'ly'
    kmPerUnit = unit === 'pc' ? KM_PER_PARSEC : KM_PER_LIGHT_YEAR
  } else if (maxKm >= KM_PER_AU) {
    unit = 'AU'
    kmPerUnit = KM_PER_AU
  } else if (maxKm >= 1) {
    unit = 'km'
    kmPerUnit = 1
  } else {
    unit = 'm'
    kmPerUnit = 1 / METRES_PER_KM
  }

  const maxInUnits = maxKm / kmPerUnit
  const magnitude = 10 ** Math.floor(Math.log10(maxInUnits))
  const step = maxInUnits >= 5 * magnitude ? 5 : maxInUnits >= 2 * magnitude ? 2 : 1
  const value = step * magnitude
  const widthPx = (value * kmPerUnit) / kmPerCssPixel

  return {
    label: `${numberFormat.format(value)} ${unit}`,
    value,
    unit,
    widthPx,
  }
}

// Scale-band nominal span boundaries (km across min viewport dimension).
export const BAND_GALACTIC_MIN_KM = 0.5 * KM_PER_PARSEC // ~1.54e13 km (~1.63 ly)
export const BAND_APPROACH_MIN_KM = 1_000 * KM_PER_AU // ~1.50e11 km
export const BAND_SYSTEM_MIN_KM = 0.1 * KM_PER_AU // ~1.50e7 km
export const BAND_PLANETARY_MIN_KM = 50_000 // 50,000 km

// Frame entry / exit hysteresis thresholds (2x deadband prevents thrashing near boundaries).
export const SYSTEM_FRAME_ENTER_SPAN_KM = 0.1 * KM_PER_PARSEC // ~20,626 AU
export const SYSTEM_FRAME_EXIT_SPAN_KM = 0.25 * KM_PER_PARSEC // ~51,566 AU
export const SYSTEM_CAPTURE_RADIUS_KM = 0.15 * KM_PER_PARSEC // ~30,940 AU

/**
 * Classifies the semantic zoom band from viewport span (km across min viewport axis).
 */
export function resolveScaleBand(viewSpanKm: number): ScaleBandId {
  if (viewSpanKm >= BAND_GALACTIC_MIN_KM) return 'galactic'
  if (viewSpanKm >= BAND_APPROACH_MIN_KM) return 'interstellar-approach'
  if (viewSpanKm >= BAND_SYSTEM_MIN_KM) return 'system'
  if (viewSpanKm >= BAND_PLANETARY_MIN_KM) return 'planetary'
  return 'local-tactical'
}

export type CandidateSystemAnchor = {
  readonly systemId: string
  readonly sectorHint: SectorAddress
  readonly frame: SystemFrameBasis
}

export type FrameTransitionResult = {
  readonly anchor: MapAnchor
  readonly transitioned: boolean
  readonly reason: 'unchanged' | 'entered-system' | 'exited-system' | 'locked-single-system'
}

/**
 * Hysteretic Galactic <-> System frame transition.
 * - Entering a system happens only when zooming inside SYSTEM_FRAME_ENTER_SPAN_KM near a
 *   visible system (within SYSTEM_CAPTURE_RADIUS_KM), preserving exact physical focus.
 * - Zooming deeply into empty interstellar space stays cleanly in `galactic` frame.
 * - Exiting a system back to `galactic` requires zooming past SYSTEM_FRAME_EXIT_SPAN_KM
 *   (2.5x wider than entry), eliminating oscillation or API thrash.
 * - Legacy single-system campaigns (`lockToSingleSystem = true`) never leave their system frame.
 */
export function evaluateFrameTransition(
  currentAnchor: MapAnchor,
  viewSpanKm: number,
  nearbySystems: readonly CandidateSystemAnchor[],
  lockToSingleSystem: boolean,
): FrameTransitionResult {
  if (lockToSingleSystem) {
    return { anchor: currentAnchor, transitioned: false, reason: 'locked-single-system' }
  }

  if (currentAnchor.kind === 'galactic') {
    if (viewSpanKm > SYSTEM_FRAME_ENTER_SPAN_KM || nearbySystems.length === 0) {
      return { anchor: currentAnchor, transitioned: false, reason: 'unchanged' }
    }

    let nearest: CandidateSystemAnchor | null = null
    let bestDistKm = Infinity
    for (const candidate of nearbySystems) {
      const origin: GalacticPosition = {
        anchorParsecs: candidate.frame.anchorParsecs,
        offsetKm: candidate.frame.offsetKm,
      }
      const delta = displacementGalacticKm(currentAnchor.position, origin)
      const dist = Math.hypot(delta.x, delta.y, delta.z)
      if (dist < bestDistKm) {
        bestDistKm = dist
        nearest = candidate
      }
    }

    if (!nearest || bestDistKm > SYSTEM_CAPTURE_RADIUS_KM) {
      return { anchor: currentAnchor, transitioned: false, reason: 'unchanged' }
    }

    const offsetKm = galacticPointToSystemKm(currentAnchor.position, nearest.frame)
    return {
      anchor: {
        kind: 'system',
        systemId: nearest.systemId,
        sectorHint: nearest.sectorHint,
        offsetKm,
      },
      transitioned: true,
      reason: 'entered-system',
    }
  }

  // Currently in a system frame: exit to galactic only beyond the outer hysteresis threshold.
  if (viewSpanKm < SYSTEM_FRAME_EXIT_SPAN_KM) {
    return { anchor: currentAnchor, transitioned: false, reason: 'unchanged' }
  }

  const currentSystem = nearbySystems.find((s) => s.systemId === currentAnchor.systemId)
  if (!currentSystem) {
    return { anchor: currentAnchor, transitioned: false, reason: 'unchanged' }
  }

  const galacticPosition = systemPointToGalactic(currentAnchor.offsetKm, currentSystem.frame)
  return {
    anchor: {
      kind: 'galactic',
      position: galacticPosition,
    },
    transitioned: true,
    reason: 'exited-system',
  }
}

export type BodyLodInput = {
  readonly id: string
  readonly kind: 'star' | 'planet' | 'moon' | 'small-body' | 'station' | 'spacecraft'
  readonly parentId: string | null
  readonly radiusKm: number
  readonly semiMajorAxisKm: number | null
}

export type BodyLodDecision = {
  readonly visible: boolean
  /** True when the body's physical radius projects large enough to render true-scale geometry instead of an icon. */
  readonly renderTrueScale: boolean
  readonly projectedRadiusPx: number
  readonly orbitVisible: boolean
}

export const MIN_CHILD_ORBIT_RADIUS_PX = 18
export const MIN_TRUE_SCALE_RADIUS_PX = 6

/**
 * Data-driven hierarchy LOD replacing the hardcoded `'star-sun'` check in `mapCoordinates.ts`.
 * Works identically for Sol, Helios, and generated star systems.
 */
export function evaluateBodyLod(
  body: BodyLodInput,
  primaryBodyId: string | null,
  kmPerCssPixel: number,
  selectedLocalId: string | null,
  focusedLocalId: string | null,
): BodyLodDecision {
  const projectedRadiusPx = body.radiusKm > 0 ? body.radiusKm / kmPerCssPixel : 0
  const renderTrueScale = projectedRadiusPx >= MIN_TRUE_SCALE_RADIUS_PX
  const orbitRadiusPx = body.semiMajorAxisKm != null ? body.semiMajorAxisKm / kmPerCssPixel : Infinity

  const isSelectedOrFocused = body.id === selectedLocalId || body.id === focusedLocalId
  const isChildOfFocused = focusedLocalId !== null && body.parentId === focusedLocalId
  const isPrimaryOrTopLevel =
    body.id === primaryBodyId ||
    body.parentId === null ||
    body.parentId === primaryBodyId ||
    body.kind === 'star' ||
    body.kind === 'spacecraft'

  if (isSelectedOrFocused || isChildOfFocused || isPrimaryOrTopLevel) {
    const orbitVisible =
      body.semiMajorAxisKm !== null &&
      (isSelectedOrFocused || isChildOfFocused || orbitRadiusPx >= 4)
    return { visible: true, renderTrueScale, projectedRadiusPx, orbitVisible }
  }

  // Secondary satellites/stations appear once their orbit spans enough CSS pixels to separate cleanly.
  const visible = orbitRadiusPx >= MIN_CHILD_ORBIT_RADIUS_PX || renderTrueScale
  return {
    visible,
    renderTrueScale,
    projectedRadiusPx,
    orbitVisible: visible && body.semiMajorAxisKm !== null,
  }
}

export const TOUCH_HIT_RADIUS_PX = 24
export const CLUSTER_MERGE_RADIUS_PX = 14

function compareOrdinal(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0
}

function compareCandidates(a: ScreenMarker, b: ScreenMarker, x: number, y: number): number {
  const da = Math.hypot(a.screenX - x, a.screenY - y)
  const db = Math.hypot(b.screenX - x, b.screenY - y)
  if (Math.abs(da - db) > 1.5) return da - db
  if (a.priority !== b.priority) return b.priority - a.priority
  if (Math.abs(a.depth - b.depth) > 1e-6) return a.depth - b.depth
  return compareOrdinal(objectRefKey(a.ref), objectRefKey(b.ref))
}

/**
 * Shared 2D/3D screen-space hit selection with deterministic overlapping-stack disambiguation.
 * Prevents co-located ships/stations/moons from permanently occluding each other at wide zoom.
 */
export function pickMarkersAtPoint(
  markers: readonly ScreenMarker[],
  x: number,
  y: number,
  hitRadiusPx = TOUCH_HIT_RADIUS_PX,
  clusterRadiusPx = CLUSTER_MERGE_RADIUS_PX,
): MapPickResult {
  const hits: ScreenMarker[] = []
  for (const marker of markers) {
    if (Math.hypot(marker.screenX - x, marker.screenY - y) <= hitRadiusPx) {
      hits.push(marker)
    }
  }
  if (hits.length === 0) return { kind: 'none' }

  hits.sort((a, b) => compareCandidates(a, b, x, y))
  if (hits.length === 1) return { kind: 'single', target: hits[0] }

  const primary = hits[0]
  const stacked = hits.filter(
    (candidate) => Math.hypot(candidate.screenX - primary.screenX, candidate.screenY - primary.screenY) <= clusterRadiusPx,
  )
  if (stacked.length <= 1) return { kind: 'single', target: primary }

  return {
    kind: 'ambiguous',
    candidates: stacked,
    screenX: primary.screenX,
    screenY: primary.screenY,
  }
}

/**
 * Deterministic O(N) screen-space grid clustering so overlapping markers display a `+N` stack badge
 * without quadratic cost when 2,000+ star systems are visible in the galactic viewport.
 */
export function clusterScreenMarkers(
  markers: readonly ScreenMarker[],
  mergeRadiusPx = CLUSTER_MERGE_RADIUS_PX,
): MarkerCluster[] {
  const keyed = markers.map((marker) => ({ marker, key: objectRefKey(marker.ref) }))
  keyed.sort((a, b) => {
    if (a.marker.priority !== b.marker.priority) return b.marker.priority - a.marker.priority
    if (Math.abs(a.marker.depth - b.marker.depth) > 1e-6) return a.marker.depth - b.marker.depth
    return compareOrdinal(a.key, b.key)
  })

  const cellSize = Math.max(1, mergeRadiusPx)
  const mergeRadiusSq = mergeRadiusPx * mergeRadiusPx
  type MutableCluster = { primary: ScreenMarker; members: ScreenMarker[] }
  const clusters: MutableCluster[] = []
  const grid = new Map<number, MutableCluster[]>()
  const cellKey = (cx: number, cy: number) => (cx + 1_048_576) * 2_097_152 + (cy + 1_048_576)

  for (const { marker } of keyed) {
    const cx = Math.floor(marker.screenX / cellSize)
    const cy = Math.floor(marker.screenY / cellSize)
    let targetCluster: MutableCluster | null = null
    let bestDistSq = mergeRadiusSq

    for (let dx = -1; dx <= 1; dx++) {
      for (let dy = -1; dy <= 1; dy++) {
        const bucket = grid.get(cellKey(cx + dx, cy + dy))
        if (!bucket) continue
        for (const cluster of bucket) {
          const rx = cluster.primary.screenX - marker.screenX
          const ry = cluster.primary.screenY - marker.screenY
          const distSq = rx * rx + ry * ry
          if (distSq <= bestDistSq) {
            bestDistSq = distSq
            targetCluster = cluster
          }
        }
      }
    }

    if (targetCluster) {
      targetCluster.members.push(marker)
    } else {
      const created: MutableCluster = { primary: marker, members: [marker] }
      clusters.push(created)
      const key = cellKey(cx, cy)
      const bucket = grid.get(key)
      if (bucket) bucket.push(created)
      else grid.set(key, [created])
    }
  }

  return clusters.map((cluster) => ({
    primary: cluster.primary,
    members: cluster.members,
    centerX: cluster.primary.screenX,
    centerY: cluster.primary.screenY,
  }))
}
