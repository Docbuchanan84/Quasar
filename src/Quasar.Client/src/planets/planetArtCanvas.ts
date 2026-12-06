import earthTextureUrl from './textures/earth.webp'
import marsTextureUrl from './textures/mars.webp'
import {
  buildPlanetArtSpec,
  clamp01,
  fbm3d,
  lerpRgb,
  planetArtCacheKey,
  type PlanetArtInput,
  type PlanetArtSpec,
  type PlanetRingSpec,
  type Rgb,
} from './planetArtModel.ts'

export const PLANET_ART_CANVAS_SIZE = 160
export const PLANET_DISC_RADIUS_PX = 40
export const PLANET_EQUIRECT_WIDTH = 256
export const PLANET_EQUIRECT_HEIGHT = 128

const MAX_CACHE_ENTRIES = 96
const MAX_EQUIRECT_ENTRIES = 48

type CacheEntry = {
  readonly canvas: HTMLCanvasElement
  readonly hasPhoto: boolean
  dataUrl: string | null
}

export type EquirectTextureBundle = {
  readonly diffuseCanvas: HTMLCanvasElement | null
  readonly emissiveCanvas: HTMLCanvasElement | null
  readonly photoUrl: string | null
  readonly spec: PlanetArtSpec
}

const portraitCache = new Map<string, CacheEntry>()
const polarAlbedo2dCache = new Map<string, CacheEntry>()
const equirectCache = new Map<string, EquirectTextureBundle>()
const ringDiscCache = new Map<string, HTMLCanvasElement>()
const starGlowCache = new Map<string, HTMLCanvasElement>()
let terminatorAirlessCanvas: HTMLCanvasElement | null = null
let terminatorAtmoCanvas: HTMLCanvasElement | null = null

const textureReadyListeners = new Set<() => void>()

type DecodedPhoto = {
  readonly width: number
  readonly height: number
  readonly data: Uint8ClampedArray
}

const photoData = new Map<'earth' | 'mars', DecodedPhoto>()
const photoLoading = new Set<'earth' | 'mars'>()

function notifyTextureReady() {
  for (const listener of textureReadyListeners) listener()
}

function invalidateFallbackEntries(cache: Map<string, CacheEntry>) {
  for (const [cacheKey, entry] of cache.entries()) {
    if (!entry.hasPhoto && (cacheKey.includes('planet-earth') || cacheKey.includes('planet-mars'))) {
      cache.delete(cacheKey)
    }
  }
}

function ensurePhotoLoaded(key: 'earth' | 'mars') {
  if (photoData.has(key) || photoLoading.has(key) || typeof Image === 'undefined' || typeof document === 'undefined') {
    return
  }
  photoLoading.add(key)
  const img = new Image()
  img.decoding = 'async'
  img.onload = () => {
    try {
      const w = Math.min(512, img.naturalWidth || 256)
      const h = Math.min(256, img.naturalHeight || 128)
      const off = document.createElement('canvas')
      off.width = w
      off.height = h
      const ctx = off.getContext('2d')
      if (ctx) {
        ctx.drawImage(img, 0, 0, w, h)
        const pixels = ctx.getImageData(0, 0, w, h)
        photoData.set(key, { width: w, height: h, data: pixels.data })
        invalidateFallbackEntries(portraitCache)
        invalidateFallbackEntries(polarAlbedo2dCache)
        notifyTextureReady()
      }
    } finally {
      photoLoading.delete(key)
    }
  }
  img.onerror = () => {
    photoLoading.delete(key)
  }
  img.src = key === 'earth' ? earthTextureUrl : marsTextureUrl
}

export function subscribePlanetArtTextures(listener: () => void): () => void {
  textureReadyListeners.add(listener)
  return () => {
    textureReadyListeners.delete(listener)
  }
}

type SurfaceSample = {
  r: number
  g: number
  b: number
  isOcean: boolean
  emissiveBoost: number
  bumpShade: number
}

/**
 * Shared 3D spherical geophysical surface evaluator used identically by:
 * - Inspector pre-lit equatorial portraits
 * - 2D tactical map North-Polar orthographic sprites (lit dynamically by real star direction)
 * - 3D Babylon equirectangular globe textures (lit dynamically by real star PointLight)
 */
