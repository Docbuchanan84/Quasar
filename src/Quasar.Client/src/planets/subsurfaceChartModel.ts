import type { GeographyPoint } from './planetGeography'

export type GeologyData = NonNullable<GeographyPoint['geology']>

export type StratumPatternKind = 'regolith' | 'sediment' | 'silicate' | 'basalt' | 'ice' | 'generic'

export type SubsurfaceStratumBand = {
  id: string
  materialId: string
  label: string
  shortLabel: string
  topM: number
  bottomM: number
  continuesBelow: boolean
  densityKgM3: number
  pattern: StratumPatternKind
  fillColor: string
  swatchColor: string
  yTop: number
  yBottom: number
}

export type SubsurfaceEnrichmentBand = {
  id: string
  name: string
  materialId: string
  topM: number
  bottomM: number
  terminatesInView: boolean
  gradePercent: number | null
  inPlaceMassKg: number | null
  evidence: string | null
  baseColor: string
  accentColor: string
  lane: number
  laneCount: number
  yTop: number
  yBottom: number
}

export type SubsurfaceCallout = {
  id: string
  title: string
  subtitle: string
  detail: string | null
  accent: 'default' | 'enrichment' | 'termination'
  anchorX: number
  anchorY: number
  labelY: number
}

export type SubsurfaceLegendItem = {
  id: string
  label: string
  swatchColor: string
  pattern: StratumPatternKind | 'enrichment'
}

export type SubsurfaceChartLayout = {
  width: number
  height: number
  plotTop: number
  plotBottom: number
  plotHeight: number
  geologyLeft: number
  geologyWidth: number
  enrichmentLeft: number
  enrichmentWidth: number
  calloutLeft: number
  profileMaxDepthM: number
  displayMaxDepthM: number
  canToggleFullDepth: boolean
  ticks: { depthM: number; y: number; label: string }[]
  strataBands: SubsurfaceStratumBand[]
  enrichmentBands: SubsurfaceEnrichmentBand[]
  unresolvedOccurrences: GeologyData['occurrences']
  callouts: SubsurfaceCallout[]
  legend: SubsurfaceLegendItem[]
  evidenceLabel: string | null
}

export type DepthInspection = {
  depthM: number
  stratum: SubsurfaceStratumBand | null
  enrichments: SubsurfaceEnrichmentBand[]
}

export const CHART_WIDTH = 420
export const CHART_HEIGHT = 376
export const PLOT_TOP = 26
export const PLOT_BOTTOM = 354
export const PLOT_HEIGHT = PLOT_BOTTOM - PLOT_TOP
export const GEOLOGY_LEFT = 62
export const GEOLOGY_WIDTH = 104
export const ENRICHMENT_LEFT = 176
export const ENRICHMENT_WIDTH = 34
export const CALLOUT_LEFT = 236

function humanizeId(key: string): string {
  return key
    .replace(/([a-z\d])([A-Z])/g, '$1 $2')
    .replace(/[-_]/g, ' ')
    .toLowerCase()
    .replace(/^./, (first) => first.toUpperCase())
}

export function formatMetres(metres: number): string {
  const rounded = Math.round(metres)
  return `${rounded.toLocaleString('en-US')} m`
}

function formatRangeMetres(topM: number, bottomM: number): string {
  return `${Math.round(topM).toLocaleString('en-US')}–${Math.round(bottomM).toLocaleString('en-US')} m`
}

function formatMassCompact(kg: number): string {
  if (kg >= 1e12) return `${(kg / 1e12).toFixed(2)} Gt`
  if (kg >= 1e9) return `${(kg / 1e9).toFixed(2)} Mt`
  if (kg >= 1e6) return `${(kg / 1e6).toFixed(1)} kt`
  if (kg >= 1e3) return `${(kg / 1e3).toFixed(1)} t`
  return `${Math.round(kg).toLocaleString('en-US')} kg`
}

