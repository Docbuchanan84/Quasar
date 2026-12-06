// Isolated A2 feasibility contract types for the unified multiscale map.
// Kept outside production routes and A1-owned shell files pending the A3 review gate.

export type Vec3 = {
  readonly x: number
  readonly y: number
  readonly z: number
}

export type Vec2 = {
  readonly x: number
  readonly y: number
}

export type SectorAddress = {
  readonly x: number
  readonly y: number
  readonly z: number
}

/**
 * Mirrors C# `GalacticPosition(AnchorParsecs, OffsetKm)` in SystemReferenceFrame.cs.
 * Keeping the coarse parsec anchor separate from the local kilometre offset prevents
 * float64 cancellation when resolving meter-separated objects far from Sol.
 */
export type GalacticPosition = {
  readonly anchorParsecs: Vec3
  readonly offsetKm: Vec3
}

/**
 * Right-handed orthonormal basis describing a system's local XYZ axes in Galactic space.
 * Mirrors `SystemReferenceFrame` in C#.
 */
export type SystemFrameBasis = {
  readonly anchorParsecs: Vec3
  readonly offsetKm: Vec3
  readonly xAxis: Vec3
  readonly yAxis: Vec3
  readonly zAxis: Vec3
  readonly epochTicks?: string
}

export type CampaignFamily = 'legacy' | 'seeded'

export type CampaignRef = {
  readonly family: CampaignFamily
  readonly campaignId: string
}

export type CelestialBodyKind = 'star' | 'planet' | 'moon' | 'small-body'

/**
 * Typed globally scoped object reference shared across map, navigator tree, inspector,
 * deep links, and multi-window workspaces (reconciled A3 contract).
 * Note: `sectorHint` is strictly a non-identity lookup optimization, never part of objectRefKey().
 */
export type GlobalObjectRef =
  | { readonly kind: 'region'; readonly regionId: string }
  | { readonly kind: 'system'; readonly systemId: string; readonly sectorHint?: SectorAddress }
  | {
      readonly kind: 'body'
      readonly systemId: string
      readonly bodyId: string
      readonly bodyKind?: CelestialBodyKind
      readonly sectorHint?: SectorAddress
    }
  | { readonly kind: 'belt'; readonly systemId: string; readonly beltId: string; readonly sectorHint?: SectorAddress }
  | { readonly kind: 'spacecraft'; readonly systemId: string | null; readonly spacecraftId: string }
  | {
      readonly kind: 'installation'
      readonly systemId: string
      readonly bodyId: string | null
      readonly installationId: string
      readonly sectorHint?: SectorAddress
    }
  | {
      readonly kind: 'surface-vehicle'
      readonly systemId: string
      readonly bodyId: string
      readonly vehicleId: string
      readonly sectorHint?: SectorAddress
    }

export type CampaignObjectRef = CampaignRef & { readonly target: GlobalObjectRef }

export function objectRefKey(ref: GlobalObjectRef): string {
  switch (ref.kind) {
    case 'region':
      return `region:${ref.regionId}`
    case 'system':
      return `system:${ref.systemId}`
    case 'body':
      return `body:${ref.systemId}:${ref.bodyId}`
    case 'belt':
      return `belt:${ref.systemId}:${ref.beltId}`
    case 'spacecraft':
      return `spacecraft:${ref.systemId ?? 'interstellar'}:${ref.spacecraftId}`
    case 'installation':
      return `installation:${ref.systemId}:${ref.bodyId ?? 'orbital'}:${ref.installationId}`
    case 'surface-vehicle':
      return `surface-vehicle:${ref.systemId}:${ref.bodyId}:${ref.vehicleId}`
  }
}

export function sameObjectRef(a: GlobalObjectRef | null, b: GlobalObjectRef | null): boolean {
  if (a === b) return true
  if (!a || !b) return false
  return objectRefKey(a) === objectRefKey(b)
}

/**
 * Canonical high-precision camera focus point.
 * - `galactic`: free point in Sol-centered Galactic space (supports empty interstellar space).
 * - `system`: local float64 kilometre offset inside a specific star system's reference frame.
 */
export type MapAnchor =
  | {
      readonly kind: 'galactic'
      readonly position: GalacticPosition
    }
  | {
      readonly kind: 'system'
      readonly systemId: string
      readonly sectorHint?: SectorAddress
      readonly offsetKm: Vec3
    }

export type MapRendererMode = '2d' | '3d'

export type ScaleBandId =
  | 'galactic'
  | 'interstellar-approach'
  | 'system'
  | 'planetary'
  | 'local-tactical'

export type MapOverlayFlags = {
  readonly orbits: boolean
  readonly labels: boolean
  readonly courses: boolean
  readonly grid: boolean
  readonly belts: boolean
  readonly atmospheres: boolean
  readonly soi: boolean
}

export type MapOrientation3d = {
  readonly alpha: number
  readonly beta: number
}

/**
 * Single authoritative presentation camera state shared by 2D (PixiJS) and 3D (Babylon.js).
 * Selection is stored separately so selecting an object never moves the camera unless
 * Focus/Track is explicitly invoked.
 */
export type MultiscaleCameraState = {
  readonly anchor: MapAnchor
  /** Canonical zoom metric: kilometres represented by one CSS pixel at the focus plane. */
  readonly kmPerCssPixel: number
  readonly rendererMode: MapRendererMode
  readonly orientation3d: MapOrientation3d
  /** Explicit camera follow target (released by pan/two-finger drag; independent of selection). */
  readonly trackedRef: GlobalObjectRef | null
  /** True for legacy single-system campaigns (/api/lab) where galactic space is unavailable. */
  readonly lockToSingleSystem: boolean
  readonly overlays: MapOverlayFlags
}

export type MapViewportSize = {
  readonly widthCssPx: number
  readonly heightCssPx: number
  readonly fovRadians: number
}

export type ScreenMarker = {
  readonly ref: GlobalObjectRef
  readonly label: string
  readonly screenX: number
  readonly screenY: number
  /** Normalized depth in [0, 1] for 3D tie-breaking; 0 in 2D. */
  readonly depth: number
  readonly priority: number
}

export type MarkerCluster = {
  readonly primary: ScreenMarker
  readonly members: readonly ScreenMarker[]
  readonly centerX: number
  readonly centerY: number
}

export type MapPickResult =
  | { readonly kind: 'none' }
  | { readonly kind: 'single'; readonly target: ScreenMarker }
  | { readonly kind: 'ambiguous'; readonly candidates: readonly ScreenMarker[]; readonly screenX: number; readonly screenY: number }