function sampleSurfaceAtSpherePoint(
  spec: PlanetArtSpec,
  rx: number,
  ry: number,
  rz: number,
  lx: number,
  ly: number,
  lz: number,
  includeBump: boolean,
  includeAtmosphere: boolean,
  out: SurfaceSample,
) {
  const seed = spec.seed
  const isGaseous =
    spec.archetype === 'gas-giant' || spec.archetype === 'ice-giant' || spec.archetype === 'sub-neptune'
  out.isOcean = false
  out.emissiveBoost = 0
  out.bumpShade = 0

  if (spec.archetype === 'star') {
    const gran = fbm3d(rx * 5.2, ry * 5.2, rz * 5.2, seed, 3)
    const col = lerpRgb(spec.starMid, spec.starCore, clamp01(0.42 + gran * 0.58))
    out.r = col[0]
    out.g = col[1]
    out.b = col[2]
    return
  }

  if (isGaseous) {
    const warp = (fbm3d(rx * 2.8, ry * 4.5, rz * 2.8, seed + 17, 3) - 0.5) * spec.bandTurbulence
    const eddy = (fbm3d(rx * 6.5, ry * 12.0, rz * 6.5, seed + 71, 2) - 0.5) * spec.bandTurbulence * 0.45
    const bandCoord = (ry + warp + eddy) * spec.bandFrequency
    const wave = Math.sin(bandCoord * Math.PI) * 0.5 + 0.5
    const subWave = Math.cos(bandCoord * Math.PI * 2.1 + warp * 5) * 0.5 + 0.5

    const cA = lerpRgb(spec.bandColors[0], spec.bandColors[1], wave)
    const cB = lerpRgb(spec.bandColors[2], spec.bandColors[3], subWave)
    const mixT = clamp01(0.28 + subWave * 0.48 + eddy * 0.8)
    let col = lerpRgb(cA, cB, mixT)

    if (spec.storms.length > 0) {
      const lon = Math.atan2(rx, rz)
      for (const storm of spec.storms) {
        const dLon = (lon - storm.lon) / storm.rx
        const dLat = (ry - storm.lat) / storm.ry
        const d2 = dLon * dLon + dLat * dLat
        if (d2 < 1.0) {
          const swirl = Math.pow(1 - d2, 1.35)
          col = lerpRgb(col, storm.color, swirl * 0.88)
        }
      }
    }
    out.r = col[0]
    out.g = col[1]
    out.b = col[2]
    return
  }

  // Solid worlds — Aurora v3.3 layered geophysical model:
  const baseH = fbm3d(rx * 2.4 + 1.3, ry * 2.4 - 0.7, rz * 2.4 + 2.1, seed, 4)
  const ridgeRaw = Math.abs(fbm3d(rx * 5.1, ry * 5.1, rz * 5.1, seed + 307, 3) * 2 - 1)
  const ridge = 1 - ridgeRaw
  let elev = clamp01(baseH * 0.78 + ridge * ridge * 0.22)

  // Impact craters
  if (spec.craters.length > 0) {
    for (const crater of spec.craters) {
      const dx = rx - crater.x
      const dy = ry - crater.y
      const dz = rz - crater.z
      const dist = Math.hypot(dx, dy, dz)
      const outer = crater.radius * 1.24
      if (dist < outer) {
        const normD = dist / crater.radius
        if (normD < 1.0) {
          const bowl = (1 - normD * normD) * crater.depth * 0.32
          elev = clamp01(elev - bowl)
          if (includeBump) {
            out.bumpShade += (dx * lx + dy * ly + dz * lz) * (1.2 / crater.radius) * 0.22
          }
        } else {
          const rimT = 1 - (normD - 1.0) / 0.24
          elev = clamp01(elev + rimT * crater.depth * 0.14)
          if (includeBump) out.bumpShade += rimT * 0.08
        }
      }
    }
  }

  let col: Rgb
  if (spec.archetype === 'wet-terrestrial' && elev < spec.oceanLevel) {
    out.isOcean = true
    const depthT = clamp01(elev / Math.max(0.05, spec.oceanLevel))
    col = lerpRgb(spec.oceanDeep, spec.oceanShallow, Math.pow(depthT, 2.2))
  } else {
    const landT =
      spec.archetype === 'wet-terrestrial'
        ? clamp01((elev - spec.oceanLevel) / Math.max(0.08, 1 - spec.oceanLevel))
        : elev
    if (landT < 0.36) {
      col = lerpRgb(spec.surfaceLow, spec.surfaceMid, landT / 0.36)
    } else if (landT < 0.74) {
      col = lerpRgb(spec.surfaceMid, spec.surfaceHigh, (landT - 0.36) / 0.38)
    } else {
      col = lerpRgb(spec.surfaceHigh, spec.surfacePeak, (landT - 0.74) / 0.26)
    }

    if (spec.archetype === 'wet-terrestrial' && Math.abs(ry) < 0.26 && landT > 0.14 && landT < 0.72) {
      const dryFactor = (1 - Math.abs(ry) / 0.26) * clamp01(baseH * 1.4 - 0.35)
      col = lerpRgb(col, spec.surfaceHigh, dryFactor * 0.45)
    }
  }

  // Ice fracture lineae (Europa/Enceladus) or volcanic magma rifts
  if (spec.fissureStrength > 0) {
    const crackA = Math.abs(fbm3d(rx * 4.2, ry * 4.2, rz * 4.2, seed + 911, 3) - 0.5)
    const crackB = Math.abs(fbm3d(rx * 6.8 + 3.1, ry * 6.8, rz * 6.8 - 1.7, seed + 1451, 2) - 0.5)
    const line = clamp01(1 - Math.min(crackA, crackB) * 26)
    if (line > 0.05) {
      const strength = line * spec.fissureStrength
      col = lerpRgb(col, spec.fissureColor, strength)
      if (spec.fissureEmissive) {
        out.emissiveBoost = strength * 0.95
      }
    }
  }

  // Polar ice caps
  const iceNoise = (baseH - 0.5) * 0.14
  if (Math.abs(ry) + iceNoise > spec.polarIceLat) {
    const cap = clamp01((Math.abs(ry) + iceNoise - spec.polarIceLat) * 9)
    col = lerpRgb(col, spec.iceColor, cap * 0.92)
    if (cap > 0.45) out.isOcean = false
  }

  // Dynamic cloud deck layer (hidden when Atmospheres overlay is toggled OFF for clear surface inspection)
  if (includeAtmosphere && spec.cloudCoverage > 0.02 && spec.cloudOpacity > 0.02) {
    const cloudNoise = fbm3d(rx * 3.4 + 4.2, ry * 5.2 - 1.9, rz * 3.4 + 0.8, seed + 2203, 3)
    const threshold = 1 - spec.cloudCoverage
    if (cloudNoise > threshold) {
      const cAmt = clamp01(((cloudNoise - threshold) / Math.max(0.08, 1 - threshold)) * 1.45) * spec.cloudOpacity
      col = lerpRgb(col, spec.cloudColor, cAmt)
      if (cAmt > 0.35) out.isOcean = false
    }
  }

  out.r = col[0]
  out.g = col[1]
  out.b = col[2]
}

