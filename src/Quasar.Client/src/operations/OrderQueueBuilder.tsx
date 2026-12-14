import { useEffect, useMemo, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import {
  operationsApi,
  type AssetOrderQueue,
  type ConditionalRuleMetric,
  type ContextualOrderAction,
  type EntityCapabilityProfile,
  type OperationsCatalogSnapshot,
  type OrderStepActionKind,
  type OrderStepShadowProjection,
} from './operationsApi.ts'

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
  readonly arrivalKind: string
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
  const firstAsset = defaultAssetId ?? catalog.assets[0]?.assetId ?? ''
  const [assetId, setAssetId] = useState(firstAsset)
  const [repeatQueue, setRepeatQueue] = useState(false)
  const [draftSteps, setDraftSteps] = useState<readonly DraftStep[]>([])
  const [capabilityProfile, setCapabilityProfile] = useState<EntityCapabilityProfile | null>(null)
  const [capError, setCapError] = useState<string | null>(null)
  const [shadowPreview, setShadowPreview] = useState<readonly OrderStepShadowProjection[]>([])

  const [divertReason, setDivertReason] = useState('Maintenance diversion')
  const [ruleName, setRuleName] = useState('Divert when Destination Full (>90%)')
  const [ruleMetric, setRuleMetric] = useState<ConditionalRuleMetric>('DestinationStorageFullPercent')
  const [ruleEnter, setRuleEnter] = useState(90)
  const [ruleExit, setRuleExit] = useState(70)
  const [ruleCooldown, setRuleCooldown] = useState(3600)

  // Keep selected asset synced when parent passes a contextual entity target
  useEffect(() => {
    if (!defaultAssetId) return
    let alive = true
    queueMicrotask(() => {
      if (alive) {
        setAssetId(defaultAssetId)
        setDraftSteps([])
      }
    })
    return () => {
      alive = false
    }
  }, [defaultAssetId])

  const selectedAsset = catalog.assets.find((a) => a.assetId === assetId)
  const activeSystem = capabilityProfile?.systemId ?? selectedAsset?.systemId ?? defaultSystemId
  const activeBody = capabilityProfile?.bodyId ?? selectedAsset?.bodyId ?? defaultBodyId

  // Fetch authoritative C# entity capabilities & context-sensitive actions whenever actor changes!
  useEffect(() => {
    if (!assetId) return
    const controller = new AbortController()
    void operationsApi
      .getEntityCapabilities(mode, observerId, assetId, null, controller.signal)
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
  }, [mode, observerId, assetId, revision])

  // Live Aurora Future-State ("Shadow State") projection whenever draft steps or asset change!
  useEffect(() => {
    if (!assetId || draftSteps.length === 0) return
    let alive = true
    void operationsApi
      .previewQueueShadow(
        mode,
        observerId,
        activeSystem,
        activeBody,
        assetId,
        draftSteps.map((s, idx) => ({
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
          arrivalKind: s.arrivalKind || null,
          targetLatitudeDegrees: s.targetLatitudeDegrees ? Number(s.targetLatitudeDegrees) : null,
          targetLongitudeDegrees: s.targetLongitudeDegrees ? Number(s.targetLongitudeDegrees) : null,
        })),
      )
      .then((res) => {
        if (alive) setShadowPreview(res.projections)
      })
      .catch(() => {
        if (alive) setShadowPreview([])
      })
    return () => {
      alive = false
    }
  }, [mode, observerId, activeSystem, activeBody, assetId, draftSteps])

  const effectiveShadowPreview = !assetId || draftSteps.length === 0 ? [] : shadowPreview
  const actionMetaByKind = useMemo(() => {
    const map = new Map<OrderStepActionKind, ContextualOrderAction>()
    for (const act of capabilityProfile?.contextualActions ?? []) {
      map.set(act.action, act)
    }
    return map
  }, [capabilityProfile])

  const selectedQueue = queues.find((q) => q.queueId === selectedQueueId) ?? queues[0] ?? null

  const addContextualStep = (spec: ContextualOrderAction) => {
    if (!spec.available) return
    const suggested = spec.suggestedDestinationIds ?? []
    const defaultOrigin =
      spec.action === 'SurfaceToOrbitTransfer'
        ? assetId
        : (suggested[0] ?? catalog.facilities[0]?.facilityId ?? '')
    const defaultDest =
      suggested.find((id) => id !== defaultOrigin) ??
      suggested[0] ??
      catalog.facilities[1]?.facilityId ??
      catalog.facilities[0]?.facilityId ??
      ''
    const defaultBodyDest = spec.requiresDestinationBody ? (suggested[0] ?? activeBody ?? 'moon-moon') : (activeBody ?? '')
    const defaultRecipe = spec.allowedRecipeIds?.[0] ?? catalog.recipes[0]?.recipeId ?? ''

    setDraftSteps((prev) => [
      ...prev,
      {
        action: spec.action,
        label: spec.label,
        bodyId: defaultBodyDest,
        originFacilityId: spec.requiresOriginFacility || spec.action === 'SurfaceToOrbitTransfer' ? defaultOrigin : '',
        destinationFacilityId: spec.requiresDestinationFacility ? defaultDest : spec.action === 'RunProductionBatch' ? assetId : '',
        commodityId: spec.requiresCommodity ? (catalog.commodities[0]?.id ?? 'water-ice') : '',
        quantityKg: spec.action === 'RunProductionBatch' ? 4 : spec.requiresQuantity ? 5000 : 0,
        waitDurationSeconds: spec.requiresDuration ? 1800 : 0,
        recipeId: spec.requiresRecipe ? defaultRecipe : '',
        arrivalKind: 'approach',
        targetLatitudeDegrees: '',
        targetLongitudeDegrees: '',
      },
    ])
  }

  const updateStep = (index: number, patch: Partial<DraftStep>) => {
    setDraftSteps((prev) => prev.map((s, i) => (i === index ? { ...s, ...patch } : s)))
  }

  const commitQueue = () => {
    if (!assetId || draftSteps.length === 0) return
    void onMutate(
      operationsApi.postQueue(mode, {
        instanceId,
        revision,
        observerId,
        action: 'create',
        assetId,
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
          arrivalKind: s.arrivalKind || null,
          targetLatitudeDegrees: s.targetLatitudeDegrees ? Number(s.targetLatitudeDegrees) : null,
          targetLongitudeDegrees: s.targetLongitudeDegrees ? Number(s.targetLongitudeDegrees) : null,
        })),
      }),
    )
    setDraftSteps([])
  }

  const facilityName = (id: string) => catalog.facilities.find((f) => f.facilityId === id)?.name ?? id

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
      {/* Context-Sensitive Capability-Driven Order Composer */}
      <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.6rem' }}>
        <div className="ops-row-head">
          <div>
            <div className="ops-pane-title">Contextual Capability-Driven Order Composer</div>
            <div className="muted" style={{ fontSize: '0.76rem' }}>
              Select any spacecraft, vehicle, or facility. C# resolves its physical capabilities and exposes only valid
              context-sensitive actions.
            </div>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', fontSize: '0.8rem' }}>
            <input
              type="checkbox"
              checked={repeatQueue}
              onChange={(e) => setRepeatQueue(e.target.checked)}
            />
            Repeat Queue
          </label>
        </div>

        <label className="ops-field">
          Target Entity to Command
          <select
            className="ops-select"
            value={assetId}
            onChange={(e) => {
              setAssetId(e.target.value)
              setDraftSteps([])
            }}
          >
            {catalog.assets.map((a) => (
              <option key={a.assetId} value={a.assetId}>
                {a.name} — {a.kind} ({a.bodyId ?? a.systemId})
              </option>
            ))}
            {catalog.assets.length === 0 && <option value="">No controllable entities in campaign</option>}
          </select>
        </label>

        {capError && (
          <div className="shell-error" role="alert">
            <span>{capError}</span>
          </div>
        )}

        {/* Live C# Entity Capability Profile */}
        {capabilityProfile && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
            <div
              style={{
                border: '1px solid #24455d',
                background: '#091825',
                borderRadius: '5px',
                padding: '0.55rem 0.65rem',
                display: 'flex',
                flexDirection: 'column',
                gap: '0.35rem',
              }}
            >
              <div className="ops-row-head">
                <strong style={{ fontSize: '0.88rem' }}>
                  {capabilityProfile.assetName}{' '}
                  <span className="muted">({capabilityProfile.assetKind})</span>
                </strong>
                <span className="ops-tag active">{capabilityProfile.currentStatus}</span>
              </div>
              <div style={{ display: 'flex', gap: '0.3rem', flexWrap: 'wrap' }}>
                {capabilityProfile.capabilities.length === 0 ? (
                  <span className="ops-tag">Basic Command Only</span>
                ) : (
                  capabilityProfile.capabilities.map((cap) => (
                    <span key={cap.tag} className="ops-tag" title={cap.detail}>
                      {cap.label}: {cap.detail}
                    </span>
                  ))
                )}
              </div>
            </div>

            {/* Context-Sensitive Actions derived from Actor Capabilities */}
            <div>
              <div className="muted" style={{ fontSize: '0.72rem', textTransform: 'uppercase', marginBottom: '0.3rem' }}>
                Available Contextual Actions (Click to Append Step)
              </div>
              <div
                style={{
                  display: 'grid',
                  gridTemplateColumns: 'repeat(auto-fit, minmax(210px, 1fr))',
                  gap: '0.4rem',
                }}
              >
                {capabilityProfile.contextualActions.map((act) => (
                  <button
                    key={act.action}
                    type="button"
                    disabled={!act.available}
                    className="menu-action-btn"
                    style={{
                      padding: '0.5rem 0.65rem',
                      opacity: act.available ? 1 : 0.48,
                      borderColor: act.available ? '#356a8c' : '#253441',
                    }}
                    onClick={() => addContextualStep(act)}
                  >
                    <span style={{ fontSize: '0.82rem', fontWeight: 600 }}>
                      {act.available ? '+ ' : '🔒 '}
                      {act.label}
                    </span>
                    <span className="menu-action-sub" style={{ fontSize: '0.71rem' }}>
                      {act.available ? act.description : (act.unavailableReason ?? 'Capability missing.')}
                    </span>
                  </button>
                ))}
              </div>
            </div>
          </div>
        )}

        {/* Draft Order Steps with Dynamic Parameters & Live Shadow-State Projection */}
        {draftSteps.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
            <div className="muted" style={{ fontSize: '0.72rem', textTransform: 'uppercase' }}>
              Queued Sequence ({draftSteps.length} step{draftSteps.length === 1 ? '' : 's'}) — Future Shadow State
            </div>
            {draftSteps.map((step, idx) => {
              const proj = effectiveShadowPreview[idx]
              const meta = actionMetaByKind.get(step.action)
              const allowedRecipes =
                meta?.allowedRecipeIds && meta.allowedRecipeIds.length > 0
                  ? catalog.recipes.filter((r) => meta.allowedRecipeIds!.includes(r.recipeId))
                  : catalog.recipes

              return (
                <div
                  key={idx}
                  className={`ops-step-card${
                    proj && !proj.feasible ? ' shadow-err' : proj?.warning ? ' shadow-warn' : ''
                  }`}
                >
                  <div className="ops-row-head">
                    <strong style={{ fontSize: '0.82rem' }}>
                      Step #{idx + 1}: {step.label}
                    </strong>
                    <button
                      type="button"
                      className="nav-tree-focus"
                      onClick={() => setDraftSteps((prev) => prev.filter((_, i) => i !== idx))}
                    >
                      Remove
                    </button>
                  </div>

                  <div className="ops-form-grid">
                    {meta?.requiresDestinationBody && (
                      <>
                        <label className="ops-field">
                          Destination Body / Station
                          <select
                            className="ops-select"
                            value={step.bodyId}
                            onChange={(e) => updateStep(idx, { bodyId: e.target.value })}
                          >
                            {(meta.suggestedDestinationIds ?? []).map((id) => (
                              <option key={id} value={id}>
                                {id}
                              </option>
                            ))}
                          </select>
                        </label>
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
                      </>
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
                        Destination Facility
                        <select
                          className="ops-select"
                          value={step.destinationFacilityId}
                          onChange={(e) => updateStep(idx, { destinationFacilityId: e.target.value })}
                        >
                          <option value="">(Use Coordinates Below)</option>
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

                    {meta?.requiresQuantity && (
                      <label className="ops-field">
                        {step.action === 'RunProductionBatch' ? 'Batch Count' : 'Quantity (kg)'}
                        <input
                          type="number"
                          className="ops-input"
                          value={step.quantityKg}
                          onChange={(e) => updateStep(idx, { quantityKg: Number(e.target.value) })}
                        />
                      </label>
                    )}

                    {meta?.requiresDuration && (
                      <label className="ops-field">
                        Duration (seconds)
                        <input
                          type="number"
                          className="ops-input"
                          value={step.waitDurationSeconds}
                          onChange={(e) => updateStep(idx, { waitDurationSeconds: Number(e.target.value) })}
                        />
                      </label>
                    )}
                  </div>

                  {proj && (
                    <div
                      style={{
                        fontSize: '0.75rem',
                        padding: '0.32rem 0.48rem',
                        borderRadius: '4px',
                        background: !proj.feasible ? '#33141a' : proj.warning ? '#2a200e' : '#0b2232',
                        color: !proj.feasible ? '#ff99a7' : proj.warning ? '#ffd57a' : '#9ee5ff',
                      }}
                    >
                      <strong>Shadow State:</strong> {proj.forecastSummary} · Loc: {proj.projectedLocationLabel} ·
                      Aboard: {(proj.projectedCargoMassKg / 1000).toFixed(1)} t · Est:{' '}
                      {(proj.projectedDurationSeconds / 60).toFixed(0)} min
                      {proj.warning ? ` — ⚠ ${proj.warning}` : ''}
                    </div>
                  )}
                </div>
              )
            })}

            <div style={{ display: 'flex', gap: '0.45rem', flexWrap: 'wrap' }}>
              <button
                type="button"
                className="shell-btn primary"
                disabled={busy || !assetId || draftSteps.length === 0}
                onClick={commitQueue}
              >
                Issue Order Sequence ({draftSteps.length} Step{draftSteps.length === 1 ? '' : 's'})
              </button>
              <button type="button" className="shell-btn" onClick={() => setDraftSteps([])}>
                Clear Draft
              </button>
            </div>
          </div>
        )}
      </div>

      {/* Active Queues + 3-Slot Lossless Interrupt Stack */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
        <div className="ops-pane-title">Active Asset Order Queues &amp; 3-Slot Interrupt Stack ({queues.length})</div>
        {queues.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.8rem', margin: 0 }}>
            No committed order sequences yet. Pick any entity above and click its available contextual actions to build
            one.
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
                    <div style={{ display: 'flex', gap: '0.3rem', flexWrap: 'wrap' }}>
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
                  <div style={{ display: 'flex', gap: '0.3rem', flexWrap: 'wrap' }}>
                    {q.steps.map((s, idx) => (
                      <span
                        key={s.stepId}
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
                        {idx + 1}. {s.label} ({s.state})
                      </span>
                    ))}
                  </div>
                </div>
              )
            })}
          </div>
        )}

        {selectedQueue && (
          <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
            <div className="ops-row-head">
              <strong>Interrupt Stack &amp; Conditional Rules — {selectedQueue.assetName}</strong>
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
                  Active Interrupt Stack Slot: {selectedQueue.activeInterrupt.slot}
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
                  Metric
                  <select
                    className="ops-select"
                    value={ruleMetric}
                    onChange={(e) => setRuleMetric(e.target.value as ConditionalRuleMetric)}
                  >
                    <option value="DestinationStorageFullPercent">Destination Storage Full (%)</option>
                    <option value="OriginStockLowPercent">Origin Stock Low (%)</option>
                    <option value="DestinationStockLowKg">Destination Stock Low (kg)</option>
                    <option value="CarrierBlocked">Carrier Blocked (1=true)</option>
                    <option value="DistressInSystem">Distress in System (1=true)</option>
                  </select>
                </label>
                <label className="ops-field">
                  Enter / Exit Hysteresis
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
                          diversionAction: 'HoldStandby',
                          diversionTargetId: catalog.facilities[0]?.facilityId ?? null,
                        },
                      }),
                    )
                  }
                >
                  + Attach Conditional Interrupt Rule
                </button>
              </div>
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
