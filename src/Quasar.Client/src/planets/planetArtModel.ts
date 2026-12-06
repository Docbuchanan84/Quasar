export type Rgb = readonly [number, number, number]

export type PlanetArtBodyKind = 'star' | 'planet' | 'moon' | 'small-body'

export type PlanetArtInput = {
  readonly id: string
  readonly name: string
  readonly kind: PlanetArtBodyKind
  readonly systemId?: string | null
  readonly environmentClass?: string | null
  readonly spectralClass?: string | null
  readonly radiusKm?: number | null
  readonly massEarth?: number | null
  readonly equilibriumTemperatureK?: number | null
  readonly surfaceTemperatureK?: number | null
  readonly surfacePressurePa?: number | null
  readonly bondAlbedo?: number | null
  readonly volatileFraction?: number | null
  readonly coreMassFraction?: number | null
  readonly obliquityDegrees?: number | null
  readonly tidallyLocked?: boolean | null
  readonly rotationPeriodHours?: number | null
  readonly atmosphereCompositionSummary?: string | null
  readonly hasSolidSurface?: boolean | null
}

export type PlanetArtArchetype =
  | 'star'
  | 'wet-terrestrial'
  | 'dry-terrestrial'
  | 'airless-rocky'
  | 'frozen-world'
  | 'volcanic-world'
  | 'gas-giant'
  | 'ice-giant'
  | 'sub-neptune'
  | 'irregular-body'

export type PlanetCraterSpec = {
  readonly x: number
  readonly y: number
  readonly z: number
  readonly radius: number
  readonly depth: number
}

export type PlanetStormSpec = {
  readonly lat: number
  readonly lon: number
  readonly rx: number
  readonly ry: number
  readonly color: Rgb
}

export type PlanetRingSpec = {
  readonly innerRatio: number
  readonly outerRatio: number
  readonly tiltRad: number
  readonly colorInner: Rgb
  readonly colorOuter: Rgb
  readonly opacity: number
  readonly cassiniGap: number
}

export type PlanetArtSpec = {
  readonly seed: number
  readonly archetype: PlanetArtArchetype
  readonly photoTextureKey: 'earth' | 'mars' | null
  readonly obliquityRad: number
  readonly tidallyLocked: boolean
  readonly rotationPeriodHours: number
  readonly oceanLevel: number
  readonly polarIceLat: number
  readonly cloudCoverage: number
  readonly cloudOpacity: number
  readonly cloudColor: Rgb
  readonly atmosphereStrength: number
  readonly atmosphereColor: Rgb
  readonly atmospherePressurePa: number
  readonly atmosphereComposition: string | null
  readonly surfaceLow: Rgb
  readonly surfaceMid: Rgb
  readonly surfaceHigh: Rgb
  readonly surfacePeak: Rgb
  readonly oceanDeep: Rgb
  readonly oceanShallow: Rgb
  readonly iceColor: Rgb
  readonly fissureStrength: number
  readonly fissureColor: Rgb
  readonly fissureEmissive: boolean
  readonly bandFrequency: number
  readonly bandTurbulence: number
  readonly bandColors: readonly [Rgb, Rgb, Rgb, Rgb]
  readonly craters: readonly PlanetCraterSpec[]
  readonly storms: readonly PlanetStormSpec[]
  readonly ring: PlanetRingSpec | null
  readonly starCore: Rgb
  readonly starMid: Rgb
  readonly starGlow: Rgb
  readonly irregularLobes: readonly [number, number, number]
}

export function hashPlanetSeed(text: string): number {
  let h = 2166136261
  for (let i = 0; i < text.length; i++) {
    h ^= text.charCodeAt(i)
    h = Math.imul(h, 16777619)
  }
  return h >>> 0
}

function mulberry32(seed: number): () => number {
  let state = seed >>> 0
  return () => {
    state = (state + 0x6d2b79f5) >>> 0
    let t = Math.imul(state ^ (state >>> 15), 1 | state)
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296
  }
}

export function clamp01(value: number): number {
  return value < 0 ? 0 : value > 1 ? 1 : value
}

export function lerpRgb(a: Rgb, b: Rgb, t: number): Rgb {
  const k = clamp01(t)
  return [
    Math.round(a[0] + (b[0] - a[0]) * k),
    Math.round(a[1] + (b[1] - a[1]) * k),
    Math.round(a[2] + (b[2] - a[2]) * k),
  ]
}

function scaleRgb(c: Rgb, factor: number): Rgb {
  return [
    Math.max(0, Math.min(255, Math.round(c[0] * factor))),
    Math.max(0, Math.min(255, Math.round(c[1] * factor))),
    Math.max(0, Math.min(255, Math.round(c[2] * factor))),
  ]
}

function starColorsForSpectral(spectralClass?: string | null): { core: Rgb; mid: Rgb; glow: Rgb } {
  const letter = (spectralClass ?? 'G').trim().charAt(0).toUpperCase()
  switch (letter) {
    case 'O':
    case 'B':
      return { core: [238, 246, 255], mid: [140, 196, 255], glow: [59, 132, 240] }
    case 'A':
      return { core: [246, 251, 255], mid: [205, 228, 255], glow: [120, 176, 240] }
    case 'F':
      return { core: [255, 253, 242], mid: [247, 233, 181], glow: [212, 180, 100] }
    case 'K':
      return { core: [255, 241, 217], mid: [242, 177, 102], glow: [201, 107, 44] }
    case 'M':
      return { core: [255, 226, 204], mid: [232, 122, 78], glow: [169, 57, 35] }
    default:
      return { core: [255, 251, 230], mid: [245, 210, 107], glow: [217, 150, 38] }
  }
}