function drawRingHalf(
  ctx: CanvasRenderingContext2D,
  ring: PlanetRingSpec,
  cx: number,
  cy: number,
  discR: number,
  frontHalf: boolean,
) {
  ctx.save()
  ctx.translate(cx, cy)
  ctx.rotate(ring.tiltRad)

  const bands = 10
  const inner = discR * ring.innerRatio
  const outer = discR * ring.outerRatio
  const span = outer - inner
  const yScale = 0.31

  for (let i = 0; i < bands; i++) {
    const t = (i + 0.5) / bands
    if (Math.abs(t - ring.cassiniGap) < 0.065) continue
    const r = inner + t * span
    const bandWidth = (span / bands) * 0.92
    const c = lerpRgb(ring.colorInner, ring.colorOuter, t)
    const density = (0.55 + 0.45 * Math.sin(t * Math.PI)) * (1 - Math.abs(t - ring.cassiniGap) * 0.25)
    const alpha = clamp01(ring.opacity * density * (frontHalf ? 0.92 : 0.72))

    ctx.beginPath()
    if (frontHalf) {
      ctx.ellipse(0, 0, r, r * yScale, 0, 0, Math.PI, false)
    } else {
      ctx.ellipse(0, 0, r, r * yScale, 0, Math.PI, Math.PI * 2, false)
    }
    ctx.strokeStyle = `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${alpha.toFixed(3)})`
    ctx.lineWidth = bandWidth
    ctx.stroke()
  }
  ctx.restore()
}

/** Top-down North-Polar ring projection for the 2D orbital map (foreshortened by real axial obliquity). */
function drawRingTopDown(
  ctx: CanvasRenderingContext2D,
  ring: PlanetRingSpec,
  obliquityRad: number,
  cx: number,
  cy: number,
  discR: number,
) {
  ctx.save()
  ctx.translate(cx, cy)
  const bands = 10
  const inner = discR * ring.innerRatio
  const outer = discR * ring.outerRatio
  const span = outer - inner
  const yScale = Math.max(0.18, Math.abs(Math.cos(obliquityRad)))

  for (let i = 0; i < bands; i++) {
    const t = (i + 0.5) / bands
    if (Math.abs(t - ring.cassiniGap) < 0.065) continue
    const r = inner + t * span
    const bandWidth = (span / bands) * 0.92
    const c = lerpRgb(ring.colorInner, ring.colorOuter, t)
    const density = (0.55 + 0.45 * Math.sin(t * Math.PI)) * (1 - Math.abs(t - ring.cassiniGap) * 0.25)
    const alpha = clamp01(ring.opacity * density * 0.82)

    ctx.beginPath()
    ctx.ellipse(0, 0, r, r * yScale, 0, 0, Math.PI * 2, false)
    ctx.strokeStyle = `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${alpha.toFixed(3)})`
    ctx.lineWidth = bandWidth
    ctx.stroke()
  }
  ctx.restore()
}

function renderStarCanvas(ctx: CanvasRenderingContext2D, spec: PlanetArtSpec, size: number, discR: number) {
  const cx = size / 2
  const cy = size / 2

  const corona = ctx.createRadialGradient(cx, cy, discR * 0.45, cx, cy, size * 0.49)
  corona.addColorStop(0, `rgba(${spec.starCore[0]}, ${spec.starCore[1]}, ${spec.starCore[2]}, 1)`)
  corona.addColorStop(0.38, `rgba(${spec.starMid[0]}, ${spec.starMid[1]}, ${spec.starMid[2]}, 0.95)`)
  corona.addColorStop(0.68, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0.38)`)
  corona.addColorStop(1, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0)`)
  ctx.fillStyle = corona
  ctx.fillRect(0, 0, size, size)

  const imgData = ctx.getImageData(0, 0, size, size)
  const buf = imgData.data
  const minX = Math.max(0, Math.floor(cx - discR - 2))
  const maxX = Math.min(size - 1, Math.ceil(cx + discR + 2))
  const minY = Math.max(0, Math.floor(cy - discR - 2))
  const maxY = Math.min(size - 1, Math.ceil(cy + discR + 2))

  for (let py = minY; py <= maxY; py++) {
    const dy = (py + 0.5 - cy) / discR
    for (let px = minX; px <= maxX; px++) {
      const dx = (px + 0.5 - cx) / discR
      const r2 = dx * dx + dy * dy
      if (r2 > 1.04) continue
      const r = Math.sqrt(r2)
      const nz = Math.sqrt(Math.max(0, 1 - Math.min(1, r2)))
      const edge = clamp01((1.02 - r) * 18)
      const gran = fbm3d(dx * 5.2, dy * 5.2, nz * 5.2, spec.seed, 3)
      const limb = 0.68 + 0.32 * Math.pow(nz, 0.55)
      const col = lerpRgb(spec.starMid, spec.starCore, clamp01(limb * 0.72 + gran * 0.38))
      const idx = (py * size + px) * 4
      const a = edge
      buf[idx] = Math.round(buf[idx] * (1 - a) + col[0] * a)
      buf[idx + 1] = Math.round(buf[idx + 1] * (1 - a) + col[1] * a)
      buf[idx + 2] = Math.round(buf[idx + 2] * (1 - a) + col[2] * a)
      buf[idx + 3] = Math.min(255, Math.max(buf[idx + 3], Math.round(a * 255)))
    }
  }
  ctx.putImageData(imgData, 0, 0)
}

