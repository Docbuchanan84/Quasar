import type { GalacticPosition, SystemFrameBasis, Vec2, Vec3 } from './types.ts'

// Canonical physical unit conversions aligned with Quasar.Simulation:
// - GalacticPosition.KilometresPerParsec (SystemReferenceFrame.cs)
// - UniversePresets.LightYearsPerParsec (GalacticSectors.cs)
// - mapRuler.ts kilometresPerAu
// Exact IEEE 754 binary64 value of C#'s GalacticPosition.KilometresPerParsec (30_856_775_814_913.673).
export const KM_PER_PARSEC = 30_856_775_814_913.67
export const LIGHT_YEARS_PER_PARSEC = 3.261563777167433
export const KM_PER_LIGHT_YEAR = KM_PER_PARSEC / LIGHT_YEARS_PER_PARSEC
export const KM_PER_AU = 149_597_870.7
export const METRES_PER_KM = 1_000

/**
 * Documented finite zoom bounds for the unified multiscale map (18.5 orders of magnitude).
 * - Min: 1e-5 km/px (1 cm/px -> ~10 m across a 1000 px desktop viewport, ~4 m on iPhone portrait).
 *   Below this, float64 ULP at outer-system offsets (~40 AU) approaches 1 mm (0.1 px).
 * - Max: 3e13 km/px (~0.97 pc/px -> ~1000 pc across 1000 px, framing the 250 pc API max radius).
 */
export const MIN_KM_PER_CSS_PIXEL = 1e-5
export const MAX_KM_PER_CSS_PIXEL = 3e13

/**
 * Power-of-two scale-band parameters for 3D (Babylon.js) floating-origin rendering.
 * Keeping camera radius inside [16, 256] scene units allows 16x smooth native camera zoom
 * without geometry rebuilds and bounds minZ/maxZ cleanly on 24-bit mobile WebGL depth buffers.
 */
export const SCENE_RADIUS_MIN = 16
export const SCENE_RADIUS_MAX = 256
export const SCENE_RADIUS_TARGET = 64
export const SCENE_BAND_STEP_BITS = 4 // 2^4 = 16x per band step
export const SCENE_CAMERA_MIN_Z = 0.05
export const SCENE_CAMERA_MAX_Z = 50_000

export const ZERO_VEC3: Vec3 = Object.freeze({ x: 0, y: 0, z: 0 })

export const IDENTITY_FRAME_BASIS: SystemFrameBasis = Object.freeze({
  anchorParsecs: ZERO_VEC3,
  offsetKm: ZERO_VEC3,
  xAxis: Object.freeze({ x: 1, y: 0, z: 0 }),
  yAxis: Object.freeze({ x: 0, y: 1, z: 0 }),
  zAxis: Object.freeze({ x: 0, y: 0, z: 1 }),
})

/**
 * Exact Sol ecliptic-to-Galactic basis matching `AuthoredSystems.BuildSolFrame()` in C#.
 * Included here to validate rotated-frame transforms; production B2 should read `frame`
 * from ScopedSystemDefinitionView once exposed by the backend (see Gap G3).
 */
export function createSolFrameBasis(): SystemFrameBasis {
  const x: Vec3 = { x: -0.0548755604162154, y: 0.4941094278755837, z: -0.8676661490190047 }
  const yEq: Vec3 = { x: -0.873437090234885, y: -0.4448296299600112, z: -0.1980763734312015 }
  const zEq: Vec3 = { x: -0.4838350155487132, y: 0.746982244497219, z: 0.4559837761750669 }
  const obliquityRad = ((84381.448 / 3600) * Math.PI) / 180
  const sin = Math.sin(obliquityRad)
  const cos = Math.cos(obliquityRad)
  const y: Vec3 = {
    x: yEq.x * cos + zEq.x * sin,
    y: yEq.y * cos + zEq.y * sin,
    z: yEq.z * cos + zEq.z * sin,
  }
  const z: Vec3 = {
    x: zEq.x * cos - yEq.x * sin,
    y: zEq.y * cos - yEq.y * sin,
    z: zEq.z * cos - yEq.z * sin,
  }
  return {
    anchorParsecs: ZERO_VEC3,
    offsetKm: ZERO_VEC3,
    xAxis: x,
    yAxis: y,
    zAxis: z,
  }
}

export function clampKmPerCssPixel(value: number): number {
  if (!Number.isFinite(value) || value <= 0) return MIN_KM_PER_CSS_PIXEL
  return Math.max(MIN_KM_PER_CSS_PIXEL, Math.min(MAX_KM_PER_CSS_PIXEL, value))
}

/**
 * High-precision displacement `target - origin` in kilometres.
 * Mirrors C# `GalacticPosition.DisplacementFrom`: subtracts parsec anchors and local
 * kilometre offsets separately so matching anchors cancel identically to 0.
 */
