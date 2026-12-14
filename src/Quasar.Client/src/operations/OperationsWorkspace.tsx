import { useCallback, useEffect, useMemo, useState } from 'react'
import { formatTime } from '../lab.ts'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily, GlobalObjectRef } from '../map-multiscale/types.ts'
import {
  operationsApi,
  type CommandAutonomyMode,
  type MissionFidelityMode,
  type OperationDryRunReport,
  type OperationMissionKind,
  type OperationNotificationPolicy,
  type OperationsWorkspaceView,
  type ServiceRequestKind,
} from './operationsApi.ts'
import { OperationsDagAndRelayView, OperationsTimelineView } from './OperationsTimelineAndDag.tsx'
import OrderQueueBuilder from './OrderQueueBuilder.tsx'
import './operations.css'

export type OperationsScopeFilter = {
  readonly systemId?: string | null
  readonly bodyId?: string | null
  readonly entityId?: string | null
  readonly label?: string | null
}

export type OperationsWorkspaceProps = {
  readonly family: CampaignFamily
  readonly seededInstanceId?: string
  readonly seededRevision?: number
  readonly seededAtTicks?: string
  readonly seededRunning?: boolean
  readonly observerMode: UniverseMode
  readonly observerId: string
  readonly initialScope?: OperationsScopeFilter | null
  readonly onRevisionAdvance?: () => void
  readonly onOpenTarget: (ref: GlobalObjectRef) => void
  readonly onBackToMap: () => void
}

type CenterMode = 'register' | 'inbox' | 'timeline' | 'dag' | 'queues' | 'templates'

type ScopeNode =
  | { readonly kind: 'all' }
  | { readonly kind: 'blocked' }
  | { readonly kind: 'system'; readonly systemId: string }
  | { readonly kind: 'body'; readonly systemId: string; readonly bodyId: string }
  | { readonly kind: 'org'; readonly organization: string }
  | { readonly kind: 'entity'; readonly entityId: string; readonly label: string }

function formatBodyName(bodyId?: string | null): string {
  if (!bodyId) return 'Space'
  return bodyId
    .replace(/^(planet|moon|station|dwarf|asteroid)-/, '')
    .split('-')
    .map((p) => (p ? p[0].toUpperCase() + p.slice(1) : p))
    .join(' ')
}

function stateTagClass(state: string): string {
  const s = state.toLowerCase()
  if (s === 'active' || s === 'delivered' || s === 'completed' || s === 'satisfied') return 'active'
  if (s === 'blocked' || s === 'cancelled') return 'blocked'
  if (s === 'diverted' || s === 'scheduled' || s === 'suspended') return 'warn'
  return ''
}