function renderPlanetPixels(
  ctx: CanvasRenderingContext2D,
  spec: PlanetArtSpec,
  size: number,
  discR: number,
  photo: DecodedPhoto | null,
  projection: 'equatorial' | 'north-polar',
  bakedDirectionalLighting: boolean,
  includeAtmosphere: boolean,
) {
  const cx = size / 2
  const cy = size / 2

  const lx = -0.56
  const ly = -0.44
  const lz = 0.7

  const hx = lx
  const hy = ly
  const hz = lz + 1
  const hLen = Math.hypot(hx, hy, hz)
  const nhx = hx / hLen
  const nhy = hy / hLen
  const nhz = hz / hLen

  const cosObliq = Math.cos(spec.obliquityRad)
  const sinObliq = Math.sin(spec.obliquityRad)
  const isIrregular = spec.archetype === 'irregular-body'
  const effectiveAtmoStrength = includeAtmosphere ? spec.atmosphereStrength : 0

  if (effectiveAtmoStrength > 0.1) {
    const glowR = discR * (1.08 + effectiveAtmoStrength * 0.16)
    const halo = ctx.createRadialGradient(
      cx - (bakedDirectionalLighting ? discR * 0.12 : 0),
      cy - (bakedDirectionalLighting ? discR * 0.1 : 0),
      discR * 0.84,
      cx,
      cy,
      glowR,
    )
    const ac = spec.atmosphereColor
    const glowScale = bakedDirectionalLighting ? 1 : 0.82
    halo.addColorStop(0, `rgba(${ac[0]}, ${ac[1]}, ${ac[2]}, ${(0.38 * effectiveAtmoStrength * glowScale).toFixed(3)})`)
    halo.addColorStop(0.65, `rgba(${ac[0]}, ${ac[1]}, ${ac[2]}, ${(0.14 * effectiveAtmoStrength * glowScale).toFixed(3)})`)
    halo.addColorStop(1, `rgba(${ac[0]}, ${ac[1]}, ${ac[2]}, 0)`)
    ctx.fillStyle = halo
    ctx.beginPath()
    ctx.arc(cx, cy, glowR, 0, Math.PI * 2)
    ctx.fill()
  }

  const imgData = ctx.getImageData(0, 0, size, size)
  const buf = imgData.data
  const pad = Math.ceil(discR * (isIrregular ? 1.24 : 1.06))
  const minX = Math.max(0, Math.floor(cx - pad))
  const maxX = Math.min(size - 1, Math.ceil(cx + pad))
  const minY = Math.max(0, Math.floor(cy - pad))
  const maxY = Math.min(size - 1, Math.ceil(cy + pad))
  const edgeAA = 1.5 / discR
  const sample: SurfaceSample = { r: 128, g: 128, b: 128, isOcean: false, emissiveBoost: 0, bumpShade: 0 }

  for (let py = minY; py <= maxY; py++) {
    const sy = (py + 0.5 - cy) / discR
    for (let px = minX; px <= maxX; px++) {
      const sx = (px + 0.5 - cx) / discR
      const rDist = Math.hypot(sx, sy)

      let maxR = 1.0
      if (isIrregular) {
        const ang = Math.atan2(sy, sx)
        const [l1, l2, phase] = spec.irregularLobes
        maxR = 0.88 + l1 * Math.cos(ang * 2 + phase) + l2 * Math.sin(ang * 3 - phase * 1.3)
      }

      if (rDist > maxR + edgeAA) continue
      const alpha = clamp01((maxR + edgeAA - rDist) / (edgeAA * 1.4))
      if (alpha <= 0) continue

      const nx = sx / maxR
      const ny = sy / maxR
      const n2 = nx * nx + ny * ny
      const nz = Math.sqrt(Math.max(0, 1 - Math.min(1, n2)))

      // Map screen hemisphere into planet-body coordinates (where ry is North +1, rx/rz span equator):
      // - 'equatorial' (Inspector): viewing equator from side, tilted by obliquity
      // - 'north-polar' (2D top-down orbital map): viewing straight down at North Pole (+Z),
      //   so r = 0 is +90° N (Arctic) and r = 1 limb is 0° Equator!
      let rx: number
      let ry: number
      let rz: number
      if (projection === 'north-polar') {
        // Right-handed top-down view from +Z (North Pole): East longitude increases counter-clockwise
        // around the North Pole (0° at bottom/+Y, +90°E at right/+X, -90°W at left/-X), unmirrored.
        rx = nx
        ry = nz
        rz = ny
      } else {
        rx = nx * cosObliq - ny * sinObliq
        ry = -(nx * sinObliq + ny * cosObliq)
        rz = nz
      }

      if (photo) {
        // Equirectangular texture UV: row 0 (v=0) is North Pole (+90°), row H (v=1) is South Pole (-90°)
        const lat = Math.asin(Math.max(-1, Math.min(1, ry)))
        const lon = Math.atan2(rx, rz)
        const lonOffset = projection === 'north-polar' ? 0.5 : 0.62
        const u = ((lon / (Math.PI * 2) + lonOffset) % 1 + 1) % 1
        const v = clamp01(0.5 - lat / Math.PI)
        const tx = Math.min(photo.width - 1, Math.floor(u * photo.width))
        const ty = Math.min(photo.height - 1, Math.floor(v * photo.height))
        const pIdx = (ty * photo.width + tx) * 4
        sample.r = photo.data[pIdx]
        sample.g = photo.data[pIdx + 1]
        sample.b = photo.data[pIdx + 2]
        sample.isOcean = spec.photoTextureKey === 'earth' && sample.b > sample.r + 14 && sample.b > sample.g
        sample.emissiveBoost = 0
        sample.bumpShade = 0

        // Overlay subtle procedural clouds on Earth photo when atmosphere overlay is ON
        if (includeAtmosphere && spec.photoTextureKey === 'earth') {
          const cloudNoise = fbm3d(rx * 3.8 + 4.2, ry * 4.8 - 1.9, rz * 3.8 + 0.8, spec.seed + 2203, 3)
          if (cloudNoise > 0.58) {
            const cAmt = clamp01(((cloudNoise - 0.58) / 0.34) * 1.15) * 0.54
            sample.r = Math.round(sample.r + (244 - sample.r) * cAmt)
            sample.g = Math.round(sample.g + (250 - sample.g) * cAmt)
            sample.b = Math.round(sample.b + (255 - sample.b) * cAmt)
            if (cAmt > 0.32) sample.isOcean = false
          }
        }
      } else {
        sampleSurfaceAtSpherePoint(spec, rx, ry, rz, lx, ly, lz, bakedDirectionalLighting, includeAtmosphere, sample)
      }

      let outR: number
      let outG: number
      let outB: number

      if (bakedDirectionalLighting) {
        const ndotl = nx * lx + ny * ly + nz * lz
        const diffuse = clamp01(ndotl * 0.92 + 0.12)
        const lit = Math.min(1.18, Math.max(0.14, 0.16 + Math.pow(diffuse, 0.88) * 0.96 + sample.bumpShade))
        outR = sample.r * lit
        outG = sample.g * lit
        outB = sample.b * lit

        if (sample.isOcean && ndotl > 0) {
          const specDot = Math.max(0, nx * nhx + ny * nhy + nz * nhz)
          const specGlint = Math.pow(specDot, 22) * 0.38
          outR += 215 * specGlint
          outG += 235 * specGlint
          outB += 255 * specGlint
        }

        if (effectiveAtmoStrength > 0.04) {
          const fresnel = Math.pow(1 - nz, 2.7) * effectiveAtmoStrength * clamp01(ndotl + 0.52)
          const ac = spec.atmosphereColor
          outR = outR * (1 - fresnel * 0.55) + ac[0] * fresnel * 0.85
          outG = outG * (1 - fresnel * 0.55) + ac[1] * fresnel * 0.85
          outB = outB * (1 - fresnel * 0.55) + ac[2] * fresnel * 0.85
        }
      } else {
        // 2D map albedo mode: subtle spherical limb shading without directional shadow
        // so the real-time rotated star terminator drives exact day/night shading!
        const limb = 0.78 + 0.28 * Math.pow(nz, 0.45)
        outR = sample.r * limb
        outG = sample.g * limb
        outB = sample.b * limb

        if (effectiveAtmoStrength > 0.04) {
          const fresnel = Math.pow(1 - nz, 2.8) * effectiveAtmoStrength * 0.82
          const ac = spec.atmosphereColor
          outR = outR * (1 - fresnel * 0.48) + ac[0] * fresnel * 0.82
          outG = outG * (1 - fresnel * 0.48) + ac[1] * fresnel * 0.82
          outB = outB * (1 - fresnel * 0.48) + ac[2] * fresnel * 0.82
        }
      }

      if (sample.emissiveBoost > 0) {
        outR = Math.max(outR, spec.fissureColor[0] * (0.65 + sample.emissiveBoost * 0.35))
        outG = Math.max(outG, spec.fissureColor[1] * (0.55 + sample.emissiveBoost * 0.45))
        outB = Math.max(outB, spec.fissureColor[2] * (0.45 + sample.emissiveBoost * 0.35))
      }

      const idx = (py * size + px) * 4
      const prevA = buf[idx + 3] / 255
      const outA = alpha + prevA * (1 - alpha)
      if (outA > 0) {
        const wNew = alpha / outA
        const wOld = (prevA * (1 - alpha)) / outA
        buf[idx] = Math.max(0, Math.min(255, Math.round(outR * wNew + buf[idx] * wOld)))
        buf[idx + 1] = Math.max(0, Math.min(255, Math.round(outG * wNew + buf[idx + 1] * wOld)))
        buf[idx + 2] = Math.max(0, Math.min(255, Math.round(outB * wNew + buf[idx + 2] * wOld)))
        buf[idx + 3] = Math.max(0, Math.min(255, Math.round(outA * 255)))
      }
    }
  }

  ctx.putImageData(imgData, 0, 0)
}

