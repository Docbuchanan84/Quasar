import { useEffect, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import {
  operationsApi,
  type AssetOrderQueue,
  type ConditionalRuleMetric,
  type OperationsCatalogSnapshot,
  type OrderStepActionKind,
  type OrderStepShadowProjection,
} from './operationsApi.ts'

type DraftStep = {
  readonly action: OrderStepActionKind
  readonly label: string
  readonly originFacilityId: string
  readonly destinationFacilityId: string
  readonly commodityId: string
  readonly quantityKg: number
  readonly waitDurationSeconds: number
  readonly recipeId: string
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
  const [repeatQueue, setRepeatQueue] = useState(true)
  const [draftSteps, setDraftSteps] = useState<readonly DraftStep[]>([
    {
      action: 'HaulCommodity',
      label: 'Haul Commodity Leg',
      originFacilityId: catalog.facilities[0]?.facilityId ?? '',
      destinationFacilityId: catalog.facilities[1]?.facilityId ?? catalog.facilities[0]?.facilityId ?? '',
      commodityId: catalog.commodities[0]?.id ?? 'water-ice',
      quantityKg: 6000,
      waitDurationSeconds: 1800,
      recipeId: catalog.recipes[0]?.recipeId ?? '',
    },
    {
      action: 'RefuelAndService',
      label: 'Recharge & Service',
      originFacilityId: '',
      destinationFacilityId: catalog.facilities[0]?.facilityId ?? '',
      commodityId: '',
      quantityKg: 0,
      waitDurationSeconds: 1200,
      recipeId: '',
    },
  ])
  const [shadowPreview, setShadowPreview] = useState<readonly OrderStepShadowProjection[]>([])
  const [divertReason, setDivertReason] = useState('Emergency coolant inspection')
  const [ruleName, setRuleName] = useState('Divert when Destination Full (>90%)')
  const [ruleMetric, setRuleMetric] = useState<ConditionalRuleMetric>('DestinationStorageFullPercent')
  const [ruleEnter, setRuleEnter] = useState(90)
  const [ruleExit, setRuleExit] = useState(70)
  const [ruleCooldown, setRuleCooldown] = useState(3600)

  const selectedAsset = catalog.assets.find((a) => a.assetId === assetId)
  const activeSystem = selectedAsset?.systemId ?? defaultSystemId
  const activeBody = selectedAsset?.bodyId ?? defaultBodyId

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
          bodyId: activeBody,
          originFacilityId: s.originFacilityId || null,
          destinationFacilityId: s.destinationFacilityId || null,
          commodityId: s.commodityId || null,
          quantityKg: s.quantityKg,
          waitDurationSeconds: s.waitDurationSeconds,
          recipeId: s.recipeId || null,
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

  const selectedQueue = queues.find((q) => q.queueId === selectedQueueId) ?? queues[0] ?? null

  const addDraftStep = (action: OrderStepActionKind) => {
    setDraftSteps((prev) => [
      ...prev,
      {
        action,
        label: action.replace(/([a-z])([A-Z])/g, '$1 $2'),
        originFacilityId: catalog.facilities[0]?.facilityId ?? '',
        destinationFacilityId: catalog.facilities[1]?.facilityId ?? catalog.facilities[0]?.facilityId ?? '',
        commodityId: catalog.commodities[0]?.id ?? 'water-ice',
        quantityKg: action === 'HaulCommodity' || action === 'LoadCargo' ? 5000 : 0,
        waitDurationSeconds: 1800,
        recipeId: catalog.recipes[0]?.recipeId ?? '',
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
          bodyId: activeBody,
          originFacilityId: s.originFacilityId || null,
          destinationFacilityId: s.destinationFacilityId || null,
          commodityId: s.commodityId || null,
          quantityKg: s.quantityKg,
          waitDurationSeconds: s.waitDurationSeconds,
          recipeId: s.recipeId || null,
        })),
      }),
    )
  }

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
      {/* Active Queues + Interrupt Stack Controls */}
      <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
        <div className="ops-pane-title">Active Asset Order Queues &amp; 3-Slot Interrupt Stack</div>
        {queues.length === 0 ? (
          <p className="muted" style={{ fontSize: '0.8rem', margin: 0 }}>
            No active asset order queues yet. Build one below with live Shadow-State projection!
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
              <strong>
                Interrupt Stack &amp; Conditional Rules — {selectedQueue.assetName}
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
                  Active Interrupt Stack Slot: {selectedQueue.activeInterrupt.slot}
                </strong>
                <div style={{ fontSize: '0.78rem' }}>
                  Reason: {selectedQueue.activeInterrupt.reason} — Original Step #
                  {selectedQueue.activeInterrupt.resumeStepIndex + 1} is preserved at its Return Anchor and will
                  resume automatically when the diversion clears.
                </div>
              </div>
            ) : (
              <div className="ops-form-grid">
                <label className="ops-field">
                  Test Diversion Reason
                  <input
                    className="ops-input"
                    value={divertReason}
                    onChange={(e) => setDivertReason(e.target.value)}
                  />
                </label>
              </div>
            )}

            {/* Hysteresis Conditional Rules */}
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
                    {r.metric} · Enter: {r.enterThreshold} / Exit: {r.exitThreshold} · Cooldown: {r.cooldownSeconds}s
                    → {r.diversionAction}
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

      {/* New Aurora Queue Composer with Live Shadow-State Projection */}
      <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
        <div className="ops-row-head">
          <div>
            <div className="ops-pane-title">Aurora Order Queue Builder (Future Shadow-State Preview)</div>
            <div className="muted" style={{ fontSize: '0.75rem' }}>
              Each step projects the asset&apos;s anticipated location, cargo hold mass, and ETA before committing.
            </div>
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: '0.35rem', fontSize: '0.8rem' }}>
            <input
              type="checkbox"
              checked={repeatQueue}
              onChange={(e) => setRepeatQueue(e.target.checked)}
            />
            Repeat / Cycle Queue
          </label>
        </div>

        <div className="ops-form-grid">
          <label className="ops-field">
            Commanded Asset
            <select className="ops-select" value={assetId} onChange={(e) => setAssetId(e.target.value)}>
              {catalog.assets.map((a) => (
                <option key={a.assetId} value={a.assetId}>
                  {a.name} ({a.kind} · {a.bodyId ?? a.systemId})
                </option>
              ))}
              {catalog.assets.length === 0 && <option value="">No assets available</option>}
            </select>
          </label>
          <div className="ops-field">
            <span>Add Order Step</span>
            <div style={{ display: 'flex', gap: '0.3rem', flexWrap: 'wrap' }}>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('HaulCommodity')}>
                + Haul
              </button>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('LoadCargo')}>
                + Load
              </button>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('UnloadCargo')}>
                + Unload
              </button>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('RefuelAndService')}>
                + Service
              </button>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('SurveyBody')}>
                + Survey
              </button>
              <button type="button" className="shell-btn" onClick={() => addDraftStep('WaitDuration')}>
                + Wait
              </button>
            </div>
          </div>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
          {draftSteps.map((step, idx) => {
            const proj = effectiveShadowPreview[idx]
            return (
              <div
                key={idx}
                className={`ops-step-card${
                  proj && !proj.feasible ? ' shadow-err' : proj?.warning ? ' shadow-warn' : ''
                }`}
              >
                <div className="ops-row-head">
                  <strong style={{ fontSize: '0.82rem' }}>
                    Step #{idx + 1}: {step.action}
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
                  <label className="ops-field">
                    Label
                    <input
                      className="ops-input"
                      value={step.label}
                      onChange={(e) => updateStep(idx, { label: e.target.value })}
                    />
                  </label>
                  {(step.action === 'HaulCommodity' || step.action === 'LoadCargo') && (
                    <label className="ops-field">
                      Origin Facility
                      <select
                        className="ops-select"
                        value={step.originFacilityId}
                        onChange={(e) => updateStep(idx, { originFacilityId: e.target.value })}
                      >
                        <option value="">(Current Location)</option>
                        {catalog.facilities.map((f) => (
                          <option key={f.facilityId} value={f.facilityId}>
                            {f.name} ({f.bodyId})
                          </option>
                        ))}
                      </select>
                    </label>
                  )}
                  {(step.action === 'HaulCommodity' ||
                    step.action === 'UnloadCargo' ||
                    step.action === 'RefuelAndService') && (
                    <label className="ops-field">
                      Destination Facility
                      <select
                        className="ops-select"
                        value={step.destinationFacilityId}
                        onChange={(e) => updateStep(idx, { destinationFacilityId: e.target.value })}
                      >
                        <option value="">(Current Location)</option>
                        {catalog.facilities.map((f) => (
                          <option key={f.facilityId} value={f.facilityId}>
                            {f.name} ({f.bodyId})
                          </option>
                        ))}
                      </select>
                    </label>
                  )}
                  {(step.action === 'HaulCommodity' ||
                    step.action === 'LoadCargo' ||
                    step.action === 'UnloadCargo') && (
                    <>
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
                      <label className="ops-field">
                        Quantity (kg)
                        <input
                          type="number"
                          className="ops-input"
                          value={step.quantityKg}
                          onChange={(e) => updateStep(idx, { quantityKg: Number(e.target.value) })}
                        />
                      </label>
                    </>
                  )}
                  {(step.action === 'WaitDuration' || step.action === 'RefuelAndService') && (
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
        </div>

        <div style={{ display: 'flex', gap: '0.45rem', flexWrap: 'wrap' }}>
          <button
            type="button"
            className="shell-btn primary"
            disabled={busy || !assetId || draftSteps.length === 0}
            onClick={commitQueue}
          >
            Commit Order Queue ({draftSteps.length} Steps)
          </button>
        </div>
      </div>
    </div>
  )
}
