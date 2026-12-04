import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { planetPath, type Coordinate } from './planetary'
import {
  automaticContourStep, contourStepAtLeast, contourValues, makeTerrainVisual, tileKey, visibleTerrainPlan,
  type TerrainPlan, type TerrainStyle, type TerrainTile, type TerrainView, type TerrainVisual, type TileAddress,
} from './terrainTiles'

export type GeographyMetadata = {
  worldId: string
  version: string
  hasTerrain: boolean
  source: string | null
  verticalDatum: string | null
  effectiveResolutionKm: number | null
  verticalUncertaintyMetres: number | null
  maxTileLevel: number
}

type Evidence = string
type SourceEvidence = { evidence?: Evidence | null; source?: string | null; qualification?: string | null }

export type GeographyPoint = Coordinate & SourceEvidence & {
  bodyId: string
  version: string
  instanceId: string
  heightKm: number
  namedElevationKm: number | null
  ellipsoidHeightKm: number | null
  clearanceKm: number | null
  clearanceAboveBedKm: number | null
  clearanceAboveLiquidKm: number | null
  slopeDegrees: number | null
  slopeSpacingKm: number | null
  depthBelowGroundKm: number | null
  nearbyRiverName: string | null
  verticalDatum: string | null
  effectiveResolutionKm: number | null
  verticalUncertaintyMetres: number | null
  water?: (SourceEvidence & {
    coverage: string
    liquid: string | null
    liquidSurfaceHeightKm: number | null
    bedHeightKm: number | null
    liquidDepthKm: number | null
    iceThicknessKm: number | null
  }) | null
  geology?: {
    surfaceUnit: (SourceEvidence & { name: string; materialId: string }) | null
    strata: (SourceEvidence & {
      materialId: string; topDepthKm: number; bottomDepthKm: number; bulkDensityKgPerCubicMetre: number
    })[]
    occurrences: (SourceEvidence & {
      name: string; materialId: string; topDepthKm: number | null; bottomDepthKm: number | null
      gradeMassFraction: number | null; inPlaceMassKg: number | null
    })[]
    maximumDepthKm: number | null
    depthReference: string | null
  } | null
  atmosphere?: (SourceEvidence & {
    reference: string
    heightFromReferenceKm: number
    minimumHeightKm: number
    maximumHeightKm: number
    pressurePa: number | null
    temperatureK: number | null
    densityKgPerCubicMetre: number | null
    constituents?: { species: string; fraction: number; basis: string; partialPressurePa: number | null;
      densityKgPerCubicMetre: number | null }[]
  }) | null
}

export type InspectionLocation = Coordinate & { heightKm: number; depthKm?: number }

type ScopedResult<T> = { key: string; value: T | null; error: string | null }
type TileResult = { key: string; tiles: TerrainTile[]; error: string | null; autoInterval: number }

export const geographyPath = (bodyId: string) => `${planetPath(bodyId)}/geography`

async function fetchJson<T>(url: string, signal: AbortSignal): Promise<T> {
  const response = await fetch(url, { signal, headers: { Accept: 'application/json' } })
  if (!response.ok) throw new Error(`Geography request returned HTTP ${response.status}.`)
  return response.json() as Promise<T>
}

export function useGeographyMetadata(bodyId: string, instanceId: string, online: boolean) {
  const [result, setResult] = useState<ScopedResult<GeographyMetadata>>()
  const key = `${bodyId}:${instanceId}`
  useEffect(() => {
    if (!instanceId || !online) return
    const controller = new AbortController()
    void fetchJson<GeographyMetadata>(geographyPath(bodyId), controller.signal).then((value) => {
      if (!controller.signal.aborted) setResult({ key, value, error: null })
    }, () => {
      if (!controller.signal.aborted) setResult({ key, value: null, error: 'Geography information is unavailable.' })
    })
    return () => controller.abort()
  }, [bodyId, instanceId, online, key])
  return result?.key === key ? result : undefined
}

export function useGeographyPoint(bodyId: string, instanceId: string, version: string | undefined,
  location: InspectionLocation | null, online: boolean) {
  const [result, setResult] = useState<ScopedResult<GeographyPoint>>()
  const latitude = location?.latitudeDegrees
  const longitude = location?.longitudeDegrees
  const height = location?.heightKm
  const depth = location?.depthKm ?? 5
  const key = `${bodyId}:${instanceId}:${version}:${latitude}:${longitude}:${height}:${depth}`
  useEffect(() => {
    if (!instanceId || !online || latitude == null || longitude == null || height == null || !version) return
    const controller = new AbortController()
    const search = new URLSearchParams({
      latitudeDegrees: String(latitude), longitudeDegrees: String(longitude), heightKm: String(height), depthKm: String(depth), version,
    })
    void fetchJson<GeographyPoint>(`${geographyPath(bodyId)}/point?${search}`, controller.signal).then((value) => {
      if (controller.signal.aborted) return
      if (value.version === version && value.instanceId === instanceId) setResult({ key, value, error: null })
      else setResult({ key, value: null, error: 'The campaign changed. Inspect the location again.' })
    }, () => {
      if (!controller.signal.aborted) setResult({ key, value: null, error: 'The point could not be inspected.' })
    })
    return () => controller.abort()
  }, [bodyId, depth, instanceId, version, latitude, longitude, height, online, key])
  return result?.key === key ? result : undefined
}