function renderSpecToCanvas(
  spec: PlanetArtSpec,
  projection: 'equatorial' | 'north-polar',
  bakedDirectionalLighting: boolean,
  includeAtmosphere: boolean,
): { canvas: HTMLCanvasElement; hasPhoto: boolean } {
  const size = PLANET_ART_CANVAS_SIZE
  const discR = PLANET_DISC_RADIUS_PX
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return { canvas, hasPhoto: false }

  if (spec.archetype === 'star') {
    renderStarCanvas(ctx, spec, size, discR * 0.88)
    return { canvas, hasPhoto: false }
  }

  let photo: DecodedPhoto | null = null
  if (spec.photoTextureKey) {
    photo = photoData.get(spec.photoTextureKey) ?? null
    if (!photo) ensurePhotoLoaded(spec.photoTextureKey)
  }

  const cx = size / 2
  const cy = size / 2

  if (projection === 'north-polar') {
    // 2D rings are rendered on a separate unrotated sprite layer (`getPlanetArt2dRingCanvas`)
    // so ringed worlds (Saturn, Uranus, ringed procedural giants) spin smoothly inside steady rings.
    renderPlanetPixels(ctx, spec, size, discR, photo, 'north-polar', bakedDirectionalLighting, includeAtmosphere)
  } else {
    if (spec.ring) {
      drawRingHalf(ctx, spec.ring, cx, cy, discR, false)
    }
    renderPlanetPixels(ctx, spec, size, discR, photo, 'equatorial', bakedDirectionalLighting, includeAtmosphere)
    if (spec.ring) {
      drawRingHalf(ctx, spec.ring, cx, cy, discR, true)
    }
  }

  return { canvas, hasPhoto: photo !== null }
}

function getOrCreateCacheEntry(
  cache: Map<string, CacheEntry>,
  input: PlanetArtInput,
  projection: 'equatorial' | 'north-polar',
  bakedDirectionalLighting: boolean,
  includeAtmosphere: boolean,
): CacheEntry | null {
  if (typeof document === 'undefined') return null
  const key = `${planetArtCacheKey(input)}|${includeAtmosphere ? 1 : 0}`
  const existing = cache.get(key)
  if (existing) {
    cache.delete(key)
    cache.set(key, existing)
    return existing
  }

  const spec = buildPlanetArtSpec(input)
  const { canvas, hasPhoto } = renderSpecToCanvas(spec, projection, bakedDirectionalLighting, includeAtmosphere)
  const entry: CacheEntry = { canvas, hasPhoto, dataUrl: null }

  if (cache.size >= MAX_CACHE_ENTRIES) {
    const oldestKey = cache.keys().next().value
    if (oldestKey !== undefined) cache.delete(oldestKey)
  }
  cache.set(key, entry)
  return entry
}

