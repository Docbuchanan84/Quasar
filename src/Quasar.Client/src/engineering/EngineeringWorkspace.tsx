import { lazy, Suspense, useState } from 'react'
import type { LabObject } from '../lab.ts'
import type { MapSystemData } from '../map-multiscale/mapDataTypes.ts'
import type { CampaignFamily } from '../map-multiscale/types.ts'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import type { EngineeringTab } from '../shell/routing.ts'
import CivilianEngineeringPanel from './CivilianEngineeringPanel.tsx'

const TorchDesigner = lazy(() => import('../torch-designer/TorchDesigner.tsx'))

export type EngineeringWorkspaceProps = {
  readonly family: CampaignFamily | null
  readonly activeTab: EngineeringTab
  readonly activeSystem: MapSystemData | null
  readonly legacyShips: readonly LabObject[]
  readonly seededInstanceId?: string
  readonly seededRevision?: number
  readonly seededAtTicks?: string
  readonly seededRunning?: boolean
  readonly observerMode?: UniverseMode
  readonly observerId?: string
  readonly onSeededRevisionBump?: (nextRevision: number) => void
  readonly onTabChange: (tab: EngineeringTab) => void
  readonly onBackToMap?: () => void
}

export default function EngineeringWorkspace({
  family,
  activeTab,
  activeSystem,
  legacyShips,
  seededInstanceId = '',
  seededRevision = 0,
  seededAtTicks,
  seededRunning = false,
  observerMode = 'civilization',
  observerId = 'civ-sol',
  onSeededRevisionBump,
  onTabChange,
  onBackToMap,
}: EngineeringWorkspaceProps) {
  const [subMode, setSubMode] = useState<'civilian' | 'torch' | 'tech'>('civilian')
  const seededShips =
    family === 'seeded' && activeSystem
      ? activeSystem.objects.filter((o) => o.kind === 'spacecraft')
      : []

  return (
    <div className="shell-page">
      <div className="shell-card">
        <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.45rem' }}>
          <div>
            <span className="inspector-eyebrow">Engineering &amp; Research</span>
            <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>
              {activeTab === 'components'
                ? subMode === 'tech'
                  ? 'Technology Graph'
                  : subMode === 'torch'
                    ? 'Fusion Torch Designer'
                    : 'Civilian Component Designer'
                : 'Vehicle, Ship & Facility Assembler'}
            </h2>
          </div>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.45rem', alignItems: 'center' }}>
            <div className="ms-segmented" role="tablist" aria-label="Engineering workspaces">
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'components' && subMode === 'civilian'}
                className={activeTab === 'components' && subMode === 'civilian' ? 'active' : ''}
                onClick={() => {
                  setSubMode('civilian')
                  onTabChange('components')
                }}
              >
                Civilian Components
              </button>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'components' && subMode === 'torch'}
                className={activeTab === 'components' && subMode === 'torch' ? 'active' : ''}
                onClick={() => {
                  setSubMode('torch')
                  onTabChange('components')
                }}
              >
                Fusion Torch
              </button>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'ships'}
                className={activeTab === 'ships' ? 'active' : ''}
                onClick={() => onTabChange('ships')}
              >
                Assembler &amp; Fleet
              </button>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'components' && subMode === 'tech'}
                className={activeTab === 'components' && subMode === 'tech' ? 'active' : ''}
                onClick={() => {
                  setSubMode('tech')
                  onTabChange('components')
                }}
              >
                Tech Graph
              </button>
            </div>
            {onBackToMap && (
              <button type="button" className="shell-btn" onClick={onBackToMap}>
                ← Back to Map
              </button>
            )}
          </div>
        </div>
      </div>

      {activeTab === 'components' && subMode === 'civilian' && family === 'seeded' && seededInstanceId && (
        <CivilianEngineeringPanel
          mode={observerMode}
          observerId={observerId}
          instanceId={seededInstanceId}
          revision={seededRevision}
          atTicks={seededAtTicks}
          running={seededRunning}
          section="designer"
          onRevisionBump={onSeededRevisionBump}
        />
      )}

      {activeTab === 'components' && subMode === 'tech' && family === 'seeded' && seededInstanceId && (
        <CivilianEngineeringPanel
          mode={observerMode}
          observerId={observerId}
          instanceId={seededInstanceId}
          revision={seededRevision}
          atTicks={seededAtTicks}
          running={seededRunning}
          section="tech"
          onRevisionBump={onSeededRevisionBump}
        />
      )}

      {activeTab === 'components' && (subMode === 'torch' || family !== 'seeded' || !seededInstanceId) && (
        <>
          <div className="shell-card">
            <div className="shell-row">
              <strong>Component Library · Propulsion</strong>
              <span className="shell-badge">Fusion Torch (Unified Seeded &amp; Legacy)</span>
            </div>
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              Tune jet power, exhaust speed, and magnetic nozzle geometry with authoritative C# test burns.
              {family === 'seeded'
                ? ' Validated designs can be fitted onto coasting powered Seeded spacecraft via /api/universe/engineering/torch/refit.'
                : ' Validated drafts can be fitted directly to Pathfinder while paused.'}
            </p>
          </div>
          <Suspense fallback={<div className="shell-card">Loading Fusion Torch Designer…</div>}>
            <TorchDesigner embedded />
          </Suspense>
        </>
      )}

      {activeTab === 'ships' && (
        <>
          {family === 'seeded' && seededInstanceId && (
            <CivilianEngineeringPanel
              mode={observerMode}
              observerId={observerId}
              instanceId={seededInstanceId}
              revision={seededRevision}
              atTicks={seededAtTicks}
              running={seededRunning}
              section="assembler"
              onRevisionBump={onSeededRevisionBump}
            />
          )}
          <div className="shell-card">
            <h3 style={{ margin: 0 }}>Active Campaign Vessel Classes</h3>
            {family === 'legacy' && legacyShips.length > 0 ? (
              <table className="shell-table">
                <thead>
                  <tr>
                    <th>Vessel</th>
                    <th>Propulsion</th>
                    <th>Dry / Wet Mass</th>
                    <th>Performance</th>
                    <th>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {legacyShips.map((ship) => {
                    const p = ship.shipStatus?.propulsion
                    const ed = ship.shipStatus?.electricDrive
                    return (
                      <tr key={ship.id}>
                        <td>
                          <strong>{ship.name}</strong>
                        </td>
                        <td>
                          {ed
                            ? `Fission-Electric (${ed.electricalPowerMw} MW)`
                            : p
                              ? 'Fusion Torch'
                              : 'Solar Sail'}
                        </td>
                        <td>
                          {p
                            ? `${(p.dryMassKg / 1000).toFixed(1)} t / ${(p.wetMassKg / 1000).toFixed(1)} t`
                            : '—'}
                        </td>
                        <td>
                          {p
                            ? `Δv ${(p.theoreticalDeltaVMPerSecond / 1000).toFixed(1)} km/s · a₀ ${p.initialAccelerationMPerSecond2.toFixed(3)} m/s²`
                            : 'Solar radiation pressure'}
                        </td>
                        <td>
                          {ship.id === 'ship-pathfinder' ? (
                            <button
                              type="button"
                              className="shell-btn primary"
                              onClick={() => {
                                setSubMode('torch')
                                onTabChange('components')
                              }}
                            >
                              Edit Torch
                            </button>
                          ) : (
                            <span className="muted" style={{ fontSize: '0.76rem' }}>
                              Read-only class
                            </span>
                          )}
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            ) : family === 'seeded' && seededShips.length > 0 ? (
              <table className="shell-table">
                <thead>
                  <tr>
                    <th>Vessel</th>
                    <th>System</th>
                    <th>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {seededShips.map((ship) => (
                    <tr key={ship.localId}>
                      <td><strong>{ship.name}</strong> ({ship.localId})</td>
                      <td>{activeSystem?.displayName ?? 'Active System'}</td>
                      <td>Operational</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ) : (
              <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
                Load or focus a system to inspect active vessels.
              </p>
            )}
          </div>
        </>
      )}
    </div>
  )
}