export default function OperationsWorkspace({
  family,
  seededInstanceId,
  seededRevision,
  seededAtTicks,
  seededRunning = false,
  observerMode,
  observerId,
  initialScope,
  onRevisionAdvance,
  onOpenTarget,
  onBackToMap,
}: OperationsWorkspaceProps) {
  const [workspace, setWorkspace] = useState<OperationsWorkspaceView | null>(null)
  const [dryRunReport, setDryRunReport] = useState<OperationDryRunReport | null>(null)
  const [mode, setMode] = useState<CenterMode>(() => (initialScope?.entityId ? 'queues' : 'register'))
  const [composerAssetId, setComposerAssetId] = useState<string | null>(() => initialScope?.entityId ?? null)
  const [scope, setScope] = useState<ScopeNode>(() => {
    if (initialScope?.entityId) {
      return { kind: 'entity', entityId: initialScope.entityId, label: initialScope.label ?? initialScope.entityId }
    }
    if (initialScope?.systemId && initialScope?.bodyId) {
      return { kind: 'body', systemId: initialScope.systemId, bodyId: initialScope.bodyId }
    }
    if (initialScope?.systemId) {
      return { kind: 'system', systemId: initialScope.systemId }
    }
    return { kind: 'all' }
  })
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  // Quick-Create Operation / Mission / Request forms
  const [newOpName, setNewOpName] = useState('')
  const [newOpOrg, setNewOpOrg] = useState('Central Operations Command')
  const [newOpCommander, setNewOpCommander] = useState('Dir. Elena Vance')
  const [newOpAutonomy, setNewOpAutonomy] = useState<CommandAutonomyMode>('Supervised')

  const [newMsnName, setNewMsnName] = useState('')
  const [newMsnKind, setNewMsnKind] = useState<OperationMissionKind>('LogisticsSupply')
  const [newMsnOpId, setNewMsnOpId] = useState('')
  const [newMsnOriginId, setNewMsnOriginId] = useState('')
  const [newMsnDestId, setNewMsnDestId] = useState('')
  const [newMsnOrbitalId, setNewMsnOrbitalId] = useState('')
  const [newMsnCommodity, setNewMsnCommodity] = useState('water-ice')
  const [newMsnRecipe, setNewMsnRecipe] = useState('electrolyze-water-ice')
  const [newMsnAutonomy, setNewMsnAutonomy] = useState<CommandAutonomyMode>('Supervised')
  const [newMsnFidelity, setNewMsnFidelity] = useState<MissionFidelityMode>('Discrete')
  const [newMsnDepId, setNewMsnDepId] = useState('')

  const [reqKind, setReqKind] = useState<ServiceRequestKind>('DistressAndTow')
  const [reqTitle, setReqTitle] = useState('')
  const [reqDetails, setReqDetails] = useState('')

  const [tplOrigin, setTplOrigin] = useState('')
  const [tplDest, setTplDest] = useState('')
  const [tplOrbital, setTplOrbital] = useState('')
  const [tplCommodity, setTplCommodity] = useState('water-ice')

  const [saveTplName, setSaveTplName] = useState('')

  // Sync external initialScope updates (e.g. clicking contextual "Orders" button)
  useEffect(() => {
    if (!initialScope) return
    let alive = true
    queueMicrotask(() => {
      if (!alive) return
      if (initialScope.entityId) {
        setScope({ kind: 'entity', entityId: initialScope.entityId, label: initialScope.label ?? initialScope.entityId })
        setComposerAssetId(initialScope.entityId)
        setMode('queues')
      } else if (initialScope.systemId && initialScope.bodyId) {
        setScope({ kind: 'body', systemId: initialScope.systemId, bodyId: initialScope.bodyId })
      } else if (initialScope.systemId) {
        setScope({ kind: 'system', systemId: initialScope.systemId })
      }
    })
    return () => {
      alive = false
    }
  }, [initialScope])

  const applyWorkspaceSnapshot = useCallback((res: OperationsWorkspaceView) => {
    setWorkspace(res)
    setDryRunReport(res.globalForecast)
    setError(null)
    if (res.catalog.facilities.length > 0) {
      const surfaceFacs = res.catalog.facilities.filter((f) => f.environmentKind !== 'Orbital')
      const orbFac = res.catalog.facilities.find((f) => f.environmentKind === 'Orbital')
      setNewMsnOriginId((prev) => prev || surfaceFacs[0]?.facilityId || res.catalog.facilities[0].facilityId)
      setNewMsnDestId(
        (prev) => prev || surfaceFacs[1]?.facilityId || surfaceFacs[0]?.facilityId || res.catalog.facilities[0].facilityId,
      )
      setNewMsnOrbitalId((prev) => prev || orbFac?.facilityId || '')
      setTplOrigin((prev) => prev || surfaceFacs[0]?.facilityId || res.catalog.facilities[0].facilityId)
      setTplDest(
        (prev) => prev || surfaceFacs[1]?.facilityId || surfaceFacs[0]?.facilityId || res.catalog.facilities[0].facilityId,
      )
      setTplOrbital((prev) => prev || orbFac?.facilityId || '')
    }
  }, [])

  const loadWorkspace = useCallback(
    async (signal?: AbortSignal) => {
      if (family !== 'seeded' || !seededInstanceId) return
      try {
        const res = await operationsApi.getWorkspace(observerMode, observerId, signal)
        if (signal?.aborted) return
        applyWorkspaceSnapshot(res)
      } catch (err) {
        if (!signal?.aborted) {
          setError(err instanceof Error ? err.message : 'Unable to load Operations & Orders workspace.')
        }
      }
    },
    [family, seededInstanceId, observerMode, observerId, applyWorkspaceSnapshot],
  )

  useEffect(() => {
    if (family !== 'seeded' || !seededInstanceId) return
    const controller = new AbortController()
    void operationsApi.getWorkspace(observerMode, observerId, controller.signal).then(
      (res) => {
        if (!controller.signal.aborted) applyWorkspaceSnapshot(res)
      },
      (err: unknown) => {
        if (!controller.signal.aborted) {
          setError(err instanceof Error ? err.message : 'Unable to load Operations & Orders workspace.')
        }
      },
    )
    return () => controller.abort()
  }, [family, seededInstanceId, observerMode, observerId, seededRevision, seededAtTicks, applyWorkspaceSnapshot])

  const runMutation = useCallback(
    async (promise: Promise<{ readonly workspace?: OperationsWorkspaceView; readonly message?: string | null }>) => {
      setBusy(true)
      setError(null)
      try {
        const result = await promise
        if (result.workspace) {
          setWorkspace(result.workspace)
          setDryRunReport(result.workspace.globalForecast)
        } else {
          await loadWorkspace()
        }
        if (result.message) setNotice(result.message)
        onRevisionAdvance?.()
      } catch (err) {
        setError(err instanceof Error ? err.message : 'Operation command failed.')
      } finally {
        setBusy(false)
      }
    },
    [loadWorkspace, onRevisionAdvance],
  )

  // Derived Scope Tree facets
  const scopeTree = useMemo(() => {
    if (!workspace) return { systems: [] as string[], bodies: [] as { systemId: string; bodyId: string }[], orgs: [] as string[] }
    const sysSet = new Set<string>(workspace.catalog.activeSystemIds)
    const bodyMap = new Map<string, { systemId: string; bodyId: string }>()
    const orgSet = new Set<string>()

    for (const r of workspace.registerEntries) {
      sysSet.add(r.systemId)
      if (r.bodyId) bodyMap.set(`${r.systemId}/${r.bodyId}`, { systemId: r.systemId, bodyId: r.bodyId })
      if (r.organizationName) orgSet.add(r.organizationName)
    }
    for (const f of workspace.catalog.facilities) {
      sysSet.add(f.systemId)
      bodyMap.set(`${f.systemId}/${f.bodyId}`, { systemId: f.systemId, bodyId: f.bodyId })
    }
    return {
      systems: [...sysSet].sort(),
      bodies: [...bodyMap.values()].sort((a, b) => a.bodyId.localeCompare(b.bodyId)),
      orgs: [...orgSet].sort(),
    }
  }, [workspace])

  const filteredRegister = useMemo(() => {
    if (!workspace) return []
    const q = search.trim().toLowerCase()
    return workspace.registerEntries.filter((entry) => {
      if (scope.kind === 'blocked' && !entry.isBlocked) return false
      if (scope.kind === 'system' && entry.systemId !== scope.systemId) return false
      if (scope.kind === 'body' && (entry.systemId !== scope.systemId || entry.bodyId !== scope.bodyId)) return false
      if (scope.kind === 'org' && entry.organizationName !== scope.organization) return false
      if (
        scope.kind === 'entity' &&
        entry.entityId !== scope.entityId &&
        entry.entryId !== scope.entityId &&
        entry.parentId !== scope.entityId
      ) {
        return false
      }
      if (!q) return true
      return (
        entry.title.toLowerCase().includes(q) ||
        entry.organizationName.toLowerCase().includes(q) ||
        entry.domainKind.toLowerCase().includes(q) ||
        entry.statusSummary.toLowerCase().includes(q) ||
        (entry.bodyId?.toLowerCase().includes(q) ?? false) ||
        (entry.entityLabel?.toLowerCase().includes(q) ?? false)
      )
    })
  }, [workspace, scope, search])

  const selectedOperation = workspace?.operations.find((o) => o.operationId === selectedId) ?? null
  const selectedMission = workspace?.missions.find((m) => m.missionId === selectedId) ?? null
  const selectedQueue = workspace?.orderQueues.find((q) => q.queueId === selectedId) ?? null
  const selectedRegisterRow = workspace?.registerEntries.find((r) => r.entryId === selectedId) ?? null
  const selectedBlockerChain = useMemo(() => {
    if (!workspace) return null
    if (selectedRegisterRow?.blockerChainId) {
      return workspace.blockerChains.find((b) => b.chainId === selectedRegisterRow.blockerChainId) ?? null
    }
    if (selectedMission?.destinationFacilityId) {
      return workspace.blockerChains.find((b) => b.subjectId === selectedMission.destinationFacilityId) ?? null
    }
    if (selectedQueue) {
      return workspace.blockerChains.find((b) => b.subjectId === selectedQueue.queueId) ?? null
    }
    return null
  }, [workspace, selectedRegisterRow, selectedMission, selectedQueue])

  const jumpToBlockerHop = (systemId: string, bodyId?: string | null) => {
    if (bodyId) {
      onOpenTarget({ kind: 'body', systemId, bodyId })
    } else {
      onOpenTarget({ kind: 'system', systemId })
    }
  }

  if (family !== 'seeded') {
    return (
      <div className="ops-workspace">
        <div className="ops-header-card">
          <div className="shell-row">
            <div>
              <span className="inspector-eyebrow">Operations &amp; Orders Command Center</span>
              <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.15rem' }}>Seeded Campaign Required</h2>
            </div>
            <button type="button" className="shell-btn" onClick={onBackToMap}>
              ← Back to Map
            </button>
          </div>
          <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
            Civilization-wide Operations, CMO-style Missions, Aurora Order Queues, Intermodal Relays, and the
            Command Inbox are active on seeded campaigns (such as Sol Industrialization). Load or create a seeded
            campaign from the Main Menu to use them.
          </p>
        </div>
      </div>
    )
  }

  const instId = workspace?.instanceId ?? seededInstanceId ?? ''
  const rev = workspace?.revision ?? seededRevision ?? 0
  const defaultSystemId = workspace?.catalog.activeSystemIds[0] ?? 'authored/sol'
  const defaultBodyId =
    scope.kind === 'body'
      ? scope.bodyId
      : (workspace?.catalog.facilities.find((f) => f.environmentKind !== 'Orbital')?.bodyId ?? 'moon-moon')

  const pendingProposals = (workspace?.commandInbox ?? []).filter((p) => p.state === 'Pending')
  const decidedProposals = (workspace?.commandInbox ?? []).filter((p) => p.state !== 'Pending')

  return (
    <div className="ops-workspace">
      {/* Header & KPI Strip */}
      <div className="ops-header-card">
        <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.5rem' }}>
          <div>
            <span className="inspector-eyebrow">Aurora + CMO Unified Command &amp; Delegation</span>
            <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.2rem' }}>Operations &amp; Orders</h2>
          </div>
          <div style={{ display: 'flex', gap: '0.4rem', flexWrap: 'wrap' }}>
            <button
              type="button"
              className="shell-btn primary"
              onClick={() => setMode('queues')}
            >
              + Issue Contextual Order
            </button>
            <button
              type="button"
              className="shell-btn"
              disabled={busy}
              onClick={() => {
                setMode('timeline')
                void operationsApi
                  .runDryRun(observerMode, observerId, selectedOperation?.operationId ?? null)
                  .then((r) => setDryRunReport(r))
                  .catch((err: unknown) => setError(err instanceof Error ? err.message : 'Dry-run failed.'))
              }}
            >
              Dry-Run Forecast
            </button>
            <button type="button" className="shell-btn" onClick={onBackToMap}>
              ← Map
            </button>
          </div>
        </div>

        {seededRunning && (
          <div className="shell-notice" role="status">
            <span>
              Clock is currently running. Stop the clock in the bar above to issue or modify operations, missions,
              or queue steps.
            </span>
          </div>
        )}
        {error && (
          <div className="shell-error" role="alert">
            <span>{error}</span>
            <button type="button" className="nav-tree-focus" onClick={() => setError(null)}>
              Dismiss
            </button>
          </div>
        )}
        {notice && (
          <div className="shell-notice" role="status">
            <span>{notice}</span>
            <button type="button" className="nav-tree-focus" onClick={() => setNotice(null)}>
              Dismiss
            </button>
          </div>
        )}

        {/* KPI Strip */}
        {workspace && (
          <div className="ops-kpi-strip">
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Operations / Missions</div>
              <div className="ops-kpi-value">
                {workspace.activeOperationsCount} · {workspace.activeMissionsCount}
              </div>
            </div>
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Order Queues</div>
              <div className="ops-kpi-value">{workspace.activeQueuesCount}</div>
            </div>
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Live Register Items</div>
              <div className="ops-kpi-value">{workspace.registerEntries.length}</div>
            </div>
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Command Inbox</div>
              <div
                className="ops-kpi-value"
                style={{ color: workspace.pendingInboxCount > 0 ? '#ffd479' : '#6ee7b7' }}
              >
                {workspace.pendingInboxCount} pending
              </div>
            </div>
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Service Requests</div>
              <div className="ops-kpi-value">{workspace.openRequestsCount} open</div>
            </div>
            <div className="ops-kpi-tile">
              <div className="ops-kpi-label">Blocked / Conflicts</div>
              <div
                className="ops-kpi-value"
                style={{
                  color:
                    workspace.blockedCount + workspace.globalForecast.conflictCount > 0
                      ? '#ff8a98'
                      : '#6ee7b7',
                }}
              >
                {workspace.blockedCount} / {workspace.globalForecast.conflictCount}
              </div>
            </div>
          </div>
        )}

        {/* Mode Tabs & Scope Chip */}
        <div className="ops-mode-bar">
          <div className="ops-mode-tabs" role="tablist" aria-label="Operations views">
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'register'}
              className={`ops-mode-tab${mode === 'register' ? ' active' : ''}`}
              onClick={() => setMode('register')}
            >
              Register <span className="ops-pill-count">{filteredRegister.length}</span>
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'inbox'}
              className={`ops-mode-tab${mode === 'inbox' ? ' active' : ''}`}
              onClick={() => setMode('inbox')}
            >
              Inbox &amp; Requests
              {(workspace?.pendingInboxCount ?? 0) > 0 && (
                <span className="ops-pill-count warn">{workspace?.pendingInboxCount}</span>
              )}
              {(workspace?.openRequestsCount ?? 0) > 0 && (
                <span className="ops-pill-count alert">{workspace?.openRequestsCount}</span>
              )}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'timeline'}
              className={`ops-mode-tab${mode === 'timeline' ? ' active' : ''}`}
              onClick={() => setMode('timeline')}
            >
              Timeline &amp; Dry-Run
              {(dryRunReport?.conflictCount ?? 0) > 0 && (
                <span className="ops-pill-count alert">{dryRunReport?.conflictCount}</span>
              )}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'dag'}
              className={`ops-mode-tab${mode === 'dag' ? ' active' : ''}`}
              onClick={() => setMode('dag')}
            >
              Dep Graph &amp; Relays
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'queues'}
              className={`ops-mode-tab${mode === 'queues' ? ' active' : ''}`}
              onClick={() => setMode('queues')}
            >
              Order Queues <span className="ops-pill-count">{workspace?.orderQueues.length ?? 0}</span>
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'templates'}
              className={`ops-mode-tab${mode === 'templates' ? ' active' : ''}`}
              onClick={() => setMode('templates')}
            >
              Templates &amp; Create
            </button>
          </div>
        </div>

        {/* Mobile Horizontal Scope Pills */}
        <div className="ops-mobile-scope-bar">
          <button
            type="button"
            className={`ops-mode-tab${scope.kind === 'all' ? ' active' : ''}`}
            onClick={() => setScope({ kind: 'all' })}
          >
            All Civ
          </button>
          <button
            type="button"
            className={`ops-mode-tab${scope.kind === 'blocked' ? ' active' : ''}`}
            onClick={() => setScope({ kind: 'blocked' })}
          >
            Blocked ({workspace?.blockedCount ?? 0})
          </button>
          {scopeTree.bodies.map((b) => (
            <button
              key={`${b.systemId}/${b.bodyId}`}
              type="button"
              className={`ops-mode-tab${
                scope.kind === 'body' && scope.bodyId === b.bodyId ? ' active' : ''
              }`}
              onClick={() => setScope({ kind: 'body', systemId: b.systemId, bodyId: b.bodyId })}
            >
              {formatBodyName(b.bodyId)}
            </button>
          ))}
        </div>

        {scope.kind === 'entity' && (
          <div className="shell-notice">
            <span>
              Filtered to entity: <strong>{scope.label}</strong>
            </span>
            <button type="button" className="nav-tree-focus" onClick={() => setScope({ kind: 'all' })}>
              Show All Civilization
            </button>
          </div>
        )}
      </div>

      {/* Main 3-Pane Command Center */}
      <div className="ops-three-pane">
        {/* LEFT PANE: Organizational & Geographical Scope Tree */}
        <aside className="ops-pane ops-scope-pane" aria-label="Operations scope filter">
          <h3 className="ops-pane-title">Scope Tree</h3>
          <input
            type="search"
            className="ops-search-input"
            placeholder="Filter orders, orgs, bodies..."
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />

          <div className="ops-scope-list">
            <button
              type="button"
              className={`ops-scope-btn${scope.kind === 'all' ? ' active' : ''}`}
              onClick={() => setScope({ kind: 'all' })}
            >
              <span>All Civilization</span>
              <span className="muted">{workspace?.registerEntries.length ?? 0}</span>
            </button>
            <button
              type="button"
              className={`ops-scope-btn${scope.kind === 'blocked' ? ' active' : ''}`}
              onClick={() => setScope({ kind: 'blocked' })}
            >
              <span>Blocked &amp; Diverted</span>
              <span style={{ color: (workspace?.blockedCount ?? 0) > 0 ? '#ff8a98' : undefined }}>
                {workspace?.blockedCount ?? 0}
              </span>
            </button>

            <div className="muted" style={{ fontSize: '0.68rem', textTransform: 'uppercase', marginTop: '0.4rem' }}>
              Systems &amp; Bodies
            </div>
            {scopeTree.systems.map((sysId) => (
              <div key={sysId}>
                <button
                  type="button"
                  className={`ops-scope-btn${scope.kind === 'system' && scope.systemId === sysId ? ' active' : ''}`}
                  onClick={() => setScope({ kind: 'system', systemId: sysId })}
                >
                  <span>{sysId.replace('authored/', '').toUpperCase()}</span>
                </button>
                {scopeTree.bodies
                  .filter((b) => b.systemId === sysId)
                  .map((b) => (
                    <button
                      key={`${b.systemId}/${b.bodyId}`}
                      type="button"
                      className={`ops-scope-btn ops-scope-indent${
                        scope.kind === 'body' && scope.bodyId === b.bodyId ? ' active' : ''
                      }`}
                      onClick={() => setScope({ kind: 'body', systemId: b.systemId, bodyId: b.bodyId })}
                    >
                      <span>{formatBodyName(b.bodyId)}</span>
                    </button>
                  ))}
              </div>
            ))}

            {scopeTree.orgs.length > 0 && (
              <>
                <div className="muted" style={{ fontSize: '0.68rem', textTransform: 'uppercase', marginTop: '0.4rem' }}>
                  Organizations
                </div>
                {scopeTree.orgs.map((org) => (
                  <button
                    key={org}
                    type="button"
                    className={`ops-scope-btn${scope.kind === 'org' && scope.organization === org ? ' active' : ''}`}
                    onClick={() => setScope({ kind: 'org', organization: org })}
                  >
                    <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{org}</span>
                  </button>
                ))}
              </>
            )}
          </div>
        </aside>

        {/* CENTER PANE: Dynamic Workspace Mode */}
        <section className="ops-pane" aria-label="Operations active workspace">
          {mode === 'register' && (
            <>
              <div className="shell-row" style={{ flexWrap: 'wrap', gap: '0.4rem' }}>
                <h3 className="ops-pane-title">Unified Operations &amp; Orders Register</h3>
                <input
                  type="search"
                  className="ops-search-input"
                  style={{ maxWidth: '240px' }}
                  placeholder="Quick search..."
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                />
              </div>

              {filteredRegister.length === 0 ? (
                <div className="shell-card" style={{ padding: '0.85rem' }}>
                  <p className="muted" style={{ margin: '0 0 0.55rem', fontSize: '0.84rem' }}>
                    No active operations, missions, or orders match this filter yet. Click{' '}
                    <strong>+ Issue Contextual Order</strong> to command any spacecraft, rover, or facility based on its
                    real capabilities, or open <strong>Templates &amp; Create</strong> to launch a delegated mission.
                  </p>
                </div>
              ) : (
                <div className="ops-register-list">
                  {filteredRegister.map((row) => (
                    <div
                      key={row.entryId}
                      className={`ops-row-card${selectedId === row.entryId ? ' selected' : ''}${
                        row.isBlocked ? ' blocked' : ''
                      }`}
                      onClick={() => setSelectedId(row.entryId)}
                    >
                      <div className="ops-row-head">
                        <span className="ops-row-title">{row.title}</span>
                        <div style={{ display: 'flex', gap: '0.28rem', flexWrap: 'wrap' }}>
                          <span className="ops-tag">{row.tier}</span>
                          {row.fidelityMode === 'CorridorBatch' && (
                            <span className="ops-tag corridor">Corridor 57×</span>
                          )}
                          {row.autonomyMode && <span className="ops-tag">{row.autonomyMode}</span>}
                          <span className={`ops-tag ${stateTagClass(row.state)}`}>{row.state}</span>
                        </div>
                      </div>
                      <div className="muted" style={{ fontSize: '0.76rem' }}>
                        {row.organizationName} · {formatBodyName(row.bodyId)} · P{row.priority} · {row.domainKind}
                      </div>
                      <div style={{ fontSize: '0.78rem', color: row.isBlocked ? '#ff9ea9' : '#c6deef' }}>
                        {row.statusSummary}
                      </div>
                      <div className="ops-progress-track">
                        <div
                          className={`ops-progress-fill${row.isBlocked ? ' blocked' : ''}`}
                          style={{ width: `${Math.round(Math.max(0.03, Math.min(1, row.progressFraction)) * 100)}%` }}
                        />
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </>
          )}

          {mode === 'inbox' && workspace && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.8rem' }}>
              <div>
                <h3 className="ops-pane-title" style={{ marginBottom: '0.4rem' }}>
                  Command Inbox — Pending Approvals ({pendingProposals.length})
                </h3>
                {pendingProposals.length === 0 ? (
                  <p className="muted" style={{ fontSize: '0.82rem', margin: 0 }}>
                    All clear — no pending commander approvals right now. Missions in <strong>Manual</strong> or{' '}
                    <strong>AutoEscalate</strong> mode submit dispatch and corridor upgrade proposals here.
                  </p>
                ) : (
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                    {pendingProposals.map((prop) => (
                      <div key={prop.proposalId} className="ops-inbox-card">
                        <div className="ops-row-head">
                          <strong style={{ fontSize: '0.9rem' }}>{prop.title}</strong>
                          <span className="ops-tag warn">{prop.kind}</span>
                        </div>
                        <div className="muted" style={{ fontSize: '0.76rem' }}>
                          {prop.organizationName} · {prop.commanderName} · {formatBodyName(prop.bodyId)}
                        </div>
                        <div style={{ fontSize: '0.82rem', color: '#dfeef8' }}>{prop.rationale}</div>
                        <div className="ops-inbox-actions">
                          <button
                            type="button"
                            className="shell-btn primary"
                            disabled={busy || seededRunning}
                            onClick={() =>
                              void runMutation(
                                operationsApi.decideInbox(observerMode, {
                                  instanceId: instId,
                                  revision: rev,
                                  observerId,
                                  proposalId: prop.proposalId,
                                  approve: true,
                                }),
                              )
                            }
                          >
                            ✓ Approve &amp; Execute
                          </button>
                          {prop.missionId && (
                            <button
                              type="button"
                              className="shell-btn"
                              onClick={() => setSelectedId(prop.missionId ?? null)}
                            >
                              Inspect Mission
                            </button>
                          )}
                          <button
                            type="button"
                            className="shell-btn danger"
                            disabled={busy || seededRunning}
                            onClick={() =>
                              void runMutation(
                                operationsApi.decideInbox(observerMode, {
                                  instanceId: instId,
                                  revision: rev,
                                  observerId,
                                  proposalId: prop.proposalId,
                                  approve: false,
                                }),
                              )
                            }
                          >
                            ✕ Reject
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                )}
              </div>

              <div>
                <h3 className="ops-pane-title" style={{ marginBottom: '0.4rem' }}>
                  Service Requests — Cross-Domain Demand Ledger ({workspace.serviceRequests.length})
                </h3>
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                  {workspace.serviceRequests.map((req) => (
                    <div key={req.requestId} className={`ops-row-card${req.state === 'Open' ? ' blocked' : ''}`}>
                      <div className="ops-row-head">
                        <span className="ops-row-title">{req.title}</span>
                        <div style={{ display: 'flex', gap: '0.28rem', flexWrap: 'wrap' }}>
                          <span className="ops-tag">{req.kind}</span>
                          <span className="ops-tag">P{req.priority}</span>
                          {req.isDerived && <span className="ops-tag">Live Telemetry</span>}
                          <span className={`ops-tag ${req.state === 'Open' ? 'blocked' : 'active'}`}>
                            {req.state}
                          </span>
                        </div>
                      </div>
                      <div style={{ fontSize: '0.78rem', color: '#cfe4f5' }}>{req.details}</div>
                      <div className="ops-inbox-actions">
                        {req.state === 'Open' && (
                          <button
                            type="button"
                            className="shell-btn primary"
                            disabled={busy || seededRunning}
                            onClick={() =>
                              void runMutation(
                                operationsApi.postServiceRequest(observerMode, {
                                  instanceId: instId,
                                  revision: rev,
                                  observerId,
                                  action: 'claim',
                                  requestId: req.requestId,
                                  state: 'InProgress',
                                  missionId: workspace.missions[0]?.missionId ?? null,
                                }),
                              )
                            }
                          >
                            Claim &amp; Dispatch
                          </button>
                        )}
                        {req.state !== 'Fulfilled' && req.state !== 'Dismissed' && (
                          <button
                            type="button"
                            className="shell-btn"
                            disabled={busy || seededRunning}
                            onClick={() =>
                              void runMutation(
                                operationsApi.postServiceRequest(observerMode, {
                                  instanceId: instId,
                                  revision: rev,
                                  observerId,
                                  action: 'update',
                                  requestId: req.requestId,
                                  state: 'Fulfilled',
                                }),
                              )
                            }
                          >
                            Mark Fulfilled
                          </button>
                        )}
                      </div>
                    </div>
                  ))}
                </div>
              </div>

              {/* File Manual Service Request (Distress / Medevac / Salvage / Tow) */}
              <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div className="ops-pane-title">File New Cross-Domain Service Request</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Request Type
                    <select
                      className="ops-select"
                      value={reqKind}
                      onChange={(e) => setReqKind(e.target.value as ServiceRequestKind)}
                    >
                      <option value="DistressAndTow">Distress &amp; Tug Recovery</option>
                      <option value="MedicalEvacuation">Medical Evacuation</option>
                      <option value="SalvageRecovery">Salvage Recovery</option>
                      <option value="MaterialShortage">Material Resupply</option>
                      <option value="PowerSupport">Grid Power Support</option>
                      <option value="ConstructionSupport">Construction Support</option>
                      <option value="SurveyRequest">Geological Survey</option>
                    </select>
                  </label>
                  <label className="ops-field">
                    Title
                    <input
                      className="ops-input"
                      placeholder="e.g. Medevac shuttle needed at Shackleton"
                      value={reqTitle}
                      onChange={(e) => setReqTitle(e.target.value)}
                    />
                  </label>
                  <label className="ops-field">
                    Details
                    <input
                      className="ops-input"
                      placeholder="Situation & required equipment"
                      value={reqDetails}
                      onChange={(e) => setReqDetails(e.target.value)}
                    />
                  </label>
                </div>
                <div>
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy || seededRunning || !reqTitle.trim()}
                    onClick={() => {
                      void runMutation(
                        operationsApi.postServiceRequest(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'create',
                          kind: reqKind,
                          title: reqTitle.trim(),
                          details: reqDetails.trim(),
                          systemId: defaultSystemId,
                          bodyId: defaultBodyId,
                          priority: 1,
                        }),
                      )
                      setReqTitle('')
                      setReqDetails('')
                    }}
                  >
                    + Broadcast Service Request
                  </button>
                </div>
              </div>

              {decidedProposals.length > 0 && (
                <div>
                  <div className="muted" style={{ fontSize: '0.74rem', textTransform: 'uppercase', marginBottom: '0.3rem' }}>
                    Recent Inbox Decisions
                  </div>
                  <div style={{ display: 'flex', flexDirection: 'column', gap: '0.3rem' }}>
                    {decidedProposals.slice(0, 6).map((p) => (
                      <div key={p.proposalId} className="ops-step-card">
                        <div className="ops-row-head">
                          <span style={{ fontSize: '0.8rem' }}>{p.title}</span>
                          <span className={`ops-tag ${p.state === 'Approved' ? 'active' : 'blocked'}`}>
                            {p.state}
                          </span>
                        </div>
                        <div className="muted" style={{ fontSize: '0.73rem' }}>
                          {p.decisionNote}
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}
            </div>
          )}

          {mode === 'timeline' && dryRunReport && (
            <OperationsTimelineView
              report={dryRunReport}
              busy={busy}
              onSelectItem={(id) => setSelectedId(id)}
              onRefreshDryRun={() => {
                void operationsApi
                  .runDryRun(observerMode, observerId, selectedOperation?.operationId ?? null)
                  .then((r) => setDryRunReport(r))
                  .catch((err: unknown) => setError(err instanceof Error ? err.message : 'Dry-run failed.'))
              }}
            />
          )}

          {mode === 'dag' && workspace && (
            <OperationsDagAndRelayView
              missions={workspace.missions}
              selectedMissionId={selectedMission?.missionId ?? null}
              onSelectMission={(id) => setSelectedId(id)}
            />
          )}

          {mode === 'queues' && workspace && (
            <OrderQueueBuilder
              mode={observerMode}
              observerId={observerId}
              instanceId={instId}
              revision={rev}
              catalog={workspace.catalog}
              queues={workspace.orderQueues}
              selectedQueueId={selectedQueue?.queueId ?? null}
              defaultSystemId={defaultSystemId}
              defaultBodyId={defaultBodyId}
              defaultAssetId={composerAssetId ?? (scope.kind === 'entity' ? scope.entityId : null)}
              busy={busy || seededRunning}
              onSelectQueue={(id) => setSelectedId(id)}
              onMutate={(p) => runMutation(p)}
            />
          )}

          {mode === 'templates' && workspace && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
              {/* Reusable Parameterized Mission Template Library */}
              <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
                <div className="ops-pane-title">Reusable Parameterized SOP Templates</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Origin Facility
                    <select className="ops-select" value={tplOrigin} onChange={(e) => setTplOrigin(e.target.value)}>
                      <option value="">(None / Body Scope)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name} ({formatBodyName(f.bodyId)})
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Destination / Spaceport Facility
                    <select className="ops-select" value={tplDest} onChange={(e) => setTplDest(e.target.value)}>
                      <option value="">(None / Body Scope)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name} ({formatBodyName(f.bodyId)})
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Orbital Dock (for Relays)
                    <select className="ops-select" value={tplOrbital} onChange={(e) => setTplOrbital(e.target.value)}>
                      <option value="">(Optional Orbital Dock)</option>
                      {workspace.catalog.facilities
                        .filter((f) => f.environmentKind === 'Orbital')
                        .map((f) => (
                          <option key={f.facilityId} value={f.facilityId}>
                            {f.name}
                          </option>
                        ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Commodity
                    <select
                      className="ops-select"
                      value={tplCommodity}
                      onChange={(e) => setTplCommodity(e.target.value)}
                    >
                      {workspace.catalog.commodities.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name}
                        </option>
                      ))}
                    </select>
                  </label>
                </div>

                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(230px, 1fr))', gap: '0.45rem' }}>
                  {workspace.templates.map((tpl) => (
                    <div key={tpl.templateId} className="ops-step-card">
                      <div className="ops-row-head">
                        <strong style={{ fontSize: '0.84rem' }}>{tpl.name}</strong>
                        <span className="ops-tag">{tpl.isBuiltIn ? tpl.category : 'Custom SOP'}</span>
                      </div>
                      <div className="muted" style={{ fontSize: '0.75rem' }}>
                        {tpl.description}
                      </div>
                      <div className="muted" style={{ fontSize: '0.72rem' }}>
                        {tpl.defaultOrganization} · {tpl.defaultAutonomy} · {tpl.defaultFidelity}
                      </div>
                      <div style={{ marginTop: '0.2rem' }}>
                        <button
                          type="button"
                          className="shell-btn primary"
                          disabled={busy || seededRunning}
                          onClick={() => {
                            const fac = workspace.catalog.facilities.find((f) => f.facilityId === (tplDest || tplOrigin))
                            void runMutation(
                              operationsApi.postTemplate(observerMode, {
                                instanceId: instId,
                                revision: rev,
                                observerId,
                                action: 'instantiate',
                                templateId: tpl.templateId,
                                systemId: fac?.systemId ?? defaultSystemId,
                                bodyId: fac?.bodyId ?? defaultBodyId,
                                operationId: selectedOperation?.operationId ?? workspace.operations[0]?.operationId ?? null,
                                originFacilityId: tplOrigin || null,
                                destinationFacilityId: tplDest || null,
                                orbitalDestinationFacilityId: tplOrbital || null,
                                commodityId: tplCommodity,
                              }),
                            )
                          }}
                        >
                          Deploy Template
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              </div>

              {/* Create Custom Operation */}
              <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div className="ops-pane-title">Create Campaign Operation</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Operation Name
                    <input
                      className="ops-input"
                      placeholder="e.g. Operation Europa Expansion"
                      value={newOpName}
                      onChange={(e) => setNewOpName(e.target.value)}
                    />
                  </label>
                  <label className="ops-field">
                    Organization
                    <input className="ops-input" value={newOpOrg} onChange={(e) => setNewOpOrg(e.target.value)} />
                  </label>
                  <label className="ops-field">
                    Commander
                    <input
                      className="ops-input"
                      value={newOpCommander}
                      onChange={(e) => setNewOpCommander(e.target.value)}
                    />
                  </label>
                  <label className="ops-field">
                    Autonomy Envelope
                    <select
                      className="ops-select"
                      value={newOpAutonomy}
                      onChange={(e) => setNewOpAutonomy(e.target.value as CommandAutonomyMode)}
                    >
                      <option value="Manual">Manual (Inbox Approval)</option>
                      <option value="Supervised">Supervised</option>
                      <option value="Autonomous">Autonomous</option>
                    </select>
                  </label>
                </div>
                <div>
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy || seededRunning || !newOpName.trim()}
                    onClick={() => {
                      void runMutation(
                        operationsApi.postOperation(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'create',
                          name: newOpName.trim(),
                          organizationName: newOpOrg.trim(),
                          commanderName: newOpCommander.trim(),
                          systemId: defaultSystemId,
                          bodyId: defaultBodyId,
                          autonomyMode: newOpAutonomy,
                        }),
                      )
                      setNewOpName('')
                    }}
                  >
                    + Launch Operation
                  </button>
                </div>
              </div>

              {/* Create Custom Mission */}
              <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div className="ops-pane-title">Create Delegated Mission (CMO Style)</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Mission Name
                    <input
                      className="ops-input"
                      placeholder="e.g. Lunar Ice Resupply"
                      value={newMsnName}
                      onChange={(e) => setNewMsnName(e.target.value)}
                    />
                  </label>
                  <label className="ops-field">
                    Mission Kind
                    <select
                      className="ops-select"
                      value={newMsnKind}
                      onChange={(e) => setNewMsnKind(e.target.value as OperationMissionKind)}
                    >
                      <option value="LogisticsSupply">Logistics Supply</option>
                      <option value="IntermodalRelay">Intermodal Relay (Surface → Orbit)</option>
                      <option value="IndustrialProduction">Industrial Production Quota</option>
                      <option value="FacilityConstruction">Facility Construction</option>
                      <option value="ResourceSurvey">Resource Survey Sweep</option>
                      <option value="SupportAndRescue">Standing Support &amp; Rescue</option>
                    </select>
                  </label>
                  <label className="ops-field">
                    Parent Operation
                    <select className="ops-select" value={newMsnOpId} onChange={(e) => setNewMsnOpId(e.target.value)}>
                      <option value="">(Standalone Mission)</option>
                      {workspace.operations.map((o) => (
                        <option key={o.operationId} value={o.operationId}>
                          {o.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Depends On Mission
                    <select className="ops-select" value={newMsnDepId} onChange={(e) => setNewMsnDepId(e.target.value)}>
                      <option value="">(Start Immediately)</option>
                      {workspace.missions.map((m) => (
                        <option key={m.missionId} value={m.missionId}>
                          After: {m.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Origin Facility
                    <select
                      className="ops-select"
                      value={newMsnOriginId}
                      onChange={(e) => setNewMsnOriginId(e.target.value)}
                    >
                      <option value="">(None)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Destination Facility
                    <select
                      className="ops-select"
                      value={newMsnDestId}
                      onChange={(e) => setNewMsnDestId(e.target.value)}
                    >
                      <option value="">(None)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  {newMsnKind === 'IntermodalRelay' && (
                    <label className="ops-field">
                      Orbital Destination Dock
                      <select
                        className="ops-select"
                        value={newMsnOrbitalId}
                        onChange={(e) => setNewMsnOrbitalId(e.target.value)}
                      >
                        <option value="">(Select Orbital Dock)</option>
                        {workspace.catalog.facilities
                          .filter((f) => f.environmentKind === 'Orbital')
                          .map((f) => (
                            <option key={f.facilityId} value={f.facilityId}>
                              {f.name}
                            </option>
                          ))}
                      </select>
                    </label>
                  )}
                  <label className="ops-field">
                    Commodity
                    <select
                      className="ops-select"
                      value={newMsnCommodity}
                      onChange={(e) => setNewMsnCommodity(e.target.value)}
                    >
                      {workspace.catalog.commodities.map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  {newMsnKind === 'IndustrialProduction' && (
                    <label className="ops-field">
                      Production Recipe
                      <select
                        className="ops-select"
                        value={newMsnRecipe}
                        onChange={(e) => setNewMsnRecipe(e.target.value)}
                      >
                        {workspace.catalog.recipes.map((r) => (
                          <option key={r.recipeId} value={r.recipeId}>
                            {r.name}
                          </option>
                        ))}
                      </select>
                    </label>
                  )}
                  <label className="ops-field">
                    Autonomy Mode
                    <select
                      className="ops-select"
                      value={newMsnAutonomy}
                      onChange={(e) => setNewMsnAutonomy(e.target.value as CommandAutonomyMode)}
                    >
                      <option value="Manual">Manual (Command Inbox)</option>
                      <option value="Supervised">Supervised</option>
                      <option value="Autonomous">Autonomous</option>
                    </select>
                  </label>
                  <label className="ops-field">
                    Execution Fidelity
                    <select
                      className="ops-select"
                      value={newMsnFidelity}
                      onChange={(e) => setNewMsnFidelity(e.target.value as MissionFidelityMode)}
                    >
                      <option value="Discrete">Gear 1: Discrete Entities</option>
                      <option value="CorridorBatch">Gear 2: Corridor Batch (57×)</option>
                      <option value="AutoEscalate">Auto-Suggest Escalation</option>
                    </select>
                  </label>
                </div>
                <div>
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy || seededRunning || !newMsnName.trim()}
                    onClick={() => {
                      const fac = workspace.catalog.facilities.find((f) => f.facilityId === (newMsnDestId || newMsnOriginId))
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'create',
                          name: newMsnName.trim(),
                          kind: newMsnKind,
                          operationId: newMsnOpId || null,
                          systemId: fac?.systemId ?? defaultSystemId,
                          bodyId: fac?.bodyId ?? defaultBodyId,
                          originFacilityId: newMsnOriginId || null,
                          destinationFacilityId: newMsnDestId || null,
                          orbitalDestinationFacilityId: newMsnOrbitalId || null,
                          commodityId: newMsnCommodity,
                          recipeId: newMsnRecipe,
                          autonomyMode: newMsnAutonomy,
                          fidelityMode: newMsnFidelity,
                          dependsOnMissionIds: newMsnDepId ? [newMsnDepId] : [],
                          activationTriggerKind: newMsnDepId ? 'AfterMissionSatisfied' : 'Immediate',
                        }),
                      )
                      setNewMsnName('')
                    }}
                  >
                    + Create Mission
                  </button>
                </div>
              </div>
            </div>
          )}
        </section>

        {/* RIGHT PANE: Contextual Inspector + Causal Root-Cause Blocker Chains + Audit History */}
        <aside className="ops-pane ops-inspector-pane" aria-label="Operations contextual inspector">
          <h3 className="ops-pane-title">Contextual Inspector</h3>

          {selectedMission ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
              <div>
                <div className="ops-row-head">
                  <strong>{selectedMission.name}</strong>
                  <span className={`ops-tag ${stateTagClass(selectedMission.state)}`}>{selectedMission.state}</span>
                </div>
                <div className="muted" style={{ fontSize: '0.76rem' }}>
                  {selectedMission.kind} · {selectedMission.organizationName} ({selectedMission.commanderName})
                </div>
                <div style={{ fontSize: '0.8rem', marginTop: '0.3rem' }}>{selectedMission.statusMessage}</div>
              </div>

              <div className="ops-form-grid">
                <label className="ops-field">
                  Fidelity Escalator
                  <select
                    className="ops-select"
                    disabled={busy || seededRunning}
                    value={selectedMission.fidelityMode}
                    onChange={(e) =>
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'update',
                          missionId: selectedMission.missionId,
                          fidelityMode: e.target.value,
                        }),
                      )
                    }
                  >
                    <option value="Discrete">Gear 1: Discrete Entities</option>
                    <option value="CorridorBatch">Gear 2: Corridor Batch (57×)</option>
                    <option value="AutoEscalate">Auto-Escalate</option>
                  </select>
                </label>

                <label className="ops-field">
                  Autonomy Envelope
                  <select
                    className="ops-select"
                    disabled={busy || seededRunning}
                    value={selectedMission.autonomyMode}
                    onChange={(e) =>
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'update',
                          missionId: selectedMission.missionId,
                          autonomyMode: e.target.value,
                        }),
                      )
                    }
                  >
                    <option value="Manual">Manual</option>
                    <option value="Supervised">Supervised</option>
                    <option value="Autonomous">Autonomous</option>
                  </select>
                </label>

                <label className="ops-field">
                  Notification Policy
                  <select
                    className="ops-select"
                    disabled={busy || seededRunning}
                    value={selectedMission.notificationPolicy}
                    onChange={(e) =>
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'update',
                          missionId: selectedMission.missionId,
                          notificationPolicy: e.target.value as OperationNotificationPolicy,
                        }),
                      )
                    }
                  >
                    <option value="SilentLog">Silent Log</option>
                    <option value="Notify">Notify</option>
                    <option value="RequireDecision">Require Decision</option>
                    <option value="PauseClock">Pause Clock on Event</option>
                  </select>
                </label>
              </div>

              <div style={{ display: 'flex', gap: '0.32rem', flexWrap: 'wrap' }}>
                {selectedMission.state !== 'Active' && (
                  <button
                    type="button"
                    className="shell-btn primary"
                    disabled={busy || seededRunning}
                    onClick={() =>
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'update',
                          missionId: selectedMission.missionId,
                          state: 'Active',
                        }),
                      )
                    }
                  >
                    Activate
                  </button>
                )}
                {selectedMission.state === 'Active' && (
                  <button
                    type="button"
                    className="shell-btn"
                    disabled={busy || seededRunning}
                    onClick={() =>
                      void runMutation(
                        operationsApi.postMission(observerMode, {
                          instanceId: instId,
                          revision: rev,
                          observerId,
                          action: 'update',
                          missionId: selectedMission.missionId,
                          state: 'Satisfied',
                        }),
                      )
                    }
                  >
                    Mark Satisfied (Release Excess)
                  </button>
                )}
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || seededRunning}
                  onClick={() =>
                    void runMutation(
                      operationsApi.postMission(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'update',
                        missionId: selectedMission.missionId,
                        state: selectedMission.state === 'Suspended' ? 'Active' : 'Suspended',
                      }),
                    )
                  }
                >
                  {selectedMission.state === 'Suspended' ? 'Resume' : 'Suspend'}
                </button>
                <button
                  type="button"
                  className="shell-btn danger"
                  disabled={busy || seededRunning}
                  onClick={() =>
                    void runMutation(
                      operationsApi.postMission(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        missionId: selectedMission.missionId,
                      }),
                    )
                  }
                >
                  Delete
                </button>
              </div>

              <div style={{ display: 'flex', gap: '0.3rem', alignItems: 'center' }}>
                <input
                  className="ops-input"
                  placeholder="Save as reusable SOP name..."
                  value={saveTplName}
                  onChange={(e) => setSaveTplName(e.target.value)}
                />
                <button
                  type="button"
                  className="shell-btn"
                  disabled={busy || seededRunning || !saveTplName.trim()}
                  onClick={() => {
                    void runMutation(
                      operationsApi.postTemplate(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'save',
                        missionId: selectedMission.missionId,
                        name: saveTplName.trim(),
                      }),
                    )
                    setSaveTplName('')
                  }}
                >
                  Save SOP
                </button>
              </div>
            </div>
          ) : selectedOperation ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
              <div className="ops-row-head">
                <strong>{selectedOperation.name}</strong>
                <span className={`ops-tag ${stateTagClass(selectedOperation.state)}`}>
                  {selectedOperation.state}
                </span>
              </div>
              <div className="muted" style={{ fontSize: '0.76rem' }}>
                {selectedOperation.organizationName} · {selectedOperation.commanderName} ·{' '}
                {selectedOperation.missionIds.length} missions
              </div>
              <div style={{ fontSize: '0.8rem' }}>{selectedOperation.description}</div>
              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  className="shell-btn primary"
                  disabled={busy || seededRunning}
                  onClick={() =>
                    void runMutation(
                      operationsApi.postOperation(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'set-state',
                        operationId: selectedOperation.operationId,
                        state: selectedOperation.state === 'Active' ? 'Suspended' : 'Active',
                      }),
                    )
                  }
                >
                  {selectedOperation.state === 'Active' ? 'Suspend Operation' : 'Activate Operation'}
                </button>
                <button
                  type="button"
                  className="shell-btn danger"
                  disabled={busy || seededRunning}
                  onClick={() =>
                    void runMutation(
                      operationsApi.postOperation(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        operationId: selectedOperation.operationId,
                      }),
                    )
                  }
                >
                  Delete
                </button>
              </div>
            </div>
          ) : selectedQueue ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
              <div className="ops-row-head">
                <strong>{selectedQueue.assetName}</strong>
                <span className={`ops-tag ${selectedQueue.activeInterrupt ? 'diverted' : 'active'}`}>
                  {selectedQueue.activeInterrupt ? 'Diverted' : selectedQueue.state}
                </span>
              </div>
              <div className="muted" style={{ fontSize: '0.76rem' }}>
                {selectedQueue.assetKind} · {selectedQueue.steps.length} steps · Repeat:{' '}
                {selectedQueue.repeatQueue ? `On (${selectedQueue.completedCycles} cycles)` : 'Off'}
              </div>
              <div style={{ fontSize: '0.8rem' }}>{selectedQueue.statusMessage}</div>
              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                <button type="button" className="shell-btn primary" onClick={() => setMode('queues')}>
                  Open in Queue Builder
                </button>
                <button
                  type="button"
                  className="shell-btn danger"
                  disabled={busy || seededRunning}
                  onClick={() =>
                    void runMutation(
                      operationsApi.postQueue(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        queueId: selectedQueue.queueId,
                      }),
                    )
                  }
                >
                  Delete Queue
                </button>
              </div>
            </div>
          ) : selectedRegisterRow ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
              <div className="ops-row-head">
                <strong>{selectedRegisterRow.title}</strong>
                <span className={`ops-tag ${stateTagClass(selectedRegisterRow.state)}`}>
                  {selectedRegisterRow.state}
                </span>
              </div>
              <div className="muted" style={{ fontSize: '0.76rem' }}>
                {selectedRegisterRow.tier} · {selectedRegisterRow.domainKind} · {selectedRegisterRow.organizationName}
              </div>
              <div style={{ fontSize: '0.8rem' }}>{selectedRegisterRow.statusSummary}</div>
              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                {selectedRegisterRow.entityId &&
                  workspace?.catalog.assets.some((a) => a.assetId === selectedRegisterRow.entityId) && (
                    <button
                      type="button"
                      className="shell-btn primary"
                      onClick={() => {
                        setComposerAssetId(selectedRegisterRow.entityId ?? null)
                        setMode('queues')
                      }}
                    >
                      Contextual Orders →
                    </button>
                  )}
                {selectedRegisterRow.bodyId && (
                  <button
                    type="button"
                    className="shell-btn"
                    onClick={() =>
                      onOpenTarget({
                        kind: 'body',
                        systemId: selectedRegisterRow.systemId,
                        bodyId: selectedRegisterRow.bodyId!,
                      })
                    }
                  >
                    Open {formatBodyName(selectedRegisterRow.bodyId)} Workspace →
                  </button>
                )}
              </div>
            </div>
          ) : (
            <p className="muted" style={{ fontSize: '0.8rem', margin: 0 }}>
              Select any Operation, Mission, Order Queue, or live native order to inspect its autonomy, fidelity,
              dependencies, and causal root-cause chains.
            </p>
          )}

          {/* Causal Root-Cause Blocker Chains */}
          <div style={{ marginTop: '0.35rem', display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
            <div className="ops-pane-title">
              Causal Root-Cause Diagnostics ({workspace?.blockerChains.length ?? 0})
            </div>
            {selectedBlockerChain ? (
              <div className="ops-blocker-chain">
                <strong style={{ fontSize: '0.8rem', color: '#ff9ea9' }}>{selectedBlockerChain.summary}</strong>
                {selectedBlockerChain.hops.map((hop) => (
                  <div key={`${hop.depth}-${hop.entityId}`} className="ops-blocker-hop">
                    <div className="ops-row-head">
                      <strong>
                        {hop.depth === 0 ? 'Symptom' : `Cause #${hop.depth}`}: {hop.entityLabel}
                      </strong>
                      <span className="ops-tag blocked">{hop.reasonCode}</span>
                    </div>
                    <div style={{ color: '#e6d6da' }}>{hop.explanation}</div>
                    <div>
                      <button
                        type="button"
                        className="nav-tree-focus"
                        onClick={() => jumpToBlockerHop(hop.systemId, hop.bodyId)}
                      >
                        Jump to {formatBodyName(hop.bodyId)} →
                      </button>
                    </div>
                  </div>
                ))}
              </div>
            ) : (workspace?.blockerChains.length ?? 0) > 0 ? (
              workspace!.blockerChains.slice(0, 3).map((chain) => (
                <div key={chain.chainId} className="ops-blocker-chain">
                  <strong style={{ fontSize: '0.78rem', color: '#ff9ea9' }}>{chain.summary}</strong>
                  {chain.hops.map((hop) => (
                    <div key={`${hop.depth}-${hop.entityId}`} className="ops-blocker-hop">
                      <span>
                        <strong>{hop.entityLabel}</strong> ({hop.reasonCode}): {hop.explanation}
                      </span>
                    </div>
                  ))}
                </div>
              ))
            ) : (
              <p className="muted" style={{ fontSize: '0.76rem', margin: 0 }}>
                No stalled chains detected across active facilities or queues.
              </p>
            )}
          </div>

          {/* Causal Audit History */}
          <div style={{ marginTop: '0.35rem', display: 'flex', flexDirection: 'column', gap: '0.32rem' }}>
            <div className="ops-pane-title">Causal Audit Log</div>
            {(workspace?.history.length ?? 0) === 0 ? (
              <p className="muted" style={{ fontSize: '0.76rem', margin: 0 }}>
                No operations history logged yet.
              </p>
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.28rem', maxHeight: '260px', overflowY: 'auto' }}>
                {workspace!.history.slice(0, 14).map((h) => (
                  <div key={h.entryId} className="ops-step-card" style={{ padding: '0.38rem 0.5rem' }}>
                    <div className="ops-row-head">
                      <strong style={{ fontSize: '0.76rem' }}>{h.title}</strong>
                      <span className="muted" style={{ fontSize: '0.68rem' }}>
                        {formatTime(String(h.atTicks))}
                      </span>
                    </div>
                    <div className="muted" style={{ fontSize: '0.72rem' }}>
                      [{h.category}] {h.detail}
                    </div>
                  </div>
                ))}
              </div>
            )}
          </div>
        </aside>
      </div>
    </div>
  )
}
