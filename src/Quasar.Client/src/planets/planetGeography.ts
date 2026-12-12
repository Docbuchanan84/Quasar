import { imageryTiles, visibleSurfaceImagery, type SurfaceImagery, type SurfaceImageryTile } from './surfaceImagery'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { planetPath, type Coordinate } from './planetary'
import {
  automaticContourStep, extractTerrainVectors, makeTerrainRasterCanvas, minimumContourStep, tileKey, visibleTerrainPlan,
  type TerrainImageryTheme, type TerrainPlan, type TerrainStyle, type TerrainTile, type TerrainView, type TerrainVisual, type TileAddress,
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
  status?: string | null
}

type Evidence = string
type SourceEvidence = { evidence?: Evidence | null; source?: string | null; qualification?: string | null }

export type GeographyPoint = Coordinate & SourceEvidence & {
  bodyId: string
  version: string
  instanceId: string
  bodySurveyLevel?: string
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
  biome?: (SourceEvidence & {
    biomeId: string
    name: string
    category: string
    localTemperatureK: number | null
    moistureIndex: number | null
  }) | null
}

export type InspectionLocation = Coordinate & { heightKm: number; depthKm?: number }

type ScopedResult<T> = { key: string; value: T | null; error: string | null }
type TileResult = { key: string; tiles: TerrainTile[]; error: string | null; autoInterval: number }

export type GeographyEndpoint = {
  baseUrl: string
  queryParams?: Record<string, string>
  headers?: Record<string, string>
  cacheScope?: string
}

export const geographyPath = (bodyId: string) => `${planetPath(bodyId)}/geography`

function buildGeographyUrl(endpoint: GeographyEndpoint, suffix: string, extra?: Record<string, string>) {
  const search = new URLSearchParams(endpoint.queryParams ?? {})
  if (extra) {
    for (const [k, v] of Object.entries(extra)) search.set(k, v)
  }
  const qs = search.toString()
  return qs ? `${endpoint.baseUrl}${suffix}?${qs}` : `${endpoint.baseUrl}${suffix}`
}

function defaultEndpoint(bodyId: string): GeographyEndpoint {
  return { baseUrl: geographyPath(bodyId), cacheScope: bodyId }
}

async function fetchJson<T>(url: string, signal: AbortSignal, headers?: Record<string, string>): Promise<T> {
  const response = await fetch(url, {
    signal,
    headers: { Accept: 'application/json', ...headers },
    cache: headers ? 'no-store' : 'default',
  })
  if (!response.ok) throw new Error(`Geography request returned HTTP ${response.status}.`)
  return response.json() as Promise<T>
}

export function useGeographyMetadata(bodyId: string, instanceId: string, online: boolean, endpoint?: GeographyEndpoint) {
  const [result, setResult] = useState<ScopedResult<GeographyMetadata>>()
  const target = endpoint ?? defaultEndpoint(bodyId)
  const scope = target.cacheScope ?? target.baseUrl
  const url = buildGeographyUrl(target, '')
  const headerKey = JSON.stringify(target.headers ?? {})
  const key = `${scope}:${instanceId}:${url}:${headerKey}`
  useEffect(() => {
    if (!instanceId || !online || !bodyId) return
    const controller = new AbortController()
    void fetchJson<GeographyMetadata>(url, controller.signal, target.headers).then((value) => {
      if (!controller.signal.aborted) setResult({ key, value, error: null })
    }, () => {
      if (!controller.signal.aborted) setResult({ key, value: null, error: 'Geography information is unavailable.' })
    })
    return () => controller.abort()
  }, [bodyId, instanceId, online, key, url, headerKey]) // eslint-disable-line react-hooks/exhaustive-deps
  return result?.key === key ? result : undefined
}

