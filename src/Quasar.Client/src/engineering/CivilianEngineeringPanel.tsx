import { useEffect, useState } from 'react'
import type { UniverseMode } from '../galaxy-lab/universeApi'
import {
  shellApi,
  type ComponentDesignView,
  type EngineeringStateView,
} from '../shell/shellApi'

type FamilyKey = 'ExcavationDrill' | 'FluidPump' | 'GasSeparator' | 'CargoModule' | 'PowerGenerator'

const DEFAULT_PARAMS: Record<FamilyKey, Record<string, number>> = {
  ExcavationDrill: { boreDiameterM: 1.4, drivePowerKw: 160, alloyTier: 1, automated: 0 },
  FluidPump: { impellerDiameterM: 0.6, pressureHeadBar: 30, cryoRated: 0 },
  GasSeparator: { intakeAreaM2: 12, compressorRatio: 6, cryoStage: 0 },
  CargoModule: { volumeM3: 40, alloyTier: 1, cryoInsulated: 0 },
  PowerGenerator: { generatorMode: 0, scaleMetric: 800, efficiencyPct: 22 },
}

function ParametricSchematicSvg({ family, params }: { readonly family: FamilyKey; readonly params: Record<string, number> }) {
  if (family === 'ExcavationDrill') {
    const bore = Math.max(0.4, Math.min(3.2, params.boreDiameterM ?? 1.4))
    const pwr = Math.max(40, Math.min(600, params.drivePowerKw ?? 160))
    const ti = (params.alloyTier ?? 1) >= 2
    const halfW = 14 + (bore / 3.2) * 56
    const motorH = 26 + (pwr / 600) * 34
    const stroke = ti ? '#7ce8ff' : '#d6b66f'
    return (
      <svg viewBox="0 0 240 130" style={{ width: '100%', maxWidth: 320, height: 130, background: '#07131e', borderRadius: 6, border: '1px solid #1e3548' }} aria-label="Parametric Excavation Drill cross-section">
        <rect x={120 - halfW * 0.55} y={14} width={halfW * 1.1} height={motorH} rx={4} fill="#163247" stroke={stroke} strokeWidth={1.8} />
        <rect x={120 - halfW * 0.22} y={14 + motorH} width={halfW * 0.44} height={82 - motorH} fill="#1f4660" stroke={stroke} strokeWidth={1.4} />
        <polygon points={`${120 - halfW},92 ${120 + halfW},92 ${120 + halfW * 0.65},116 ${120 - halfW * 0.65},116`} fill={ti ? '#1b4f66' : '#4a3d24'} stroke={stroke} strokeWidth={2} />
        <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Bore {bore.toFixed(2)} m</text>
        <text x={8} y={32} fill="#9ec2d8" fontSize={10}>{pwr.toFixed(0)} kW · {ti ? 'Ti-Alloy' : 'Steel'}</text>
      </svg>
    )
  }

  if (family === 'FluidPump') {
    const d = Math.max(0.2, Math.min(1.6, params.impellerDiameterM ?? 0.6))
    const cryo = (params.cryoRated ?? 0) >= 1
    const r = 18 + (d / 1.6) * 34
    const color = cryo ? '#67e8f9' : '#58c4a6'
    return (
      <svg viewBox="0 0 240 130" style={{ width: '100%', maxWidth: 320, height: 130, background: '#07131e', borderRadius: 6, border: '1px solid #1e3548' }} aria-label="Parametric Fluid Pump schematic">
        <circle cx={120} cy={66} r={r + 8} fill="#10293d" stroke={color} strokeWidth={2} />
        <circle cx={120} cy={66} r={r} fill="none" stroke={color} strokeDasharray="6 4" strokeWidth={2} />
        <rect x={120} y={66 - r - 8} width={75} height={14} fill="#173850" stroke={color} strokeWidth={1.5} />
        <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Impeller {d.toFixed(2)} m</text>
        <text x={8} y={32} fill="#9ec2d8" fontSize={10}>{(params.pressureHeadBar ?? 30).toFixed(0)} bar · {cryo ? 'Cryo' : 'Std'}</text>
      </svg>
    )
  }

  if (family === 'GasSeparator') {
    const area = Math.max(2, Math.min(45, params.intakeAreaM2 ?? 12))
    const ratio = Math.max(2, Math.min(24, params.compressorRatio ?? 6))
    const mouthH = 18 + (area / 45) * 68
    const stages = Math.max(2, Math.min(6, Math.round(ratio / 4)))
    return (
      <svg viewBox="0 0 240 130" style={{ width: '100%', maxWidth: 320, height: 130, background: '#07131e', borderRadius: 6, border: '1px solid #1e3548' }} aria-label="Parametric Gas Separator schematic">
        <polygon points={`28,${65 - mouthH / 2} 190,${65 - 12} 190,${65 + 12} 28,${65 + mouthH / 2}`} fill="#112b3f" stroke="#7dd3fc" strokeWidth={1.8} />
        {Array.from({ length: stages }, (_, idx) => {
          const x = 60 + idx * (115 / stages)
          const h = mouthH * (1 - idx / (stages + 1.5)) * 0.45
          return <line key={idx} x1={x} y1={65 - h} x2={x} y2={65 + h} stroke="#38bdf8" strokeWidth={2} />
        })}
        <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Intake {area.toFixed(0)} m² · {ratio.toFixed(0)}:1</text>
      </svg>
    )
  }

  if (family === 'CargoModule') {
    const vol = Math.max(10, Math.min(260, params.volumeM3 ?? 40))
    const ti = (params.alloyTier ?? 1) >= 2
    const w = 52 + (vol / 260) * 130
    const h = 34 + (vol / 260) * 44
    const stroke = ti ? '#67e8f9' : '#e5b85a'
    return (
      <svg viewBox="0 0 240 130" style={{ width: '100%', maxWidth: 320, height: 130, background: '#07131e', borderRadius: 6, border: '1px solid #1e3548' }} aria-label="Parametric Cargo Module schematic">
        <rect x={120 - w / 2} y={66 - h / 2} width={w} height={h} rx={8} fill="#122b3e" stroke={stroke} strokeWidth={2} />
        <line x1={120 - w * 0.25} y1={66 - h / 2} x2={120 - w * 0.25} y2={66 + h / 2} stroke={stroke} strokeWidth={1.2} />
        <line x1={120 + w * 0.25} y1={66 - h / 2} x2={120 + w * 0.25} y2={66 + h / 2} stroke={stroke} strokeWidth={1.2} />
        <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Hold {vol.toFixed(0)} m³ · {ti ? 'Ti Hull' : 'Steel'}</text>
      </svg>
    )
  }

  // PowerGenerator (SolarArray vs FissionCore)
  const isFission = (params.generatorMode ?? 0) >= 1
  const scale = Math.max(200, Math.min(4000, params.scaleMetric ?? 800))
  const span = 30 + (scale / 4000) * 74
  return (
    <svg viewBox="0 0 240 130" style={{ width: '100%', maxWidth: 320, height: 130, background: '#07131e', borderRadius: 6, border: '1px solid #1e3548' }} aria-label="Parametric Power Generator schematic">
      {isFission ? (
        <>
          <circle cx={120} cy={66} r={18} fill="#4b2e19" stroke="#f59e0b" strokeWidth={2} />
          <rect x={120 - 22 - span} y={48} width={span} height={36} fill="#3a1f1b" stroke="#fb923c" strokeWidth={1.5} />
          <rect x={120 + 22} y={48} width={span} height={36} fill="#3a1f1b" stroke="#fb923c" strokeWidth={1.5} />
          <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Fission {scale.toFixed(0)} kWth · {(params.efficiencyPct ?? 32).toFixed(0)}%</text>
        </>
      ) : (
        <>
          <rect x={112} y={54} width={16} height={24} fill="#1b3a54" stroke="#38bdf8" strokeWidth={1.6} />
          <rect x={110 - span} y={42} width={span} height={48} fill="#103652" stroke="#38bdf8" strokeWidth={1.6} />
          <rect x={130} y={42} width={span} height={48} fill="#103652" stroke="#38bdf8" strokeWidth={1.6} />
          <text x={8} y={18} fill="#9ec2d8" fontSize={10}>Solar {scale.toFixed(0)} m² · {(params.efficiencyPct ?? 22).toFixed(0)}%</text>
        </>
      )}
    </svg>
  )
}

