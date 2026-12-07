import { useState, type FormEvent } from 'react'
import ArrivalNotifications from '../ArrivalNotifications.tsx'
import { checkpointName, formatSaveDate, type Checkpoint } from '../campaigns.ts'
import { formatTime } from '../lab.ts'
import type { CampaignFamily } from '../map-multiscale/types.ts'
import { shellApi, type ShellStateView } from './shellApi.ts'

type MenuSection = 'overview' | 'new' | 'load' | 'settings' | 'credits'

export type MainMenuProps = {
  readonly shellState: ShellStateView | null
  readonly loading: boolean
  readonly busy: boolean
  readonly error: string | null
  readonly interstellarUnit: 'ly' | 'pc'
  readonly onInterstellarUnitChange: (unit: 'ly' | 'pc') => void
  readonly onContinue: () => void
  readonly onCreateSeeded: (name: string, presetId: string, seedHex: string) => void
  readonly onCreateLegacy: (name: string) => void
  readonly onLoadCampaign: (family: CampaignFamily, campaignId: string, checkpointId?: string) => void
  readonly onOpenTools: () => void
  readonly onRefresh: () => void
}

const seededPresetLabels = [
  { id: 'sol-industrialization', label: 'Sol Industrialization (Luna Bootstrap · Playable Economy)' },
  { id: 'dev-small', label: 'Local Frontier (~20 ly · ~35–45 systems)' },
  { id: 'dev-medium', label: 'Regional Sector (~40 ly · ~300 systems)' },
  { id: 'local-100ly', label: 'Local 100 Light-Years (~2,000+ systems)' },
] as const