function generateCraters(seed: number, count: number, maxRadius: number): PlanetCraterSpec[] {
  const rand = mulberry32(seed ^ 0x51a7c3d1)
  const craters: PlanetCraterSpec[] = []
  for (let i = 0; i < count; i++) {
    // Bias toward the front visible hemisphere (z > -0.15) so craters are clearly visible
    const u = rand() * 2 - 1
    const theta = (rand() - 0.5) * Math.PI * 1.15
    const s = Math.sqrt(Math.max(0, 1 - u * u))
    const x = s * Math.sin(theta)
    const y = u
    const z = s * Math.cos(theta)
    const radius = 0.06 + Math.pow(rand(), 1.8) * (maxRadius - 0.06)
    const depth = 0.35 + rand() * 0.55
    craters.push({ x, y, z, radius, depth })
  }
  return craters
}

function generateStorms(seed: number, count: number, baseColor: Rgb, accentColor: Rgb): PlanetStormSpec[] {
  const rand = mulberry32(seed ^ 0x9e3779b9)
  const storms: PlanetStormSpec[] = []
  for (let i = 0; i < count; i++) {
    const lat = (rand() * 0.9 - 0.45) * (i === 0 ? 0.75 : 1.1)
    const lon = (rand() - 0.5) * 1.35
    const rx = 0.14 + rand() * 0.14
    const ry = rx * (0.42 + rand() * 0.22)
    const color = lerpRgb(baseColor, accentColor, 0.45 + rand() * 0.5)
    storms.push({ lat, lon, rx, ry, color })
  }
  return storms
}

export function planetArtCacheKey(input: PlanetArtInput): string {
  const temp = input.surfaceTemperatureK ?? input.equilibriumTemperatureK ?? -1
  const press = input.surfacePressurePa ?? -1
  const vol = input.volatileFraction ?? -1
  const alb = input.bondAlbedo ?? -1
  const core = input.coreMassFraction ?? -1
  const obliq = input.obliquityDegrees ?? -1
  return [
    input.systemId ?? '',
    input.id,
    input.kind,
    input.environmentClass ?? '',
    input.spectralClass ?? '',
    Math.round(input.radiusKm ?? 0),
    Math.round(temp),
    press > 0 ? Math.round(Math.log10(press + 1) * 10) : -1,
    vol >= 0 ? Math.round(vol * 100) : -1,
    alb >= 0 ? Math.round(alb * 100) : -1,
    core >= 0 ? Math.round(core * 100) : -1,
    Math.round(obliq),
    input.tidallyLocked ? 1 : 0,
    input.hasSolidSurface === false ? 0 : 1,
  ].join('|')
}

function baseSpec(seed: number, archetype: PlanetArtArchetype): PlanetArtSpec {
  return {
    seed,
    archetype,
    photoTextureKey: null,
    obliquityRad: 0.18,
    tidallyLocked: false,
    rotationPeriodHours: 24,
    oceanLevel: -1,
    polarIceLat: 1.2,
    cloudCoverage: 0,
    cloudOpacity: 0,
    cloudColor: [242, 248, 255],
    atmosphereStrength: 0,
    atmosphereColor: [110, 185, 245],
    atmospherePressurePa: 0,
    atmosphereComposition: null,
    surfaceLow: [78, 86, 94],
    surfaceMid: [122, 130, 140],
    surfaceHigh: [164, 170, 178],
    surfacePeak: [204, 210, 218],
    oceanDeep: [16, 52, 102],
    oceanShallow: [44, 128, 168],
    iceColor: [228, 242, 250],
    fissureStrength: 0,
    fissureColor: [155, 96, 80],
    fissureEmissive: false,
    bandFrequency: 8,
    bandTurbulence: 0.25,
    bandColors: [
      [176, 134, 96],
      [226, 200, 160],
      [142, 92, 62],
      [208, 164, 122],
    ],
    craters: [],
    storms: [],
    ring: null,
    starCore: [255, 251, 230],
    starMid: [245, 210, 107],
    starGlow: [217, 150, 38],
    irregularLobes: [0, 0, 0],
  }
}