export function displacementGalacticKm(target: GalacticPosition, origin: GalacticPosition): Vec3 {
  const dAnchorX = target.anchorParsecs.x - origin.anchorParsecs.x
  const dAnchorY = target.anchorParsecs.y - origin.anchorParsecs.y
  const dAnchorZ = target.anchorParsecs.z - origin.anchorParsecs.z
  const dOffsetX = target.offsetKm.x - origin.offsetKm.x
  const dOffsetY = target.offsetKm.y - origin.offsetKm.y
  const dOffsetZ = target.offsetKm.z - origin.offsetKm.z
  return {
    x: dAnchorX * KM_PER_PARSEC + dOffsetX,
    y: dAnchorY * KM_PER_PARSEC + dOffsetY,
    z: dAnchorZ * KM_PER_PARSEC + dOffsetZ,
  }
}

/**
 * Same-frame camera-relative offset in float64 kilometres.
 */
export function subtractVec3(a: Vec3, b: Vec3): Vec3 {
  return { x: a.x - b.x, y: a.y - b.y, z: a.z - b.z }
}

/** Rotate a system-local vector into Galactic axes using the system frame's orthonormal basis. */
export function systemToGalacticVector(local: Vec3, basis: SystemFrameBasis): Vec3 {
  return {
    x: basis.xAxis.x * local.x + basis.yAxis.x * local.y + basis.zAxis.x * local.z,
    y: basis.xAxis.y * local.x + basis.yAxis.y * local.y + basis.zAxis.y * local.z,
    z: basis.xAxis.z * local.x + basis.yAxis.z * local.y + basis.zAxis.z * local.z,
  }
}

/** Unrotate a Galactic vector into system-local axes using the transpose of the orthonormal basis. */
export function galacticToSystemVector(galactic: Vec3, basis: SystemFrameBasis): Vec3 {
  return {
    x: galactic.x * basis.xAxis.x + galactic.y * basis.xAxis.y + galactic.z * basis.xAxis.z,
    y: galactic.x * basis.yAxis.x + galactic.y * basis.yAxis.y + galactic.z * basis.yAxis.z,
    z: galactic.x * basis.zAxis.x + galactic.y * basis.zAxis.y + galactic.z * basis.zAxis.z,
  }
}

/** Convert a system-local point (km) into a dual-component GalacticPosition. */
export function systemPointToGalactic(localKm: Vec3, basis: SystemFrameBasis): GalacticPosition {
  const rotated = systemToGalacticVector(localKm, basis)
  return {
    anchorParsecs: basis.anchorParsecs,
    offsetKm: {
      x: basis.offsetKm.x + rotated.x,
      y: basis.offsetKm.y + rotated.y,
      z: basis.offsetKm.z + rotated.z,
    },
  }
}

/** Convert a dual-component GalacticPosition into system-local km relative to a system frame. */
export function galacticPointToSystemKm(point: GalacticPosition, basis: SystemFrameBasis): Vec3 {
  const frameOrigin: GalacticPosition = {
    anchorParsecs: basis.anchorParsecs,
    offsetKm: basis.offsetKm,
  }
  const galacticDeltaKm = displacementGalacticKm(point, frameOrigin)
  return galacticToSystemVector(galacticDeltaKm, basis)
}

/**
 * Exact 2D <-> 3D scale equivalence on the screen-parallel plane through the camera focus pivot.
 */
export function kmPerPixelToCameraDistanceKm(
  kmPerCssPixel: number,
  viewportHeightCssPx: number,
  fovRadians: number,
): number {
  const height = Math.max(1, viewportHeightCssPx)
  return (kmPerCssPixel * height) / (2 * Math.tan(fovRadians / 2))
}

export function cameraDistanceKmToKmPerPixel(
  cameraDistanceKm: number,
  viewportHeightCssPx: number,
  fovRadians: number,
): number {
  const height = Math.max(1, viewportHeightCssPx)
  return (2 * cameraDistanceKm * Math.tan(fovRadians / 2)) / height
}

export type SceneScaleBand = {
  /** Integer power-of-two exponent k where sceneUnitsPerKm = 2^k. */
  readonly exponent: number
  /** Exact power-of-two multiplier (zero mantissa rounding error in IEEE 754). */
  readonly sceneUnitsPerKm: number
  /** Normalized Babylon ArcRotateCamera radius in [SCENE_RADIUS_MIN, SCENE_RADIUS_MAX]. */
  readonly cameraRadiusSceneUnits: number
}

/**
 * Selects a power-of-two scale exponent k (multiples of SCENE_BAND_STEP_BITS) so that
 * `cameraDistanceKm * 2^k` stays inside [SCENE_RADIUS_MIN, SCENE_RADIUS_MAX].
 * If `previousExponent` already keeps radius within bounds, it is retained to avoid
 * unnecessary scene rebases during continuous zoom.
 */
