import type { MapBeltItem } from './mapDataTypes.ts'
import type { Vec3 } from './types.ts'

export type ProceduralBeltRock = {
  readonly id: number
  readonly xKm: number
  readonly yKm: number
  readonly zKm: number
  readonly sizeFactor: number
  readonly spinRad: number
  readonly aspectX: number
  readonly aspectY: number
  readonly aspectZ: number
  readonly icy: boolean
}

function hashCell(a: number, b: number, c: number): number {
  let h = Math.imul(a, 374761393) + Math.imul(b, 668265263) + Math.imul(c, 2147483647)
  h = (h ^ (h >>> 13)) >>> 0
  h = Math.imul(h, 1274126177) >>> 0
  return (h ^ (h >>> 16)) >>> 0
}

function hashString(text: string): number {
  let h = 2166136261
  for (let i = 0; i < text.length; i++) {
    h ^= text.charCodeAt(i)
    h = Math.imul(h, 16777619)
  }
  return h >>> 0
}

/**
 * Deterministically samples lightweight visual-only procedural "floaty rocks" inside the portion
 * of an orbital belt overlapping a camera focus window. Anchored in star-centered polar cells
 * so rocks remain rock-solid as the camera pans/zooms without simulating individual minor bodies.
 */
export function sampleVisibleBeltRocks(
  belt: Pick<MapBeltItem, 'id' | 'kind' | 'innerRadiusKm' | 'outerRadiusKm'>,
  starPosKm: Vec3,
  focusKm: Vec3,
  windowHalfExtentKm: number,
  maxRocks = 180,
): ProceduralBeltRock[] {
  const widthKm = belt.outerRadiusKm - belt.innerRadiusKm
  if (widthKm <= 0 || windowHalfExtentKm <= 0 || maxRocks <= 0) return []

  const dx = focusKm.x - starPosKm.x
  const dy = focusKm.y - starPosKm.y
  const focusR = Math.hypot(dx, dy)

  // Quick radial rejection: skip if focus window cannot intersect the belt annulus
  if (focusR + windowHalfExtentKm * 1.45 < belt.innerRadiusKm) return []
  if (focusR - windowHalfExtentKm * 1.45 > belt.outerRadiusKm) return []

  const icy = belt.kind.toLowerCase().includes('kuiper') || belt.kind.toLowerCase().includes('icy')
  const beltSeed = hashString(belt.id)

  // Choose an adaptive polar cell grid sized to the current zoom window so density stays pleasant
  const targetCellKm = Math.max(widthKm / 120, Math.min(widthKm / 6, windowHalfExtentKm / 4.2))
  const radialMin = Math.max(belt.innerRadiusKm, focusR - windowHalfExtentKm * 1.45)
  const radialMax = Math.min(belt.outerRadiusKm, focusR + windowHalfExtentKm * 1.45)
  if (radialMax <= radialMin) return []

  const rStartIdx = Math.floor((radialMin - belt.innerRadiusKm) / targetCellKm)
  const rEndIdx = Math.ceil((radialMax - belt.innerRadiusKm) / targetCellKm)

  const focusTheta = Math.atan2(dy, dx)
  const fullCircle = focusR < windowHalfExtentKm * 1.65
  const angularHalfSpan = fullCircle
    ? Math.PI
    : Math.min(Math.PI, Math.asin(Math.min(1, (windowHalfExtentKm * 1.45) / Math.max(1, focusR))) + 0.08)

  // Vertical belt half-thickness (~3.5% of belt width, slight inclination spread)
  const verticalSpreadKm = widthKm * 0.035
  const rocks: ProceduralBeltRock[] = []
  const maxCells = maxRocks * 3
  let visited = 0

  for (let ri = rStartIdx; ri <= rEndIdx && rocks.length < maxRocks && visited < maxCells; ri++) {
    const cellR0 = belt.innerRadiusKm + ri * targetCellKm
    const cellR1 = Math.min(belt.outerRadiusKm, cellR0 + targetCellKm)
    if (cellR1 <= belt.innerRadiusKm || cellR0 >= belt.outerRadiusKm) continue
    const midR = (cellR0 + cellR1) * 0.5
    const sectors = Math.max(12, Math.round((2 * Math.PI * midR) / targetCellKm))
    const sectorAngle = (2 * Math.PI) / sectors

    let tStart: number
    let tEnd: number
    if (fullCircle) {
      tStart = 0
      tEnd = sectors - 1
    } else {
      tStart = Math.floor((focusTheta - angularHalfSpan) / sectorAngle)
      tEnd = Math.ceil((focusTheta + angularHalfSpan) / sectorAngle)
    }

    const sectorCount = Math.min(sectors, tEnd - tStart + 1)
    for (let si = 0; si < sectorCount && rocks.length < maxRocks && visited < maxCells; si++) {
      visited++
      const wrappedSector = (((tStart + si) % sectors) + sectors) % sectors
      const h1 = hashCell(ri + 17, wrappedSector + 31, beltSeed)
      // Keep ~68% occupancy with natural radial bell-curve density tapering at belt edges
      const radialNorm = (midR - belt.innerRadiusKm) / widthKm
      const edgeWeight = Math.sin(Math.max(0, Math.min(1, radialNorm)) * Math.PI)
      if ((h1 & 0xff) / 255 > 0.25 + 0.58 * edgeWeight) continue

      const h2 = hashCell(h1, ri * 13 + 7, wrappedSector * 29 + 3)
      const h3 = hashCell(h2, beltSeed ^ 0x9e3779b9, ri + wrappedSector)

      const fracR = ((h1 >>> 8) & 0xfff) / 4096
      const fracA = ((h1 >>> 20) & 0xfff) / 4096
      const fracZ = (((h2 & 0xfff) / 4096) * 2 - 1)

      const rKm = cellR0 + fracR * (cellR1 - cellR0)
      const theta = (wrappedSector + fracA) * sectorAngle
      const xKm = starPosKm.x + Math.cos(theta) * rKm
      const yKm = starPosKm.y + Math.sin(theta) * rKm
      const zKm = starPosKm.z + fracZ * verticalSpreadKm * edgeWeight

      if (
        Math.abs(xKm - focusKm.x) > windowHalfExtentKm * 1.35 ||
        Math.abs(yKm - focusKm.y) > windowHalfExtentKm * 1.35
      ) {
        continue
      }

      const rawSize = ((h2 >>> 12) & 0xfff) / 4096
      // Power-law asteroid size distribution: mostly small pebbles with occasional larger boulders
      const sizeFactor = 0.35 + Math.pow(rawSize, 2.3) * 1.45
      const spinRad = (((h2 >>> 24) & 0xff) / 255) * Math.PI * 2
      const aspectX = 0.72 + ((h3 & 0xff) / 255) * 0.56
      const aspectY = 0.68 + (((h3 >>> 8) & 0xff) / 255) * 0.52
      const aspectZ = 0.58 + (((h3 >>> 16) & 0xff) / 255) * 0.54

      rocks.push({
        id: h1,
        xKm,
        yKm,
        zKm,
        sizeFactor,
        spinRad,
        aspectX,
        aspectY,
        aspectZ,
        icy,
      })
    }
  }

  return rocks
}