export function useGeographyPoint(bodyId: string, instanceId: string, version: string | undefined,
  location: InspectionLocation | null, online: boolean, endpoint?: GeographyEndpoint) {
  const [result, setResult] = useState<ScopedResult<GeographyPoint>>()
  const target = endpoint ?? defaultEndpoint(bodyId)
  const scope = target.cacheScope ?? target.baseUrl
  const latitude = location?.latitudeDegrees
  const longitude = location?.longitudeDegrees
  const height = location?.heightKm
  const depth = location?.depthKm ?? 5
  const headerKey = JSON.stringify(target.headers ?? {})
  const key = `${scope}:${instanceId}:${version}:${latitude}:${longitude}:${height}:${depth}:${headerKey}`
  useEffect(() => {
    if (!instanceId || !online || latitude == null || longitude == null || height == null || !version || !bodyId) return
    const controller = new AbortController()
    const url = buildGeographyUrl(target, '/point', {
      latitudeDegrees: String(latitude), longitudeDegrees: String(longitude), heightKm: String(height), depthKm: String(depth), version,
    })
    void fetchJson<GeographyPoint>(url, controller.signal, target.headers).then((value) => {
      if (controller.signal.aborted) return
      if (value.version === version && value.instanceId === instanceId) setResult({ key, value, error: null })
      else setResult({ key, value: null, error: 'The campaign changed. Inspect the location again.' })
    }, () => {
      if (!controller.signal.aborted) setResult({ key, value: null, error: 'The point could not be inspected.' })
    })
    return () => controller.abort()
  }, [bodyId, depth, instanceId, version, latitude, longitude, height, online, key, headerKey]) // eslint-disable-line react-hooks/exhaustive-deps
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
  imagery: SurfaceImageryTile[]
  reportView: (view: TerrainView) => void
}

