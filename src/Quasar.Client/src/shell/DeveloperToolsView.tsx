import type {
  GalaxySystemSummary,
  UniverseMode,
  UniverseStatus,
} from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily } from '../map-multiscale/types.ts'

export type DeveloperToolsViewProps = {
  readonly family: CampaignFamily | null
  readonly seededStatus: UniverseStatus | null
  readonly seededSystems: readonly GalaxySystemSummary[]
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly busy: boolean
  readonly legacyCanRefuel: boolean
  readonly onObserverModeChange: (mode: UniverseMode) => void
  readonly onActivateSystem: (sys: GalaxySystemSummary) => void
  readonly onDeactivateSystem: (systemId: string) => void
  readonly onRecordSurvey: (sys: GalaxySystemSummary, level: 'detected' | 'visited' | 'surveyed') => void
  readonly onLegacyRefuel: () => void
  readonly onBack: () => void
}

export default function DeveloperToolsView({
  family,
  seededStatus,
  seededSystems,
  observerMode,
  observerId,
  busy,
  legacyCanRefuel,
  onObserverModeChange,
  onActivateSystem,
  onDeactivateSystem,
  onRecordSurvey,
  onLegacyRefuel,
  onBack,
}: DeveloperToolsViewProps) {
  return (
    <div className="shell-page">
      <div className="shell-card">
        <div className="shell-row">
          <div>
            <span className="shell-badge dev">Developer Tools · Separated from Player Operations</span>
            <h2 style={{ margin: '0.35rem 0 0', fontSize: '1.2rem' }}>Diagnostics, Visibility &amp; Test Controls</h2>
          </div>
          <button type="button" className="shell-btn" onClick={onBack}>
            ← Return
          </button>
        </div>
        <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
          Switching observer authority immediately aborts pending requests and purges client caches so omniscient
          data never leaks into civilization views.
        </p>
      </div>

      {/* Seeded Universe Diagnostics & Observer Mode */}
      <div className="shell-card">
        <h3 style={{ margin: 0 }}>Seeded Universe Diagnostics &amp; Observer Mode</h3>
        {seededStatus?.hasCampaign ? (
          <>
            <div className="shell-row">
              <div className="ms-segmented" role="group" aria-label="Observer knowledge mode">
                <button
                  type="button"
                  className={observerMode === 'civilization' ? 'active' : ''}
                  onClick={() => onObserverModeChange('civilization')}
                >
                  Minimal Civilization ({observerId})
                </button>
                <button
                  type="button"
                  className={observerMode === 'omniscient' ? 'active' : ''}
                  disabled={!seededStatus.allowDeveloperOmniscient}
                  onClick={() => onObserverModeChange('omniscient')}
                >
                  Developer Omniscient
                </button>
              </div>
              <span className="muted" style={{ fontSize: '0.8rem' }}>
                Seed: <code>{seededStatus.seedHex}</code> · Preset: <code>{seededStatus.regionName}</code>
              </span>
            </div>

            <dl className="inspector-facts">
              <div>
                <dt>Active Contexts</dt>
                <dd>{seededStatus.activeContextCount}</dd>
              </div>
              <div>
                <dt>Loaded Contexts</dt>
                <dd>{seededStatus.loadedContextCount}</dd>
              </div>
              <div>
                <dt>Catalogues Built</dt>
                <dd>{seededStatus.cataloguesMaterialized}</dd>
              </div>
              <div>
                <dt>Cached Catalogues</dt>
                <dd>{seededStatus.cachedCatalogueCount}</dd>
              </div>
            </dl>

            <h4 style={{ margin: '0.35rem 0 0', fontSize: '0.88rem' }}>
              System Context &amp; Survey Overrides (Showing up to 25 loaded systems)
            </h4>
            <table className="shell-table">
              <thead>
                <tr>
                  <th>System</th>
                  <th>Visibility</th>
                  <th>Sim Context</th>
                  <th>Developer Actions</th>
                </tr>
              </thead>
              <tbody>
                {seededSystems.slice(0, 25).map((sys) => (
                  <tr key={sys.systemId}>
                    <td>{sys.displayName}</td>
                    <td>{sys.knowledgeLevel}</td>
                    <td>{sys.isActive ? 'Active' : 'Dormant'}</td>
                    <td>
                      <div style={{ display: 'flex', flexWrap: 'wrap', gap: '0.3rem' }}>
                        {!sys.isActive ? (
                          <button
                            type="button"
                            className="nav-tree-focus"
                            disabled={busy}
                            onClick={() => onActivateSystem(sys)}
                          >
                            Activate + Scout
                          </button>
                        ) : (
                          <button
                            type="button"
                            className="nav-tree-focus"
                            disabled={busy}
                            onClick={() => onDeactivateSystem(sys.systemId)}
                          >
                            Deactivate
                          </button>
                        )}
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'detected')}
                        >
                          Detect
                        </button>
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'visited')}
                        >
                          Visit
                        </button>
                        <button
                          type="button"
                          className="nav-tree-focus"
                          disabled={busy}
                          onClick={() => onRecordSurvey(sys, 'surveyed')}
                        >
                          Survey
                        </button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        ) : (
          <p className="muted" style={{ margin: 0 }}>
            No seeded universe campaign is currently loaded on the host. Create or load a seeded campaign from the
            Main Menu to inspect galaxy generation diagnostics.
          </p>
        )}
      </div>

      {/* Legacy Testing Controls */}
      <div className="shell-card">
        <h3 style={{ margin: 0 }}>Legacy Solar System Testing Controls</h3>
        {family === 'legacy' ? (
          <div className="shell-row">
            <span className="muted" style={{ fontSize: '0.82rem' }}>
              Refill the selected ship&apos;s installed propellant tank while the clock is paused.
            </span>
            <button
              type="button"
              className="shell-btn"
              disabled={busy || !legacyCanRefuel}
              onClick={onLegacyRefuel}
            >
              Debug Refill Selected Ship
            </button>
          </div>
        ) : (
          <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
            Switch to an active Legacy Sol campaign to use ship propellant testing commands.
          </p>
        )}
      </div>
    </div>
  )
}