function stratumVisual(materialId: string): {
  label: string
  shortLabel: string
  pattern: StratumPatternKind
  fillColor: string
  swatchColor: string
} {
  switch (materialId) {
    case 'regolith':
      return {
        label: 'Surface regolith',
        shortLabel: 'Regolith',
        pattern: 'regolith',
        fillColor: '#987753',
        swatchColor: '#a68259',
      }
    case 'sediment':
      return {
        label: 'Sedimentary strata',
        shortLabel: 'Sediment',
        pattern: 'sediment',
        fillColor: '#7e6e54',
        swatchColor: '#968262',
      }
    case 'silicate-rock':
      return {
        label: 'Silicate bedrock',
        shortLabel: 'Bedrock',
        pattern: 'silicate',
        fillColor: '#4c5b68',
        swatchColor: '#566775',
      }
    case 'basalt':
      return {
        label: 'Basalt bedrock',
        shortLabel: 'Basalt',
        pattern: 'basalt',
        fillColor: '#3b4552',
        swatchColor: '#4c5868',
      }
    case 'water-ice':
      return {
        label: 'Water ice',
        shortLabel: 'Water ice',
        pattern: 'ice',
        fillColor: '#6da5be',
        swatchColor: '#82bad4',
      }
    default:
      return {
        label: humanizeId(materialId),
        shortLabel: humanizeId(materialId),
        pattern: 'generic',
        fillColor: '#52616e',
        swatchColor: '#667887',
      }
  }
}

function enrichmentVisual(materialId: string): { baseColor: string; accentColor: string } {
  switch (materialId) {
    case 'rare-earth-elements':
      return { baseColor: '#785a31', accentColor: '#e2b26b' }
    case 'iron-oxide-ore':
      return { baseColor: '#7c4738', accentColor: '#e08b6f' }
    case 'titanium-ilmenite':
      return { baseColor: '#5c5377', accentColor: '#b7a9e6' }
    case 'sulfide-ore':
      return { baseColor: '#7a682e', accentColor: '#e6c96a' }
    case 'hydrocarbons':
      return { baseColor: '#5b4b34', accentColor: '#c9a46c' }
    case 'water-ice':
    case 'water':
      return { baseColor: '#386e86', accentColor: '#7fd0f0' }
    default:
      return { baseColor: '#735833', accentColor: '#deb26e' }
  }
}

function niceDepthCeiling(metres: number): number {
  const value = Math.max(100, metres)
  const magnitude = 10 ** Math.floor(Math.log10(value))
  const normalized = value / magnitude
  const steps = [1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10]
  const picked = steps.find((step) => step >= normalized - 1e-9) ?? 10
  return Math.round(picked * magnitude)
}

function tickStepForDepth(maxDepthM: number): number {
  const candidates = [25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000]
  for (const step of candidates) {
    const count = maxDepthM / step
    if (count >= 4 && count <= 9) return step
  }
  return Math.max(50, Math.round(maxDepthM / 6))
}

export function depthToY(depthM: number, displayMaxDepthM: number): number {
  if (displayMaxDepthM <= 0) return PLOT_TOP
  const clamped = Math.max(0, Math.min(displayMaxDepthM, depthM))
  return PLOT_TOP + (clamped / displayMaxDepthM) * PLOT_HEIGHT
}

export function yToDepth(y: number, displayMaxDepthM: number): number {
  if (displayMaxDepthM <= 0) return 0
  const fraction = Math.max(0, Math.min(1, (y - PLOT_TOP) / PLOT_HEIGHT))
  return fraction * displayMaxDepthM
}