function useVisibleDocument() {
  const [visible, setVisible] = useState(!document.hidden)
  useEffect(() => {
    const update = () => setVisible(!document.hidden)
    document.addEventListener('visibilitychange', update)
    return () => document.removeEventListener('visibilitychange', update)
  }, [])
  return visible
}

const maxCachedTiles = 64
const concurrentRequests = 4
const initialPlan: TerrainPlan = { level: 0, tiles: [{ level: 0, x: 0, y: 0 }, { level: 0, x: 1, y: 0 }], key: '0/0/0,0/1/0' }

function validateTile(tile: TerrainTile, address: TileAddress): TerrainTile {
  if (tileKey(tile) !== tileKey(address) || !Number.isInteger(tile.side) || tile.side < 2 || tile.side > 65
    || !Array.isArray(tile.heightsMetres) || tile.heightsMetres.length !== tile.side * tile.side)
    throw new Error('The server returned an invalid geography tile.')
  return tile
}

export type TerrainDisplay = {
  enabled: boolean
  visuals: TerrainVisual[]
  reportView: (view: TerrainView) => void
}

export function useTerrainDisplay(bodyId: string, metadata: GeographyMetadata | null | undefined, online: boolean,
  equatorialRadiusKm: number, selection: Omit<TerrainStyle, 'intervalMetres'>, manualInterval: number | null) {
  const visible = useVisibleDocument()
  const [results, setResults] = useState<TileResult>()
  const [plan, setPlan] = useState(initialPlan)
  const [retry, setRetry] = useState(0)
  const cache = useRef(new Map<string, TerrainTile>())
  const version = metadata?.version
  const sourceFloor = metadata?.verticalUncertaintyMetres ?? null
  const maximumLevel = metadata?.maxTileLevel ?? 0
  const enabled = (selection.layer !== 'imagery' || selection.contours) && !!metadata?.hasTerrain
  const requested = `${bodyId}:${version}:${plan.key}`
  const reportView = useCallback((view: TerrainView) => {
    if (!enabled) return
    const next = visibleTerrainPlan(view, maximumLevel)
    setPlan((previous) => previous.key === next.key ? previous : next)
  }, [enabled, maximumLevel])

  useEffect(() => {
    if (!online || !visible || !enabled || !version) return
    const controller = new AbortController()
    // Wait for a gesture to settle and keep the previous cohort visible while loading the next.
    const timer = window.setTimeout(() => {
      const queue = [...plan.tiles]
      const loaded = new Map<string, TerrainTile>()
      async function readTiles() {
        for (let address = queue.shift(); address && !controller.signal.aborted; address = queue.shift()) {
          const key = `${bodyId}:${version}:${tileKey(address)}`
          let tile = cache.current.get(key)
          if (!tile) {
            try {
              const data = await fetchJson<TerrainTile>(`${geographyPath(bodyId)}/tiles/${tileKey(address)}?version=${encodeURIComponent(version!)}`, controller.signal)
              tile = validateTile(data, address)
            } catch {
              continue
            }
          }
          if (controller.signal.aborted) break
          cache.current.delete(key)
          cache.current.set(key, tile)
          while (cache.current.size > maxCachedTiles) {
            const oldest = cache.current.keys().next().value
            if (oldest !== undefined) cache.current.delete(oldest)
          }
          loaded.set(tileKey(address), tile)
        }
      }
      void Promise.all(Array.from({ length: Math.min(concurrentRequests, queue.length) }, readTiles)).then(() => {
        if (controller.signal.aborted) return
        const tiles = plan.tiles.map((address) => loaded.get(tileKey(address))).filter((tile) => tile !== undefined)
        setResults((prior) => ({
          key: requested,
          tiles,
          error: tiles.length < plan.tiles.length ? 'Some map tiles are unavailable.' : null,
          autoInterval: automaticContourStep(tiles, sourceFloor, prior?.autoInterval ?? 0, selection.bathymetry),
        }))
      })
    }, 90)
    return () => { controller.abort(); window.clearTimeout(timer) }
  }, [bodyId, enabled, online, plan, requested, retry, selection.bathymetry, sourceFloor, version, visible])

  const sourceMinimum = contourStepAtLeast(sourceFloor ?? 1)
  const minContour = useMemo(() => {
    let minimum = Infinity
    let maximum = -Infinity
    for (const tile of results?.tiles ?? []) {
      for (const number of contourValues(tile, selection.bathymetry)) {
        if (number == null) continue
        minimum = Math.min(minimum, number)
        maximum = Math.max(maximum, number)
      }
    }
    // Apply one lower bound to the entire cohort so simplification cannot sever a shared contour.
    return contourStepAtLeast(Math.max(sourceMinimum, (maximum - minimum) / 200))
  }, [results, selection.bathymetry, sourceMinimum])
  const intervalMetres = Math.max(minContour, manualInterval ?? results?.autoInterval ?? 100)
  const { layer, contours, bathymetry } = selection
  const sameVersion = results?.key.startsWith(`${bodyId}:${version}:`)
  const visuals = useMemo(() => enabled && sameVersion && results?.tiles
    ? results.tiles.map((tile) => makeTerrainVisual(tile, { layer, contours, bathymetry, intervalMetres }, equatorialRadiusKm))
    : [], [bathymetry, contours, enabled, equatorialRadiusKm, intervalMetres, layer, results, sameVersion])
  return {
    display: { enabled, visuals, reportView } satisfies TerrainDisplay, intervalMetres, minContour,
    loading: enabled && results?.key !== requested,
    error: results?.key === requested ? results.error : null,
    retry: () => setRetry((previous) => previous + 1),
  }
}
