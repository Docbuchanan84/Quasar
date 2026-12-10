import { useMemo, useState } from 'react'
import { formatCoordinate, formatNumber, type Coordinate } from './planetary'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import {
  shellApi,
  type BodyResourcesView,
  type EconomyCommodityView,
  type ScopedPlanetaryEntityView,
} from '../shell/shellApi'

function formatMass(kg: number | null): string {
  if (kg == null || !Number.isFinite(kg)) return 'Prospect to measure'
  if (kg >= 1e9) return `${formatNumber(kg / 1e9, 2)} Mt`
  if (kg >= 1e6) return `${formatNumber(kg / 1e6, 2)} kt`
  if (kg >= 1e3) return `${formatNumber(kg / 1e3, 1)} t`
  return `${formatNumber(kg, 0)} kg`
}

function surveyBadgeLabel(level: BodyResourcesView['bodySurveyLevel']): string {
  switch (level) {
    case 'OrbitalDetailed':
      return 'Detailed orbital survey'
    case 'OrbitalCoarse':
      return 'Coarse orbital survey'
    default:
      return 'Unsurveyed'
  }
}

export default function ResourceEconomyPanel({
  systemId,
  sectorHint,
  bodyId,
  bodyName,
  instanceId,
  revision,
  running,
  mode,
  observerId,
  resources,
  materials,
  entities,
  selectedEntityId,
  inspectLocation,
  onSelectLocation,
  onResourcesUpdated,
}: {
  readonly systemId: string
  readonly sectorHint: { readonly x: number; readonly y: number; readonly z: number }
  readonly bodyId: string
  readonly bodyName: string
  readonly instanceId: string
  readonly revision: number
  readonly running: boolean
  readonly mode: UniverseMode
  readonly observerId: string
  readonly resources: BodyResourcesView | null
  readonly materials: readonly EconomyCommodityView[]
  readonly entities: readonly ScopedPlanetaryEntityView[]
  readonly selectedEntityId: string
  readonly inspectLocation: Coordinate | null
  readonly onSelectLocation: (coord: Coordinate) => void
  readonly onResourcesUpdated: (next: BodyResourcesView, nextRevision: number) => void
}) {
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  const facilities = useMemo(
    () => entities.filter((e) => e.kind === 'surfaceFacility' || e.kind === 'subterraneanFacility'),
    [entities],
  )
  const [chosenFacilityId, setChosenFacilityId] = useState('')
  const effectiveFacilityId = facilities.some((f) => f.id === selectedEntityId)
    ? selectedEntityId
    : facilities.some((f) => f.id === chosenFacilityId)
      ? chosenFacilityId
      : (facilities[0]?.id ?? '')

  const [extractMode, setExtractMode] = useState<'SolidExcavation' | 'LiquidPumping' | 'GasCollection'>('SolidExcavation')
  const [commodityId, setCommodityId] = useState('titanium-ilmenite')
  const [targetDepositId, setTargetDepositId] = useState('')
  const [nominalRate, setNominalRate] = useState('1200')
  const [storageCapacity, setStorageCapacity] = useState('25000')
  const [enabled, setEnabled] = useState(true)

  const phaseForMode = extractMode === 'SolidExcavation' ? 'solid' : extractMode === 'LiquidPumping' ? 'liquid' : 'gas'
  const rawCommodities = useMemo(
    () => materials.filter((m) => m.phase.toLowerCase() === phaseForMode && m.tier.toLowerCase().startsWith('raw')),
    [materials, phaseForMode],
  )
  const activeCommodityId = rawCommodities.some((c) => c.id === commodityId)
    ? commodityId
    : (rawCommodities[0]?.id ?? commodityId)

  async function runSurvey(
    kind: 'OrbitalCoarseScan' | 'OrbitalDetailedScan' | 'SurfaceProspect',
    targetDepId?: string,
  ) {
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.startResourceSurvey(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        kind,
        latitudeDegrees: inspectLocation?.latitudeDegrees,
        longitudeDegrees: inspectLocation?.longitudeDegrees,
        targetDepositId: targetDepId,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onResourcesUpdated(res.resources, res.revision)
      setMessage(
        kind === 'SurfaceProspect'
          ? 'Surface prospecting order scheduled (4 h simulated time). Advance the clock to complete.'
          : `${kind === 'OrbitalCoarseScan' ? 'Coarse' : 'Detailed'} orbital scan scheduled. Advance the clock to complete.`,
      )
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to start survey order.')
    } finally {
      setBusy(false)
    }
  }

  async function submitExtractor() {
    if (!effectiveFacilityId) return
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await shellApi.configureExtractor(mode, observerId, {
        instanceId,
        revision,
        systemId,
        bodyId,
        entityId: effectiveFacilityId,
        modeKind: extractMode,
        commodityId: activeCommodityId,
        targetDepositId: targetDepositId || null,
        nominalRateKgPerHour: Number(nominalRate) || 500,
        storageCapacityKg: Number(storageCapacity) || 10000,
        enabled,
        sectorX: sectorHint.x,
        sectorY: sectorHint.y,
        sectorZ: sectorHint.z,
      })
      onResourcesUpdated(res.resources, res.revision)
      setMessage(res.configuredSite?.statusMessage ?? 'Extractor configuration saved.')
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to configure extractor.')
    } finally {
      setBusy(false)
    }
  }

  const selectedFacilitySite = useMemo(
    () => (resources?.extractionSites ?? []).find((s) => s.entityId === effectiveFacilityId) ?? null,
    [resources?.extractionSites, effectiveFacilityId],
  )

  if (!resources) return null

  return (
    <details className="shell-card" open data-testid="resource-economy-panel" style={{ marginTop: '0.65rem' }}>
      <summary style={{ cursor: 'pointer', fontWeight: 600 }}>
        Resources, Survey &amp; Extraction · {bodyName} ({mode === 'omniscient' ? 'Omniscient' : surveyBadgeLabel(resources.bodySurveyLevel)})
      </summary>

      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.65rem', marginTop: '0.5rem' }}>
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.4rem', alignItems: 'center' }}>
          {resources.bodySurveyLevel === 'None' && (
            <button
              type="button"
              className="shell-btn"
              disabled={busy || running}
              onClick={() => void runSurvey('OrbitalCoarseScan')}
            >
              Orbital Coarse Scan (6h)
            </button>
          )}
          {resources.bodySurveyLevel !== 'OrbitalDetailed' && (
            <button
              type="button"
              className="shell-btn"
              disabled={busy || running}
              onClick={() => void runSurvey('OrbitalDetailedScan')}
            >
              Orbital Detailed Scan (24h)
            </button>
          )}
          {inspectLocation && (
            <button
              type="button"
              className="shell-btn"
              disabled={busy || running}
              onClick={() => void runSurvey('SurfaceProspect')}
            >
              Prospect Point ({formatCoordinate(inspectLocation)}, 4h)
            </button>
          )}
        </div>

        {running && (
          <p className="muted" style={{ margin: 0, fontSize: '0.78rem' }}>
            Pause Continuous time processing to issue new survey or extractor orders.
          </p>
        )}
        {message && <p style={{ margin: 0, fontSize: '0.82rem', color: '#7ee0b8' }}>{message}</p>}
        {error && (
          <div className="shell-error" role="alert">
            {error}
          </div>
        )}

        {resources.activeSurveyOrders.length > 0 && (
          <div>
            <strong style={{ fontSize: '0.82rem' }}>Active Survey Orders ({resources.activeSurveyOrders.length})</strong>
            <ul style={{ margin: '0.25rem 0 0', paddingLeft: '1.1rem', fontSize: '0.8rem' }}>
              {resources.activeSurveyOrders.map((order) => (
                <li key={order.orderId}>
                  {order.kind}
                  {order.latitudeDegrees != null && order.longitudeDegrees != null
                    ? ` @ ${formatCoordinate({ latitudeDegrees: order.latitudeDegrees, longitudeDegrees: order.longitudeDegrees })}`
                    : ''}
                  {' · '}in progress
                </li>
              ))}
            </ul>
          </div>
        )}

        <div>
          <strong style={{ fontSize: '0.82rem' }}>
            Surveyed Deposits ({resources.deposits.length})
          </strong>
          {resources.deposits.length === 0 ? (
            <p className="muted" style={{ margin: '0.2rem 0 0', fontSize: '0.8rem' }}>
              {resources.bodySurveyLevel === 'None'
                ? 'No surveyed deposits yet. Run an orbital scan or prospect a point to discover resources.'
                : 'No finite deposits detected at the current survey tier.'}
            </p>
          ) : (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem', marginTop: '0.3rem', maxHeight: 200, overflowY: 'auto' }}>
              {resources.deposits.map((dep) => (
                <div
                  key={dep.depositId}
                  style={{
                    display: 'flex',
                    justifyContent: 'space-between',
                    gap: '0.5rem',
                    alignItems: 'center',
                    padding: '0.35rem 0.5rem',
                    borderRadius: 4,
                    background: 'rgba(19, 34, 48, 0.72)',
                    border: '1px solid #21384d',
                    fontSize: '0.78rem',
                  }}
                >
                  <div>
                    <div style={{ fontWeight: 600 }}>
                      {dep.name} <span className="muted">({dep.commodityId})</span>
                    </div>
                    <div className="muted">
                      {dep.surveyTier} ({Math.round(dep.confidence * 100)}%)
                      {dep.gradeMassFraction != null ? ` · Grade ${(dep.gradeMassFraction * 100).toFixed(1)}%` : ''}
                      {dep.topDepthKm != null ? ` · Depth ${Math.round(dep.topDepthKm * 1000)} m` : ' · Depth unsurveyed'}
                      {' · '}Reserve: {formatMass(dep.remainingReserveKg)}
                    </div>
                  </div>
                  <div style={{ display: 'flex', gap: '0.3rem', flexShrink: 0 }}>
                    <button
                      type="button"
                      className="shell-btn"
                      onClick={() => {
                        onSelectLocation({
                          latitudeDegrees: dep.centreLatitudeDegrees,
                          longitudeDegrees: dep.centreLongitudeDegrees,
                        })
                        setTargetDepositId(dep.depositId)
                        setCommodityId(dep.commodityId)
                        setExtractMode(dep.phase === 'Liquid' ? 'LiquidPumping' : 'SolidExcavation')
                      }}
                    >
                      Focus
                    </button>
                    {dep.surveyTier !== 'Prospected' && (
                      <button
                        type="button"
                        className="shell-btn"
                        disabled={busy || running}
                        onClick={() => void runSurvey('SurfaceProspect', dep.depositId)}
                      >
                        Prospect
                      </button>
                    )}
                  </div>
                </div>
              ))}
            </div>
          )}
        </div>

        {resources.bodySurveyLevel !== 'OrbitalDetailed' ? (
          <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
            Detailed orbital survey required for local atmospheric and liquid reservoir estimates.
          </p>
        ) : resources.environmentalReservoirs.length > 0 ? (
          <div>
            <strong style={{ fontSize: '0.82rem' }}>
              Local Atmospheric &amp; Liquid Reservoirs ({resources.environmentalReservoirs.length})
            </strong>
            <ul style={{ margin: '0.25rem 0 0', paddingLeft: '1.1rem', fontSize: '0.78rem' }}>
              {resources.environmentalReservoirs.map((res) => (
                <li key={res.reservoirId}>
                  {res.name} ({res.phase}) · cap {formatNumber(res.maxRateKgPerHourPerUnit, 1)} kg/hr
                </li>
              ))}
            </ul>
          </div>
        ) : (
          <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
            No atmospheric or liquid reservoirs detected at this location.
          </p>
        )}

        <div style={{ borderTop: '1px solid #1e3548', paddingTop: '0.55rem' }}>
          <strong style={{ fontSize: '0.82rem' }}>Facility Extractor Configuration</strong>
          {facilities.length === 0 ? (
            <p className="muted" style={{ margin: '0.25rem 0 0', fontSize: '0.8rem' }}>
              Place a Surface Facility or Subterranean Facility in Terrestrial Operations above to install an extractor.
            </p>
          ) : (
            <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: '0.45rem', marginTop: '0.35rem', fontSize: '0.8rem' }}>
              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Facility
                <select value={effectiveFacilityId} onChange={(e) => setChosenFacilityId(e.target.value)}>
                  {facilities.map((f) => (
                    <option key={f.id} value={f.id}>
                      {f.label || f.id} ({f.kind === 'subterraneanFacility' ? `${Math.round(f.depthMetres)}m` : 'Surface'})
                    </option>
                  ))}
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Extraction mode
                <select
                  value={extractMode}
                  onChange={(e) => setExtractMode(e.target.value as 'SolidExcavation' | 'LiquidPumping' | 'GasCollection')}
                >
                  <option value="SolidExcavation">Solid excavation</option>
                  <option value="LiquidPumping">Liquid pumping</option>
                  <option value="GasCollection">Gas collection</option>
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Commodity
                <select value={activeCommodityId} onChange={(e) => setCommodityId(e.target.value)}>
                  {rawCommodities.map((c) => (
                    <option key={c.id} value={c.id}>{c.name}</option>
                  ))}
                </select>
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Target deposit (optional)
                <input
                  type="text"
                  value={targetDepositId}
                  placeholder="Auto-match at site"
                  onChange={(e) => setTargetDepositId(e.target.value)}
                />
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Nominal rate (kg/hr)
                <input type="number" min={1} max={100000} value={nominalRate} onChange={(e) => setNominalRate(e.target.value)} />
              </label>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.2rem' }}>
                Output buffer (kg)
                <input type="number" min={10} max={50000000} value={storageCapacity} onChange={(e) => setStorageCapacity(e.target.value)} />
              </label>

              <label style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', paddingTop: '1rem' }}>
                <input type="checkbox" checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
                Enabled
              </label>

              <div style={{ display: 'flex', alignItems: 'flex-end' }}>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || running || !effectiveFacilityId}
                  onClick={() => void submitExtractor()}
                >
                  Apply Extractor
                </button>
              </div>
            </div>
          )}

          {resources.extractionSites.length > 0 && (
            <div style={{ marginTop: '0.5rem', display: 'flex', flexDirection: 'column', gap: '0.3rem' }}>
              <strong style={{ fontSize: '0.8rem' }}>Active Extractors ({resources.extractionSites.length})</strong>
              {resources.extractionSites.map((site) => {
                const fac = facilities.find((f) => f.id === site.entityId)
                const pct = site.storageCapacityKg > 0 ? Math.min(100, (site.storedOutputKg / site.storageCapacityKg) * 100) : 0
                return (
                  <div
                    key={site.entityId}
                    style={{
                      padding: '0.35rem 0.5rem',
                      borderRadius: 4,
                      background: 'rgba(15, 29, 41, 0.78)',
                      border: '1px solid #21384d',
                      fontSize: '0.78rem',
                    }}
                  >
                    <div>
                      <strong>{fac?.label || site.entityId}</strong> · {site.mode} ({site.commodityId}) ·{' '}
                      {formatNumber(site.effectiveRateKgPerHour, 1)} kg/hr
                    </div>
                    <div className="muted">
                      Buffer: {formatNumber(site.storedOutputKg, 1)} / {formatNumber(site.storageCapacityKg, 0)} kg ({pct.toFixed(0)}%)
                      {' · '}Status: <strong>{site.bottleneck === 'None' ? 'Extracting' : site.bottleneck}</strong>
                      {site.statusMessage ? ` — ${site.statusMessage}` : ''}
                    </div>
                  </div>
                )
              })}
            </div>
          )}
          {selectedFacilitySite && (
            <p className="muted" style={{ margin: '0.35rem 0 0', fontSize: '0.76rem' }}>
              Selected facility currently configured for {selectedFacilitySite.mode} ({selectedFacilitySite.commodityId}).
            </p>
          )}
        </div>
      </div>
    </details>
  )
}
