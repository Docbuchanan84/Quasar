import { useCallback, useEffect, useMemo, useState } from 'react'
import { formatTime } from '../lab.ts'
import type { UniverseMode } from '../galaxy-lab/universeApi.ts'
import type { CampaignFamily, GlobalObjectRef } from '../map-multiscale/types.ts'
import {
  operationsApi,
  type CommandAutonomyMode,
  type CourseRoutePreference,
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

type PrimaryTab = 'active' | 'command' | 'missions' | 'plan'
type PlanSubTab = 'timeline' | 'dag'
type QuickCategory = 'all' | 'blocked' | 'ships' | 'missions' | 'facilities'

type ScopeNode =
  | { readonly kind: 'all' }
  | { readonly kind: 'blocked' }
  | { readonly kind: 'system'; readonly systemId: string }
  | { readonly kind: 'body'; readonly systemId: string; readonly bodyId: string }
  | { readonly kind: 'org'; readonly organization: string }
  | { readonly kind: 'entity'; readonly entityId: string; readonly label: string }

function formatBodyName(bodyId?: string | null, catalog?: OperationsWorkspaceView['catalog']): string {
  if (!bodyId) return 'Space'
  const match = catalog?.bodies?.find((b) => b.bodyId === bodyId)
  if (match) return match.name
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

function isCompletedState(state: string): boolean {
  const s = state.toLowerCase()
  return s === 'completed' || s === 'delivered' || s === 'cancelled' || s === 'dismissed' || s === 'fulfilled'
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
  const [tab, setTab] = useState<PrimaryTab>(() => (initialScope?.entityId ? 'command' : 'active'))
  const [planSubTab, setPlanSubTab] = useState<PlanSubTab>('timeline')
  const [quickCategory, setQuickCategory] = useState<QuickCategory>('all')
  const [hideCompleted, setHideCompleted] = useState(true)
  const [showRequestForm, setShowRequestForm] = useState(false)
  const [mobileSheetOpen, setMobileSheetOpen] = useState(false)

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

  // Quick-Create Operation / Mission / Request / Template parameters
  const [newOpName, setNewOpName] = useState('')
  const [newOpOrg, setNewOpOrg] = useState('Central Operations Command')
  const [newOpCommander, setNewOpCommander] = useState('Dir. Elena Vance')
  const [newOpAutonomy, setNewOpAutonomy] = useState<CommandAutonomyMode>('Supervised')

  const [newMsnName, setNewMsnName] = useState('')
  const [newMsnKind, setNewMsnKind] = useState<OperationMissionKind>('LogisticsSupply')
  const [newMsnOpId, setNewMsnOpId] = useState('')
  const [newMsnBodyId, setNewMsnBodyId] = useState('planet-mars')
  const [newMsnOriginId, setNewMsnOriginId] = useState('')
  const [newMsnDestId, setNewMsnDestId] = useState('')
  const [newMsnOrbitalId, setNewMsnOrbitalId] = useState('')
  const [newMsnCommodity, setNewMsnCommodity] = useState('water-ice')
  const [newMsnRecipe, setNewMsnRecipe] = useState('electrolyze-water-ice')
  const [newMsnAutonomy, setNewMsnAutonomy] = useState<CommandAutonomyMode>('Supervised')
  const [newMsnFidelity, setNewMsnFidelity] = useState<MissionFidelityMode>('Discrete')
  const [newMsnRoutePref, setNewMsnRoutePref] = useState<CourseRoutePreference>('Fastest')
  const [newMsnDepId, setNewMsnDepId] = useState('')

  const [reqKind, setReqKind] = useState<ServiceRequestKind>('DistressAndTow')
  const [reqTitle, setReqTitle] = useState('')
  const [reqDetails, setReqDetails] = useState('')

  const [tplBodyId, setTplBodyId] = useState('planet-mars')
  const [tplOrigin, setTplOrigin] = useState('')
  const [tplDest, setTplDest] = useState('')
  const [tplOrbital, setTplOrbital] = useState('')
  const [tplCommodity, setTplCommodity] = useState('water-ice')
  const [saveTplName, setSaveTplName] = useState('')

  // Sync external initialScope updates (e.g. clicking contextual "Orders" button from Map/Planet panels)
  useEffect(() => {
    if (!initialScope) return
    let alive = true
    queueMicrotask(() => {
      if (!alive) return
      if (initialScope.entityId) {
        setScope({ kind: 'entity', entityId: initialScope.entityId, label: initialScope.label ?? initialScope.entityId })
        setComposerAssetId(initialScope.entityId)
        setTab('command')
      } else if (initialScope.systemId && initialScope.bodyId) {
        setScope({ kind: 'body', systemId: initialScope.systemId, bodyId: initialScope.bodyId })
        setTplBodyId(initialScope.bodyId)
        setNewMsnBodyId(initialScope.bodyId)
        setTab('active')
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

  const selectAndInspect = (id: string) => {
    setSelectedId(id)
    setMobileSheetOpen(true)
  }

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

  const hiddenCompletedCount = useMemo(() => {
    if (!workspace) return 0
    return workspace.registerEntries.filter((e) => isCompletedState(e.state)).length
  }, [workspace])

  const filteredRegister = useMemo(() => {
    if (!workspace) return []
    const q = search.trim().toLowerCase()
    return workspace.registerEntries.filter((entry) => {
      if (hideCompleted && isCompletedState(entry.state)) return false
      if (quickCategory === 'blocked' && !entry.isBlocked) return false
      if (
        quickCategory === 'ships' &&
        !entry.domainKind.toLowerCase().includes('spacecraft') &&
        !entry.domainKind.toLowerCase().includes('orbital') &&
        !entry.domainKind.toLowerCase().includes('survey')
      ) {
        return false
      }
      if (
        quickCategory === 'missions' &&
        entry.tier !== 'Operation' &&
        entry.tier !== 'Mission'
      ) {
        return false
      }
      if (
        quickCategory === 'facilities' &&
        !entry.domainKind.toLowerCase().includes('production') &&
        !entry.domainKind.toLowerCase().includes('research') &&
        !entry.domainKind.toLowerCase().includes('facility') &&
        !entry.domainKind.toLowerCase().includes('construction') &&
        !entry.domainKind.toLowerCase().includes('logistics') &&
        !entry.domainKind.toLowerCase().includes('transport')
      ) {
        return false
      }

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
  }, [workspace, scope, search, hideCompleted, quickCategory])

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
    setMobileSheetOpen(false)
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
          <div className="ops-header-top">
            <div>
              <span className="inspector-eyebrow">Operations &amp; Orders</span>
              <h2 style={{ margin: '0.15rem 0 0', fontSize: '1.15rem' }}>Seeded Campaign Required</h2>
            </div>
            <button type="button" className="shell-btn" onClick={onBackToMap}>
              ← Back to Map
            </button>
          </div>
          <p className="muted" style={{ margin: 0, fontSize: '0.84rem' }}>
            Operations, CMO Missions, Multi-Leg Order Queues, and Intermodal Relays run on seeded campaigns. Load or
            create a seeded campaign from the Menu to use them.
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
  const openRequests = (workspace?.serviceRequests ?? []).filter(
    (r) => r.state === 'Open' || r.state === 'Claimed' || r.state === 'InProgress',
  )
  const catalogBodies = workspace?.catalog.bodies ?? []

  return (
    <div className="ops-workspace">
      {/* COMPACT STICKY HEADER + 4-TAB SEGMENTED NAV */}
      <div className="ops-header-card">
        <div className="ops-header-top">
          <div>
            <span className="inspector-eyebrow">Aurora + CMO Command Center</span>
            <h2 style={{ margin: '0.1rem 0 0', fontSize: '1.12rem' }}>Operations &amp; Orders</h2>
          </div>
          <div style={{ display: 'flex', gap: '0.35rem', alignItems: 'center' }}>
            <button
              type="button"
              className="shell-btn primary"
              style={{ minHeight: '38px' }}
              onClick={() => setTab('command')}
            >
              + Order
            </button>
            <button type="button" className="shell-btn" style={{ minHeight: '38px' }} onClick={onBackToMap}>
              ← Map
            </button>
          </div>
        </div>

        {/* Compact Status Pills (tappable shortcuts instead of 6 bulky tiles) */}
        {workspace && (
          <div className="ops-status-pills">
            <button
              type="button"
              className="ops-stat-chip"
              onClick={() => {
                setTab('active')
                setQuickCategory('all')
              }}
            >
              Active <strong>{workspace.activeOperationsCount + workspace.activeMissionsCount}</strong>
            </button>
            <button type="button" className="ops-stat-chip" onClick={() => setTab('command')}>
              Queues <strong>{workspace.activeQueuesCount}</strong>
            </button>
            {workspace.pendingInboxCount > 0 && (
              <button
                type="button"
                className="ops-stat-chip warn"
                onClick={() => {
                  setTab('active')
                  setQuickCategory('all')
                }}
              >
                Inbox <strong>{workspace.pendingInboxCount}</strong>
              </button>
            )}
            {workspace.blockedCount > 0 && (
              <button
                type="button"
                className="ops-stat-chip alert"
                onClick={() => {
                  setTab('active')
                  setQuickCategory('blocked')
                }}
              >
                Blocked <strong>{workspace.blockedCount}</strong>
              </button>
            )}
            {workspace.openRequestsCount > 0 && (
              <button type="button" className="ops-stat-chip warn" onClick={() => setTab('active')}>
                Requests <strong>{workspace.openRequestsCount}</strong>
              </button>
            )}
          </div>
        )}

        {/* 4 Clean Primary Tabs */}
        <div className="ops-primary-tabs" role="tablist" aria-label="Operations sections">
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'active'}
            className={`ops-primary-tab${tab === 'active' ? ' active' : ''}`}
            onClick={() => setTab('active')}
          >
            Active
            {(workspace?.pendingInboxCount ?? 0) > 0 ? (
              <span className="ops-pill-count warn">{workspace?.pendingInboxCount}</span>
            ) : (
              <span className="ops-pill-count">{filteredRegister.length}</span>
            )}
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'command'}
            className={`ops-primary-tab${tab === 'command' ? ' active' : ''}`}
            onClick={() => setTab('command')}
          >
            Command
            {(workspace?.activeQueuesCount ?? 0) > 0 && (
              <span className="ops-pill-count">{workspace?.activeQueuesCount}</span>
            )}
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'missions'}
            className={`ops-primary-tab${tab === 'missions' ? ' active' : ''}`}
            onClick={() => setTab('missions')}
          >
            Missions
          </button>
          <button
            type="button"
            role="tab"
            aria-selected={tab === 'plan'}
            className={`ops-primary-tab${tab === 'plan' ? ' active' : ''}`}
            onClick={() => setTab('plan')}
          >
            Plan
            {(dryRunReport?.conflictCount ?? 0) > 0 && (
              <span className="ops-pill-count alert">{dryRunReport?.conflictCount}</span>
            )}
          </button>
        </div>

        {seededRunning && (
          <div className="shell-notice" role="status">
            <span>Clock is running — pause time in the top bar to issue or edit orders.</span>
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

        {scope.kind === 'entity' && (
          <div className="shell-notice">
            <span>
              Scoped to: <strong>{scope.label}</strong>
            </span>
            <button type="button" className="nav-tree-focus" onClick={() => setScope({ kind: 'all' })}>
              Show All Civ
            </button>
          </div>
        )}
      </div>

      {/* MAIN COMMAND CENTER (3-Pane Desktop / 1-Pane + Slide-Up Sheet on iPhone) */}
      <div className="ops-three-pane">
        {/* LEFT PANE (Desktop only): Organizational & Geographical Scope Tree */}
        <aside className="ops-pane ops-scope-pane" aria-label="Operations scope filter">
          <h3 className="ops-pane-title">Scope Tree</h3>
          <input
            type="search"
            className="ops-search-input"
            placeholder="Search orders, ships, orgs..."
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
                      <span>{formatBodyName(b.bodyId, workspace?.catalog)}</span>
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

        {/* CENTER PANE: Active / Command / Missions / Plan */}
        <section className="ops-pane" aria-label="Operations active workspace">
          {tab === 'active' && workspace && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.7rem' }}>
              {/* Urgent Command Inbox pinned at top when proposals await decision */}
              {pendingProposals.length > 0 && (
                <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem' }}>
                  <div className="ops-pane-title" style={{ color: '#ffd57a' }}>
                    Command Inbox — Needs Your Decision ({pendingProposals.length})
                  </div>
                  {pendingProposals.map((prop) => (
                    <div key={prop.proposalId} className="ops-inbox-card">
                      <div className="ops-row-head">
                        <strong style={{ fontSize: '0.88rem' }}>{prop.title}</strong>
                        <span className="ops-tag warn">{prop.kind}</span>
                      </div>
                      <div className="muted" style={{ fontSize: '0.74rem' }}>
                        {prop.organizationName} · {prop.commanderName} · {formatBodyName(prop.bodyId, workspace.catalog)}
                      </div>
                      <div style={{ fontSize: '0.81rem', color: '#dfeef8' }}>{prop.rationale}</div>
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
                            onClick={() => selectAndInspect(prop.missionId!)}
                          >
                            Inspect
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

              {/* Quick Filter Strip + Hide Completed Toggle */}
              <div className="ops-filter-strip">
                {(
                  [
                    { id: 'all', label: 'All' },
                    { id: 'blocked', label: `Blocked (${workspace.blockedCount})` },
                    { id: 'ships', label: 'Ships & Surveys' },
                    { id: 'missions', label: 'Missions' },
                    { id: 'facilities', label: 'Industry & Hauls' },
                  ] as const
                ).map((chip) => (
                  <button
                    key={chip.id}
                    type="button"
                    className={`ops-mode-tab${quickCategory === chip.id ? ' active' : ''}`}
                    onClick={() => setQuickCategory(chip.id)}
                  >
                    {chip.label}
                  </button>
                ))}
                <button
                  type="button"
                  className={`ops-mode-tab${!hideCompleted ? ' active' : ''}`}
                  onClick={() => setHideCompleted((v) => !v)}
                >
                  {hideCompleted ? `Show Done (${hiddenCompletedCount})` : 'Hide Done'}
                </button>
              </div>

              <input
                type="search"
                className="ops-search-input"
                placeholder="Search ships, facilities, missions..."
                value={search}
                onChange={(e) => setSearch(e.target.value)}
              />

              {/* Live Register Cards */}
              {filteredRegister.length === 0 ? (
                <div className="shell-card" style={{ padding: '0.85rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                  <div style={{ fontSize: '0.86rem', color: '#cfe4f4' }}>
                    No active orders match this filter.
                  </div>
                  <div style={{ display: 'flex', gap: '0.45rem', flexWrap: 'wrap' }}>
                    <button type="button" className="shell-btn primary" onClick={() => setTab('command')}>
                      + Command Ship / Unit
                    </button>
                    <button type="button" className="shell-btn" onClick={() => setTab('missions')}>
                      Browse Standing Missions
                    </button>
                  </div>
                </div>
              ) : (
                <div className="ops-register-list">
                  {filteredRegister.map((row) => (
                    <div
                      key={row.entryId}
                      className={`ops-row-card${selectedId === row.entryId ? ' selected' : ''}${
                        row.isBlocked ? ' blocked' : ''
                      }`}
                      onClick={() => selectAndInspect(row.entryId)}
                    >
                      <div className="ops-row-head">
                        <span className="ops-row-title">{row.title}</span>
                        <div style={{ display: 'flex', gap: '0.26rem', flexWrap: 'wrap' }}>
                          {row.fidelityMode === 'CorridorBatch' && (
                            <span className="ops-tag corridor">Corridor 57×</span>
                          )}
                          <span className={`ops-tag ${stateTagClass(row.state)}`}>{row.state}</span>
                        </div>
                      </div>
                      <div className="muted" style={{ fontSize: '0.74rem' }}>
                        {row.tier} · {formatBodyName(row.bodyId, workspace.catalog)} · {row.organizationName}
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

              {/* Cross-Domain Service Requests (Compact + Collapsible Broadcast) */}
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.45rem', marginTop: '0.25rem' }}>
                <div className="ops-row-head">
                  <span className="ops-pane-title">
                    Service Requests ({openRequests.length} open)
                  </span>
                  <button
                    type="button"
                    className="nav-tree-focus"
                    onClick={() => setShowRequestForm((v) => !v)}
                  >
                    {showRequestForm ? 'Close Form' : '+ Broadcast Request'}
                  </button>
                </div>

                {showRequestForm && (
                  <div className="shell-card" style={{ padding: '0.65rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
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
                          placeholder="e.g. Emergency fuel tow to Mars orbit"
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
                        setShowRequestForm(false)
                      }}
                    >
                      + Broadcast Service Request
                    </button>
                  </div>
                )}

                {openRequests.map((req) => (
                  <div key={req.requestId} className={`ops-row-card${req.state === 'Open' ? ' blocked' : ''}`}>
                    <div className="ops-row-head">
                      <span className="ops-row-title">{req.title}</span>
                      <span className={`ops-tag ${req.state === 'Open' ? 'blocked' : 'active'}`}>{req.state}</span>
                    </div>
                    <div style={{ fontSize: '0.77rem', color: '#cfe4f5' }}>{req.details}</div>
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
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          {tab === 'command' && workspace && (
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
              onSelectQueue={(id) => selectAndInspect(id)}
              onMutate={(p) => runMutation(p)}
            />
          )}

          {tab === 'missions' && workspace && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.85rem' }}>
              {/* TOP-DOWN STANDING MISSION TEMPLATES */}
              <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.58rem' }}>
                <div>
                  <div className="ops-pane-title">Standing Mission Templates (Top-Down Automation)</div>
                  <div className="muted" style={{ fontSize: '0.75rem' }}>
                    Pick target world, facilities, and commodity, then deploy a standing mission that automatically
                    assigns ships, rovers, and orbital docks.
                  </div>
                </div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Target World / Body (Surveys &amp; Scope)
                    <select className="ops-select" value={tplBodyId} onChange={(e) => setTplBodyId(e.target.value)}>
                      {catalogBodies.map((b) => (
                        <option key={b.bodyId} value={b.bodyId}>
                          {b.name} ({b.kind} · {b.surveyLevel})
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Origin Facility / Dock
                    <select className="ops-select" value={tplOrigin} onChange={(e) => setTplOrigin(e.target.value)}>
                      <option value="">(None / System Scope)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name} ({formatBodyName(f.bodyId, workspace.catalog)})
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Destination / Spaceport Facility
                    <select className="ops-select" value={tplDest} onChange={(e) => setTplDest(e.target.value)}>
                      <option value="">(None / System Scope)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name} ({formatBodyName(f.bodyId, workspace.catalog)})
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Orbital Dock (for Relays &amp; Freight)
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

                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(235px, 1fr))', gap: '0.45rem' }}>
                  {workspace.templates.map((tpl) => {
                    const isSpaceTemplate =
                      tpl.missionKind === 'SystemSurveySweep' ||
                      tpl.missionKind === 'ResourceSurvey' ||
                      tpl.missionKind === 'OrbitalFreight'
                    return (
                      <div key={tpl.templateId} className="ops-step-card">
                        <div className="ops-row-head">
                          <strong style={{ fontSize: '0.85rem' }}>{tpl.name}</strong>
                          <span className={`ops-tag ${isSpaceTemplate ? 'shadow' : ''}`}>
                            {tpl.isBuiltIn ? tpl.category : 'Custom SOP'}
                          </span>
                        </div>
                        <div className="muted" style={{ fontSize: '0.75rem' }}>
                          {tpl.description}
                        </div>
                        <div className="muted" style={{ fontSize: '0.71rem' }}>
                          {tpl.defaultOrganization} · {tpl.defaultAutonomy} · {tpl.defaultFidelity}
                        </div>
                        <button
                          type="button"
                          className="shell-btn primary"
                          style={{ minHeight: '40px', marginTop: '0.15rem' }}
                          disabled={busy || seededRunning}
                          onClick={() => {
                            const fac = workspace.catalog.facilities.find((f) => f.facilityId === (tplDest || tplOrigin))
                            const chosenBody =
                              tpl.missionKind === 'ResourceSurvey' || tpl.missionKind === 'SystemSurveySweep'
                                ? tplBodyId
                                : (fac?.bodyId ?? tplBodyId ?? defaultBodyId)
                            void runMutation(
                              operationsApi.postTemplate(observerMode, {
                                instanceId: instId,
                                revision: rev,
                                observerId,
                                action: 'instantiate',
                                templateId: tpl.templateId,
                                systemId: fac?.systemId ?? defaultSystemId,
                                bodyId: chosenBody,
                                operationId: selectedOperation?.operationId ?? workspace.operations[0]?.operationId ?? null,
                                originFacilityId: tplOrigin || null,
                                destinationFacilityId: tplDest || null,
                                orbitalDestinationFacilityId: tplOrbital || null,
                                commodityId: tplCommodity,
                              }),
                            )
                          }}
                        >
                          Deploy Mission
                        </button>
                      </div>
                    )
                  })}
                </div>
              </div>

              {/* CREATE CUSTOM DELEGATED MISSION */}
              <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.52rem' }}>
                <div className="ops-pane-title">Create Custom Delegated Mission</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Mission Name
                    <input
                      className="ops-input"
                      placeholder="e.g. Sol Exploration Sweep"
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
                      <option value="SystemSurveySweep">Autonomous System Survey Sweep</option>
                      <option value="OrbitalFreight">Interplanetary Orbital Freight Line</option>
                      <option value="LogisticsSupply">Planetary Logistics Supply</option>
                      <option value="IntermodalRelay">Intermodal Relay (Surface → Orbit)</option>
                      <option value="IndustrialProduction">Industrial Production Quota</option>
                      <option value="FacilityConstruction">Facility Construction</option>
                      <option value="ResourceSurvey">Single-Body Survey</option>
                      <option value="SupportAndRescue">Standing Support &amp; Rescue</option>
                    </select>
                  </label>
                  <label className="ops-field">
                    Target World / Body
                    <select className="ops-select" value={newMsnBodyId} onChange={(e) => setNewMsnBodyId(e.target.value)}>
                      {catalogBodies.map((b) => (
                        <option key={b.bodyId} value={b.bodyId}>
                          {b.name} ({b.surveyLevel})
                        </option>
                      ))}
                    </select>
                  </label>
                  <div className="ops-field">
                    <span>Spacecraft Route Profile</span>
                    <div className="ops-seg-group">
                      {(['Fastest', 'Efficient', 'Direct'] as const).map((pref) => (
                        <button
                          key={pref}
                          type="button"
                          className={`ops-seg-btn${newMsnRoutePref === pref ? ' active' : ''}`}
                          onClick={() => setNewMsnRoutePref(pref)}
                        >
                          {pref}
                        </button>
                      ))}
                    </div>
                  </div>
                  <label className="ops-field">
                    Origin Facility / Dock
                    <select
                      className="ops-select"
                      value={newMsnOriginId}
                      onChange={(e) => setNewMsnOriginId(e.target.value)}
                    >
                      <option value="">(Auto / None)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label className="ops-field">
                    Destination Facility / Dock
                    <select
                      className="ops-select"
                      value={newMsnDestId}
                      onChange={(e) => setNewMsnDestId(e.target.value)}
                    >
                      <option value="">(Auto / None)</option>
                      {workspace.catalog.facilities.map((f) => (
                        <option key={f.facilityId} value={f.facilityId}>
                          {f.name}
                        </option>
                      ))}
                    </select>
                  </label>
                  {(newMsnKind === 'IntermodalRelay' || newMsnKind === 'OrbitalFreight') && (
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
                <button
                  type="button"
                  className="shell-btn primary"
                  style={{ minHeight: '44px' }}
                  disabled={busy || seededRunning || !newMsnName.trim()}
                  onClick={() => {
                    const fac = workspace.catalog.facilities.find((f) => f.facilityId === (newMsnDestId || newMsnOriginId))
                    const chosenBody =
                      newMsnKind === 'SystemSurveySweep' || newMsnKind === 'ResourceSurvey'
                        ? newMsnBodyId
                        : (fac?.bodyId ?? newMsnBodyId ?? defaultBodyId)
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
                        bodyId: chosenBody,
                        originFacilityId: newMsnOriginId || null,
                        destinationFacilityId: newMsnDestId || null,
                        orbitalDestinationFacilityId: newMsnOrbitalId || null,
                        commodityId: newMsnCommodity,
                        recipeId: newMsnRecipe,
                        autonomyMode: newMsnAutonomy,
                        fidelityMode: newMsnFidelity,
                        routePreference: newMsnRoutePref,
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

              {/* CREATE CAMPAIGN OPERATION */}
              <div className="shell-card" style={{ padding: '0.7rem', display: 'flex', flexDirection: 'column', gap: '0.5rem' }}>
                <div className="ops-pane-title">Create Campaign Operation</div>
                <div className="ops-form-grid">
                  <label className="ops-field">
                    Operation Name
                    <input
                      className="ops-input"
                      placeholder="e.g. Operation Mars Pioneers"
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
                <button
                  type="button"
                  className="shell-btn primary"
                  style={{ minHeight: '42px' }}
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
          )}

          {tab === 'plan' && workspace && (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.65rem' }}>
              <div className="ops-seg-group" role="tablist" aria-label="Planning views">
                <button
                  type="button"
                  className={`ops-seg-btn${planSubTab === 'timeline' ? ' active' : ''}`}
                  onClick={() => setPlanSubTab('timeline')}
                >
                  Timeline &amp; Dry-Run
                </button>
                <button
                  type="button"
                  className={`ops-seg-btn${planSubTab === 'dag' ? ' active' : ''}`}
                  onClick={() => setPlanSubTab('dag')}
                >
                  Dep Graph &amp; Relays
                </button>
              </div>

              {planSubTab === 'timeline' && dryRunReport && (
                <OperationsTimelineView
                  report={dryRunReport}
                  busy={busy}
                  onSelectItem={(id) => selectAndInspect(id)}
                  onRefreshDryRun={() => {
                    void operationsApi
                      .runDryRun(observerMode, observerId, selectedOperation?.operationId ?? null)
                      .then((r) => setDryRunReport(r))
                      .catch((err: unknown) => setError(err instanceof Error ? err.message : 'Dry-run failed.'))
                  }}
                />
              )}

              {planSubTab === 'dag' && (
                <OperationsDagAndRelayView
                  missions={workspace.missions}
                  selectedMissionId={selectedMission?.missionId ?? null}
                  onSelectMission={(id) => selectAndInspect(id)}
                />
              )}
            </div>
          )}
        </section>

        {/* MOBILE BACKDROP + RIGHT PANE / SLIDE-UP BOTTOM SHEET INSPECTOR */}
        <div
          className={`ops-mobile-sheet-backdrop${mobileSheetOpen ? ' mobile-open' : ''}`}
          onClick={() => setMobileSheetOpen(false)}
          aria-hidden={!mobileSheetOpen}
        />

        <aside
          className={`ops-pane ops-inspector-pane${mobileSheetOpen ? ' mobile-open' : ''}`}
          aria-label="Operations contextual inspector"
        >
          <div className="ops-mobile-sheet-header">
            <strong style={{ fontSize: '0.9rem', color: '#e9f6ff' }}>Inspector &amp; Diagnostics</strong>
            <button
              type="button"
              className="shell-btn"
              style={{ minHeight: '36px' }}
              onClick={() => setMobileSheetOpen(false)}
            >
              Done ✕
            </button>
          </div>

          <h3 className="ops-pane-title">Contextual Inspector</h3>

          {selectedMission ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.55rem' }}>
              <div>
                <div className="ops-row-head">
                  <strong>{selectedMission.name}</strong>
                  <span className={`ops-tag ${stateTagClass(selectedMission.state)}`}>{selectedMission.state}</span>
                </div>
                <div className="muted" style={{ fontSize: '0.75rem' }}>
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

              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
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
                    Mark Satisfied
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
                  onClick={() => {
                    void runMutation(
                      operationsApi.postMission(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        missionId: selectedMission.missionId,
                      }),
                    )
                    setMobileSheetOpen(false)
                  }}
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
              <div className="muted" style={{ fontSize: '0.75rem' }}>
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
                  onClick={() => {
                    void runMutation(
                      operationsApi.postOperation(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        operationId: selectedOperation.operationId,
                      }),
                    )
                    setMobileSheetOpen(false)
                  }}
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
              <div className="muted" style={{ fontSize: '0.75rem' }}>
                {selectedQueue.assetKind} · {selectedQueue.steps.length} steps · Repeat:{' '}
                {selectedQueue.repeatQueue ? `On (${selectedQueue.completedCycles} cycles)` : 'Off'}
              </div>
              <div style={{ fontSize: '0.8rem' }}>{selectedQueue.statusMessage}</div>
              <div style={{ display: 'flex', gap: '0.35rem', flexWrap: 'wrap' }}>
                <button
                  type="button"
                  className="shell-btn primary"
                  onClick={() => {
                    setComposerAssetId(selectedQueue.assetId)
                    setTab('command')
                    setMobileSheetOpen(false)
                  }}
                >
                  Edit in Command →
                </button>
                <button
                  type="button"
                  className="shell-btn danger"
                  disabled={busy || seededRunning}
                  onClick={() => {
                    void runMutation(
                      operationsApi.postQueue(observerMode, {
                        instanceId: instId,
                        revision: rev,
                        observerId,
                        action: 'delete',
                        queueId: selectedQueue.queueId,
                      }),
                    )
                    setMobileSheetOpen(false)
                  }}
                >
                  Delete Queue
                </button>
              </div>
            </div>
          ) : selectedRegisterRow ? (
            <div style={{ display: 'flex', flexDirection: 'column', gap: '0.42rem' }}>
              <div className="ops-row-head">
                <strong>{selectedRegisterRow.title}</strong>
                <span className={`ops-tag ${stateTagClass(selectedRegisterRow.state)}`}>
                  {selectedRegisterRow.state}
                </span>
              </div>
              <div className="muted" style={{ fontSize: '0.75rem' }}>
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
                        setTab('command')
                        setMobileSheetOpen(false)
                      }}
                    >
                      Command Entity →
                    </button>
                  )}
                {selectedRegisterRow.bodyId && (
                  <button
                    type="button"
                    className="shell-btn"
                    onClick={() => {
                      setMobileSheetOpen(false)
                      onOpenTarget({
                        kind: 'body',
                        systemId: selectedRegisterRow.systemId,
                        bodyId: selectedRegisterRow.bodyId!,
                      })
                    }}
                  >
                    Open {formatBodyName(selectedRegisterRow.bodyId, workspace?.catalog)} →
                  </button>
                )}
              </div>
            </div>
          ) : (
            <p className="muted" style={{ fontSize: '0.8rem', margin: 0 }}>
              Tap any Operation, Mission, Order Queue, or active unit to inspect controls, fidelity gear, and
              root-cause diagnostics.
            </p>
          )}

          {/* Causal Root-Cause Blocker Chains */}
          <div style={{ marginTop: '0.35rem', display: 'flex', flexDirection: 'column', gap: '0.4rem' }}>
            <div className="ops-pane-title">
              Root-Cause Diagnostics ({workspace?.blockerChains.length ?? 0})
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
                        Jump to {formatBodyName(hop.bodyId, workspace?.catalog)} →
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
            <div className="ops-pane-title">Audit Log</div>
            {(workspace?.history.length ?? 0) === 0 ? (
              <p className="muted" style={{ fontSize: '0.76rem', margin: 0 }}>
                No operations history logged yet.
              </p>
            ) : (
              <div style={{ display: 'flex', flexDirection: 'column', gap: '0.28rem', maxHeight: '240px', overflowY: 'auto' }}>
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
