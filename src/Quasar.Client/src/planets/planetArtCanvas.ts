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

const MAX_CACHE_ENTRIES = 96

type CacheEntry = {
  readonly canvas: HTMLCanvasElement
  readonly hasPhoto: boolean
  dataUrl: string | null
}

const artCache = new Map<string, CacheEntry>()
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
        // Invalidate fallback cache entries that want this photo texture
        for (const [cacheKey, entry] of artCache.entries()) {
          if (!entry.hasPhoto && (cacheKey.includes('planet-earth') || cacheKey.includes('planet-mars'))) {
            artCache.delete(cacheKey)
          }
        }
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
    // Leave Cassini-like division gap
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

function renderStarCanvas(ctx: CanvasRenderingContext2D, spec: PlanetArtSpec, size: number, discR: number) {
  const cx = size / 2
  const cy = size / 2

  // Outer luminous corona
  const corona = ctx.createRadialGradient(cx, cy, discR * 0.45, cx, cy, size * 0.49)
  corona.addColorStop(0, `rgba(${spec.starCore[0]}, ${spec.starCore[1]}, ${spec.starCore[2]}, 1)`)
  corona.addColorStop(0.38, `rgba(${spec.starMid[0]}, ${spec.starMid[1]}, ${spec.starMid[2]}, 0.95)`)
  corona.addColorStop(0.68, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0.38)`)
  corona.addColorStop(1, `rgba(${spec.starGlow[0]}, ${spec.starGlow[1]}, ${spec.starGlow[2]}, 0)`)
  ctx.fillStyle = corona
  ctx.fillRect(0, 0, size, size)

  // Subtle limb-darkened granulated photosphere disc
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
) {
  const cx = size / 2
  const cy = size / 2

  // Light direction (top-left sunlit crescent, matching classic astronomical portraits)
  const lx = -0.56
  const ly = -0.44
  const lz = 0.7

  // Half-vector for subtle ocean specular reflection
  const hx = lx
  const hy = ly
  const hz = lz + 1
  const hLen = Math.hypot(hx, hy, hz)
  const nhx = hx / hLen
  const nhy = hy / hLen
  const nhz = hz / hLen

  const cosObliq = Math.cos(spec.obliquityRad)
  const sinObliq = Math.sin(spec.obliquityRad)
  const seed = spec.seed
  const isIrregular = spec.archetype === 'irregular-body'
  const isGaseous =
    spec.archetype === 'gas-giant' || spec.archetype === 'ice-giant' || spec.archetype === 'sub-neptune'

  // Atmospheric outer glow halo behind the disc
  if (spec.atmosphereStrength > 0.14) {
    const glowR = discR * (1.07 + spec.atmosphereStrength * 0.14)
    const halo = ctx.createRadialGradient(
      cx - discR * 0.12,
      cy - discR * 0.1,
      discR * 0.84,
      cx,
      cy,
      glowR,
    )
    const ac = spec.atmosphereColor
    halo.addColorStop(0, `rgba(${ac[0]}, ${ac[1]}, ${ac[2]}, ${(0.34 * spec.atmosphereStrength).toFixed(3)})`)
    halo.addColorStop(0.65, `rgba(${ac[0]}, ${ac[1]}, ${ac[2]}, ${(0.12 * spec.atmosphereStrength).toFixed(3)})`)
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

      // Axial obliquity rotation into planet-body coordinates
      const rx = nx * cosObliq - ny * sinObliq
      const ry = nx * sinObliq + ny * cosObliq
      const rz = nz

      let r = 128
      let g = 128
      let b = 128
      let isOcean = false
      let emissiveBoost = 0
      let bumpShade = 0

      if (photo) {
        // Spherical equirectangular projection of authored Earth/Mars texture
        const lon = Math.atan2(rx, rz)
        const lat = Math.asin(Math.max(-1, Math.min(1, ry)))
        // Center prime meridian/continents pleasantly on front hemisphere
        const u = ((lon / (Math.PI * 2) + 0.62) % 1 + 1) % 1
        const v = clamp01(0.5 + lat / Math.PI)
        const tx = Math.min(photo.width - 1, Math.floor(u * photo.width))
        const ty = Math.min(photo.height - 1, Math.floor(v * photo.height))
        const pIdx = (ty * photo.width + tx) * 4
        r = photo.data[pIdx]
        g = photo.data[pIdx + 1]
        b = photo.data[pIdx + 2]
        if (spec.photoTextureKey === 'earth' && b > r + 14 && b > g) {
          isOcean = true
        }
      } else if (isGaseous) {
        // Turbulent domain-warped zonal bands + anticyclonic storm ovals
        const warp = (fbm3d(rx * 2.8, ry * 4.5, rz * 2.8, seed + 17, 3) - 0.5) * spec.bandTurbulence
        const eddy = (fbm3d(rx * 6.5, ry * 12.0, rz * 6.5, seed + 71, 2) - 0.5) * spec.bandTurbulence * 0.45
        const bandCoord = (ry + warp + eddy) * spec.bandFrequency
        const wave = Math.sin(bandCoord * Math.PI) * 0.5 + 0.5
        const subWave = Math.cos(bandCoord * Math.PI * 2.1 + warp * 5) * 0.5 + 0.5

        const cA = lerpRgb(spec.bandColors[0], spec.bandColors[1], wave)
        const cB = lerpRgb(spec.bandColors[2], spec.bandColors[3], subWave)
        const mixT = clamp01(0.28 + subWave * 0.48 + eddy * 0.8)
        let col = lerpRgb(cA, cB, mixT)

        // Anticyclonic storm ovals (Great Red Spot / Great Dark Spot style)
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
        r = col[0]
        g = col[1]
        b = col[2]
      } else {
        // Solid worlds — Aurora v3.3 layered geophysical model:
        // 1. Permanent 3D fBM topography (continents + ridged tectonic relief)
        const baseH = fbm3d(rx * 2.4 + 1.3, ry * 2.4 - 0.7, rz * 2.4 + 2.1, seed, 4)
        const ridgeRaw = Math.abs(fbm3d(rx * 5.1, ry * 5.1, rz * 5.1, seed + 307, 3) * 2 - 1)
        const ridge = 1 - ridgeRaw
        let elev = clamp01(baseH * 0.78 + ridge * ridge * 0.22)

        // 2. Impact craters (depressed floor + bright raised rim)
        if (spec.craters.length > 0) {
          for (const crater of spec.craters) {
            const dx = nx - crater.x
            const dy = ny - crater.y
            const dz = nz - crater.z
            const dist = Math.hypot(dx, dy, dz)
            const outer = crater.radius * 1.24
            if (dist < outer) {
              const normD = dist / crater.radius
              if (normD < 1.0) {
                const bowl = (1 - normD * normD) * crater.depth * 0.32
                elev = clamp01(elev - bowl)
                bumpShade += ((nx - crater.x) * lx + (ny - crater.y) * ly) * (1.2 / crater.radius) * 0.22
              } else {
                const rimT = 1 - (normD - 1.0) / 0.24
                elev = clamp01(elev + rimT * crater.depth * 0.14)
                bumpShade += rimT * 0.08
              }
            }
          }
        }

        // 3. Hydrosphere / biomes / frozen lineae / magma fissures
        let col: Rgb
        if (spec.archetype === 'wet-terrestrial' && elev < spec.oceanLevel) {
          isOcean = true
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

          // Subtle dry equatorial desert belt on wet terrestrial worlds
          if (spec.archetype === 'wet-terrestrial' && Math.abs(ry) < 0.26 && landT > 0.14 && landT < 0.72) {
            const dryFactor = (1 - Math.abs(ry) / 0.26) * clamp01(baseH * 1.4 - 0.35)
            col = lerpRgb(col, spec.surfaceHigh, dryFactor * 0.45)
          }
        }

        // Tectonic ice lineae (Europa/Enceladus) or volcanic magma rifts
        if (spec.fissureStrength > 0) {
          const crackA = Math.abs(fbm3d(rx * 4.2, ry * 4.2, rz * 4.2, seed + 911, 3) - 0.5)
          const crackB = Math.abs(fbm3d(rx * 6.8 + 3.1, ry * 6.8, rz * 6.8 - 1.7, seed + 1451, 2) - 0.5)
          const line = clamp01(1 - Math.min(crackA, crackB) * 26)
          if (line > 0.05) {
            const strength = line * spec.fissureStrength
            col = lerpRgb(col, spec.fissureColor, strength)
            if (spec.fissureEmissive) {
              emissiveBoost = strength * 0.95
            }
          }
        }

        // Polar ice caps (or tidally locked night-terminator glaciation)
        const iceNoise = (baseH - 0.5) * 0.14
        if (spec.tidallyLocked && spec.archetype === 'wet-terrestrial') {
          const subsolar = nx * lx + ny * ly + nz * lz
          if (subsolar < 0.08 + iceNoise) {
            const frost = clamp01((0.08 + iceNoise - subsolar) * 5.5)
            col = lerpRgb(col, spec.iceColor, frost * 0.92)
            if (frost > 0.5) isOcean = false
          }
        } else if (Math.abs(ry) + iceNoise > spec.polarIceLat) {
          const cap = clamp01((Math.abs(ry) + iceNoise - spec.polarIceLat) * 9)
          col = lerpRgb(col, spec.iceColor, cap * 0.92)
          if (cap > 0.45) isOcean = false
        }

        // Dynamic cloud deck layer
        if (spec.cloudCoverage > 0.02 && spec.cloudOpacity > 0.02) {
          const cloudNoise = fbm3d(rx * 3.4 + 4.2, ry * 5.2 - 1.9, rz * 3.4 + 0.8, seed + 2203, 3)
          const threshold = 1 - spec.cloudCoverage
          if (cloudNoise > threshold) {
            const cAmt = clamp01(((cloudNoise - threshold) / Math.max(0.08, 1 - threshold)) * 1.45) * spec.cloudOpacity
            col = lerpRgb(col, spec.cloudColor, cAmt)
            if (cAmt > 0.35) isOcean = false
          }
        }

        r = col[0]
        g = col[1]
        b = col[2]
      }

      // 4. Spherical lighting (Lambertian diffuse + soft space ambient + subtle ocean specular + Fresnel atmo rim)
      const ndotl = nx * lx + ny * ly + nz * lz
      const diffuse = clamp01(ndotl * 0.92 + 0.12)
      const lit = Math.min(1.18, Math.max(0.14, 0.16 + Math.pow(diffuse, 0.88) * 0.96 + bumpShade))

      let outR = r * lit
      let outG = g * lit
      let outB = b * lit

      // Emissive lava glow remains bright even on the night terminator
      if (emissiveBoost > 0) {
        outR = Math.max(outR, spec.fissureColor[0] * (0.65 + emissiveBoost * 0.35))
        outG = Math.max(outG, spec.fissureColor[1] * (0.55 + emissiveBoost * 0.45))
        outB = Math.max(outB, spec.fissureColor[2] * (0.45 + emissiveBoost * 0.35))
      }

      // Subtle ocean specular highlight
      if (isOcean && ndotl > 0) {
        const specDot = Math.max(0, nx * nhx + ny * nhy + nz * nhz)
        const specGlint = Math.pow(specDot, 22) * 0.38
        outR += 215 * specGlint
        outG += 235 * specGlint
        outB += 255 * specGlint
      }

      // Fresnel atmospheric rim scattering on the sunlit limb
      if (spec.atmosphereStrength > 0.04) {
        const fresnel = Math.pow(1 - nz, 2.7) * spec.atmosphereStrength * clamp01(ndotl + 0.52)
        const ac = spec.atmosphereColor
        outR = outR * (1 - fresnel * 0.55) + ac[0] * fresnel * 0.85
        outG = outG * (1 - fresnel * 0.55) + ac[1] * fresnel * 0.85
        outB = outB * (1 - fresnel * 0.55) + ac[2] * fresnel * 0.85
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

function renderSpecToCanvas(spec: PlanetArtSpec): { canvas: HTMLCanvasElement; hasPhoto: boolean } {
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

  // Back half of planetary rings (occluded by sphere)
  if (spec.ring) {
    drawRingHalf(ctx, spec.ring, cx, cy, discR, false)
  }

  renderPlanetPixels(ctx, spec, size, discR, photo)

  // Front half of planetary rings (in front of sphere)
  if (spec.ring) {
    drawRingHalf(ctx, spec.ring, cx, cy, discR, true)
  }

  return { canvas, hasPhoto: photo !== null }
}

function getOrCreateCacheEntry(input: PlanetArtInput): CacheEntry | null {
  if (typeof document === 'undefined') return null
  const key = planetArtCacheKey(input)
  const existing = artCache.get(key)
  if (existing) {
    // Refresh LRU position
    artCache.delete(key)
    artCache.set(key, existing)
    return existing
  }

  const spec = buildPlanetArtSpec(input)
  const { canvas, hasPhoto } = renderSpecToCanvas(spec)
  const entry: CacheEntry = { canvas, hasPhoto, dataUrl: null }

  if (artCache.size >= MAX_CACHE_ENTRIES) {
    const oldestKey = artCache.keys().next().value
    if (oldestKey !== undefined) artCache.delete(oldestKey)
  }
  artCache.set(key, entry)
  return entry
}

export function getPlanetArtCanvas(input: PlanetArtInput): HTMLCanvasElement | null {
  return getOrCreateCacheEntry(input)?.canvas ?? null
}

export function getPlanetArtDataUrl(input: PlanetArtInput): string | null {
  const entry = getOrCreateCacheEntry(input)
  if (!entry) return null
  if (!entry.dataUrl) {
    entry.dataUrl = entry.canvas.toDataURL('image/png')
  }
  return entry.dataUrl
}