export function selectSceneScaleBand(
  cameraDistanceKm: number,
  previousExponent?: number,
): SceneScaleBand {
  const safeDist = Math.max(1e-6, cameraDistanceKm)
  if (previousExponent !== undefined) {
    const prevScale = 2 ** previousExponent
    const prevRadius = safeDist * prevScale
    if (prevRadius >= SCENE_RADIUS_MIN && prevRadius <= SCENE_RADIUS_MAX) {
      return {
        exponent: previousExponent,
        sceneUnitsPerKm: prevScale,
        cameraRadiusSceneUnits: prevRadius,
      }
    }
  }
  const idealExponent = Math.log2(SCENE_RADIUS_TARGET / safeDist)
  const quantized = Math.round(idealExponent / SCENE_BAND_STEP_BITS) * SCENE_BAND_STEP_BITS
  let exponent = quantized
  let scale = 2 ** exponent
  let radius = safeDist * scale
  while (radius < SCENE_RADIUS_MIN) {
    exponent += SCENE_BAND_STEP_BITS
    scale = 2 ** exponent
    radius = safeDist * scale
  }
  while (radius > SCENE_RADIUS_MAX) {
    exponent -= SCENE_BAND_STEP_BITS
    scale = 2 ** exponent
    radius = safeDist * scale
  }
  return { exponent, sceneUnitsPerKm: scale, cameraRadiusSceneUnits: radius }
}

/**
 * Converts a camera-relative float64 kilometre offset into GPU-safe float32 scene coordinates.
 * Subtraction happens in float64 BEFORE multiplying by the exact power-of-two scale factor
 * and rounding to IEEE 754 binary32 (WebGL shader precision).
 */
export function toFloatingOriginSceneFloat32(
  relativeKm: Vec3,
  sceneUnitsPerKm: number,
): Vec3 {
  return {
    x: Math.fround(relativeKm.x * sceneUnitsPerKm),
    y: Math.fround(relativeKm.y * sceneUnitsPerKm),
    z: Math.fround(relativeKm.z * sceneUnitsPerKm),
  }
}

/**
 * Projects a camera-relative float64 kilometre offset directly into 2D CSS pixel coordinates
 * (world +X right, world +Y up -> screen -Y).
 */
export function projectRelativeKmTo2dCss(
  relativeKm: Vec3,
  kmPerCssPixel: number,
  viewportWidthCssPx: number,
  viewportHeightCssPx: number,
): Vec2 {
  return {
    x: viewportWidthCssPx / 2 + relativeKm.x / kmPerCssPixel,
    y: viewportHeightCssPx / 2 - relativeKm.y / kmPerCssPixel,
  }
}

/**
 * Compute IEEE 754 float64 ULP (unit in the last place) at magnitude `value` in kilometres.
 * Used to verify documented numeric limits without guessing.
 */
export function float64UlpKm(valueKm: number): number {
  const mag = Math.abs(valueKm)
  if (mag === 0) return Number.MIN_VALUE
  const exp = Math.floor(Math.log2(mag))
  return 2 ** (exp - 52)
}

/**
 * Liang-Barsky float64 segment clipping against an expanded 2D viewport rectangle.
 * Prevents huge orbit or trajectory vertices (e.g., 1e11 px at meter zoom) from entering
 * PixiJS WebGL float32 vertex buffers.
 */
export function clipSegmentToRect(
  a: Vec2,
  b: Vec2,
  minX: number,
  minY: number,
  maxX: number,
  maxY: number,
): [Vec2, Vec2] | null {
  const dx = b.x - a.x
  const dy = b.y - a.y
  let t0 = 0
  let t1 = 1

  const p = [-dx, dx, -dy, dy]
  const q = [a.x - minX, maxX - a.x, a.y - minY, maxY - a.y]

  for (let i = 0; i < 4; i++) {
    if (p[i] === 0) {
      if (q[i] < 0) return null
    } else {
      const r = q[i] / p[i]
      if (p[i] < 0) {
        if (r > t1) return null
        if (r > t0) t0 = r
      } else {
        if (r < t0) return null
        if (r < t1) t1 = r
      }
    }
  }

  return [
    { x: a.x + t0 * dx, y: a.y + t0 * dy },
    { x: a.x + t1 * dx, y: a.y + t1 * dy },
  ]
}

/**
 * Clips an open or closed polyline in float64 CSS pixel space into visible sub-polylines
 * bounded strictly within `[-marginPx, width + marginPx] x [-marginPx, height + marginPx]`.
 */
export function clipPolylineToViewport(
  points: readonly Vec2[],
  widthCssPx: number,
  heightCssPx: number,
  marginPx = 64,
): Vec2[][] {
  if (points.length < 2) return []
  const minX = -marginPx
  const minY = -marginPx
  const maxX = widthCssPx + marginPx
  const maxY = heightCssPx + marginPx

  const strips: Vec2[][] = []
  let current: Vec2[] | null = null

  for (let i = 1; i < points.length; i++) {
    const clipped = clipSegmentToRect(points[i - 1], points[i], minX, minY, maxX, maxY)
    if (!clipped) {
      current = null
      continue
    }
    const [p0, p1] = clipped
    if (
      current &&
      Math.hypot(current[current.length - 1].x - p0.x, current[current.length - 1].y - p0.y) <= 1e-6
    ) {
      current.push(p1)
    } else {
      current = [p0, p1]
      strips.push(current)
    }
  }
  return strips
}