function computeDisplayDepth(geology: GeologyData, showFullDepth: boolean): {
  profileMaxDepthM: number
  displayMaxDepthM: number
} {
  let profileMaxDepthM = Math.max(0, (geology.maximumDepthKm ?? 0) * 1000)
  for (const stratum of geology.strata ?? []) {
    profileMaxDepthM = Math.max(profileMaxDepthM, stratum.bottomDepthKm * 1000)
  }
  for (const occ of geology.occurrences ?? []) {
    if (occ.bottomDepthKm != null) profileMaxDepthM = Math.max(profileMaxDepthM, occ.bottomDepthKm * 1000)
  }
  if (profileMaxDepthM <= 0) profileMaxDepthM = 2000
  if (showFullDepth) return { profileMaxDepthM, displayMaxDepthM: profileMaxDepthM }

  // Find the deepest meaningful transition (stratum boundary or occurrence termination)
  // strictly inside the profile so uniform deep bedrock doesn't squash shallow detail.
  let deepestTransitionM = 0
  for (const stratum of geology.strata ?? []) {
    const bottomM = stratum.bottomDepthKm * 1000
    if (bottomM < profileMaxDepthM - 1) deepestTransitionM = Math.max(deepestTransitionM, bottomM)
  }
  for (const occ of geology.occurrences ?? []) {
    if (occ.bottomDepthKm != null) {
      deepestTransitionM = Math.max(deepestTransitionM, occ.bottomDepthKm * 1000)
    }
  }
  if (deepestTransitionM <= 0) {
    return { profileMaxDepthM, displayMaxDepthM: profileMaxDepthM }
  }
  const padded = niceDepthCeiling(deepestTransitionM * 1.1)
  const displayMaxDepthM = padded < profileMaxDepthM * 0.85 ? padded : profileMaxDepthM
  return { profileMaxDepthM, displayMaxDepthM }
}

function resolveCalloutCollisions(callouts: SubsurfaceCallout[]): SubsurfaceCallout[] {
  if (callouts.length <= 1) return callouts
  const sorted = [...callouts].sort((a, b) => a.anchorY - b.anchorY)
  const gapFor = (c: SubsurfaceCallout) => {
    const wrapped = c.title.length > 22 ? 11 : 0
    return (c.detail ? 46 : 34) + wrapped
  }

  // Forward pass: push overlapping labels downward.
  for (let i = 0; i < sorted.length; i++) {
    const minY = i === 0 ? PLOT_TOP + 6 : sorted[i - 1].labelY + gapFor(sorted[i - 1])
    sorted[i].labelY = Math.max(sorted[i].anchorY, minY)
  }
  // Backward pass: keep the bottom-most callout inside the chart height.
  const lastIndex = sorted.length - 1
  const maxLastY = PLOT_BOTTOM - (sorted[lastIndex].detail ? 26 : 14)
  if (sorted[lastIndex].labelY > maxLastY) {
    sorted[lastIndex].labelY = maxLastY
    for (let i = lastIndex - 1; i >= 0; i--) {
      const maxY = sorted[i + 1].labelY - gapFor(sorted[i])
      if (sorted[i].labelY > maxY) sorted[i].labelY = maxY
    }
  }
  return sorted
}