export function useTerrainDisplay(bodyId: string, metadata: GeographyMetadata | null | undefined, online: boolean,
  equatorialRadiusKm: number, selection: Omit<TerrainStyle, 'intervalMetres'>, manualInterval: number | null,
  endpoint?: GeographyEndpoint, imageryTheme?: TerrainImageryTheme, surfaceImagery?: SurfaceImagery,
  projection: '2d' | '3d' = '2d') {
  const visible = useVisibleDocument()
  const [results, setResults] = useState<TileResult>()
  const [plan, setPlan] = useState(initialPlan)
  const [imagePlan, setImagePlan] = useState<{
    source: SurfaceImagery; projection: '2d' | '3d'; plan: TerrainPlan
  } | null>(null)
  const [viewPixels, setViewPixels] = useState(840)
  const [retry, setRetry] = useState(0)
  const cache = useRef(new Map<string, TerrainTile>())
  const latestPixels = useRef(840)
  const zoomTimer = useRef<number | null>(null)
  const target = endpoint ?? defaultEndpoint(bodyId)
  const scope = target.cacheScope ?? target.baseUrl
  const version = metadata?.version
  const sourceFloor = metadata?.verticalUncertaintyMetres ?? null
  const maximumLevel = metadata?.maxTileLevel ?? 0
  const wantsProceduralImagery = selection.layer === 'imagery' && !imageryTheme?.hasStaticPhoto
  const enabled = (selection.layer !== 'imagery' || selection.contours || wantsProceduralImagery) && !!metadata?.hasTerrain
  const requested = `${scope}:${version}:${plan.key}`
  const reportView = useCallback((view: TerrainView) => {
    if (surfaceImagery) {
      const next = visibleSurfaceImagery(view)
      setImagePlan((previous) => {
        if (!next) return null
        return previous?.source === surfaceImagery && previous.projection === projection && previous.plan.key === next.key
          ? previous : { source: surfaceImagery, projection, plan: next }
      })
    }
    if (!enabled) return
    const next = visibleTerrainPlan(view, maximumLevel)
    setPlan((previous) => previous.key === next.key ? previous : next)
    if (Number.isFinite(view.fullMapPixels) && view.fullMapPixels > 0) {
      latestPixels.current = view.fullMapPixels
      if (zoomTimer.current !== null) window.clearTimeout(zoomTimer.current)
      zoomTimer.current = window.setTimeout(() => {
        zoomTimer.current = null
        const cur = latestPixels.current
        setViewPixels((prev) => (prev > 0 && Math.abs(cur - prev) / prev < 0.08 ? prev : cur))
        setResults((prior) => {
          if (!prior || !prior.tiles.length) return prior
          const nextInterval = automaticContourStep(prior.tiles, sourceFloor, prior.autoInterval, selection.bathymetry, cur)
          return nextInterval === prior.autoInterval ? prior : { ...prior, autoInterval: nextInterval }
        })
      }, 110)
    }
  }, [enabled, maximumLevel, projection, selection.bathymetry, sourceFloor, surfaceImagery])

  useEffect(() => () => {
    if (zoomTimer.current !== null) window.clearTimeout(zoomTimer.current)
  }, [])

  useEffect(() => {
    if (!online || !visible || !enabled || !version) return
    const controller = new AbortController()
    // Wait for a gesture to settle and keep the previous cohort visible while loading the next.
    const timer = window.setTimeout(() => {
      const queue = [...plan.tiles]
      const loaded = new Map<string, TerrainTile>()
      async function readTiles() {
        for (let address = queue.shift(); address && !controller.signal.aborted; address = queue.shift()) {
          const key = `${scope}:${version}:${tileKey(address)}`
          let tile = cache.current.get(key)
          if (!tile) {
            try {
              const tileUrl = buildGeographyUrl(target, `/tiles/${tileKey(address)}`, { version: version! })
              const data = await fetchJson<TerrainTile>(tileUrl, controller.signal, target.headers)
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
          autoInterval: automaticContourStep(tiles, sourceFloor, prior?.autoInterval ?? 0, selection.bathymetry, latestPixels.current),
        }))
      })
    }, 90)
    return () => { controller.abort(); window.clearTimeout(timer) }
  }, [bodyId, enabled, online, plan, requested, retry, scope, selection.bathymetry, sourceFloor, version, visible]) // eslint-disable-line react-hooks/exhaustive-deps

  const minContour = useMemo(
    () => minimumContourStep(results?.tiles ?? [], sourceFloor, selection.bathymetry, viewPixels),
    [results, selection.bathymetry, sourceFloor, viewPixels],
  )
  const intervalMetres = Math.max(minContour, manualInterval ?? results?.autoInterval ?? 100)
  const { layer, contours, bathymetry } = selection
  const sameVersion = results?.key.startsWith(`${scope}:${version}:`)
  const envClass = imageryTheme?.environmentClass
  const surfTemp = imageryTheme?.surfaceTemperatureK
  const hasPhoto = imageryTheme?.hasStaticPhoto
  // Decoupled raster underlay memoization: toggling contours or stepping contour intervals
  // reuses existing raster canvases and GPU textures with zero pixel regeneration.
  const rasters = useMemo(() => enabled && sameVersion && results?.tiles
    ? results.tiles.map((tile) => ({
        tile,
        canvas: makeTerrainRasterCanvas(
          tile,
          layer,
          equatorialRadiusKm,
          { environmentClass: envClass, surfaceTemperatureK: surfTemp, hasStaticPhoto: hasPhoto },
        ),
      }))
    : [], [enabled, envClass, equatorialRadiusKm, hasPhoto, layer, results, sameVersion, surfTemp])

  const visuals = useMemo(() => rasters.map(({ tile, canvas }) => ({
    tile,
    canvas,
    vectors: extractTerrainVectors(
      tile,
      { layer, contours, bathymetry, intervalMetres },
      { environmentClass: envClass, surfaceTemperatureK: surfTemp, hasStaticPhoto: hasPhoto },
    ),
  })), [bathymetry, contours, envClass, hasPhoto, intervalMetres, layer, rasters, surfTemp])
  const imagery = useMemo(() => layer === 'imagery' && visible && online
    && imagePlan?.source === surfaceImagery && imagePlan?.projection === projection
    ? imageryTiles(imagePlan.source, imagePlan.plan) : [], [imagePlan, layer, online, projection, surfaceImagery, visible])
  return {
    display: { enabled: enabled || Boolean(surfaceImagery), visuals, imagery, reportView } satisfies TerrainDisplay,
    intervalMetres, minContour,
    loading: enabled && results?.key !== requested,
    error: results?.key === requested ? results.error : null,
    retry: () => setRetry((previous) => previous + 1),
  }
}