/** Pre-lit equatorial portrait canvas for the Inspector preview card. */
export function getPlanetArtCanvas(input: PlanetArtInput, includeAtmosphere = true): HTMLCanvasElement | null {
  return getOrCreateCacheEntry(portraitCache, input, 'equatorial', true, includeAtmosphere)?.canvas ?? null
}

/** Pre-lit equatorial portrait PNG data URL for the Inspector preview card. */
export function getPlanetArtDataUrl(input: PlanetArtInput, includeAtmosphere = true): string | null {
  const entry = getOrCreateCacheEntry(portraitCache, input, 'equatorial', true, includeAtmosphere)
  if (!entry) return null
  if (!entry.dataUrl) {
    entry.dataUrl = entry.canvas.toDataURL('image/png')
  }
  return entry.dataUrl
}

/** North-Polar top-down 2D albedo sprite canvas paired with the rotated real-time star terminator on the 2D map. */
export function getPlanetArt2dAlbedoCanvas(input: PlanetArtInput, includeAtmosphere = true): HTMLCanvasElement | null {
  return getOrCreateCacheEntry(polarAlbedo2dCache, input, 'north-polar', false, includeAtmosphere)?.canvas ?? null
}

/** Separate North-Polar 2D ring overlay canvas so ringed planets spin smoothly inside steady rings on the 2D map. */
export function getPlanetArt2dRingCanvas(ring: PlanetRingSpec, obliquityRad: number): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  const key = `2d-ring|${obliquityRad.toFixed(2)}|${ring.innerRatio.toFixed(2)}|${ring.outerRatio.toFixed(2)}|${ring.cassiniGap.toFixed(2)}|${ring.colorInner.join(',')}|${ring.colorOuter.join(',')}|${ring.opacity.toFixed(2)}`
  const cached = ringDiscCache.get(key)
  if (cached) return cached

  const size = PLANET_ART_CANVAS_SIZE
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  drawRingTopDown(ctx, ring, obliquityRad, size / 2, size / 2, PLANET_DISC_RADIUS_PX)

  if (ringDiscCache.size >= 36) {
    const oldest = ringDiscCache.keys().next().value
    if (oldest !== undefined) ringDiscCache.delete(oldest)
  }
  ringDiscCache.set(key, canvas)
  return canvas
}

/**
 * Shared 160x160 spherical day/night terminator overlay oriented toward +X (star at angle 0).
 * Rotating this single GPU sprite to `computeStarScreenAngle2d(body, star)` gives exact 360-degree
 * real-time day/night shading across every planet and moon on the 2D map with zero per-frame CPU cost.
 */
export function getPlanetTerminatorCanvas(atmospheric: boolean): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  if (atmospheric && terminatorAtmoCanvas) return terminatorAtmoCanvas
  if (!atmospheric && terminatorAirlessCanvas) return terminatorAirlessCanvas

  const size = PLANET_ART_CANVAS_SIZE
  const discR = PLANET_DISC_RADIUS_PX
  const cx = size / 2
  const cy = size / 2
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  const imgData = ctx.createImageData(size, size)
  const buf = imgData.data
  const pad = Math.ceil(discR + 2)
  const minX = Math.max(0, Math.floor(cx - pad))
  const maxX = Math.min(size - 1, Math.ceil(cx + pad))
  const minY = Math.max(0, Math.floor(cy - pad))
  const maxY = Math.min(size - 1, Math.ceil(cy + pad))
  const edgeAA = 1.4 / discR
  const twilightWidth = atmospheric ? 0.34 : 0.16

  for (let py = minY; py <= maxY; py++) {
    const sy = (py + 0.5 - cy) / discR
    for (let px = minX; px <= maxX; px++) {
      const sx = (px + 0.5 - cx) / discR
      const rDist = Math.hypot(sx, sy)
      if (rDist > 1.0 + edgeAA) continue
      const circleAlpha = clamp01((1.0 + edgeAA - rDist) / (edgeAA * 1.4))
      if (circleAlpha <= 0) continue

      const nz = Math.sqrt(Math.max(0, 1 - Math.min(1, rDist * rDist)))
      const ndotl = sx * 0.975 + nz * 0.22

      const shadowT = clamp01((twilightWidth * 0.35 - ndotl) / twilightWidth)
      const smoothShadow = shadowT * shadowT * (3 - 2 * shadowT)
      const shadowAlpha = smoothShadow * 0.85 * circleAlpha
      if (shadowAlpha <= 0.004) continue

      const idx = (py * size + px) * 4
      buf[idx] = 3
      buf[idx + 1] = 8
      buf[idx + 2] = 16
      buf[idx + 3] = Math.round(shadowAlpha * 255)
    }
  }

  ctx.putImageData(imgData, 0, 0)
  if (atmospheric) terminatorAtmoCanvas = canvas
  else terminatorAirlessCanvas = canvas
  return canvas
}

/**
 * Generates a seamless 256x128 equirectangular diffuse texture (and optional molten emissive map
 * for scorched volcanic worlds) for the 3D Babylon.js map using the exact same geophysical model.
 */