export default function CivilianEngineeringPanel({
  mode,
  observerId,
  instanceId,
  revision,
  atTicks,
  running,
  section,
  onRevisionBump,
}: {
  readonly mode: UniverseMode
  readonly observerId: string
  readonly instanceId: string
  readonly revision: number
  readonly atTicks?: string
  readonly running: boolean
  readonly section: 'designer' | 'assembler' | 'tech'
  readonly onRevisionBump?: (nextRevision: number) => void
}) {
  const [eng, setEng] = useState<EngineeringStateView | null>(null)
  const [family, setFamily] = useState<FamilyKey>('ExcavationDrill')
  const [designName, setDesignName] = useState('Mk-2 Deep Lunar Drill')
  const [params, setParams] = useState<Record<string, number>>(DEFAULT_PARAMS.ExcavationDrill)
  const [preview, setPreview] = useState<ComponentDesignView | null>(null)
  const [facilityIdInput, setFacilityIdInput] = useState('')
  const [targetIdInput, setTargetIdInput] = useState('')
  const [assemblyKind, setAssemblyKind] = useState<'CivilianVehicle' | 'FacilityModule' | 'OrbitalFreighter'>('CivilianVehicle')
  const [assemblyName, setAssemblyName] = useState('Custom Heavy Lunar Rig')
  const [selectedDesignKey, setSelectedDesignKey] = useState('')
  const [labFacilityId, setLabFacilityId] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!instanceId) return
    const controller = new AbortController()
    void shellApi
      .getEngineeringState(mode, observerId, controller.signal)
      .then((res) => {
        if (!controller.signal.aborted) setEng(res)
      })
      .catch(() => {
        if (!controller.signal.aborted) setEng(null)
      })
    return () => controller.abort()
  }, [mode, observerId, instanceId, revision, atTicks])

  useEffect(() => {
    if (!instanceId || section !== 'designer') return
    const timer = window.setTimeout(() => {
      void shellApi
        .previewComponentDesign(mode, observerId, { family, name: designName, parameters: params })
        .then(setPreview)
        .catch(() => {})
    }, 120)
    return () => window.clearTimeout(timer)
  }, [mode, observerId, instanceId, section, family, designName, params])

  function handleFamilyChange(next: FamilyKey) {
    setFamily(next)
    setParams(DEFAULT_PARAMS[next])
    setDesignName(`Custom ${next.replace(/([A-Z])/g, ' $1').trim()}`)
  }

  async function runEng(action: () => Promise<{ state: EngineeringStateView; revision: number }>, okMsg: string) {
    setBusy(true)
    setError(null)
    setMessage(null)
    try {
      const res = await action()
      setEng(res.state)
      onRevisionBump?.(res.revision)
      setMessage(okMsg)
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Engineering action failed.')
    } finally {
      setBusy(false)
    }
  }

  const unlockedSet = new Set(eng?.unlockedTechIds ?? [])
  const researchLabs = eng?.researchLabs ?? []
  const selectedLab = labFacilityId
    ? researchLabs.find((lab) => lab.facilityId === labFacilityId)
    : researchLabs.find((lab) => !lab.busy) ?? researchLabs[0]
  const activeResearch = eng?.researchOrders.filter((order) => !order.completed) ?? []
  const techNames = new Map(eng?.technologyGraph.map((node) => [node.techId, node.name]))

  return (
    <div style={{ display: 'grid', gap: '0.65rem' }} data-testid="civilian-engineering-panel">
      {error && (
        <div className="shell-error" role="alert" style={{ fontSize: '0.8rem' }}>
          {error}
        </div>
      )}
      {message && (
        <div style={{ fontSize: '0.8rem', color: '#7be0b4' }} role="status">
          {message}
        </div>
      )}

      {/* SECTION 1: Parametric Civilian Component Designer */}
      {section === 'designer' && (
        <div className="shell-card" style={{ display: 'grid', gap: '0.6rem' }}>
          <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
            <div>
              <span className="inspector-eyebrow">One Engineering Truth · Parametric C# Evaluator</span>
              <h3 style={{ margin: '0.1rem 0 0', fontSize: '1rem' }}>Civilian Equipment Designer</h3>
            </div>
            <select
              className="shell-select"
              value={family}
              onChange={(e) => handleFamilyChange(e.target.value as FamilyKey)}
              disabled={busy}
            >
              <option value="ExcavationDrill">Excavation Drill</option>
              <option value="FluidPump">Fluid &amp; Cryo Pump</option>
              <option value="GasSeparator">Atmospheric Gas Separator</option>
              <option value="CargoModule">Modular Cargo Hold</option>
              <option value="PowerGenerator">Solar / Fission Power Generator</option>
            </select>
          </div>

          <div style={{ display: 'grid', gap: '0.75rem', gridTemplateColumns: 'repeat(auto-fit, minmax(240px, 1fr))', alignItems: 'start' }}>
            <div style={{ display: 'grid', gap: '0.45rem' }}>
              <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                <span>Design Name</span>
                <input className="shell-input" value={designName} onChange={(e) => setDesignName(e.target.value)} disabled={busy} />
              </label>

              {family === 'ExcavationDrill' && (
                <>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Bore Diameter: {(params.boreDiameterM ?? 1.4).toFixed(2)} m (0.4 – 3.2 m)</span>
                    <input type="range" min={0.4} max={3.2} step={0.1} value={params.boreDiameterM ?? 1.4} onChange={(e) => setParams({ ...params, boreDiameterM: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Drive Power: {(params.drivePowerKw ?? 160).toFixed(0)} kW (40 – 600 kW)</span>
                    <input type="range" min={40} max={600} step={20} value={params.drivePowerKw ?? 160} onChange={(e) => setParams({ ...params, drivePowerKw: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Cutter Alloy</span>
                    <select className="shell-select" value={params.alloyTier ?? 1} onChange={(e) => setParams({ ...params, alloyTier: Number(e.target.value) })}>
                      <option value={1}>Steel Alloy (Starter)</option>
                      <option value={2}>Titanium Alloy (Requires Deep Drilling)</option>
                    </select>
                  </label>
                </>
              )}

              {family === 'FluidPump' && (
                <>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Impeller Diameter: {(params.impellerDiameterM ?? 0.6).toFixed(2)} m</span>
                    <input type="range" min={0.2} max={1.6} step={0.05} value={params.impellerDiameterM ?? 0.6} onChange={(e) => setParams({ ...params, impellerDiameterM: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Pressure Head: {(params.pressureHeadBar ?? 30).toFixed(0)} bar</span>
                    <input type="range" min={5} max={120} step={5} value={params.pressureHeadBar ?? 30} onChange={(e) => setParams({ ...params, pressureHeadBar: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'inline-flex', alignItems: 'center', gap: '0.35rem', fontSize: '0.8rem' }}>
                    <input type="checkbox" checked={(params.cryoRated ?? 0) >= 1} onChange={(e) => setParams({ ...params, cryoRated: e.target.checked ? 1 : 0 })} />
                    Cryo-rated seals (Titan methane / cryo tanks)
                  </label>
                </>
              )}

              {family === 'GasSeparator' && (
                <>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Intake Area: {(params.intakeAreaM2 ?? 12).toFixed(0)} m²</span>
                    <input type="range" min={2} max={45} step={1} value={params.intakeAreaM2 ?? 12} onChange={(e) => setParams({ ...params, intakeAreaM2: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Compression Ratio: {(params.compressorRatio ?? 6).toFixed(0)}:1</span>
                    <input type="range" min={2} max={24} step={1} value={params.compressorRatio ?? 6} onChange={(e) => setParams({ ...params, compressorRatio: Number(e.target.value) })} />
                  </label>
                </>
              )}

              {family === 'CargoModule' && (
                <>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Internal Volume: {(params.volumeM3 ?? 40).toFixed(0)} m³</span>
                    <input type="range" min={10} max={260} step={5} value={params.volumeM3 ?? 40} onChange={(e) => setParams({ ...params, volumeM3: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Shell Alloy</span>
                    <select className="shell-select" value={params.alloyTier ?? 1} onChange={(e) => setParams({ ...params, alloyTier: Number(e.target.value) })}>
                      <option value={1}>Steel Shell</option>
                      <option value={2}>Titanium Composite (Requires Heavy Cargo Frames)</option>
                    </select>
                  </label>
                </>
              )}

              {family === 'PowerGenerator' && (
                <>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Generator Type</span>
                    <select className="shell-select" value={params.generatorMode ?? 0} onChange={(e) => setParams({ ...params, generatorMode: Number(e.target.value) })}>
                      <option value={0}>Solar Photovoltaic Array</option>
                      <option value={1}>Compact Fission Core + Radiators</option>
                    </select>
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>{(params.generatorMode ?? 0) >= 1 ? 'Thermal Power (kWth)' : 'Collector Area (m²)'}: {(params.scaleMetric ?? 800).toFixed(0)}</span>
                    <input type="range" min={200} max={4000} step={100} value={params.scaleMetric ?? 800} onChange={(e) => setParams({ ...params, scaleMetric: Number(e.target.value) })} />
                  </label>
                  <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.8rem' }}>
                    <span>Conversion Efficiency: {(params.efficiencyPct ?? 22).toFixed(0)}%</span>
                    <input type="range" min={16} max={38} step={1} value={params.efficiencyPct ?? 22} onChange={(e) => setParams({ ...params, efficiencyPct: Number(e.target.value) })} />
                  </label>
                </>
              )}

              <button
                type="button"
                className="shell-btn shell-btn-primary"
                disabled={busy || running || !instanceId || (preview?.validationIssues.length ?? 0) > 0}
                onClick={() =>
                  void runEng(
                    () =>
                      shellApi.saveComponentDesign(mode, observerId, {
                        instanceId,
                        revision,
                        family,
                        name: designName,
                        parameters: params,
                        requireValidated: true,
                      }),
                    `Saved validated design '${designName}'.`,
                  )
                }
              >
                Validate &amp; Save Revision
              </button>
            </div>

            <div style={{ display: 'grid', gap: '0.5rem' }}>
              <ParametricSchematicSvg family={family} params={params} />
              {preview && (
                <>
                  {preview.validationIssues.length > 0 && (
                    <div className="shell-error" style={{ fontSize: '0.78rem' }}>
                      {preview.validationIssues.join(' ')}
                    </div>
                  )}
                  <div style={{ fontSize: '0.78rem', display: 'grid', gap: '0.2rem' }}>
                    <strong>Bill of Materials ({preview.manufacturingWorkHours} wh):</strong>
                    <span className="muted">
                      {preview.billOfMaterials.map((b) => `${b.commodityId}: ${b.massKg.toLocaleString()} kg`).join(' · ')}
                    </span>
                  </div>
                  {preview.explanations.map((ex) => (
                    <div key={ex.topic} style={{ padding: '0.45rem 0.55rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.7)', fontSize: '0.76rem', display: 'grid', gap: '0.15rem' }}>
                      <strong>{ex.topic}</strong>
                      <span className="muted">{ex.whatItIs}</span>
                      <span className="muted">{ex.whyItMatters}</span>
                      <span style={{ color: '#7be0b4' }}>{ex.systemImpact}</span>
                    </div>
                  ))}
                </>
              )}
            </div>
          </div>

          {/* Saved Designs & Manufacturing / Installation */}
          {eng && eng.componentDesigns.length > 0 && (
            <div style={{ display: 'grid', gap: '0.4rem', borderTop: '1px solid #1e3548', paddingTop: '0.5rem' }}>
              <span className="inspector-eyebrow">Persisted Design Catalog ({eng.componentDesigns.length} revisions)</span>
              <div style={{ display: 'grid', gap: '0.35rem', gridTemplateColumns: 'repeat(auto-fit, minmax(170px, 1fr))' }}>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Manufacturing Facility ID</span>
                  <input className="shell-input" placeholder="surface-..." value={facilityIdInput} onChange={(e) => setFacilityIdInput(e.target.value)} />
                </label>
                <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                  <span>Install Target ID (Extractor / Facility / Carrier)</span>
                  <input className="shell-input" placeholder="surface-..." value={targetIdInput} onChange={(e) => setTargetIdInput(e.target.value)} />
                </label>
              </div>
              {eng.componentDesigns.map((d) => (
                <div key={`${d.designId}@${d.revision}`} className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.6)', fontSize: '0.78rem' }}>
                  <span>
                    <strong>{d.name}</strong> ({d.designId} rev {d.revision} · {d.family})
                  </span>
                  <button
                    type="button"
                    className="shell-btn"
                    disabled={busy || running || !facilityIdInput}
                    onClick={() =>
                      void runEng(
                        () =>
                          shellApi.manufactureComponentDesign(mode, observerId, {
                            instanceId,
                            revision,
                            facilityId: facilityIdInput.trim(),
                            designId: d.designId,
                            designRevision: d.revision,
                          }),
                        `Manufactured ${d.name} rev ${d.revision}.`,
                      )
                    }
                  >
                    Manufacture
                  </button>
                </div>
              ))}
              {eng.manufacturedHardware.length > 0 && (
                <div style={{ display: 'grid', gap: '0.25rem' }}>
                  <span className="inspector-eyebrow">Manufactured Hardware ({eng.manufacturedHardware.length})</span>
                  {eng.manufacturedHardware.map((hw) => (
                    <div key={hw.itemId} className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem', padding: '0.3rem 0.45rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.45)', fontSize: '0.78rem' }}>
                      <span>
                        <strong>{hw.designName}</strong> rev {hw.revision} · {hw.installedOnId ? `Installed on ${hw.installedOnId}` : `In stock at ${hw.facilityId}`}
                      </span>
                      {!hw.installedOnId && (
                        <button
                          type="button"
                          className="shell-btn shell-btn-primary"
                          disabled={busy || running || !targetIdInput}
                          onClick={() =>
                            void runEng(
                              () =>
                                shellApi.installManufacturedHardware(mode, observerId, {
                                  instanceId,
                                  revision,
                                  hardwareItemId: hw.itemId,
                                  targetId: targetIdInput.trim(),
                                }),
                              `Installed ${hw.designName} rev ${hw.revision} on ${targetIdInput.trim()}.`,
                            )
                          }
                        >
                          Install
                        </button>
                      )}
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}
        </div>
      )}

      {/* SECTION 2: Component-Up Vehicle, Ship & Facility Assembler */}
      {section === 'assembler' && (
        <div className="shell-card" style={{ display: 'grid', gap: '0.55rem' }}>
          <div>
            <span className="inspector-eyebrow">Component-Up Blueprints</span>
            <h3 style={{ margin: '0.1rem 0 0', fontSize: '1rem' }}>Vehicle, Freighter &amp; Facility Assembler</h3>
          </div>
          {eng && eng.componentDesigns.length > 0 ? (
            <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))' }}>
              <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                <span>Assembly Kind</span>
                <select className="shell-select" value={assemblyKind} onChange={(e) => setAssemblyKind(e.target.value as 'CivilianVehicle' | 'FacilityModule' | 'OrbitalFreighter')}>
                  <option value="CivilianVehicle">Civilian Vehicle</option>
                  <option value="FacilityModule">Facility Equipment Assembly</option>
                  <option value="OrbitalFreighter">Orbital Freighter</option>
                </select>
              </label>
              <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                <span>Assembly Name</span>
                <input className="shell-input" value={assemblyName} onChange={(e) => setAssemblyName(e.target.value)} />
              </label>
              <label style={{ display: 'grid', gap: '0.15rem', fontSize: '0.78rem' }}>
                <span>Primary Component</span>
                <select className="shell-select" value={selectedDesignKey || `${eng.componentDesigns[0].designId}@${eng.componentDesigns[0].revision}`} onChange={(e) => setSelectedDesignKey(e.target.value)}>
                  {eng.componentDesigns.map((d) => (
                    <option key={`${d.designId}@${d.revision}`} value={`${d.designId}@${d.revision}`}>
                      {d.name} (rev {d.revision} · {d.family})
                    </option>
                  ))}
                </select>
              </label>
            </div>
          ) : (
            <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
              Validate and save at least one component design first to compose custom vehicles, ships, or facility assemblies.
            </p>
          )}
          {eng && eng.componentDesigns.length > 0 && (
            <button
              type="button"
              className="shell-btn shell-btn-primary"
              disabled={busy || running}
              onClick={() => {
                const key = selectedDesignKey || `${eng.componentDesigns[0].designId}@${eng.componentDesigns[0].revision}`
                const [dId, revStr] = key.split('@')
                void runEng(
                  () =>
                    shellApi.saveAssemblyDesign(mode, observerId, {
                      instanceId,
                      revision,
                      kind: assemblyKind,
                      name: assemblyName,
                      components: [{ slotName: 'Primary', designId: dId, revision: Number(revStr) || 1 }],
                    }),
                  `Saved assembly blueprint '${assemblyName}'.`,
                )
              }}
            >
              Save Assembly Blueprint
            </button>
          )}
          {eng && eng.assemblyDesigns.length > 0 && (
            <div style={{ display: 'grid', gap: '0.3rem' }}>
              {eng.assemblyDesigns.map((a) => (
                <div key={`${a.assemblyId}@${a.revision}`} className="muted" style={{ fontSize: '0.78rem', padding: '0.4rem 0.5rem', borderRadius: 4, background: 'rgba(13, 30, 44, 0.65)' }}>
                  <strong>{a.name}</strong> ({a.kind} rev {a.revision}) · Dry {(a.dryMassKg / 1000).toFixed(1)} t · Payload {(a.payloadCapacityKg / 1000).toFixed(1)} t · Power {a.powerBalanceKw.toFixed(0)} kW · {a.primaryPerformanceValue} {a.primaryPerformanceUnit}
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {/* SECTION 3: Compact 14-Node Technology Graph */}
      {section === 'tech' && eng && (
        <div className="shell-card" style={{ display: 'grid', gap: '0.6rem' }}>
          <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
            <div>
              <span className="inspector-eyebrow">Civilian Industrialization Tech Graph (14 Nodes · 4 Tiers)</span>
              <h3 style={{ margin: '0.1rem 0 0', fontSize: '1rem' }}>
                Unlocked: {eng.unlockedTechIds.length} / {eng.technologyGraph.length}
              </h3>
            </div>
            <label style={{ display: 'grid', gap: '0.25rem', fontSize: '0.78rem', minWidth: 0 }}>
              <span>Research Lab</span>
              <select
                className="shell-select"
                style={{ minHeight: 44 }}
                value={selectedLab?.facilityId ?? ''}
                disabled={researchLabs.length === 0}
                onChange={(e) => setLabFacilityId(e.target.value)}
              >
                <option value="" disabled>{researchLabs.length ? 'Choose a lab' : 'No operational labs'}</option>
                {researchLabs.map((lab) => (
                  <option key={lab.facilityId} value={lab.facilityId}>
                    {lab.name}{lab.busy ? ' (Busy)' : ''}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {researchLabs.length === 0 && (
            <span className="muted">Build or enable a Research Lab at a facility to start research.</span>
          )}
          {selectedLab?.busy && (
            <span className="muted">This lab is already researching a technology.</span>
          )}
          {running && (
            <span className="muted">Pause the game to start research.</span>
          )}

          {activeResearch.length > 0 && (
            <div style={{ display: 'grid', gap: '0.25rem' }}>
              <span className="inspector-eyebrow">Active Research</span>
              {activeResearch.map((order) => {
                const lab = researchLabs.find((site) => site.facilityId === order.labFacilityId)
                return (
                  <div key={order.orderId} style={{ fontSize: '0.78rem', padding: '0.35rem 0.5rem', borderRadius: 4, background: 'rgba(18, 49, 68, 0.7)' }}>
                    <strong>{techNames.get(order.techId) ?? order.techId}</strong>
                    {lab && ` · ${lab.name}`} · {order.completedPoints.toFixed(1)} / {order.requiredPoints} RP
                    {' '}({order.ratePointsPerHour} RP/hr) · {((order.requiredPoints - order.completedPoints) / order.ratePointsPerHour).toFixed(1)} h left
                  </div>
                )
              })}
            </div>
          )}

          {[1, 2, 3, 4].map((tier) => (
            <div key={tier} style={{ display: 'grid', gap: '0.35rem' }}>
              <span className="inspector-eyebrow">Tier {tier}</span>
              <div style={{ display: 'grid', gap: '0.4rem', gridTemplateColumns: 'repeat(auto-fit, minmax(220px, 1fr))' }}>
                {eng.technologyGraph.filter((n) => n.tier === tier).map((node) => {
                  const isUnlocked = unlockedSet.has(node.techId)
                  const missingPrereqs = node.prerequisiteTechIds.filter((id) => !unlockedSet.has(id))
                  const prereqsMet = missingPrereqs.length === 0
                  const inProgress = activeResearch.some((order) =>
                    order.techId === node.techId && order.observerId === (mode === 'omniscient' ? 'civ-sol' : observerId))
                  return (
                    <div
                      key={node.techId}
                      style={{
                        padding: '0.45rem 0.55rem',
                        borderRadius: 5,
                        border: `1px solid ${isUnlocked ? '#2b8a6e' : prereqsMet ? '#2b5876' : '#1b2b3a'}`,
                        background: isUnlocked ? 'rgba(17, 56, 48, 0.55)' : 'rgba(11, 24, 36, 0.7)',
                        display: 'grid',
                        gap: '0.25rem',
                        fontSize: '0.78rem',
                      }}
                    >
                      <div className="shell-row" style={{ gap: '0.3rem' }}>
                        <strong>{node.name}</strong>
                        <span className="shell-pill">{isUnlocked ? 'Unlocked' : `${node.researchPointsRequired} RP`}</span>
                      </div>
                      <span className="muted">{node.summary}</span>
                      <span className="muted" style={{ fontSize: '0.73rem' }}>Unlocks: {node.unlocks.join(' · ')}</span>
                      {!isUnlocked && !prereqsMet && (
                        <span className="muted">Requires {missingPrereqs.map((id) => techNames.get(id) ?? id).join(', ')}</span>
                      )}
                      {!isUnlocked && prereqsMet && (
                        <button
                          type="button"
                          className="shell-btn"
                          disabled={busy || running || !selectedLab || selectedLab.busy || inProgress}
                          onClick={() => {
                            if (!selectedLab) return
                            setLabFacilityId(selectedLab.facilityId)
                            void runEng(
                              () => shellApi.startTechnologyResearch(mode, observerId, {
                                instanceId,
                                revision,
                                labFacilityId: selectedLab.facilityId,
                                techId: node.techId,
                              }),
                              `Started researching '${node.name}'.`,
                            )
                          }}
                        >
                          {inProgress ? 'Research in progress' : 'Start Research'}
                        </button>
                      )}
                    </div>
                  )
                })}
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  )
}