export default function MainMenu({
  shellState,
  loading,
  busy,
  error,
  interstellarUnit,
  onInterstellarUnitChange,
  onContinue,
  onCreateSeeded,
  onCreateLegacy,
  onLoadCampaign,
  onOpenTools,
  onRefresh,
}: MainMenuProps) {
  const [section, setSection] = useState<MenuSection>('overview')
  const [newFamily, setNewFamily] = useState<CampaignFamily>('seeded')
  const [campaignName, setCampaignName] = useState('New Frontier')
  const [presetId, setPresetId] = useState('sol-industrialization')
  const [seedHex, setSeedHex] = useState('')
  const [expandedCampaignId, setExpandedCampaignId] = useState<string | null>(null)
  const [checkpointsByCampaign, setCheckpointsByCampaign] = useState<Record<string, Checkpoint[]>>({})
  const [checkpointsLoadingId, setCheckpointsLoadingId] = useState<string | null>(null)
  const [checkpointsError, setCheckpointsError] = useState<Record<string, string>>({})

  const cont = shellState?.continueTarget
  const stored = shellState?.storedCampaigns ?? []

  const fetchCheckpoints = async (campaignId: string) => {
    setCheckpointsLoadingId(campaignId)
    setCheckpointsError((prev) => {
      if (!prev[campaignId]) return prev
      const next = { ...prev }
      delete next[campaignId]
      return next
    })
    try {
      const result = await shellApi.listCheckpoints(campaignId)
      setCheckpointsByCampaign((prev) => ({ ...prev, [campaignId]: result.checkpoints }))
    } catch (err) {
      setCheckpointsError((prev) => ({
        ...prev,
        [campaignId]: err instanceof Error ? err.message : 'Could not load checkpoints.',
      }))
    } finally {
      setCheckpointsLoadingId((current) => (current === campaignId ? null : current))
    }
  }

  const toggleCheckpoints = (campaignId: string) => {
    if (expandedCampaignId === campaignId) {
      setExpandedCampaignId(null)
      return
    }
    setExpandedCampaignId(campaignId)
    void fetchCheckpoints(campaignId)
  }

  const handleRefreshAll = () => {
    onRefresh()
    if (expandedCampaignId) {
      void fetchCheckpoints(expandedCampaignId)
    }
  }

  const handleCreateSubmit = (event: FormEvent) => {
    event.preventDefault()
    const trimmed = campaignName.trim() || 'New Frontier'
    if (newFamily === 'seeded') {
      onCreateSeeded(trimmed, presetId, seedHex.trim())
    } else {
      onCreateLegacy(trimmed)
    }
  }

  return (
    <div className="menu-screen">
      <header className="menu-hero">
        <h1>QUASAR</h1>
        <p>Simulation-first 4X Grand Strategy · Unified Game Interface 0.1</p>
      </header>

      {error && (
        <div className="shell-error" role="alert" style={{ width: '100%' }}>
          <span>{error}</span>
          <button type="button" className="shell-btn" onClick={onRefresh}>
            Refresh
          </button>
        </div>
      )}

      <div className="menu-grid">
        <nav className="menu-nav-card" aria-label="Main menu">
          <button
            type="button"
            className="menu-action-btn primary"
            disabled={busy || loading || !cont?.available}
            onClick={onContinue}
          >
            <strong>Continue</strong>
            <span className="menu-action-sub">
              {loading
                ? 'Checking active campaigns…'
                : cont?.available
                  ? `${cont.displayName} · ${cont.family === 'seeded' ? 'Seeded Universe' : 'Legacy Sol'}${
                      cont.mode === 'attach-active'
                        ? cont.running
                          ? ' · Running on host'
                          : ' · Active'
                        : ' · Resume last save'
                    }`
                  : (cont?.reason ?? 'No campaign available')}
            </span>
          </button>

          <button
            type="button"
            className={`menu-action-btn ${section === 'new' ? 'active' : ''}`}
            onClick={() => setSection('new')}
          >
            <strong>New Campaign</strong>
            <span className="menu-action-sub">Start a seeded star region or Solar System operations</span>
          </button>

          <button
            type="button"
            className={`menu-action-btn ${section === 'load' ? 'active' : ''}`}
            onClick={() => setSection('load')}
          >
            <strong>Load Campaign</strong>
            <span className="menu-action-sub">
              {stored.length} stored {stored.length === 1 ? 'campaign' : 'campaigns'}
            </span>
          </button>

          <button
            type="button"
            className={`menu-action-btn ${section === 'settings' ? 'active' : ''}`}
            onClick={() => setSection('settings')}
          >
            <strong>Settings</strong>
            <span className="menu-action-sub">Distance units and arrival notifications</span>
          </button>

          <button type="button" className="menu-action-btn" onClick={onOpenTools}>
            <strong>Developer Tools</strong>
            <span className="menu-action-sub">Generation diagnostics, omniscient view &amp; test controls</span>
          </button>

          <button
            type="button"
            className={`menu-action-btn ${section === 'credits' ? 'active' : ''}`}
            onClick={() => setSection('credits')}
          >
            <strong>Credits</strong>
            <span className="menu-action-sub">Project license and baseline attributions</span>
          </button>
        </nav>

        <section className="menu-detail-card" aria-label="Menu details">
          {section === 'overview' && (
            <>
              <h2 style={{ margin: 0, fontSize: '1.05rem' }}>Host Campaign Status</h2>
              {shellState?.seeded.hasCampaign && shellState.seeded.campaign && (
                <div className="shell-notice">
                  <div>
                    <span className="shell-badge seeded">Seeded Universe</span>{' '}
                    <strong>{shellState.seeded.campaign.displayName}</strong> ·{' '}
                    <code>{formatTime(shellState.seeded.atTicks)}</code>
                    {shellState.seeded.dirty && ' · Unsaved changes'}
                  </div>
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy}
                    onClick={() => onLoadCampaign('seeded', shellState.seeded.campaign!.id)}
                  >
                    Open
                  </button>
                </div>
              )}

              {shellState?.legacy.hasCampaign && shellState.legacy.campaign && (
                <div className="shell-notice">
                  <div>
                    <span className="shell-badge legacy">Legacy Sol</span>{' '}
                    <strong>{shellState.legacy.campaign.displayName}</strong> ·{' '}
                    {shellState.legacy.atTicks ? <code>{formatTime(shellState.legacy.atTicks)}</code> : 'Ready'}
                    {shellState.legacy.running && (
                      <>
                        {' '}
                        <span className="shell-badge running">Running</span>
                      </>
                    )}
                    {shellState.legacy.dirty && ' · Unsaved changes'}
                  </div>
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy}
                    onClick={() => onLoadCampaign('legacy', shellState.legacy.campaign!.id)}
                  >
                    Open
                  </button>
                </div>
              )}

              {!shellState?.seeded.hasCampaign && !shellState?.legacy.hasCampaign && (
                <p className="muted" style={{ margin: 0 }}>
                  No campaign is currently active on the host. Choose <strong>New Campaign</strong> or{' '}
                  <strong>Load Campaign</strong> to begin.
                </p>
              )}

              <p className="muted" style={{ margin: 0, fontSize: '0.82rem' }}>
                Navigating menus never advances simulation time or replaces a running campaign. Continue attaches
                directly to the active host simulation when present.
              </p>
            </>
          )}

          {section === 'new' && (
            <form onSubmit={handleCreateSubmit} style={{ display: 'flex', flexDirection: 'column', gap: '0.75rem' }}>
              <h2 style={{ margin: 0, fontSize: '1.05rem' }}>New Campaign</h2>
              <div className="nav-chips" role="group" aria-label="Campaign type">
                <button
                  type="button"
                  className={`nav-chip ${newFamily === 'seeded' ? 'active' : ''}`}
                  onClick={() => setNewFamily('seeded')}
                >
                  Seeded Universe (Multi-System)
                </button>
                <button
                  type="button"
                  className={`nav-chip ${newFamily === 'legacy' ? 'active' : ''}`}
                  onClick={() => setNewFamily('legacy')}
                >
                  Solar System Operations (Full Flight &amp; Refit)
                </button>
              </div>

              <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                Campaign Name
                <input
                  className="shell-input"
                  value={campaignName}
                  onChange={(e) => setCampaignName(e.target.value)}
                  required
                  placeholder="Campaign name"
                />
              </label>

              {newFamily === 'seeded' ? (
                <>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                    Galactic Region Size
                    <select
                      className="shell-select"
                      value={presetId}
                      onChange={(e) => setPresetId(e.target.value)}
                    >
                      {seededPresetLabels.map((preset) => (
                        <option key={preset.id} value={preset.id}>
                          {preset.label}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label style={{ display: 'flex', flexDirection: 'column', gap: '0.25rem', fontSize: '0.82rem' }}>
                    Universe Seed (optional 32 hex digits; blank = random)
                    <input
                      className="shell-input"
                      value={seedHex}
                      onChange={(e) => setSeedHex(e.target.value)}
                      placeholder="Leave blank for random 128-bit seed"
                    />
                  </label>
                  <p className="muted" style={{ margin: 0, fontSize: '0.78rem' }}>
                    Starts with Sol surveyed and active in a continuous 3D star region, with Pathfinder in Earth orbit,
                    full flight controls, continuous host clock, and Developer Tools vessel spawning.
                  </p>
                </>
              ) : (
                <p className="muted" style={{ margin: 0, fontSize: '0.78rem' }}>
                  Starts in the full Solar System campaign with Pathfinder (fusion torch), Sundiver (solar sail),
                  Surveyor (fission-electric), continuous host clock, course plotting, Torch Designer refits, and
                  Earth/Mars surface operations.
                </p>
              )}

              <div>
                <button type="submit" className="shell-btn primary" disabled={busy}>
                  {busy ? 'Creating…' : 'Start Campaign'}
                </button>
              </div>
            </form>
          )}

          {section === 'load' && (
            <>
              <div className="shell-row">
                <h2 style={{ margin: 0, fontSize: '1.05rem' }}>Stored Campaigns</h2>
                <button type="button" className="shell-btn" onClick={handleRefreshAll} disabled={busy}>
                  Refresh
                </button>
              </div>
              {stored.length === 0 ? (
                <p className="muted" style={{ margin: 0 }}>
                  No saved campaigns found in host storage.
                </p>
              ) : (
                <ul className="nav-tree-list" style={{ gap: '0.45rem' }}>
                  {stored.map((item) => {
                    const isExpanded = expandedCampaignId === item.id
                    const cpCount = item.checkpointCount ?? 0
                    const checkpoints = checkpointsByCampaign[item.id]
                    const cpError = checkpointsError[item.id]
                    const cpLoading = checkpointsLoadingId === item.id
                    return (
                      <li
                        key={`${item.family}:${item.id}`}
                        className="shell-notice menu-campaign-card"
                      >
                        <div className="menu-campaign-header">
                          <div style={{ display: 'flex', flexDirection: 'column', gap: '0.18rem', minWidth: 0 }}>
                            <div>
                              <span className={`shell-badge ${item.family}`}>
                                {item.family === 'seeded' ? 'Seeded Universe' : 'Legacy Sol'}
                              </span>{' '}
                              <strong>{item.displayName}</strong>
                            </div>
                            <span className="menu-action-sub">
                              {item.error
                                ? item.error
                                : `Last saved: ${item.updatedUtc ? new Date(item.updatedUtc).toLocaleString() : 'Unknown'} · #${item.headSequence ?? 0}${item.latestCheckpointLabel ? ` (“${item.latestCheckpointLabel}”)` : ''}`}
                            </span>
                          </div>
                          <div className="menu-campaign-actions">
                            {!item.error && (
                              <button
                                type="button"
                                className="shell-btn"
                                disabled={busy}
                                aria-expanded={isExpanded}
                                onClick={() => toggleCheckpoints(item.id)}
                              >
                                {isExpanded ? 'Hide Saves' : `Saves${cpCount > 0 ? ` (${cpCount})` : ''}`}
                              </button>
                            )}
                            <button
                              type="button"
                              className="shell-btn primary"
                              disabled={busy || Boolean(item.error)}
                              onClick={() => onLoadCampaign(item.family, item.id)}
                            >
                              Load
                            </button>
                          </div>
                        </div>

                        {isExpanded && (
                          <div className="menu-checkpoint-drawer">
                            {cpLoading && (
                              <span className="menu-action-sub">Loading checkpoints…</span>
                            )}
                            {cpError && (
                              <span className="menu-action-sub" style={{ color: '#ffb8b8' }}>
                                {cpError}
                              </span>
                            )}
                            {!cpLoading && !cpError && checkpoints && checkpoints.length === 0 && (
                              <span className="menu-action-sub">No checkpoints found for this campaign.</span>
                            )}
                            {!cpLoading && !cpError && checkpoints && checkpoints.length > 0 && (
                              <ul className="menu-checkpoint-list">
                                {checkpoints.map((cp) => (
                                  <li key={cp.id} className="menu-checkpoint-row">
                                    <div style={{ display: 'flex', flexDirection: 'column', gap: '0.1rem', minWidth: 0 }}>
                                      <span className="menu-checkpoint-title">
                                        <strong>#{cp.sequence}</strong> · {checkpointName(cp)}
                                      </span>
                                      <span className="menu-action-sub">
                                        {formatTime(cp.simulationTicks)} · {formatSaveDate(cp.createdUtc)}
                                      </span>
                                    </div>
                                    <button
                                      type="button"
                                      className="shell-btn"
                                      disabled={busy}
                                      onClick={() => onLoadCampaign(item.family, item.id, cp.id)}
                                    >
                                      Load
                                    </button>
                                  </li>
                                ))}
                              </ul>
                            )}
                          </div>
                        )}
                      </li>
                    )
                  })}
                </ul>
              )}
            </>
          )}

          {section === 'settings' && (
            <>
              <h2 style={{ margin: 0, fontSize: '1.05rem' }}>Display &amp; Notification Settings</h2>
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.35rem' }}>
                <span style={{ fontSize: '0.82rem' }}>Interstellar distance unit</span>
                <div className="nav-chips" role="group" aria-label="Interstellar distance unit">
                  <button
                    type="button"
                    className={`nav-chip ${interstellarUnit === 'ly' ? 'active' : ''}`}
                    onClick={() => onInterstellarUnitChange('ly')}
                  >
                    Light-years (ly)
                  </button>
                  <button
                    type="button"
                    className={`nav-chip ${interstellarUnit === 'pc' ? 'active' : ''}`}
                    onClick={() => onInterstellarUnitChange('pc')}
                  >
                    Parsecs (pc)
                  </button>
                </div>
              </div>
              <ArrivalNotifications />
            </>
          )}

          {section === 'credits' && (
            <>
              <h2 style={{ margin: 0, fontSize: '1.05rem' }}>About Quasar</h2>
              <p className="muted" style={{ margin: 0, fontSize: '0.84rem', lineHeight: 1.5 }}>
                Quasar is an original, simulation-first 4X grand strategy game licensed under the MIT License.
                Authoritative headless simulation in C#/.NET 10; responsive browser interface built with React,
                TypeScript, PixiJS, and Babylon.js.
              </p>
              <p className="muted" style={{ margin: 0, fontSize: '0.8rem' }}>
                Repository: github.com/Docbuchanan84/Quasar
              </p>
            </>
          )}
        </section>
      </div>
    </div>
  )
}