function buildSolPreset(input: PlanetArtInput, seed: number): PlanetArtSpec | null {
  const id = input.id.toLowerCase()
  const isSol = !input.systemId || input.systemId === 'authored/sol'
  if (!isSol) return null

  if (id === 'star-sun' || id === 'sun' || input.kind === 'star') {
    const star = starColorsForSpectral(input.spectralClass ?? 'G2V')
    return {
      ...baseSpec(seed, 'star'),
      starCore: star.core,
      starMid: star.mid,
      starGlow: star.glow,
    }
  }

  if (id === 'planet-earth') {
    return {
      ...baseSpec(seed, 'wet-terrestrial'),
      photoTextureKey: 'earth',
      obliquityRad: 0.41,
      rotationPeriodHours: 23.934,
      oceanLevel: 0.54,
      polarIceLat: 0.78,
      cloudCoverage: 0.48,
      cloudOpacity: 0.56,
      atmosphereStrength: 0.72,
      atmosphereColor: [104, 188, 255],
      atmospherePressurePa: input.surfacePressurePa ?? 101_325,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'N2 78% · O2 21% · Ar 1%',
      surfaceLow: [48, 112, 66],
      surfaceMid: [88, 134, 78],
      surfaceHigh: [152, 136, 98],
      surfacePeak: [228, 234, 240],
      oceanDeep: [14, 48, 104],
      oceanShallow: [34, 118, 168],
    }
  }

  if (id === 'planet-mars') {
    return {
      ...baseSpec(seed, 'dry-terrestrial'),
      photoTextureKey: 'mars',
      obliquityRad: 0.44,
      rotationPeriodHours: 24.623,
      polarIceLat: 0.87,
      atmosphereStrength: 0.28,
      atmosphereColor: [232, 160, 120],
      atmospherePressurePa: input.surfacePressurePa ?? 636,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'CO2 95% · N2 3% · Ar 2%',
      surfaceLow: [122, 54, 34],
      surfaceMid: [178, 88, 54],
      surfaceHigh: [212, 128, 88],
      surfacePeak: [232, 174, 132],
      craters: generateCraters(seed, 8, 0.22),
    }
  }

  if (id === 'planet-mercury') {
    return {
      ...baseSpec(seed, 'airless-rocky'),
      obliquityRad: 0.02,
      rotationPeriodHours: 1407.6,
      surfaceLow: [92, 88, 84],
      surfaceMid: [138, 134, 128],
      surfaceHigh: [172, 168, 162],
      surfacePeak: [204, 200, 194],
      craters: generateCraters(seed, 16, 0.28),
    }
  }

  if (id === 'planet-venus') {
    return {
      ...baseSpec(seed, 'dry-terrestrial'),
      obliquityRad: 0.05,
      rotationPeriodHours: -5832.5,
      cloudCoverage: 0.94,
      cloudOpacity: 0.88,
      cloudColor: [242, 224, 176],
      atmosphereStrength: 0.88,
      atmosphereColor: [244, 212, 146],
      atmospherePressurePa: input.surfacePressurePa ?? 9_200_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'CO2 96% · N2 4%',
      surfaceLow: [154, 112, 56],
      surfaceMid: [198, 158, 92],
      surfaceHigh: [228, 198, 134],
      surfacePeak: [244, 228, 182],
    }
  }

  if (id === 'planet-jupiter') {
    return {
      ...baseSpec(seed, 'gas-giant'),
      obliquityRad: 0.06,
      rotationPeriodHours: 9.925,
      atmosphereStrength: 0.35,
      atmosphereColor: [232, 204, 162],
      atmospherePressurePa: input.surfacePressurePa ?? 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 90% · He 10%',
      bandFrequency: 11,
      bandTurbulence: 0.34,
      bandColors: [
        [204, 162, 118],
        [238, 224, 198],
        [164, 104, 68],
        [222, 184, 138],
      ],
      storms: [{ lat: -0.34, lon: 0.28, rx: 0.24, ry: 0.13, color: [196, 88, 56] }],
    }
  }

  if (id === 'planet-saturn') {
    return {
      ...baseSpec(seed, 'gas-giant'),
      obliquityRad: 0.46,
      rotationPeriodHours: 10.656,
      atmosphereStrength: 0.32,
      atmosphereColor: [240, 222, 176],
      atmospherePressurePa: input.surfacePressurePa ?? 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 96% · He 3%',
      bandFrequency: 9,
      bandTurbulence: 0.16,
      bandColors: [
        [218, 196, 144],
        [242, 230, 192],
        [184, 158, 108],
        [228, 210, 162],
      ],
      ring: {
        innerRatio: 1.24,
        outerRatio: 1.98,
        tiltRad: -0.36,
        colorInner: [212, 192, 148],
        colorOuter: [176, 160, 126],
        opacity: 0.84,
        cassiniGap: 0.66,
      },
    }
  }

  if (id === 'planet-uranus') {
    return {
      ...baseSpec(seed, 'ice-giant'),
      obliquityRad: 1.28,
      rotationPeriodHours: -17.24,
      atmosphereStrength: 0.52,
      atmosphereColor: [168, 236, 242],
      atmospherePressurePa: input.surfacePressurePa ?? 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 83% · He 15% · CH4 2%',
      bandFrequency: 5,
      bandTurbulence: 0.08,
      bandColors: [
        [134, 212, 218],
        [164, 228, 234],
        [106, 188, 198],
        [148, 220, 226],
      ],
      ring: {
        innerRatio: 1.32,
        outerRatio: 1.62,
        tiltRad: 1.18,
        colorInner: [168, 212, 224],
        colorOuter: [118, 154, 170],
        opacity: 0.36,
        cassiniGap: 0.5,
      },
    }
  }

  if (id === 'planet-neptune') {
    return {
      ...baseSpec(seed, 'ice-giant'),
      obliquityRad: 0.49,
      rotationPeriodHours: 16.11,
      atmosphereStrength: 0.62,
      atmosphereColor: [112, 174, 255],
      atmospherePressurePa: input.surfacePressurePa ?? 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 80% · He 19% · CH4 1%',
      bandFrequency: 7,
      bandTurbulence: 0.22,
      bandColors: [
        [48, 92, 192],
        [82, 134, 228],
        [34, 68, 162],
        [114, 168, 242],
      ],
      storms: [{ lat: -0.28, lon: -0.2, rx: 0.2, ry: 0.1, color: [24, 48, 126] }],
    }
  }

  if (id === 'dwarfplanet-pluto') {
    return {
      ...baseSpec(seed, 'frozen-world'),
      obliquityRad: 2.13,
      rotationPeriodHours: -153.3,
      atmosphereStrength: 0.12,
      atmosphereColor: [164, 206, 240],
      atmospherePressurePa: input.surfacePressurePa ?? 1,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'N2 99% · CH4 1%',
      surfaceLow: [122, 86, 68],
      surfaceMid: [178, 152, 134],
      surfaceHigh: [222, 210, 196],
      surfacePeak: [244, 238, 232],
      fissureStrength: 0.28,
      fissureColor: [118, 72, 54],
      craters: generateCraters(seed, 8, 0.2),
    }
  }

  if (id === 'dwarfplanet-ceres') {
    return {
      ...baseSpec(seed, 'airless-rocky'),
      obliquityRad: 0.07,
      rotationPeriodHours: 9.07,
      surfaceLow: [74, 74, 78],
      surfaceMid: [112, 114, 118],
      surfaceHigh: [148, 150, 154],
      surfacePeak: [232, 236, 242],
      craters: generateCraters(seed, 16, 0.26),
    }
  }

  if (id === 'dwarfplanet-eris' || id === 'dwarfplanet-haumea' || id === 'dwarfplanet-makemake') {
    const reddish = id === 'dwarfplanet-makemake'
    return {
      ...baseSpec(seed, 'frozen-world'),
      obliquityRad: 0.35,
      rotationPeriodHours: id === 'dwarfplanet-haumea' ? 3.9 : 25.9,
      surfaceLow: reddish ? [138, 92, 74] : [164, 178, 192],
      surfaceMid: reddish ? [184, 132, 108] : [206, 218, 228],
      surfaceHigh: reddish ? [216, 176, 152] : [232, 240, 248],
      surfacePeak: [248, 248, 252],
      fissureStrength: 0.24,
      fissureColor: reddish ? [112, 68, 52] : [116, 146, 172],
      craters: generateCraters(seed, 10, 0.22),
    }
  }

  if (id === 'moon-luna' || id === 'moon-moon') {
    return {
      ...baseSpec(seed, 'airless-rocky'),
      tidallyLocked: true,
      rotationPeriodHours: 655.7,
      surfaceLow: [104, 108, 114],
      surfaceMid: [158, 162, 166],
      surfaceHigh: [192, 196, 200],
      surfacePeak: [218, 220, 224],
      craters: generateCraters(seed, 16, 0.28),
    }
  }

  if (id === 'moon-io') {
    return {
      ...baseSpec(seed, 'volcanic-world'),
      surfaceLow: [164, 120, 36],
      surfaceMid: [224, 202, 74],
      surfaceHigh: [242, 232, 134],
      surfacePeak: [250, 246, 196],
      fissureStrength: 0.55,
      fissureColor: [232, 92, 34],
      fissureEmissive: true,
    }
  }

  if (id === 'moon-europa' || id === 'moon-enceladus') {
    return {
      ...baseSpec(seed, 'frozen-world'),
      surfaceLow: [166, 190, 204],
      surfaceMid: [208, 224, 234],
      surfaceHigh: [232, 242, 248],
      surfacePeak: [248, 252, 255],
      fissureStrength: id === 'moon-europa' ? 0.72 : 0.45,
      fissureColor: id === 'moon-europa' ? [154, 98, 76] : [116, 184, 218],
      craters: generateCraters(seed, 4, 0.14),
    }
  }

  if (id === 'moon-titan') {
    return {
      ...baseSpec(seed, 'dry-terrestrial'),
      cloudCoverage: 0.96,
      cloudOpacity: 0.88,
      cloudColor: [218, 164, 82],
      atmosphereStrength: 0.92,
      atmosphereColor: [236, 178, 92],
      atmospherePressurePa: input.surfacePressurePa ?? 146_700,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'N2 94% · CH4 6%',
      surfaceLow: [138, 92, 42],
      surfaceMid: [188, 134, 62],
      surfaceHigh: [218, 168, 92],
      surfacePeak: [236, 196, 128],
    }
  }

  if (id === 'moon-phobos' || id === 'moon-deimos' || id.includes('eros') || input.kind === 'small-body') {
    const rand = mulberry32(seed ^ 0x4123)
    return {
      ...baseSpec(seed, 'irregular-body'),
      surfaceLow: [84, 80, 76],
      surfaceMid: [128, 122, 116],
      surfaceHigh: [162, 156, 148],
      surfacePeak: [194, 188, 180],
      craters: generateCraters(seed, 9, 0.26),
      irregularLobes: [0.1 + rand() * 0.08, 0.06 + rand() * 0.07, rand() * Math.PI * 2],
    }
  }

  return null
}