export function getPlanetEquirectTextures(
  input: PlanetArtInput,
  includeAtmosphere = true,
): EquirectTextureBundle | null {
  if (typeof document === 'undefined') return null
  const key = `${planetArtCacheKey(input)}|${includeAtmosphere ? 1 : 0}`
  const existing = equirectCache.get(key)
  if (existing) {
    equirectCache.delete(key)
    equirectCache.set(key, existing)
    return existing
  }

  const spec = buildPlanetArtSpec(input)
  if (spec.photoTextureKey) {
    const bundle: EquirectTextureBundle = {
      diffuseCanvas: null,
      emissiveCanvas: null,
      photoUrl: spec.photoTextureKey === 'earth' ? earthTextureUrl : marsTextureUrl,
      spec,
    }
    equirectCache.set(key, bundle)
    return bundle
  }

  const w = PLANET_EQUIRECT_WIDTH
  const h = PLANET_EQUIRECT_HEIGHT
  const diffuseCanvas = document.createElement('canvas')
  diffuseCanvas.width = w
  diffuseCanvas.height = h
  const dCtx = diffuseCanvas.getContext('2d')
  if (!dCtx) return null
  const dImg = dCtx.createImageData(w, h)
  const dBuf = dImg.data

  let emissiveCanvas: HTMLCanvasElement | null = null
  let eCtx: CanvasRenderingContext2D | null = null
  let eImg: ImageData | null = null
  let eBuf: Uint8ClampedArray | null = null
  if (spec.fissureEmissive) {
    emissiveCanvas = document.createElement('canvas')
    emissiveCanvas.width = w
    emissiveCanvas.height = h
    eCtx = emissiveCanvas.getContext('2d')
    if (eCtx) {
      eImg = eCtx.createImageData(w, h)
      eBuf = eImg.data
    }
  }

  const sample: SurfaceSample = { r: 128, g: 128, b: 128, isOcean: false, emissiveBoost: 0, bumpShade: 0 }
  for (let py = 0; py < h; py++) {
    const v = (py + 0.5) / h
    const lat = (0.5 - v) * Math.PI
    const cosLat = Math.cos(lat)
    const sinLat = Math.sin(lat)

    for (let px = 0; px < w; px++) {
      const u = (px + 0.5) / w
      const lon = (u - 0.5) * Math.PI * 2
      const rx = cosLat * Math.sin(lon)
      const ry = sinLat
      const rz = cosLat * Math.cos(lon)

      sampleSurfaceAtSpherePoint(spec, rx, ry, rz, 0, 0, 1, false, includeAtmosphere, sample)

      const idx = (py * w + px) * 4
      dBuf[idx] = sample.r
      dBuf[idx + 1] = sample.g
      dBuf[idx + 2] = sample.b
      dBuf[idx + 3] = 255

      if (eBuf) {
        if (sample.emissiveBoost > 0.04) {
          eBuf[idx] = Math.round(spec.fissureColor[0] * sample.emissiveBoost)
          eBuf[idx + 1] = Math.round(spec.fissureColor[1] * sample.emissiveBoost)
          eBuf[idx + 2] = Math.round(spec.fissureColor[2] * sample.emissiveBoost)
        } else {
          eBuf[idx] = 0
          eBuf[idx + 1] = 0
          eBuf[idx + 2] = 0
        }
        eBuf[idx + 3] = 255
      }
    }
  }

  dCtx.putImageData(dImg, 0, 0)
  if (eCtx && eImg) eCtx.putImageData(eImg, 0, 0)

  const bundle: EquirectTextureBundle = {
    diffuseCanvas,
    emissiveCanvas,
    photoUrl: null,
    spec,
  }
  if (equirectCache.size >= MAX_EQUIRECT_ENTRIES) {
    const oldest = equirectCache.keys().next().value
    if (oldest !== undefined) equirectCache.delete(oldest)
  }
  equirectCache.set(key, bundle)
  return bundle
}

/** Alpha-blended top-down ring annulus canvas for 3D ringed planets (Saturn, Uranus, ringed gas/ice giants). */
export function getPlanetRingDiscCanvas(ring: PlanetRingSpec): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  const key = `${ring.innerRatio.toFixed(2)}|${ring.outerRatio.toFixed(2)}|${ring.cassiniGap.toFixed(2)}|${ring.colorInner.join(',')}|${ring.colorOuter.join(',')}|${ring.opacity.toFixed(2)}`
  const cached = ringDiscCache.get(key)
  if (cached) return cached

  const size = 256
  const cx = size / 2
  const cy = size / 2
  const maxR = size / 2 - 2
  const innerNorm = ring.innerRatio / ring.outerRatio

  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  const imgData = ctx.createImageData(size, size)
  const buf = imgData.data

  for (let py = 0; py < size; py++) {
    const dy = (py + 0.5 - cy) / maxR
    for (let px = 0; px < size; px++) {
      const dx = (px + 0.5 - cx) / maxR
      const r = Math.hypot(dx, dy)
      if (r < innerNorm || r > 1.0) continue

      const t = (r - innerNorm) / (1.0 - innerNorm)
      const gapDist = Math.abs(t - ring.cassiniGap)
      const gapFade = gapDist < 0.055 ? clamp01((gapDist - 0.02) / 0.035) : 1.0
      const ringlets = 0.72 + 0.28 * Math.sin(t * 48) * Math.cos(t * 17)
      const edgeFade = clamp01(Math.min(t * 10, (1 - t) * 10))
      const alpha = clamp01(ring.opacity * gapFade * ringlets * edgeFade)
      if (alpha <= 0.005) continue

      const col = lerpRgb(ring.colorInner, ring.colorOuter, t)
      const idx = (py * size + px) * 4
      buf[idx] = col[0]
      buf[idx + 1] = col[1]
      buf[idx + 2] = col[2]
      buf[idx + 3] = Math.round(alpha * 255)
    }
  }
  ctx.putImageData(imgData, 0, 0)

  if (ringDiscCache.size >= 24) {
    const oldest = ringDiscCache.keys().next().value
    if (oldest !== undefined) ringDiscCache.delete(oldest)
  }
  ringDiscCache.set(key, canvas)
  return canvas
}

