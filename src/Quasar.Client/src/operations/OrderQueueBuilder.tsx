import { useEffect, useMemo, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import {
  operationsApi,
  type AssetOrderQueue,
  type ConditionalRuleMetric,
  type ContextualOrderAction,
  type CourseRoutePreference,
  type EntityCapabilityProfile,
  type OperationsAssetOption,
  type OperationsCatalogSnapshot,
  type OrderStepActionKind,
} from './operationsApi.ts'

type EntityCategory = 'ship' | 'vehicle' | 'facility'

type DraftStep = {
  readonly action: OrderStepActionKind
  readonly label: string
  readonly bodyId: string
  readonly originFacilityId: string
  readonly destinationFacilityId: string
  readonly commodityId: string
  readonly quantityKg: number
  readonly waitDurationSeconds: number
  readonly recipeId: string
  readonly techId: string
  readonly arrivalKind: string
  readonly routePreference: CourseRoutePreference
  readonly targetLatitudeDegrees: string
  readonly targetLongitudeDegrees: string
}

export type OrderQueueBuilderProps = {
  readonly mode: UniverseMode
  readonly observerId: string
  readonly instanceId: string
  readonly revision: number
  readonly catalog: OperationsCatalogSnapshot
  readonly queues: readonly AssetOrderQueue[]
  readonly selectedQueueId: string | null
  readonly defaultSystemId: string
  readonly defaultBodyId: string | null
  readonly defaultAssetId: string | null
  readonly busy: boolean
  readonly onSelectQueue: (queueId: string) => void
  readonly onMutate: (promise: Promise<{ readonly message?: string | null }>) => Promise<void>
}

function classifyAsset(asset: OperationsAssetOption): EntityCategory {
  const k = asset.kind.toLowerCase()
  if (k.includes('spacecraft') || k.includes('ship')) return 'ship'
  if (k.includes('facility') || k.includes('station') || k.includes('dock')) return 'facility'
  return 'vehicle'
}

function formatBodyLabel(catalog: OperationsCatalogSnapshot, bodyId?: string | null): string {
  if (!bodyId) return 'Deep Space'
  const found = catalog.bodies?.find((b) => b.bodyId === bodyId)
  if (found) return found.name
  return bodyId
    .replace(/^(planet|moon|station|dwarf|asteroid)-/, '')
    .split('-')
    .map((p) => (p ? p[0].toUpperCase() + p.slice(1) : p))
    .join(' ')
}

export default function OrderQueueBuilder({
  mode,
  observerId,
  instanceId,
  revision,
  catalog,
  queues,
  selectedQueueId,
  defaultSystemId,
  defaultBodyId,
  defaultAssetId,
  busy,
  onSelectQueue,
  onMutate,
}: OrderQueueBuilderProps) {
  const initialAsset =
    catalog.assets.find((a) => a.assetId === defaultAssetId) ??
    catalog.assets.find((a) => classifyAsset(a) === 'ship') ??
    catalog.assets[0] ??
    null

  const [category, setCategory] = useState<EntityCategory>(() =>
    initialAsset ? classifyAsset(initialAsset) : 'ship',
  )
  const [assetId, setAssetId] = useState(initialAsset?.assetId ?? '')
  const [repeatQueue, setRepeatQueue] = useState(false)
  const [draftSteps, setDraftSteps] = useState<readonly DraftStep[]>([])
  const [showLockedActions, setShowLockedActions] = useState(false)
  const [capabilityProfile, setCapabilityProfile] = useState<EntityCapabilityProfile | null>(null)
  const [capError, setCapError] = useState<string | null>(null)

  const [divertReason, setDivertReason] = useState('Maintenance / Refuel diversion')
  const [ruleName, setRuleName] = useState('Auto-Divert on Low Propellant (<25%)')
  const [ruleMetric, setRuleMetric] = useState<ConditionalRuleMetric>('PropellantLowPercent')
  const [ruleEnter, setRuleEnter] = useState(25)
  const [ruleExit, setRuleExit] = useState(80)
  const [ruleCooldown, setRuleCooldown] = useState(3600)

  // Keep selected asset + category synced when opened contextually from Map / Register / Domain panel
  useEffect(() => {
    if (!defaultAssetId) return
    let alive = true
    queueMicrotask(() => {
      if (!alive) return
      const found = catalog.assets.find((a) => a.assetId === defaultAssetId)
      if (found) setCategory(classifyAsset(found))
      setAssetId(defaultAssetId)
      setDraftSteps([])
    })
    return () => {
      alive = false
    }
  }, [defaultAssetId, catalog.assets])

  const groupedAssets = useMemo(() => {
    const ships: OperationsAssetOption[] = []
    const vehicles: OperationsAssetOption[] = []
    const facilities: OperationsAssetOption[] = []
    for (const a of catalog.assets) {
      const c = classifyAsset(a)
      if (c === 'ship') ships.push(a)
      else if (c === 'facility') facilities.push(a)
      else vehicles.push(a)
    }
    return { ship: ships, vehicle: vehicles, facility: facilities }
  }, [catalog.assets])

  const visibleAssets = groupedAssets[category]
  const effectiveAssetId =
    catalog.assets.some((a) => a.assetId === assetId) ? assetId : (visibleAssets[0]?.assetId ?? catalog.assets[0]?.assetId ?? '')

  const selectedAsset = catalog.assets.find((a) => a.assetId === effectiveAssetId)
  const activeSystem = capabilityProfile?.systemId ?? selectedAsset?.systemId ?? defaultSystemId
  const activeBody = capabilityProfile?.bodyId ?? selectedAsset?.bodyId ?? defaultBodyId

  // Single authoritative C# round-trip for BOTH live capabilities AND Future Shadow-State unlocking!
  useEffect(() => {
    if (!effectiveAssetId) return
    const controller = new AbortController()
    const payloadSteps = draftSteps.map((s, idx) => ({
      stepId: `draft-${idx + 1}`,
      action: s.action,
      label: s.label,
      systemId: activeSystem,
      bodyId: s.bodyId || activeBody,
      originFacilityId: s.originFacilityId || null,
      destinationFacilityId: s.destinationFacilityId || null,
      commodityId: s.commodityId || null,
      quantityKg: s.quantityKg,
      waitDurationSeconds: s.waitDurationSeconds,
      recipeId: s.recipeId || null,
      techId: s.techId || null,
      arrivalKind: s.arrivalKind || null,
      routePreference: s.routePreference,
      targetLatitudeDegrees: s.targetLatitudeDegrees ? Number(s.targetLatitudeDegrees) : null,
      targetLongitudeDegrees: s.targetLongitudeDegrees ? Number(s.targetLongitudeDegrees) : null,
    }))

    void operationsApi
      .getEntityCapabilitiesWithShadow(mode, observerId, effectiveAssetId, payloadSteps, null, controller.signal)
      .then(
        (profile) => {
          if (!controller.signal.aborted) {
            setCapabilityProfile(profile)
            setCapError(null)
          }
        },
        (err: unknown) => {
          if (!controller.signal.aborted) {
            setCapabilityProfile(null)
            setCapError(err instanceof Error ? err.message : 'Unable to resolve entity capabilities.')
          }
        },
      )
    return () => controller.abort()
  }, [mode, observerId, effectiveAssetId, activeSystem, activeBody, draftSteps, revision])

  const actionMetaByKind = useMemo(() => {
    const map = new Map<OrderStepActionKind, ContextualOrderAction>()
    for (const act of capabilityProfile?.contextualActions ?? []) {
      map.set(act.action, act)
    }
    return map
  }, [capabilityProfile])

  const availableActions = useMemo(
    () => (capabilityProfile?.contextualActions ?? []).filter((a) => a.available),
    [capabilityProfile],
  )
  const lockedActions = useMemo(
    () => (capabilityProfile?.contextualActions ?? []).filter((a) => !a.available),
    [capabilityProfile],
  )

  const stepProjections = capabilityProfile?.stepProjections ?? []
  const selectedQueue = queues.find((q) => q.queueId === selectedQueueId) ?? queues[0] ?? null
  const facilityName = (id: string) => catalog.facilities.find((f) => f.facilityId === id)?.name ?? id

  const addContextualStep = (spec: ContextualOrderAction) => {
    if (!spec.available) return
    const suggested = spec.suggestedDestinationIds ?? []
    const defaultOrigin =
      spec.action === 'SurfaceToOrbitTransfer'
        ? effectiveAssetId
        : (suggested[0] ?? catalog.facilities[0]?.facilityId ?? '')
    const defaultDest =
      spec.action === 'DockAtFacility'
        ? (suggested[0] ?? catalog.facilities.find((f) => f.environmentKind === 'Orbital')?.facilityId ?? '')
        : (suggested.find((id) => id !== defaultOrigin) ??
          suggested[0] ??
          catalog.facilities[1]?.facilityId ??
          catalog.facilities[0]?.facilityId ??
          '')
    const defaultBodyDest = spec.requiresDestinationBody
      ? (suggested.find((id) => id === 'planet-mars') ?? suggested[0] ?? activeBody ?? 'moon-moon')
      : (activeBody ?? '')
    const defaultRecipe = spec.allowedRecipeIds?.[0] ?? catalog.recipes[0]?.recipeId ?? ''
    const defaultTech = spec.allowedTechIds?.[0] ?? catalog.technologies?.find((t) => t.unlocked && !t.researched)?.techId ?? ''

    setDraftSteps((prev) => [
      ...prev,
      {
        action: spec.action,
        label: spec.label,
        bodyId: defaultBodyDest,
        originFacilityId: spec.requiresOriginFacility || spec.action === 'SurfaceToOrbitTransfer' ? defaultOrigin : '',
        destinationFacilityId:
          spec.requiresDestinationFacility
            ? defaultDest
            : spec.action === 'RunProductionBatch' || spec.action === 'StartResearchProject'
              ? effectiveAssetId
              : '',
        commodityId: spec.requiresCommodity ? (catalog.commodities[0]?.id ?? 'water-ice') : '',
        quantityKg: spec.action === 'RunProductionBatch' ? 4 : spec.requiresQuantity ? 5000 : 0,
        waitDurationSeconds: spec.requiresDuration ? 1800 : 0,
        recipeId: spec.requiresRecipe ? defaultRecipe : '',
        techId: spec.requiresTech ? defaultTech : '',
        arrivalKind: 'approach',
        routePreference: 'Fastest',
        targetLatitudeDegrees: '',
        targetLongitudeDegrees: '',
      },
    ])
  }

  const updateStep = (index: number, patch: Partial<DraftStep>) => {
    setDraftSteps((prev) => prev.map((s, i) => (i === index ? { ...s, ...patch } : s)))
  }

  const moveDraftStep = (index: number, delta: number) => {
    setDraftSteps((prev) => {
      const target = index + delta
      if (target < 0 || target >= prev.length) return prev
      const copy = [...prev]
      const [item] = copy.splice(index, 1)
      copy.splice(target, 0, item)
      return copy
    })
  }

  const commitQueue = () => {
    if (!effectiveAssetId || draftSteps.length === 0) return
    void onMutate(
      operationsApi.postQueue(mode, {
        instanceId,
        revision,
        observerId,
        action: 'create',
        assetId: effectiveAssetId,
        systemId: activeSystem,
        bodyId: activeBody,
        repeatQueue,
        steps: draftSteps.map((s) => ({
          action: s.action,
          label: s.label,
          systemId: activeSystem,
          bodyId: s.bodyId || activeBody,
          originFacilityId: s.originFacilityId || null,
          destinationFacilityId: s.destinationFacilityId || null,
          commodityId: s.commodityId || null,
          quantityKg: s.quantityKg,
          waitDurationSeconds: s.waitDurationSeconds,
          recipeId: s.recipeId || null,
          techId: s.techId || null,
          arrivalKind: s.arrivalKind || null,
          routePreference: s.routePreference,
          targetLatitudeDegrees: s.targetLatitudeDegrees ? Number(s.targetLatitudeDegrees) : null,
          targetLongitudeDegrees: s.targetLongitudeDegrees ? Number(s.targetLongitudeDegrees) : null,
        })),
      }),
    )
    setDraftSteps([])
  }

  const propKg = capabilityProfile?.projectedPropellantKg
  const propCapKg = capabilityProfile?.projectedPropellantCapacityKg
  const propPct =
    propKg != null && propCapKg != null && propCapKg > 0 ? Math.round((propKg / propCapKg) * 100) : null

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
      {/* 1. ENTITY PICKER (iPhone-First Segmented Category + Tappable Cards) */}
      <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.6rem' }}>
        <div className="ops-row-head">
          <div>
            <div className="ops-pane-title">1. Choose Unit or Facility</div>
            <div className="muted" style={{ fontSize: '0.74rem' }}>
              Tap any ship, rover, or installation to inspect its physical capabilities and build a multi-leg sequence.
            </div>
          </div>
          <label
            style={{
              display: 'inline-flex',
              alignItems: 'center',
              gap: '0.35rem',
              fontSize: '0.8rem',
              padding: '0.28rem 0.55rem',
              border: '1px solid #264359',
              borderRadius: '999px',
              background: repeatQueue ? '#153a52' : '#0a1824',
              cursor: 'pointer',
            }}
          >
            <input
              type="checkbox"
              checked={repeatQueue}
              onChange={(e) => setRepeatQueue(e.target.checked)}
            />
            Repeat Loop
          </label>
        </div>

        <div className="ops-seg-group" role="tablist" aria-label="Entity type filter">
          <button
            type="button"
            className={`ops-seg-btn${category === 'ship' ? ' active' : ''}`}
            onClick={() => {
              setCategory('ship')
              if (groupedAssets.ship[0]) {
                setAssetId(groupedAssets.ship[0].assetId)
                setDraftSteps([])
              }
            }}
          >
            Ships <span className="ops-pill-count">{groupedAssets.ship.length}</span>
          </button>
          <button
            type="button"
            className={`ops-seg-btn${category === 'vehicle' ? ' active' : ''}`}
            onClick={() => {
              setCategory('vehicle')
              if (groupedAssets.vehicle[0]) {
                setAssetId(groupedAssets.vehicle[0].assetId)
                setDraftSteps([])
              }
            }}
          >
            Vehicles <span className="ops-pill-count">{groupedAssets.vehicle.length}</span>
          </button>
          <button
            type="button"
            className={`ops-seg-btn${category === 'facility' ? ' active' : ''}`}
            onClick={() => {
              setCategory('facility')
              if (groupedAssets.facility[0]) {
                setAssetId(groupedAssets.facility[0].assetId)
                setDraftSteps([])
              }
            }}
          >
            Facilities <span className="ops-pill-count">{groupedAssets.facility.length}</span>
          </button>
        </div>

        <div className="ops-entity-deck">
          {visibleAssets.length === 0 ? (
            <div className="muted" style={{ fontSize: '0.8rem', padding: '0.4rem' }}>
              No controllable {category}s in this campaign yet.
            </div>
          ) : (
            visibleAssets.map((a) => (
              <button
                key={a.assetId}
                type="button"
                className={`ops-entity-card${effectiveAssetId === a.assetId ? ' selected' : ''}`}
                onClick={() => {
                  if (a.assetId !== effectiveAssetId) {
                    setAssetId(a.assetId)
                    setDraftSteps([])
                  }
                }}
              >
                <div className="ops-entity-card-name">
                  <span>{a.name}</span>
                  <span className="ops-tag active" style={{ fontSize: '0.64rem' }}>
                    {a.state}
                  </span>
                </div>
                <div className="ops-entity-card-meta">
                  {a.kind} · {formatBodyLabel(catalog, a.bodyId)}
                </div>
              </button>
            ))
          )}
        </div>

        {capError && (
          <div className="shell-error" role="alert">
            <span>{capError}</span>
          </div>
        )}

        {/* 2. LIVE SHADOW-STATE & CAPABILITIES BANNER */}
        {capabilityProfile && (
          <>
            <div className="ops-shadow-banner">
              <div className="ops-row-head">
                <strong style={{ fontSize: '0.88rem' }}>
                  {capabilityProfile.assetName}{' '}
                  <span className="muted" style={{ fontWeight: 400 }}>
                    ({capabilityProfile.assetKind})
                  </span>
                </strong>
                <span className="ops-tag shadow">
                  {draftSteps.length > 0 ? `After Step #${draftSteps.length}` : 'Current State'}
                </span>
              </div>
              <div className="ops-shadow-metrics">
                <span>
                  Location:{' '}
                  <strong>
                    {capabilityProfile.projectedLocationLabel ?? formatBodyLabel(catalog, capabilityProfile.bodyId)}
                  </strong>
                </span>
                {capabilityProfile.projectedDockedFacilityId && (
                  <span style={{ color: '#79efc0' }}>
                    Docked: <strong>{facilityName(capabilityProfile.projectedDockedFacilityId)}</strong>
                  </span>
                )}
                {capabilityProfile.maxCargoMassKg > 0 && (
                  <span>
                    Hold:{' '}
                    <strong>
                      {((stepProjections[stepProjections.length - 1]?.projectedCargoMassKg ??
                        capabilityProfile.currentCargoMassKg) /
                        1000).toFixed(1)}{' '}
                      / {(capabilityProfile.maxCargoMassKg / 1000).toFixed(0)} t
                    </strong>
                  </span>
                )}
                {propPct !== null && propKg != null && (
                  <span>
                    Propellant:{' '}
                    <strong style={{ color: propPct < 25 ? '#ff9ea9' : '#7de8ff' }}>
                      {(propKg / 1000).toFixed(1)} t ({propPct}%)
                    </strong>
                  </span>
                )}
              </div>
              <div style={{ display: 'flex', gap: '0.28rem', flexWrap: 'wrap' }}>
                {capabilityProfile.capabilities.map((cap) => (
                  <span key={cap.tag} className="ops-tag" title={cap.detail}>
                    {cap.label}
                  </span>
                ))}
              </div>
            </div>

            {/* 3. CONTEXTUAL ACTIONS (Tap to Append Leg) */}
            <div>
              <div className="ops-row-head" style={{ marginBottom: '0.32rem' }}>
                <span className="ops-pane-title">
                  2. Tap Action to Add {draftSteps.length > 0 ? `Step #${draftSteps.length + 1}` : 'First Step'}
                </span>
                {lockedActions.length > 0 && (
                  <button
                    type="button"
                    className="nav-tree-focus"
                    onClick={() => setShowLockedActions((v) => !v)}
                  >
                    {showLockedActions ? 'Hide locked' : `Show ${lockedActions.length} locked`}
                  </button>
                )}
              </div>
              <div className="ops-action-grid">
                {availableActions.map((act) => (
                  <button
                    key={act.action}
                    type="button"
                    className={`ops-action-btn${act.unlockedByShadowState ? ' shadow-unlocked' : ''}`}
                    onClick={() => addContextualStep(act)}
                  >
                    <span className="ops-action-title">
                      <span>+ {act.label}</span>
                      {act.unlockedByShadowState && <span className="ops-tag shadow">Shadow Unlocked</span>}
                    </span>
                    <span className="ops-action-sub">{act.description}</span>
                  </button>
                ))}
                {showLockedActions &&
                  lockedActions.map((act) => (
                    <button key={act.action} type="button" disabled className="ops-action-btn locked">
                      <span className="ops-action-title">
                        <span>🔒 {act.label}</span>
                      </span>
                      <span className="ops-action-sub">{act.unavailableReason ?? 'Prerequisite not met.'}</span>
                    </button>
                  ))}
              </div>
            </div>
          </>
        )}

        {/* 4. DRAFT MULTI-LEG SEQUENCE WITH REORDER & SHADOW FORECAST */}
        {draftSteps.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.48rem', marginTop: '0.2rem' }}>
            <div className="ops-row-head">
              <span className="ops-pane-title">
                3. Queued Multi-Leg Sequence ({draftSteps.length} Step{draftSteps.length === 1 ? '' : 's'})
              </span>
              <button type="button" className="nav-tree-focus" onClick={() => setDraftSteps([])}>
                Clear Draft
              </button>
            </div>

            {draftSteps.map((step, idx) => {
              const proj = stepProjections[idx]
              const meta = actionMetaByKind.get(step.action)
              const allowedRecipes =
                meta?.allowedRecipeIds && meta.allowedRecipeIds.length > 0
                  ? catalog.recipes.filter((r) => meta.allowedRecipeIds!.includes(r.recipeId))
                  : catalog.recipes
              const allowedTechs =
                meta?.allowedTechIds && meta.allowedTechIds.length > 0
                  ? (catalog.technologies ?? []).filter((t) => meta.allowedTechIds!.includes(t.techId))
                  : (catalog.technologies ?? []).filter((t) => t.unlocked && !t.researched)

              return (
                <div
                  key={`${step.action}-${idx}`}
                  className={`ops-step-card${
                    proj && !proj.feasible ? ' shadow-err' : proj?.warning ? ' shadow-warn' : ''
                  }`}
                >
                  <div className="ops-row-head">
                    <strong style={{ fontSize: '0.86rem' }}>
                      Step {idx + 1}: {step.label}
                    </strong>
                    <div className="ops-step-controls">
                      <button
                        type="button"
                        className="ops-icon-btn"
                        disabled={idx === 0}
                        aria-label="Move step up"
                        onClick={() => moveDraftStep(idx, -1)}
                      >
                        ↑
                      </button>
                      <button
                        type="button"
                        className="ops-icon-btn"
                        disabled={idx === draftSteps.length - 1}
                        aria-label="Move step down"
                        onClick={() => moveDraftStep(idx, 1)}
                      >
                        ↓
                      </button>
                      <button
                        type="button"
                        className="ops-icon-btn danger"
                        aria-label="Remove step"
                        onClick={() => setDraftSteps((prev) => prev.filter((_, i) => i !== idx))}
                      >
                        ✕
                      </button>
                    </div>
                  </div>

                  <div className="ops-form-grid">
                    {meta?.requiresDestinationBody && (
                      <label className="ops-field">
                        Destination World / Station
                        <select
                          className="ops-select"
                          value={step.bodyId}
                          onChange={(e) => updateStep(idx, { bodyId: e.target.value })}
                        >
                          {(meta.suggestedDestinationIds?.length
                            ? meta.suggestedDestinationIds
                            : (catalog.bodies ?? []).map((b) => b.bodyId)
                          ).map((id) => {
                            const b = catalog.bodies?.find((x) => x.bodyId === id)
                            const surveyHint =
                              step.action === 'SurveyBody' && b ? ` — ${b.surveyLevel}` : b ? ` (${b.kind})` : ''
                            return (
                              <option key={id} value={id}>
                                {formatBodyLabel(catalog, id)}
                                {surveyHint}
                              </option>
                            )
                          })}
                        </select>
                      </label>
                    )}

                    {meta?.requiresRoutePreference && (
                      <div className="ops-field">
                        <span>Trajectory Speed Profile</span>
                        <div className="ops-seg-group">
                          {(['Fastest', 'Efficient', 'Direct'] as const).map((pref) => (
                            <button
                              key={pref}
                              type="button"
                              className={`ops-seg-btn${step.routePreference === pref ? ' active' : ''}`}
                              onClick={() => updateStep(idx, { routePreference: pref })}
                            >
                              {pref}
                            </button>
                          ))}
                        </div>
                      </div>
                    )}

                    {step.action === 'OrbitalCourseTransit' && (
                      <label className="ops-field">
                        Arrival Mode
                        <select
                          className="ops-select"
                          value={step.arrivalKind}
                          onChange={(e) => updateStep(idx, { arrivalKind: e.target.value })}
                        >
                          <option value="approach">Approach (Match Velocity)</option>
                          <option value="orbit">Capture Orbit</option>
                        </select>
                      </label>
                    )}

                    {meta?.requiresOriginFacility && (
                      <label className="ops-field">
                        Origin Facility
                        <select
                          className="ops-select"
                          value={step.originFacilityId}
                          onChange={(e) => updateStep(idx, { originFacilityId: e.target.value })}
                        >
                          {(meta.suggestedDestinationIds?.length
                            ? meta.suggestedDestinationIds
                            : catalog.facilities.map((f) => f.facilityId)
                          ).map((id) => (
                            <option key={id} value={id}>
                              {facilityName(id)}
                            </option>
                          ))}
                        </select>
                      </label>
                    )}

                    {meta?.requiresDestinationFacility && (
                      <label className="ops-field">
                        {step.action === 'DockAtFacility' ? 'Orbital Station Dock' : 'Destination Facility'}
                        <select
                          className="ops-select"
                          value={step.destinationFacilityId}
                          onChange={(e) => updateStep(idx, { destinationFacilityId: e.target.value })}
                        >
                          {meta.requiresCoordinates && <option value="">(Use Coordinates Below)</option>}
                          {(meta.suggestedDestinationIds?.length
                            ? meta.suggestedDestinationIds
                            : catalog.facilities.map((f) => f.facilityId)
                          ).map((id) => (
                            <option key={id} value={id}>
                              {facilityName(id)}
                            </option>
                          ))}
                        </select>
                      </label>
                    )}

                    {meta?.requiresCoordinates && !step.destinationFacilityId && (
                      <>
                        <label className="ops-field">
                          Target Latitude (°)
                          <input
                            type="number"
                            step="0.1"
                            className="ops-input"
                            placeholder="e.g. 0.5"
                            value={step.targetLatitudeDegrees}
                            onChange={(e) => updateStep(idx, { targetLatitudeDegrees: e.target.value })}
                          />
                        </label>
                        <label className="ops-field">
                          Target Longitude (°)
                          <input
                            type="number"
                            step="0.1"
                            className="ops-input"
                            placeholder="e.g. 23.4"
                            value={step.targetLongitudeDegrees}
                            onChange={(e) => updateStep(idx, { targetLongitudeDegrees: e.target.value })}
                          />
                        </label>
                      </>
                    )}

                    {meta?.requiresCommodity && (
                      <label className="ops-field">
                        Commodity
                        <select
                          className="ops-select"
                          value={step.commodityId}
                          onChange={(e) => updateStep(idx, { commodityId: e.target.value })}
                        >
                          {catalog.commodities.map((c) => (
                            <option key={c.id} value={c.id}>
                              {c.name}
                            </option>
                          ))}
                        </select>
                      </label>
                    )}

                    {meta?.requiresRecipe && (
                      <label className="ops-field">
                        Installed Recipe
                        <select
                          className="ops-select"
                          value={step.recipeId}
                          onChange={(e) => updateStep(idx, { recipeId: e.target.value })}
                        >
                          {allowedRecipes.map((r) => (
                            <option key={r.recipeId} value={r.recipeId}>
                              {r.name}
                            </option>
                          ))}
                        </select>
                      </label>
                    )}

                    {meta?.requiresTech && (
                      <label className="ops-field">
                        Research Technology
                        <select
                          className="ops-select"
                          value={step.techId}
                          onChange={(e) => updateStep(idx, { techId: e.target.value })}
                        >
                          {allowedTechs.map((t) => (
                            <option key={t.techId} value={t.techId}>
                              {t.name} ({t.costPoints} RP · {t.branch})
                            </option>
                          ))}
                        </select>
                      </label>
                    )}

                    {meta?.requiresQuantity && (
                      <div className="ops-field">
                        <label>
                          {step.action === 'RunProductionBatch' ? 'Batch Count' : 'Quantity (kg)'}
                          <input
                            type="number"
                            className="ops-input"
                            value={step.quantityKg}
                            onChange={(e) => updateStep(idx, { quantityKg: Number(e.target.value) })}
                          />
                        </label>
                        <div className="ops-preset-row">
                          {step.action === 'RunProductionBatch'
                            ? [1, 4, 10, 25].map((b) => (
                                <button
                                  key={b}
                                  type="button"
                                  className={`ops-preset-chip${step.quantityKg === b ? ' active' : ''}`}
                                  onClick={() => updateStep(idx, { quantityKg: b })}
                                >
                                  {b}×
                                </button>
                              ))
                            : [1000, 5000, 10000, 25000].map((kg) => (
                                <button
                                  key={kg}
                                  type="button"
                                  className={`ops-preset-chip${step.quantityKg === kg ? ' active' : ''}`}
                                  onClick={() => updateStep(idx, { quantityKg: kg })}
                                >
                                  {kg / 1000} t
                                </button>
                              ))}
                        </div>
                      </div>
                    )}

                    {meta?.requiresDuration && (
                      <div className="ops-field">
                        <label>
                          Duration (seconds)
                          <input
                            type="number"
                            className="ops-input"
                            value={step.waitDurationSeconds}
                            onChange={(e) => updateStep(idx, { waitDurationSeconds: Number(e.target.value) })}
                          />
                        </label>
                        <div className="ops-preset-row">
                          {[
                            { s: 1800, l: '30m' },
                            { s: 7200, l: '2h' },
                            { s: 43200, l: '12h' },
                            { s: 86400, l: '24h' },
                          ].map((p) => (
                            <button
                              key={p.s}
                              type="button"
                              className={`ops-preset-chip${step.waitDurationSeconds === p.s ? ' active' : ''}`}
                              onClick={() => updateStep(idx, { waitDurationSeconds: p.s })}
                            >
                              {p.l}
                            </button>
                          ))}
                        </div>
                      </div>
                    )}
                  </div>

                  {proj && (
                    <div
                      style={{
                        fontSize: '0.75rem',
                        padding: '0.35rem 0.52rem',
                        borderRadius: '5px',
                        background: !proj.feasible ? '#33141a' : proj.warning ? '#2a200e' : '#0b2232',
                        color: !proj.feasible ? '#ff99a7' : proj.warning ? '#ffd57a' : '#9ee5ff',
                      }}
                    >
                      <strong>Projected:</strong> {proj.forecastSummary} · Loc: {proj.projectedLocationLabel} · Est:{' '}
                      {proj.projectedDurationSeconds >= 7200
                        ? `${(proj.projectedDurationSeconds / 3600).toFixed(1)} h`
                        : `${Math.round(proj.projectedDurationSeconds / 60)} min`}
                      {proj.warning ? ` — ⚠ ${proj.warning}` : ''}
                    </div>
                  )}
                </div>
              )
            })}

            <button
              type="button"
              className="shell-btn primary"
              style={{ minHeight: '46px', fontSize: '0.92rem', fontWeight: 700 }}
              disabled={busy || !effectiveAssetId || draftSteps.length === 0}
              onClick={commitQueue}
            >
              ✓ Issue Order Sequence ({draftSteps.length} Step{draftSteps.length === 1 ? '' : 's'})
              {repeatQueue ? ' · Repeat' : ''}
            </button>
          </div>
        )}
      </div>

      {/* ACTIVE ORDER QUEUES + LIVE REORDER + 3-SLOT INTERRUPT STACK */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.48rem' }}>
        <div className="ops-pane-title">Active Order Sequences &amp; Interrupt Stack ({queues.length})</div>
        {queues.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.8rem', margin: 0 }}>
            No committed order sequences yet. Select a ship, rover, or facility above to compose one.
          </p>
        ) : (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
            {queues.map((q) => {
              const isSel = selectedQueue?.queueId === q.queueId
              return (
                <div
                  key={q.queueId}
                  className={`ops-row-card${isSel ? ' selected' : ''}${q.activeInterrupt ? ' blocked' : ''}`}
                  onClick={() => onSelectQueue(q.queueId)}
                >
                  <div className="ops-row-head">
                    <span className="ops-row-title">
                      {q.assetName} <span className="muted">({q.assetKind})</span>
                    </span>
                    <div style={{ display: 'flex', gap: '0.28rem', flexWrap: 'wrap' }}>
                      {q.repeatQueue && <span className="ops-tag">Repeat ×{q.completedCycles}</span>}
                      {q.activeInterrupt ? (
                        <span className="ops-tag diverted">Diverted ({q.activeInterrupt.slot})</span>
                      ) : (
                        <span className="ops-tag active">{q.state}</span>
                      )}
                    </div>
                  </div>
                  <div className="muted" style={{ fontSize: '0.76rem' }}>
                    {q.statusMessage}
                  </div>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.28rem' }}>
                    {q.steps.map((s, idx) => (
                      <div
                        key={s.stepId}
                        style={{
                          display: 'flex',
                          alignItems: 'center',
                          justifyContent: 'space-between',
                          gap: '0.35rem',
                          padding: '0.24rem 0.42rem',
                          borderRadius: '4px',
                          background: s.state === 'InProgress' ? '#123147' : '#091622',
                          border: '1px solid #1d3548',
                        }}
                      >
                        <span style={{ fontSize: '0.77rem' }}>
                          <strong>{idx + 1}.</strong> {s.label}{' '}
                          <span
                            className={`ops-tag ${
                              s.state === 'InProgress'
                                ? 'active'
                                : s.state === 'Interrupted'
                                  ? 'diverted'
                                  : s.state === 'Blocked'
                                    ? 'blocked'
                                    : ''
                            }`}
                          >
                            {s.state}
                          </span>
                        </span>
                        {s.state === 'Pending' && (
                          <div
                            className="ops-step-controls"
                            onClick={(e) => e.stopPropagation()}
                          >
                            <button
                              type="button"
                              className="ops-icon-btn"
                              disabled={busy || idx <= q.activeStepIndex + 1}
                              aria-label="Move queued step up"
                              onClick={() =>
                                void onMutate(
                                  operationsApi.postQueue(mode, {
                                    instanceId,
                                    revision,
                                    observerId,
                                    action: 'reorder-step',
                                    queueId: q.queueId,
                                    stepId: s.stepId,
                                    delta: -1,
                                  }),
                                )
                              }
                            >
                              ↑
                            </button>
                            <button
                              type="button"
                              className="ops-icon-btn"
                              disabled={busy || idx >= q.steps.length - 1}
                              aria-label="Move queued step down"
                              onClick={() =>
                                void onMutate(
                                  operationsApi.postQueue(mode, {
                                    instanceId,
                                    revision,
                                    observerId,
                                    action: 'reorder-step',
                                    queueId: q.queueId,
                                    stepId: s.stepId,
                                    delta: 1,
                                  }),
                                )
                              }
                            >
                              ↓
                            </button>
                            <button
                              type="button"
                              className="ops-icon-btn danger"
                              disabled={busy}
                              aria-label="Remove queued step"
                              onClick={() =>
                                void onMutate(
                                  operationsApi.postQueue(mode, {
                                    instanceId,
                                    revision,
                                    observerId,
                                    action: 'remove-step',
                                    queueId: q.queueId,
                                    stepId: s.stepId,
                                  }),
                                )
                              }
                            >
                              ✕
                            </button>
                          </div>
                        )}
                      </div>
                    ))}
                  </div>
                </div>
              )
            })}
          </div>
        )}

        {selectedQueue && (
          <div className="shell-card" style={{ padding: '0.68rem', display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
            <div className="ops-row-head">
              <strong style={{ fontSize: '0.86rem' }}>
                Interrupt Stack &amp; Standing Rules — {selectedQueue.assetName}
              </strong>
              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy}
                  onClick={() =>
                    void onMutate(
                      operationsApi.postQueue(mode, {
                        instanceId,
                        revision,
                        observerId,
                        action: 'update',
                        queueId: selectedQueue.queueId,
                        repeatQueue: !selectedQueue.repeatQueue,
                      }),
                    )
                  }
                >
                  {selectedQueue.repeatQueue ? 'Disable Repeat' : 'Enable Repeat'}
                </button>
                {selectedQueue.activeInterrupt ? (
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy}
                    onClick={() =>
                      void onMutate(
                        operationsApi.postQueue(mode, {
                          instanceId,
                          revision,
                          observerId,
                          action: 'resume',
                          queueId: selectedQueue.queueId,
                        }),
                      )
                    }
                  >
                    Pop Diversion &amp; Resume Step #{selectedQueue.activeInterrupt.resumeStepIndex + 1}
                  </button>
                ) : (
                  <button
                    type="button"
                    className="shell-btn"
                    disabled={busy}
                    onClick={() =>
                      void onMutate(
                        operationsApi.postQueue(mode, {
                          instanceId,
                          revision,
                          observerId,
                          action: 'divert',
                          queueId: selectedQueue.queueId,
                          diversionReason: divertReason,
                          interruptSlot: 'ActiveDiversion',
                          diversionAction: 'RefuelAndService',
                          waitDurationSeconds: 1800,
                        }),
                      )
                    }
                  >
                    Push Lossless Diversion
                  </button>
                )}
              </div>
            </div>

            {selectedQueue.activeInterrupt ? (
              <div className="ops-blocker-chain" style={{ borderColor: '#9b7328', background: '#241b0c' }}>
                <strong style={{ fontSize: '0.8rem', color: '#ffd57a' }}>
                  Active Interrupt Slot: {selectedQueue.activeInterrupt.slot}
                </strong>
                <div style={{ fontSize: '0.78rem' }}>
                  Reason: {selectedQueue.activeInterrupt.reason} — Original Step #
                  {selectedQueue.activeInterrupt.resumeStepIndex + 1} is preserved at its Return Anchor.
                </div>
              </div>
            ) : (
              <label className="ops-field">
                Diversion Reason
                <input className="ops-input" value={divertReason} onChange={(e) => setDivertReason(e.target.value)} />
              </label>
            )}

            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
              <div className="muted" style={{ fontSize: '0.74rem', textTransform: 'uppercase' }}>
                Hysteresis Conditional Rules ({selectedQueue.conditionalRules.length})
              </div>
              {selectedQueue.conditionalRules.map((r) => (
                <div key={r.ruleId} className="ops-step-card">
                  <div className="ops-row-head">
                    <span style={{ fontSize: '0.8rem', fontWeight: 600 }}>{r.name}</span>
                    <button
                      type="button"
                      className="nav-tree-focus"
                      disabled={busy}
                      onClick={() =>
                        void onMutate(
                          operationsApi.postQueue(mode, {
                            instanceId,
                            revision,
                            observerId,
                            action: 'remove-rule',
                            queueId: selectedQueue.queueId,
                            ruleId: r.ruleId,
                          }),
                        )
                      }
                    >
                      Remove
                    </button>
                  </div>
                  <div className="muted" style={{ fontSize: '0.73rem' }}>
                    {r.metric} · Enter: {r.enterThreshold} / Exit: {r.exitThreshold} · Cooldown: {r.cooldownSeconds}s →{' '}
                    {r.diversionAction}
                  </div>
                </div>
              ))}
              <div className="ops-form-grid">
                <label className="ops-field">
                  Rule Name
                  <input className="ops-input" value={ruleName} onChange={(e) => setRuleName(e.target.value)} />
                </label>
                <label className="ops-field">
                  Trigger Metric
                  <select
                    className="ops-select"
                    value={ruleMetric}
                    onChange={(e) => setRuleMetric(e.target.value as ConditionalRuleMetric)}
                  >
                    <option value="PropellantLowPercent">Ship Propellant Low (%)</option>
                    <option value="DestinationStorageFullPercent">Destination Storage Full (%)</option>
                    <option value="OriginStockLowPercent">Origin Stock Low (%)</option>
                    <option value="DestinationStockLowKg">Destination Stock Low (kg)</option>
                    <option value="CarrierBlocked">Carrier Blocked (1=true)</option>
                    <option value="DistressInSystem">Distress in System (1=true)</option>
                  </select>
                </label>
                <label className="ops-field">
                  Enter / Exit Threshold
                  <div style={{ display: 'flex', gap: '0.3rem' }}>
                    <input
                      type="number"
                      className="ops-input"
                      value={ruleEnter}
                      onChange={(e) => setRuleEnter(Number(e.target.value))}
                    />
                    <input
                      type="number"
                      className="ops-input"
                      value={ruleExit}
                      onChange={(e) => setRuleExit(Number(e.target.value))}
                    />
                  </div>
                </label>
                <label className="ops-field">
                  Cooldown (sec)
                  <input
                    type="number"
                    className="ops-input"
                    value={ruleCooldown}
                    onChange={(e) => setRuleCooldown(Number(e.target.value))}
                  />
                </label>
              </div>
              <div>
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy}
                  onClick={() =>
                    void onMutate(
                      operationsApi.postQueue(mode, {
                        instanceId,
                        revision,
                        observerId,
                        action: 'add-rule',
                        queueId: selectedQueue.queueId,
                        rule: {
                          name: ruleName,
                          metric: ruleMetric,
                          enterThreshold: ruleEnter,
                          exitThreshold: ruleExit,
                          cooldownSeconds: ruleCooldown,
                          diversionAction: ruleMetric === 'PropellantLowPercent' ? 'RefuelAndService' : 'HoldStandby',
                          diversionTargetId: catalog.facilities[0]?.facilityId ?? null,
                        },
                      }),
                    )
                  }
                >
                  + Attach Conditional Rule
                </button>
              </div>
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
