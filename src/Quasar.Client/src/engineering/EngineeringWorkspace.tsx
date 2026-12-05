import { lazy, Suspense } from 'react'
import type { LabObject } from '../lab.ts'
import type { MapSystemData } from '../map-multiscale/mapDataTypes.ts'
import type { CampaignFamily } from '../map-multiscale/types.ts'
import type { EngineeringTab } from '../shell/routing.ts'

const TorchDesigner = lazy(() => import('../torch-designer/TorchDesigner.tsx'))

export type EngineeringWorkspaceProps = {
  readonly family: CampaignFamily | null
  readonly activeTab: EngineeringTab
  readonly activeSystem: MapSystemData | null
  readonly legacyShips: readonly LabObject[]
  readonly onTabChange: (tab: EngineeringTab) => void
  readonly onBackToMap?: () => void
}

export default function EngineeringWorkspace({
  family,
  activeTab,
  activeSystem,
  legacyShips,
  onTabChange,
  onBackToMap,
}: EngineeringWorkspaceProps) {
  const seededShips =
    family === 'seeded' && activeSystem
      ? activeSystem.objects.filter((o) => o.kind === 'spacecraft')
      : []

  return (
    <div className="shell-page">
      <div className="shell-card">
        <div className="shell-row">
          <div>
            <span className="inspector-eyebrow">Engineering</span>
            <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>
              {activeTab === 'components' ? 'Component Designer' : 'Ship Designer'}
            </h2>
          </div>
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.45rem', alignItems: 'center' }}>
            <div className="ms-segmented" role="tablist" aria-label="Engineering workspaces">
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'components'}
                className={activeTab === 'components' ? 'active' : ''}
                onClick={() => onTabChange('components')}
              >
                Component Designer
              </button>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'ships'}
                className={activeTab === 'ships' ? 'active' : ''}
                onClick={() => onTabChange('ships')}
              >
                Ship Designer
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

      {activeTab === 'components' ? (
        <>
          <div className="shell-card">
            <div className="shell-row">
              <strong>Component Library · Propulsion</strong>
              <span className="shell-badge">Fusion Torch (Active Prototype)</span>
            </div>
            <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
              Tune jet power, exhaust speed, and magnetic nozzle geometry with authoritative C# test burns.
              {family === 'seeded'
                ? ' Live ship refit currently applies to Pathfinder in Legacy Solar System campaigns; design previews and test burns work in any mode.'
                : ' Validated drafts can be fitted directly to Pathfinder while paused.'}
            </p>
          </div>
          <Suspense fallback={<div className="shell-card">Loading Fusion Torch Designer…</div>}>
            <TorchDesigner embedded />
          </Suspense>
        </>
      ) : (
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
                            onClick={() => onTabChange('components')}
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
                    <td>{ship.name}</td>
                    <td>{activeSystem?.displayName ?? '—'}</td>
                    <td>Active orbital scout (read-only)</td>
                  </tr>
                ))}
              </tbody>
            </table>
          ) : (
            <p className="muted" style={{ margin: 0 }}>
              Open or create a campaign to inspect its active vessels.
            </p>
          )}

          <div className="shell-notice" style={{ marginTop: '0.5rem' }}>
            <span>
              <strong>Engineering scope note:</strong> Persisted custom hull assembly, multi-component design
              libraries, reactor/thermal budgets, and non-torch propulsion editors require a dedicated backend
              engineering milestone before editing controls are enabled.
            </span>
          </div>
        </div>
      )}
    </div>
  )
}