export function buildSubsurfaceChartLayout(
  geology: GeologyData,
  showFullDepth = false,
): SubsurfaceChartLayout {
  const { profileMaxDepthM, displayMaxDepthM } = computeDisplayDepth(geology, showFullDepth)
  const canToggleFullDepth = displayMaxDepthM < profileMaxDepthM - 1

  const tickStep = tickStepForDepth(displayMaxDepthM)
  const ticks: SubsurfaceChartLayout['ticks'] = []
  for (let d = 0; d <= displayMaxDepthM + 1e-6; d += tickStep) {
    const depthM = Math.min(displayMaxDepthM, Math.round(d))
    ticks.push({ depthM, y: depthToY(depthM, displayMaxDepthM), label: formatMetres(depthM) })
  }
  if (ticks.length && ticks[ticks.length - 1].depthM < displayMaxDepthM) {
    ticks.push({
      depthM: displayMaxDepthM,
      y: PLOT_BOTTOM,
      label: formatMetres(displayMaxDepthM),
    })
  }

  // Build visible strata bands with a small minimum visual thickness for thin surface covers (e.g. 80 m regolith).
  const rawStrata = (geology.strata ?? [])
    .filter((s) => s.topDepthKm * 1000 < displayMaxDepthM)
    .sort((a, b) => a.topDepthKm - b.topDepthKm)

  const strataBands: SubsurfaceStratumBand[] = []
  let prevVisualBottom = PLOT_TOP
  for (let i = 0; i < rawStrata.length; i++) {
    const stratum = rawStrata[i]
    const topM = stratum.topDepthKm * 1000
    const bottomM = stratum.bottomDepthKm * 1000
    const vis = stratumVisual(stratum.materialId)
    const rawTopY = depthToY(topM, displayMaxDepthM)
    const rawBottomY = depthToY(Math.min(bottomM, displayMaxDepthM), displayMaxDepthM)
    const yTop = i === 0 ? rawTopY : Math.max(rawTopY, prevVisualBottom)
    const minBandHeight = i === 0 && rawStrata.length > 1 ? 8 : 4
    const yBottom = i === rawStrata.length - 1
      ? Math.max(yTop + 2, rawBottomY)
      : Math.min(PLOT_BOTTOM - 6, Math.max(yTop + minBandHeight, rawBottomY))
    prevVisualBottom = yBottom
    strataBands.push({
      id: `stratum-${i}-${stratum.materialId}`,
      materialId: stratum.materialId,
      label: vis.label,
      shortLabel: vis.shortLabel,
      topM,
      bottomM,
      continuesBelow: bottomM >= displayMaxDepthM - 1,
      densityKgM3: stratum.bulkDensityKgPerCubicMetre,
      pattern: vis.pattern,
      fillColor: vis.fillColor,
      swatchColor: vis.swatchColor,
      yTop,
      yBottom,
    })
  }

  const boundedOccurrences = (geology.occurrences ?? []).filter(
    (occ) => occ.topDepthKm != null && occ.bottomDepthKm != null && occ.bottomDepthKm > occ.topDepthKm,
  )
  const unresolvedOccurrences = (geology.occurrences ?? []).filter(
    (occ) => occ.topDepthKm == null || occ.bottomDepthKm == null || occ.bottomDepthKm <= occ.topDepthKm,
  )

  const laneCount = Math.max(1, boundedOccurrences.length)
  const enrichmentBands: SubsurfaceEnrichmentBand[] = boundedOccurrences
    .filter((occ) => occ.topDepthKm! * 1000 < displayMaxDepthM)
    .map((occ, index) => {
      const topM = occ.topDepthKm! * 1000
      const bottomM = occ.bottomDepthKm! * 1000
      const vis = enrichmentVisual(occ.materialId)
      const yTop = depthToY(topM, displayMaxDepthM)
      const yBottom = Math.max(yTop + 5, depthToY(Math.min(bottomM, displayMaxDepthM), displayMaxDepthM))
      return {
        id: `occ-${index}-${occ.materialId}`,
        name: occ.name,
        materialId: occ.materialId,
        topM,
        bottomM,
        terminatesInView: bottomM < displayMaxDepthM - 1,
        gradePercent: occ.gradeMassFraction != null ? occ.gradeMassFraction * 100 : null,
        inPlaceMassKg: occ.inPlaceMassKg ?? null,
        evidence: occ.evidence ?? null,
        baseColor: vis.baseColor,
        accentColor: vis.accentColor,
        lane: index,
        laneCount,
        yTop,
        yBottom,
      }
    })

  // Build Survey Interpretation callouts with exact depth anchors.
  const rawCallouts: SubsurfaceCallout[] = []
  const geologyRight = GEOLOGY_LEFT + GEOLOGY_WIDTH
  const enrichmentRight = ENRICHMENT_LEFT + ENRICHMENT_WIDTH

  for (const band of strataBands) {
    const anchorY = band.continuesBelow
      ? Math.min(band.yTop + 42, (band.yTop + band.yBottom) / 2)
      : (band.yTop + band.yBottom) / 2
    const subtitle = band.continuesBelow
      ? `${formatMetres(band.topM)} onward`
      : formatRangeMetres(band.topM, band.bottomM)
    rawCallouts.push({
      id: `callout-${band.id}`,
      title: band.label,
      subtitle,
      detail: null,
      accent: 'default',
      anchorX: geologyRight,
      anchorY,
      labelY: anchorY,
    })
  }

  for (const occ of enrichmentBands) {
    const midY = (occ.yTop + occ.yBottom) / 2
    const detailParts: string[] = []
    if (occ.gradePercent != null) detailParts.push(`Mean grade: ${occ.gradePercent.toFixed(1)}%`)
    if (occ.inPlaceMassKg != null) detailParts.push(formatMassCompact(occ.inPlaceMassKg))
    rawCallouts.push({
      id: `callout-${occ.id}`,
      title: occ.name,
      subtitle: formatRangeMetres(occ.topM, occ.bottomM),
      detail: detailParts.length ? detailParts.join(' · ') : null,
      accent: 'enrichment',
      anchorX: enrichmentRight,
      anchorY: midY,
      labelY: midY,
    })
    if (occ.terminatesInView) {
      rawCallouts.push({
        id: `callout-end-${occ.id}`,
        title: 'Enrichment terminates',
        subtitle: formatMetres(occ.bottomM),
        detail: null,
        accent: 'termination',
        anchorX: enrichmentRight,
        anchorY: occ.yBottom,
        labelY: occ.yBottom,
      })
    }
  }

  const callouts = resolveCalloutCollisions(rawCallouts)

  // Deduplicated legend matching materials present in this profile.
  const legend: SubsurfaceLegendItem[] = []
  const seenLegend = new Set<string>()
  for (const band of strataBands) {
    if (seenLegend.has(band.shortLabel)) continue
    seenLegend.add(band.shortLabel)
    legend.push({
      id: band.id,
      label: band.shortLabel,
      swatchColor: band.swatchColor,
      pattern: band.pattern,
    })
  }
  if (enrichmentBands.length > 0) {
    legend.push({
      id: 'legend-enrichment',
      label: 'Mineral enrichment',
      swatchColor: enrichmentBands[0].baseColor,
      pattern: 'enrichment',
    })
  }

  const rawEvidence = geology.surfaceUnit?.evidence ?? geology.occurrences?.[0]?.evidence ?? null
  const evidenceLabel = rawEvidence
    ? rawEvidence.toLowerCase() === 'synthetic'
      ? 'Simulated data'
      : humanizeId(rawEvidence)
    : null

  return {
    width: CHART_WIDTH,
    height: CHART_HEIGHT,
    plotTop: PLOT_TOP,
    plotBottom: PLOT_BOTTOM,
    plotHeight: PLOT_HEIGHT,
    geologyLeft: GEOLOGY_LEFT,
    geologyWidth: GEOLOGY_WIDTH,
    enrichmentLeft: ENRICHMENT_LEFT,
    enrichmentWidth: ENRICHMENT_WIDTH,
    calloutLeft: CALLOUT_LEFT,
    profileMaxDepthM,
    displayMaxDepthM,
    canToggleFullDepth,
    ticks,
    strataBands,
    enrichmentBands,
    unresolvedOccurrences,
    callouts,
    legend,
    evidenceLabel,
  }
}

export function inspectSubsurfaceAtDepth(
  layout: SubsurfaceChartLayout,
  depthM: number,
): DepthInspection {
  const clamped = Math.max(0, Math.min(layout.displayMaxDepthM, depthM))
  const stratum =
    layout.strataBands.find((band) => clamped >= band.topM && clamped <= band.bottomM) ??
    layout.strataBands[layout.strataBands.length - 1] ??
    null
  const enrichments = layout.enrichmentBands.filter(
    (band) => clamped >= band.topM && clamped <= band.bottomM,
  )
  return { depthM: clamped, stratum, enrichments }
}