/** Alpha-blended orbital belt annulus canvas for 3D abstract asteroid/Kuiper belt bands. */
export function getBeltBandDiscCanvas(innerRatio: number, icy: boolean): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  const clampedInner = Math.max(0.15, Math.min(0.92, innerRatio))
  const key = `belt|${clampedInner.toFixed(2)}|${icy ? 1 : 0}`
  const cached = ringDiscCache.get(key)
  if (cached) return cached

  const size = 256
  const cx = size / 2
  const cy = size / 2
  const maxR = size / 2 - 2
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  const imgData = ctx.createImageData(size, size)
  const buf = imgData.data
  const baseCol: Rgb = icy ? [116, 168, 206] : [132, 146, 162]
  const dustCol: Rgb = icy ? [168, 212, 238] : [168, 152, 134]

  for (let py = 0; py < size; py++) {
    const dy = (py + 0.5 - cy) / maxR
    for (let px = 0; px < size; px++) {
      const dx = (px + 0.5 - cx) / maxR
      const r = Math.hypot(dx, dy)
      if (r < clampedInner || r > 1.0) continue

      const t = (r - clampedInner) / (1.0 - clampedInner)
      const radialBell = Math.sin(t * Math.PI)
      const angle = Math.atan2(dy, dx)
      const grain = 0.72 + 0.28 * Math.sin(t * 24 + Math.cos(angle * 7) * 1.4)
      const alpha = clamp01(radialBell * grain * 0.26)
      if (alpha <= 0.004) continue

      const col = lerpRgb(baseCol, dustCol, t * 0.65 + (grain - 0.72))
      const idx = (py * size + px) * 4
      buf[idx] = col[0]
      buf[idx + 1] = col[1]
      buf[idx + 2] = col[2]
      buf[idx + 3] = Math.round(alpha * 255)
    }
  }
  ctx.putImageData(imgData, 0, 0)

  if (ringDiscCache.size >= 32) {
    const oldest = ringDiscCache.keys().next().value
    if (oldest !== undefined) ringDiscCache.delete(oldest)
  }
  ringDiscCache.set(key, canvas)
  return canvas
}

/** Soft radial star corona canvas for a lightweight additive 3D star halo billboard. */
export function getStarGlowDiscCanvas(spec: PlanetArtSpec): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  const key = `${spec.starCore.join(',')}|${spec.starMid.join(',')}|${spec.starGlow.join(',')}`
  const cached = starGlowCache.get(key)
  if (cached) return cached

  const size = 128
  const cx = size / 2
  const canvas = document.createElement('canvas')
  canvas.width = size
  canvas.height = size
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  const grad = ctx.createRadialGradient(cx, cx, 4, cx, cx, cx)
  grad.addColorStop(0, `rgba(${spec.starCore[0]}, ${spec.starCore[1]}, ${spec.starCore[2]}, 0.95)`)
  grad.addColorStop(0.28, `rgba(${spec.starMid[0]}, ${spec.starMid[1]}, ${spec.starMid[2]}, 0.55)`)
  grad.addColorStop(0.62, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0.18)`)
  grad.addColorStop(1, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0)`)
  ctx.fillStyle = grad
  ctx.fillRect(0, 0, size, size)

  starGlowCache.set(key, canvas)
  return canvas
}

/** Subtle procedural equirectangular cloud-haze overlay canvas for 3D atmospheric shells (Earth + cloudy worlds). */
export function getAtmosphereCloudShellCanvas(spec: PlanetArtSpec): HTMLCanvasElement | null {
  if (typeof document === 'undefined') return null
  const key = `atmo-shell|${spec.seed}|${spec.cloudCoverage.toFixed(2)}|${spec.atmosphereStrength.toFixed(2)}`
  const cached = starGlowCache.get(key)
  if (cached) return cached

  const w = 128
  const h = 64
  const canvas = document.createElement('canvas')
  canvas.width = w
  canvas.height = h
  const ctx = canvas.getContext('2d')
  if (!ctx) return canvas

  const imgData = ctx.createImageData(w, h)
  const buf = imgData.data
  const cc = spec.cloudColor
  const ac = spec.atmosphereColor
  const coverage = Math.max(spec.cloudCoverage, spec.photoTextureKey === 'earth' ? 0.45 : 0)
  const hazeAlpha = clamp01(spec.atmosphereStrength * 0.22)

  for (let py = 0; py < h; py++) {
    const v = (py + 0.5) / h
    const lat = (0.5 - v) * Math.PI
    const cosLat = Math.cos(lat)
    const sinLat = Math.sin(lat)
    for (let px = 0; px < w; px++) {
      const u = (px + 0.5) / w
      const lon = (u - 0.5) * Math.PI * 2
      const rx = cosLat * Math.sin(lon)
      const ry = sinLat
      const rz = cosLat * Math.cos(lon)

      let a = hazeAlpha
      let col: Rgb = ac
      if (coverage > 0.06) {
        const n = fbm3d(rx * 3.5 + 2.7, ry * 5.0 - 1.3, rz * 3.5 + 1.1, spec.seed + 5113, 3)
        const thr = 1 - coverage
        if (n > thr) {
          const wisp = clamp01(((n - thr) / Math.max(0.1, 1 - thr)) * 1.35) * Math.max(0.35, spec.cloudOpacity * 0.72)
          a = clamp01(hazeAlpha + wisp * 0.55)
          col = lerpRgb(ac, cc, clamp01(wisp * 1.3))
        }
      }

      const idx = (py * w + px) * 4
      buf[idx] = col[0]
      buf[idx + 1] = col[1]
      buf[idx + 2] = col[2]
      buf[idx + 3] = Math.round(a * 255)
    }
  }
  ctx.putImageData(imgData, 0, 0)

  if (starGlowCache.size >= 36) {
    const oldest = starGlowCache.keys().next().value
    if (oldest !== undefined) starGlowCache.delete(oldest)
  }
  starGlowCache.set(key, canvas)
  return canvas
}