export function buildPlanetArtSpec(input: PlanetArtInput): PlanetArtSpec {
  const seed = hashPlanetSeed(`${input.systemId ?? 'sol'}:${input.id}:${input.name}`)
  const preset = buildSolPreset(input, seed)
  if (preset) return preset

  if (input.kind === 'star') {
    const star = starColorsForSpectral(input.spectralClass)
    return {
      ...baseSpec(seed, 'star'),
      starCore: star.core,
      starMid: star.mid,
      starGlow: star.glow,
    }
  }

  const rand = mulberry32(seed)
  const env = (input.environmentClass ?? '').toLowerCase()
  const temp = input.surfaceTemperatureK ?? input.equilibriumTemperatureK ?? (env.includes('frozen') ? 130 : env.includes('wet') ? 288 : 240)
  const pressurePa = input.surfacePressurePa ?? (env.includes('airless') ? 0 : env.includes('wet') ? 101_325 : env.includes('dry') ? 8_000 : 0)
  const albedo = clamp01(input.bondAlbedo ?? (env.includes('frozen') ? 0.58 : env.includes('wet') ? 0.31 : 0.22))
  const volatiles = clamp01(input.volatileFraction ?? (env.includes('wet') ? 0.08 : env.includes('frozen') ? 0.35 : 0.005))
  const coreFraction = clamp01(input.coreMassFraction ?? 0.3)
  const radiusKm = input.radiusKm ?? (input.kind === 'moon' ? 1400 : 5500)
  const obliquityRad = (((input.obliquityDegrees ?? ((seed % 34) - 17)) * Math.PI) / 180)
  const tidallyLocked = Boolean(input.tidallyLocked)
  const rotationPeriodHours =
    input.rotationPeriodHours && Number.isFinite(input.rotationPeriodHours) && Math.abs(input.rotationPeriodHours) > 0.1
      ? input.rotationPeriodHours
      : input.kind === 'planet' && env.includes('giant')
        ? 11 + (seed % 9)
        : 16 + (seed % 36)
  const albedoScale = 0.76 + albedo * 0.46

  // Irregular small bodies & tiny moons (< 380 km radius)
  if (input.kind === 'small-body' || (input.kind === 'moon' && radiusKm > 0 && radiusKm < 380)) {
    const tint = lerpRgb([118, 114, 110], [148, 128, 112], coreFraction)
    return {
      ...baseSpec(seed, 'irregular-body'),
      obliquityRad,
      rotationPeriodHours,
      surfaceLow: scaleRgb(tint, 0.65 * albedoScale),
      surfaceMid: scaleRgb(tint, 0.96 * albedoScale),
      surfaceHigh: scaleRgb(tint, 1.22 * albedoScale),
      surfacePeak: scaleRgb(tint, 1.42 * albedoScale),
      craters: generateCraters(seed, 10, 0.28),
      irregularLobes: [0.1 + rand() * 0.09, 0.06 + rand() * 0.07, rand() * Math.PI * 2],
    }
  }

  // Gas Giants (Sudarsky temperature classes + optional rings & anticyclonic storms)
  if (env.includes('gasgiant') || (!input.hasSolidSurface && input.hasSolidSurface !== null && radiusKm > 28_000)) {
    let palette: readonly [Rgb, Rgb, Rgb, Rgb]
    let atmo: Rgb
    if (temp > 850) {
      // Class IV/V Hot Jupiter: dark charcoal, smoky copper, crimson thermal glow
      palette = [
        [72, 44, 46],
        [136, 72, 54],
        [46, 30, 38],
        [184, 102, 64],
      ]
      atmo = [228, 118, 76]
    } else if (temp > 340) {
      // Class III Cloudless warm giant: deep azure & slate bands
      palette = [
        [56, 88, 142],
        [98, 134, 184],
        [38, 60, 108],
        [136, 166, 206],
      ]
      atmo = [132, 182, 245]
    } else if (temp > 165) {
      // Class II Water-cloud giant: luminous alabaster, pale cerulean, warm ochre
      palette = [
        [188, 198, 208],
        [232, 236, 240],
        [146, 162, 182],
        [208, 194, 166],
      ]
      atmo = [196, 222, 248]
    } else {
      // Class I Ammonia-cloud giant: ochre, cream, rust, sienna variations
      const hueShift = rand()
      palette = [
        lerpRgb([196, 154, 110], [184, 166, 128], hueShift),
        lerpRgb([238, 222, 188], [234, 226, 202], hueShift),
        lerpRgb([152, 92, 60], [136, 110, 80], hueShift),
        lerpRgb([216, 178, 132], [204, 188, 146], hueShift),
      ]
      atmo = lerpRgb([238, 208, 164], [224, 214, 182], hueShift)
    }

    const hasRing = rand() < 0.34
    const ring: PlanetRingSpec | null = hasRing
      ? {
          innerRatio: 1.24 + rand() * 0.1,
          outerRatio: 1.72 + rand() * 0.28,
          tiltRad: (rand() > 0.5 ? -1 : 1) * (0.24 + rand() * 0.26),
          colorInner: lerpRgb(palette[1], [224, 210, 178], 0.5),
          colorOuter: lerpRgb(palette[2], [156, 146, 132], 0.5),
          opacity: 0.55 + rand() * 0.28,
          cassiniGap: 0.52 + rand() * 0.22,
        }
      : null

    return {
      ...baseSpec(seed, 'gas-giant'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      atmosphereStrength: 0.42,
      atmosphereColor: atmo,
      atmospherePressurePa: pressurePa > 0 ? pressurePa : 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 · He envelope',
      bandFrequency: 8 + Math.floor(rand() * 6),
      bandTurbulence: 0.18 + rand() * 0.24,
      bandColors: palette,
      storms: generateStorms(seed, 1 + (rand() < 0.45 ? 1 : 0), palette[2], palette[1]),
      ring,
    }
  }

  // Ice Giants & Sub-Neptunes
  if (env.includes('icegiant') || env.includes('subneptune') || input.hasSolidSurface === false) {
    const isSub = env.includes('subneptune')
    const hueMix = rand()
    const palette: readonly [Rgb, Rgb, Rgb, Rgb] = isSub
      ? [
          lerpRgb([82, 132, 156], [118, 114, 158], hueMix),
          lerpRgb([134, 184, 204], [174, 164, 206], hueMix),
          lerpRgb([52, 92, 118], [76, 72, 116], hueMix),
          lerpRgb([164, 208, 218], [198, 188, 222], hueMix),
        ]
      : [
          lerpRgb([64, 142, 198], [108, 194, 208], hueMix),
          lerpRgb([112, 188, 232], [154, 226, 234], hueMix),
          lerpRgb([38, 86, 162], [68, 146, 168], hueMix),
          lerpRgb([144, 212, 244], [182, 236, 242], hueMix),
        ]

    const hasRing = !isSub && rand() < 0.28
    return {
      ...baseSpec(seed, isSub ? 'sub-neptune' : 'ice-giant'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      atmosphereStrength: isSub ? 0.66 : 0.56,
      atmosphereColor: palette[3],
      atmospherePressurePa: pressurePa > 0 ? pressurePa : 100_000,
      atmosphereComposition: input.atmosphereCompositionSummary ?? 'H2 · He · CH4',
      bandFrequency: 5 + Math.floor(rand() * 4),
      bandTurbulence: 0.1 + rand() * 0.16,
      bandColors: palette,
      storms: rand() < 0.5 ? generateStorms(seed, 1, palette[2], palette[3]) : [],
      ring: hasRing
        ? {
            innerRatio: 1.3,
            outerRatio: 1.64,
            tiltRad: (rand() > 0.5 ? -1 : 1) * (0.3 + rand() * 0.5),
            colorInner: palette[3],
            colorOuter: palette[0],
            opacity: 0.36,
            cassiniGap: 0.56,
          }
        : null,
    }
  }

  // Wet Terrestrial (Aurora v3.3 continents + ocean basins + latitude biomes + polar caps + clouds)
  if (env.includes('wet')) {
    const oceanLevel = 0.28 + clamp01(Math.sqrt(volatiles * 3.2)) * 0.44
    const polarIceLat = clamp01((temp - 220) / 105) * 0.52 + 0.42
    const atmLog = pressurePa > 0 ? clamp01(Math.log10(pressurePa / 2_000) / 2.6) : 0.45
    const warmShift = clamp01((temp - 265) / 65)
    const landBase = lerpRgb([54, 118, 72], [96, 134, 68], warmShift)
    const aridTint = lerpRgb([148, 134, 96], [186, 128, 78], coreFraction)
    const oceanHue = rand() * 0.35

    return {
      ...baseSpec(seed, 'wet-terrestrial'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      oceanLevel,
      polarIceLat,
      cloudCoverage: 0.24 + atmLog * 0.46,
      cloudOpacity: 0.32 + atmLog * 0.42,
      cloudColor: [242, 248, 255],
      atmosphereStrength: 0.38 + atmLog * 0.46,
      atmosphereColor: lerpRgb([92, 178, 252], [126, 214, 242], oceanHue),
      atmospherePressurePa: pressurePa,
      atmosphereComposition: input.atmosphereCompositionSummary ?? null,
      surfaceLow: scaleRgb(landBase, 0.85),
      surfaceMid: lerpRgb(landBase, aridTint, 0.35 + rand() * 0.2),
      surfaceHigh: aridTint,
      surfacePeak: [224, 228, 232],
      oceanDeep: lerpRgb([14, 46, 98], [16, 68, 96], oceanHue),
      oceanShallow: lerpRgb([34, 124, 172], [44, 152, 158], oceanHue),
      iceColor: [232, 244, 252],
      craters: pressurePa < 25_000 ? generateCraters(seed, 4, 0.16) : [],
    }
  }

  // Frozen World (cryovolcanic / icy crust, Europa-like fracture lineae, frost/nitrogen basins)
  if (env.includes('frozen') || (temp < 195 && volatiles > 0.08)) {
    const iceTint = lerpRgb([152, 188, 212], [202, 224, 238], albedo)
    const lineaeTint = lerpRgb([86, 128, 164], [156, 102, 84], coreFraction)
    const atmLog = pressurePa > 500 ? clamp01(Math.log10(pressurePa / 500) / 3.2) : 0
    return {
      ...baseSpec(seed, 'frozen-world'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      polarIceLat: 0.35 + rand() * 0.3,
      cloudCoverage: atmLog * 0.45,
      cloudOpacity: atmLog * 0.45,
      cloudColor: [212, 234, 248],
      atmosphereStrength: atmLog * 0.65,
      atmosphereColor: [148, 214, 246],
      atmospherePressurePa: pressurePa,
      atmosphereComposition: input.atmosphereCompositionSummary ?? null,
      surfaceLow: scaleRgb(iceTint, 0.72),
      surfaceMid: iceTint,
      surfaceHigh: lerpRgb(iceTint, [238, 248, 254], 0.55),
      surfacePeak: [248, 253, 255],
      fissureStrength: 0.35 + rand() * 0.42,
      fissureColor: lineaeTint,
      craters: generateCraters(seed, pressurePa > 20_000 ? 4 : 9, 0.2),
    }
  }

  // Scorched Volcanic Worlds (> 740 K solid bodies — glowing magma rifts & dark basalt)
  if (temp >= 740) {
    return {
      ...baseSpec(seed, 'volcanic-world'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      atmosphereStrength: pressurePa > 5_000 ? 0.48 : 0.16,
      atmosphereColor: [244, 134, 68],
      atmospherePressurePa: pressurePa,
      atmosphereComposition: input.atmosphereCompositionSummary ?? null,
      surfaceLow: [46, 36, 36],
      surfaceMid: [82, 62, 56],
      surfaceHigh: [122, 88, 72],
      surfacePeak: [164, 114, 86],
      fissureStrength: 0.65 + clamp01((temp - 740) / 700) * 0.3,
      fissureColor: [255, 112, 34],
      fissureEmissive: true,
      craters: generateCraters(seed, 5, 0.18),
    }
  }

  // Dry Terrestrial (desert/Mars/Venus/Titan spectrum driven by pressure, temperature & iron core)
  if (env.includes('dry') || pressurePa > 2_000) {
    const atmLog = pressurePa > 0 ? clamp01(Math.log10(pressurePa / 1_000) / 3.0) : 0.15
    const denseOvercast = pressurePa > 250_000
    const ironMix = clamp01(coreFraction * 1.65 + (rand() - 0.5) * 0.25)
    const baseHue = lerpRgb([164, 146, 112], [186, 94, 58], ironMix)
    const atmoHue = denseOvercast
      ? lerpRgb([238, 212, 148], [218, 174, 108], rand())
      : lerpRgb([214, 168, 128], [148, 188, 224], clamp01(1 - ironMix))

    return {
      ...baseSpec(seed, 'dry-terrestrial'),
      obliquityRad,
      tidallyLocked,
      rotationPeriodHours,
      polarIceLat: temp < 265 ? 0.72 + clamp01((temp - 180) / 90) * 0.22 : 1.2,
      cloudCoverage: denseOvercast ? 0.88 : atmLog * 0.42,
      cloudOpacity: denseOvercast ? 0.82 : atmLog * 0.45,
      cloudColor: denseOvercast ? atmoHue : [234, 226, 212],
      atmosphereStrength: 0.18 + atmLog * 0.72,
      atmosphereColor: atmoHue,
      atmospherePressurePa: pressurePa,
      atmosphereComposition: input.atmosphereCompositionSummary ?? null,
      surfaceLow: scaleRgb(baseHue, 0.64 * albedoScale),
      surfaceMid: scaleRgb(baseHue, 0.98 * albedoScale),
      surfaceHigh: scaleRgb(baseHue, 1.22 * albedoScale),
      surfacePeak: scaleRgb(lerpRgb(baseHue, [236, 226, 212], 0.45), albedoScale),
      craters: denseOvercast ? [] : generateCraters(seed, Math.round(10 * (1 - atmLog * 0.7)), 0.22),
    }
  }

  // Airless Rocky (Mercury / Luna / silicate / carbonaceous regolith + impact craters)
  const regolith = lerpRgb([112, 118, 126], [156, 134, 118], coreFraction * 0.9 + rand() * 0.25)
  return {
    ...baseSpec(seed, 'airless-rocky'),
    obliquityRad,
    tidallyLocked,
    rotationPeriodHours,
    surfaceLow: scaleRgb(regolith, 0.62 * albedoScale),
    surfaceMid: scaleRgb(regolith, 0.98 * albedoScale),
    surfaceHigh: scaleRgb(regolith, 1.24 * albedoScale),
    surfacePeak: scaleRgb(regolith, 1.44 * albedoScale),
    craters: generateCraters(seed, input.kind === 'moon' ? 14 : 16, 0.28),
  }
}

// Fast deterministic 3D lattice value noise on the unit sphere (zero seam artifacts)
function hash3(ix: number, iy: number, iz: number, seed: number): number {
  let h = Math.imul(ix, 374761393) + Math.imul(iy, 668265263) + Math.imul(iz, 2147483647) + Math.imul(seed, 1274126177)
  h = (h ^ (h >>> 13)) >>> 0
  h = Math.imul(h, 1274126177) >>> 0
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296
}

export function noise3d(x: number, y: number, z: number, seed: number): number {
  const ix = Math.floor(x)
  const iy = Math.floor(y)
  const iz = Math.floor(z)
  const fx = x - ix
  const fy = y - iy
  const fz = z - iz
  const ux = fx * fx * (3 - 2 * fx)
  const uy = fy * fy * (3 - 2 * fy)
  const uz = fz * fz * (3 - 2 * fz)

  const n000 = hash3(ix, iy, iz, seed)
  const n100 = hash3(ix + 1, iy, iz, seed)
  const n010 = hash3(ix, iy + 1, iz, seed)
  const n110 = hash3(ix + 1, iy + 1, iz, seed)
  const n001 = hash3(ix, iy, iz + 1, seed)
  const n101 = hash3(ix + 1, iy, iz + 1, seed)
  const n011 = hash3(ix, iy + 1, iz + 1, seed)
  const n111 = hash3(ix + 1, iy + 1, iz + 1, seed)

  const nx00 = n000 + (n100 - n000) * ux
  const nx10 = n010 + (n110 - n010) * ux
  const nx01 = n001 + (n101 - n001) * ux
  const nx11 = n011 + (n111 - n011) * ux

  const nxy0 = nx00 + (nx10 - nx00) * uy
  const nxy1 = nx01 + (nx11 - nx01) * uy
  return nxy0 + (nxy1 - nxy0) * uz
}

export function fbm3d(x: number, y: number, z: number, seed: number, octaves = 4): number {
  let value = 0
  let amp = 0.5
  let freq = 1
  let norm = 0
  for (let i = 0; i < octaves; i++) {
    value += noise3d(x * freq, y * freq, z * freq, seed + i * 1013) * amp
    norm += amp
    amp *= 0.5
    freq *= 2.04
  }
  return value / norm
}

const TICKS_PER_HOUR = 36_000_000_000

/**
 * Computes deterministic planetary axial spin angle (radians) from authoritative simulation
 * elapsed ticks and rotation period without float precision collapse on multi-year campaigns.
 */
export function computePlanetSpinRadians(
  elapsedTicks: string,
  rotationPeriodHours: number,
  seed: number,
): number {
  const phaseOffset = ((seed & 0xffff) / 65536) * Math.PI * 2
  if (!Number.isFinite(rotationPeriodHours) || Math.abs(rotationPeriodHours) < 1e-3) {
    return phaseOffset
  }
  const periodTicks = Math.max(1, Math.round(Math.abs(rotationPeriodHours) * TICKS_PER_HOUR))
  const sign = rotationPeriodHours < 0 ? -1 : 1
  try {
    const ticks = BigInt(elapsedTicks || '0')
    const periodBig = BigInt(periodTicks)
    const modTicks = Number(((ticks % periodBig) + periodBig) % periodBig)
    return phaseOffset + sign * (modTicks / periodTicks) * Math.PI * 2
  } catch {
    const ticksNum = Number(elapsedTicks) || 0
    return phaseOffset + sign * ((ticksNum / periodTicks) % 1) * Math.PI * 2
  }
}

/**
 * Computes smooth 60fps planetary spin angle from MapMotion's interpolated clock state.
 * Matches exact authoritative sidereal longitude whenever paused or advancing at <= 1.25 rev/poll,
 * and caps visual sweep during extreme multi-day time warp to eliminate 60Hz strobe aliasing.
 */
export function computeDisplayPlanetSpinRadians(
  displayedTicks: string,
  rotationPeriodHours: number,
  seed: number,
  blend?: {
    readonly blending: boolean
    readonly fromTicks: string
    readonly toTicks: string
    readonly deltaTicks: number
    readonly fraction: number
  },
): number {
  if (!blend || !blend.blending || blend.deltaTicks <= 0 || !Number.isFinite(rotationPeriodHours) || Math.abs(rotationPeriodHours) < 1e-3) {
    return computePlanetSpinRadians(displayedTicks, rotationPeriodHours, seed)
  }
  const deltaHours = blend.deltaTicks / TICKS_PER_HOUR
  const revsInBlend = deltaHours / Math.abs(rotationPeriodHours)
  if (revsInBlend <= 1.25) {
    return computePlanetSpinRadians(displayedTicks, rotationPeriodHours, seed)
  }
  const twoPi = Math.PI * 2
  const startAngle = computePlanetSpinRadians(blend.fromTicks, rotationPeriodHours, seed)
  const endAngle = computePlanetSpinRadians(blend.toTicks, rotationPeriodHours, seed)
  const sign = rotationPeriodHours < 0 ? -1 : 1
  const forwardDelta = (((endAngle - startAngle) * sign) % twoPi + twoPi) % twoPi
  // Sweep 1 full turn plus exact remainder so extreme multi-day warps look smoothly fast
  // without 60 Hz strobe aliasing and land seamlessly on the exact authoritative longitude.
  return startAngle + sign * (twoPi + forwardDelta) * blend.fraction
}

/** Human-readable rotation period readout for the Inspector. */
export function formatRotationPeriod(rotationPeriodHours: number, tidallyLocked: boolean): string {
  if (tidallyLocked) return 'Tidally locked'
  if (!Number.isFinite(rotationPeriodHours) || Math.abs(rotationPeriodHours) < 1e-3) return 'Unknown'
  const absH = Math.abs(rotationPeriodHours)
  const suffix = rotationPeriodHours < 0 ? ' (retrograde)' : ''
  if (absH >= 72) return `${(absH / 24).toFixed(1)} d${suffix}`
  return `${absH.toFixed(1)} h${suffix}`
}

/**
 * Screen-space angle (radians, 0 = +X right, +PI/2 = +Y down) pointing from a celestial body
 * toward the system's primary star on the 2D XY orbital map (world +Y maps to screen -Y).
 */
export function computeStarScreenAngle2d(
  bodyPosKm: { readonly x: number; readonly y: number },
  starPosKm: { readonly x: number; readonly y: number },
): number | null {
  const dx = starPosKm.x - bodyPosKm.x
  const dy = starPosKm.y - bodyPosKm.y
  if (!Number.isFinite(dx) || !Number.isFinite(dy) || dx * dx + dy * dy < 1e-6) {
    return null
  }
  return Math.atan2(-dy, dx)
}

/**
 * Computes a float32-safe PointLight position in floating-origin 3D scene space for the primary star.
 * When the star is nearby (system overview), places the light at the exact star position so planets
 * on all 360° sides receive true radial illumination. When zoomed deep into an outer planet/moon,
 * clamps distance to `maxDistanceScene` along the exact float64 unit direction to avoid float32 overflow.
 */
export function computeStarLightScenePosition(
  starPosKm: { readonly x: number; readonly y: number; readonly z: number },
  originKm: { readonly x: number; readonly y: number; readonly z: number },
  unitsPerKm: number,
  maxDistanceScene = 10_000,
): { readonly x: number; readonly y: number; readonly z: number } {
  const rx = starPosKm.x - originKm.x
  const ry = starPosKm.y - originKm.y
  const rz = starPosKm.z - originKm.z
  const distKm = Math.hypot(rx, ry, rz)
  if (!Number.isFinite(distKm) || distKm < 1e-6) {
    return { x: 0, y: 0, z: 0 }
  }
  const distScene = distKm * unitsPerKm
  if (distScene <= maxDistanceScene) {
    return {
      x: Math.fround(rx * unitsPerKm),
      y: Math.fround(ry * unitsPerKm),
      z: Math.fround(rz * unitsPerKm),
    }
  }
  const scale = maxDistanceScene / distKm
  return {
    x: Math.fround(rx * scale),
    y: Math.fround(ry * scale),
    z: Math.fround(rz * scale),
  }
}

/** Realistic starlight diffuse tint (blends 70% crisp white with 30% spectral color). */
export function starLightTintRgb(spectralClass?: string | null): Rgb {
  const star = starColorsForSpectral(spectralClass)
  return lerpRgb([255, 255, 255], star.mid, 0.28)
}

export type AtmosphereBadge = {
  readonly hasAtmosphere: boolean
  readonly label: string
  readonly pressureLabel: string
  readonly composition: string | null
}

/** Concise human-readable atmosphere classification derived from authoritative body physics. */
export function describePlanetAtmosphere(input: PlanetArtInput): AtmosphereBadge {
  const spec = buildPlanetArtSpec(input)
  const pa = input.surfacePressurePa ?? spec.atmospherePressurePa
  const comp = input.atmosphereCompositionSummary ?? spec.atmosphereComposition
  if (spec.archetype === 'gas-giant' || spec.archetype === 'ice-giant' || spec.archetype === 'sub-neptune') {
    return {
      hasAtmosphere: true,
      label: spec.archetype === 'gas-giant' ? 'Deep gas envelope' : spec.archetype === 'ice-giant' ? 'Ice-giant envelope' : 'Volatile envelope',
      pressureLabel: '1 bar reference',
      composition: comp,
    }
  }
  if (!pa || pa < 10) {
    return { hasAtmosphere: false, label: 'Airless / Exosphere', pressureLabel: '0 atm', composition: null }
  }
  const atm = pa / 101_325
  const pressureLabel = atm >= 10 ? `${atm.toFixed(1)} atm` : atm >= 0.1 ? `${atm.toFixed(2)} atm` : `${atm.toFixed(4)} atm`
  const label =
    atm >= 10 ? 'Super-dense' : atm >= 2.5 ? 'Dense' : atm >= 0.35 ? 'Substantial' : atm >= 0.02 ? 'Thin' : 'Trace'
  return { hasAtmosphere: true, label, pressureLabel, composition: comp }
}
