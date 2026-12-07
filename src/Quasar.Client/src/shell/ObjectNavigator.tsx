import { useMemo, useRef, useState } from 'react'
import type { MapStarSystemItem, MapSystemData, MapSystemObject } from '../map-multiscale/mapDataTypes.ts'
import { objectRefKey, type CampaignFamily, type GlobalObjectRef } from '../map-multiscale/types.ts'
import type { SystemTerrestrialSummary, TerrestrialTreeEntry } from '../planets/planetary.ts'
import { operationalStateLabel } from '../planets/terrestrialMapGeometry.ts'
import type { CampaignAssetsResponse } from './shellApi.ts'

type SystemFilter = 'all' | 'assets' | 'wet' | 'planets' | 'active'
type ObjectFilter = 'all' | 'spacecraft' | 'terrestrial' | 'planet' | 'moon' | 'belt'
type SystemSort = 'distance' | 'assets' | 'name' | 'planets' | 'active'
type ObjectSort = 'orbit' | 'name' | 'radius' | 'kind'

const LONG_PRESS_MS = 480
const MOVE_CANCEL_PX = 8

export type ObjectNavigatorProps = {
  readonly family: CampaignFamily
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly terrestrialSummary?: SystemTerrestrialSummary | null
  readonly campaignAssets?: CampaignAssetsResponse | null
  readonly selectedRef: GlobalObjectRef | null
  readonly onSelectAndFocus: (ref: GlobalObjectRef) => void
  readonly onOpenDetails: (ref: GlobalObjectRef) => void
  readonly onExpandSystem?: (system: MapStarSystemItem) => void
}

function terrestrialDotColor(kind: TerrestrialTreeEntry['kind']): string {
  switch (kind) {
    case 'tankCompany':
    case 'groundVehicle':
      return '#e5b85a'
    case 'navalShip':
      return '#5ec6f2'
    case 'submarine':
      return '#3a82c4'
    case 'atmosphericCraft':
    case 'atmosphericVehicle':
      return '#7cd9ff'
    case 'subterraneanFacility':
      return '#c48bf2'
    default:
      return '#6be2a8'
  }
}

function terrestrialEntryRef(
  entry: TerrestrialTreeEntry,
  sectorHint?: { readonly x: number; readonly y: number; readonly z: number },
): GlobalObjectRef {
  if (entry.kind === 'surfaceFacility' || entry.kind === 'subterraneanFacility' || entry.kind === 'installation') {
    return {
      kind: 'installation',
      systemId: entry.systemId,
      bodyId: entry.bodyId,
      installationId: entry.id,
      sectorHint,
    }
  }
  return {
    kind: 'surface-vehicle',
    systemId: entry.systemId,
    bodyId: entry.bodyId,
    vehicleId: entry.id,
    sectorHint,
  }
}

function kindDotColor(kind: MapSystemObject['kind']): string {
  switch (kind) {
    case 'star':
      return '#efc46b'
    case 'planet':
      return '#6ab2dc'
    case 'moon':
      return '#a9b5c4'
    case 'spacecraft':
      return '#87e4bd'
    case 'station':
      return '#e99dcd'
    default:
      return '#8798a8'
  }
}

function compareObjects(a: MapSystemObject, b: MapSystemObject, sort: ObjectSort): number {
  if (sort === 'name') return a.name.localeCompare(b.name, undefined, { numeric: true })
  if (sort === 'radius') return (b.radiusKm - a.radiusKm) || a.name.localeCompare(b.name, undefined, { numeric: true })
  if (sort === 'kind') {
    const rank = (k: MapSystemObject['kind']) =>
      k === 'star' ? 0 : k === 'spacecraft' ? 1 : k === 'planet' ? 2 : k === 'moon' ? 3 : k === 'station' ? 4 : 5
    return (rank(a.kind) - rank(b.kind)) || a.name.localeCompare(b.name, undefined, { numeric: true })
  }
  // Default 'orbit': stars first, then inner-to-outer by orbital semi-major axis, then numeric name
  if (a.kind === 'star' && b.kind !== 'star') return -1
  if (b.kind === 'star' && a.kind !== 'star') return 1
  const aSma = a.orbit?.semiMajorAxisKm ?? Number.POSITIVE_INFINITY
  const bSma = b.orbit?.semiMajorAxisKm ?? Number.POSITIVE_INFINITY
  if (aSma !== bSma) return aSma - bSma
  return a.name.localeCompare(b.name, undefined, { numeric: true })
}

type RowPressState = {
  timer: number | null
  startX: number
  startY: number
  longPressed: boolean
}

export default function ObjectNavigator({
  family,
  systems,
  activeSystem,
  terrestrialSummary,
  campaignAssets,
  selectedRef,
  onSelectAndFocus,
  onOpenDetails,
  onExpandSystem,
}: ObjectNavigatorProps) {
  const [search, setSearch] = useState('')
  const [systemFilter, setSystemFilter] = useState<SystemFilter>('all')
  const [objectFilter, setObjectFilter] = useState<ObjectFilter>('all')
  const [systemSort, setSystemSort] = useState<SystemSort>('distance')
  const [objectSort, setObjectSort] = useState<ObjectSort>('orbit')
  const [collapsed, setCollapsed] = useState<Set<string>>(() => new Set())
  const pressRef = useRef<RowPressState>({ timer: null, startX: 0, startY: 0, longPressed: false })

  const clearLongPress = () => {
    if (pressRef.current.timer !== null) {
      window.clearTimeout(pressRef.current.timer)
      pressRef.current.timer = null
    }
  }

  const rowHandlers = (ref: GlobalObjectRef, extraTap?: () => void) => ({
    onPointerDown: (e: React.PointerEvent) => {
      if (e.button !== 0) return
      clearLongPress()
      pressRef.current = {
        timer: window.setTimeout(() => {
          pressRef.current.timer = null
          pressRef.current.longPressed = true
          onOpenDetails(ref)
        }, LONG_PRESS_MS),
        startX: e.clientX,
        startY: e.clientY,
        longPressed: false,
      }
    },
    onPointerMove: (e: React.PointerEvent) => {
      if (pressRef.current.timer === null) return
      if (Math.hypot(e.clientX - pressRef.current.startX, e.clientY - pressRef.current.startY) > MOVE_CANCEL_PX) {
        clearLongPress()
      }
    },
    onPointerUp: () => clearLongPress(),
    onPointerCancel: () => clearLongPress(),
    onClick: () => {
      if (pressRef.current.longPressed) {
        pressRef.current.longPressed = false
        return
      }
      extraTap?.()
      onSelectAndFocus(ref)
    },
    onDoubleClick: (e: React.MouseEvent) => {
      e.preventDefault()
      clearLongPress()
      onOpenDetails(ref)
    },
  })

  const toggleCollapse = (key: string) => {
    setCollapsed((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else next.add(key)
      return next
    })
  }

  const query = search.trim().toLowerCase()
  const selectedKey = selectedRef ? objectRefKey(selectedRef) : null

  const filteredSystems = useMemo(() => {
    const list = systems.filter((sys) => {
      if (systemFilter === 'assets' && (sys.spacecraftCount ?? 0) === 0 && (sys.terrestrialCount ?? 0) === 0) return false
      if (systemFilter === 'wet' && (sys.wetWorldCount ?? 0) === 0) return false
      if (systemFilter === 'planets' && (sys.planetCount ?? 0) === 0) return false
      if (systemFilter === 'active' && !sys.isActive) return false
      if (query && !sys.displayName.toLowerCase().includes(query) && !sys.systemId.toLowerCase().includes(query)) {
        return false
      }
      return true
    })

    return list.sort((a, b) => {
      if (systemSort === 'assets') {
        const aTotal = (a.spacecraftCount ?? 0) + (a.terrestrialCount ?? 0)
        const bTotal = (b.spacecraftCount ?? 0) + (b.terrestrialCount ?? 0)
        if (bTotal !== aTotal) return bTotal - aTotal
      }
      if (systemSort === 'name') return a.displayName.localeCompare(b.displayName, undefined, { numeric: true })
      if (systemSort === 'planets') {
        return ((b.planetCount ?? -1) - (a.planetCount ?? -1)) || (a.distanceLightYears ?? 0) - (b.distanceLightYears ?? 0)
      }
      if (systemSort === 'active') {
        if (a.isActive !== b.isActive) return a.isActive ? -1 : 1
      }
      return (a.distanceLightYears ?? 0) - (b.distanceLightYears ?? 0) || a.displayName.localeCompare(b.displayName)
    })
  }, [systems, systemFilter, systemSort, query])

  const filteredGlobalAssets = useMemo(() => {
    if (!campaignAssets || campaignAssets.systems.length === 0) return []
    if (!query) return campaignAssets.systems
    return campaignAssets.systems
      .map((sys) => {
        const sysMatches =
          sys.displayName.toLowerCase().includes(query) ||
          sys.systemId.toLowerCase().includes(query)
        if (sysMatches) return sys
        const spacecraft = sys.spacecraft.filter(
          (s) => s.name.toLowerCase().includes(query) || s.id.toLowerCase().includes(query) || 'ship'.includes(query),
        )
        const bodies = sys.bodies
          .map((body) => {
            const bodyMatches =
              body.bodyName.toLowerCase().includes(query) ||
              body.bodyId.toLowerCase().includes(query)
            if (bodyMatches) return body
            const entries = body.entries.filter(
              (e) =>
                e.label.toLowerCase().includes(query) ||
                e.kind.toLowerCase().includes(query) ||
                e.domain.toLowerCase().includes(query) ||
                e.operationalState.toLowerCase().includes(query),
            )
            return entries.length > 0 ? { ...body, entries } : null
          })
          .filter((b): b is NonNullable<typeof b> => b !== null)
        if (spacecraft.length === 0 && bodies.length === 0) return null
        return { ...sys, spacecraft, bodies }
      })
      .filter((s): s is NonNullable<typeof s> => s !== null)
  }, [campaignAssets, query])

  const systemTree = useMemo(() => {
    if (!activeSystem) return null
    const matchesSearch = (o: MapSystemObject) =>
      !query ||
      o.name.toLowerCase().includes(query) ||
      o.localId.toLowerCase().includes(query) ||
      o.kind.includes(query)

    const terrestrialByBody = new Map<string, TerrestrialTreeEntry[]>()
    const matchingTerrestrial: TerrestrialTreeEntry[] = []
    if (terrestrialSummary && terrestrialSummary.systemId === activeSystem.systemId) {
      for (const entry of terrestrialSummary.entries) {
        const matchesEntry =
          !query ||
          entry.label.toLowerCase().includes(query) ||
          entry.kind.toLowerCase().includes(query) ||
          entry.domain.toLowerCase().includes(query) ||
          entry.operationalState.toLowerCase().includes(query)
        if (!matchesEntry) continue
        matchingTerrestrial.push(entry)
        const list = terrestrialByBody.get(entry.bodyId) ?? []
        list.push(entry)
        terrestrialByBody.set(entry.bodyId, list)
      }
    }

    const ships =
      objectFilter === 'all' || objectFilter === 'spacecraft'
        ? activeSystem.objects
            .filter((o) => o.kind === 'spacecraft' && matchesSearch(o))
            .sort((a, b) => compareObjects(a, b, objectSort))
        : []

    const belts =
      objectFilter === 'all' || objectFilter === 'belt'
        ? activeSystem.belts
            .filter((b) => !query || b.name.toLowerCase().includes(query))
            .sort((a, b) =>
              objectSort === 'name'
                ? a.name.localeCompare(b.name, undefined, { numeric: true })
                : a.innerRadiusKm - b.innerRadiusKm,
            )
        : []

    let roots: MapSystemObject[] = []
    const childrenByParent = new Map<string, MapSystemObject[]>()

    if (objectFilter === 'all') {
      const bodies = activeSystem.objects.filter(
        (o) => o.kind !== 'spacecraft' && (matchesSearch(o) || terrestrialByBody.has(o.localId)),
      )
      const bodyIds = new Set(bodies.map((b) => b.localId))
      for (const body of bodies) {
        if (body.parentId && bodyIds.has(body.parentId)) {
          const list = childrenByParent.get(body.parentId) ?? []
          list.push(body)
          childrenByParent.set(body.parentId, list)
        } else {
          roots.push(body)
        }
      }
      roots.sort((a, b) => compareObjects(a, b, objectSort))
      for (const list of childrenByParent.values()) {
        list.sort((a, b) => compareObjects(a, b, objectSort))
      }
    } else if (objectFilter === 'planet' || objectFilter === 'moon') {
      roots = activeSystem.objects
        .filter((o) => o.kind === objectFilter && (matchesSearch(o) || terrestrialByBody.has(o.localId)))
        .sort((a, b) => compareObjects(a, b, objectSort))
    }

    return { roots, childrenByParent, ships, belts, terrestrialByBody, matchingTerrestrial }
  }, [activeSystem, terrestrialSummary, objectFilter, objectSort, query])

  const activeSystemSector = useMemo(
    () => (activeSystem ? systems.find((s) => s.systemId === activeSystem.systemId)?.sectorHint : undefined),
    [activeSystem, systems],
  )

  const renderTerrestrialRow = (
    entry: TerrestrialTreeEntry,
    sectorOverride?: { readonly x: number; readonly y: number; readonly z: number },
  ) => {
    const ref = terrestrialEntryRef(entry, sectorOverride ?? activeSystemSector)
    const key = objectRefKey(ref)
    return (
      <li key={key} className="nav-tree-row">
        <span className="nav-tree-toggle nav-tree-leaf" aria-hidden="true">
          ·
        </span>
        <button
          type="button"
          className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
          title={`${entry.label} (${operationalStateLabel(entry.operationalState)}) — tap to open planetary workspace`}
          onClick={() => onOpenDetails(ref)}
        >
          <span className="nav-tree-name">
            <span className="nav-kind-dot" style={{ background: terrestrialDotColor(entry.kind) }} aria-hidden="true" />
            <span>
              {entry.label}
              {entry.quantity > 1 ? ` ×${entry.quantity}` : ''}
            </span>
          </span>
          <span className="nav-tree-tag">
            {entry.operationalState === 'MovingDirect' || entry.operationalState === 'FollowingRoute'
              ? 'moving'
              : entry.kind === 'atmosphericCraft'
                ? 'air'
                : entry.kind === 'navalShip'
                  ? 'nav'
                  : entry.kind === 'submarine'
                    ? 'sub'
                    : entry.kind === 'tankCompany'
                      ? 'gnd'
                      : 'fac'}
          </span>
        </button>
      </li>
    )
  }

  const renderBranch = (node: MapSystemObject) => {
    const key = objectRefKey(node.ref)
    const children = systemTree?.childrenByParent.get(node.localId) ?? []
    const terrestrialChildren = systemTree?.terrestrialByBody.get(node.localId) ?? []
    const hasChildren = children.length > 0 || terrestrialChildren.length > 0
    const isExpanded = !collapsed.has(key)

    return (
      <li key={key}>
        <div className="nav-tree-row">
          {hasChildren ? (
            <button
              type="button"
              className="nav-tree-toggle"
              aria-label={isExpanded ? `Collapse ${node.name}` : `Expand ${node.name}`}
              onClick={() => toggleCollapse(key)}
            >
              {isExpanded ? '▾' : '▸'}
            </button>
          ) : (
            <span className="nav-tree-toggle nav-tree-leaf" aria-hidden="true">
              ·
            </span>
          )}
          <button
            type="button"
            className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
            title={`${node.name} — tap to focus, double-click or hold for details`}
            {...rowHandlers(node.ref)}
          >
            <span className="nav-tree-name">
              <span className="nav-kind-dot" style={{ background: kindDotColor(node.kind) }} aria-hidden="true" />
              <span>{node.name}</span>
            </span>
            <span className="nav-tree-tag">
              {terrestrialChildren.length > 0 ? `${terrestrialChildren.length} surf` : node.kind === 'small-body' ? 'body' : node.kind}
            </span>
          </button>
        </div>
        {hasChildren && isExpanded && (
          <ul className="nav-tree-children">
            {terrestrialChildren.map((entry) => renderTerrestrialRow(entry))}
            {children.map(renderBranch)}
          </ul>
        )}
      </li>
    )
  }

  return (
    <div className="workbench-pane-scroll nav-compact-pane" aria-label="Object navigator">
      <div className="nav-header-bar">
        <strong className="nav-title">Objects</strong>
        <span className="nav-count">
          {family === 'seeded'
            ? `${filteredSystems.length} sys`
            : `${activeSystem?.objects.length ?? 0} obj`}
        </span>
      </div>

      <div className="nav-search-row">
        <input
          type="search"
          aria-label="Search objects and systems"
          placeholder={family === 'seeded' ? 'Find systems, ships, units…' : 'Filter bodies or ships…'}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>

      <div className="nav-hint">Tap to focus · Double-click or hold for details</div>

      {/* Global Deployed Forces Hierarchy (always accessible from anywhere in the galaxy!) */}
      {family === 'seeded' && campaignAssets && (campaignAssets.totalSpacecraft > 0 || campaignAssets.totalTerrestrial > 0) && (
        <section className="nav-section" aria-label="Deployed forces across galaxy">
          <div className="nav-section-head">
            <button
              type="button"
              className="nav-tree-toggle"
              style={{ width: 'auto', padding: '0 0.2rem', gap: '0.25rem', display: 'inline-flex', alignItems: 'center' }}
              aria-label={collapsed.has('section:deployed-forces') ? 'Expand Deployed Forces' : 'Collapse Deployed Forces'}
              onClick={() => toggleCollapse('section:deployed-forces')}
            >
              <span>{collapsed.has('section:deployed-forces') ? '▸' : '▾'}</span>
              <span className="nav-section-label">Deployed Forces</span>
            </button>
            <span className="nav-count" style={{ color: '#87e4bd' }}>
              {campaignAssets.totalSpacecraft > 0 ? `▲${campaignAssets.totalSpacecraft}` : ''}
              {campaignAssets.totalSpacecraft > 0 && campaignAssets.totalTerrestrial > 0 ? ' · ' : ''}
              {campaignAssets.totalTerrestrial > 0 ? `◆${campaignAssets.totalTerrestrial}` : ''}
            </span>
          </div>

          {!collapsed.has('section:deployed-forces') && (
            filteredGlobalAssets.length > 0 ? (
              <ul className="nav-tree-list">
                {filteredGlobalAssets.map((assetSys) => {
                  const sectorHint = { x: assetSys.sectorX, y: assetSys.sectorY, z: assetSys.sectorZ }
                  const sysRef: GlobalObjectRef = { kind: 'system', systemId: assetSys.systemId, sectorHint }
                  const sysKey = `assets:${assetSys.systemId}`
                  const sysExpanded = !collapsed.has(sysKey)
                  return (
                    <li key={sysKey}>
                      <div className="nav-tree-row">
                        <button
                          type="button"
                          className="nav-tree-toggle"
                          aria-label={sysExpanded ? `Collapse ${assetSys.displayName}` : `Expand ${assetSys.displayName}`}
                          onClick={() => toggleCollapse(sysKey)}
                        >
                          {sysExpanded ? '▾' : '▸'}
                        </button>
                        <button
                          type="button"
                          className={`nav-tree-item ${selectedKey === objectRefKey(sysRef) ? 'selected' : ''}`}
                          title={`${assetSys.displayName} — tap to jump to system`}
                          {...rowHandlers(sysRef)}
                        >
                          <span className="nav-tree-name">
                            <span className="nav-kind-dot" style={{ background: '#87e4bd' }} aria-hidden="true" />
                            <span>{assetSys.displayName}</span>
                          </span>
                          <span className="nav-tree-tag ship">
                            {assetSys.spacecraftCount > 0 ? `▲${assetSys.spacecraftCount}` : ''}
                            {assetSys.spacecraftCount > 0 && assetSys.terrestrialCount > 0 ? ' ' : ''}
                            {assetSys.terrestrialCount > 0 ? `◆${assetSys.terrestrialCount}` : ''}
                          </span>
                        </button>
                      </div>

                      {sysExpanded && (
                        <ul className="nav-tree-children">
                          {assetSys.spacecraft.map((ship) => {
                            const shipRef: GlobalObjectRef = {
                              kind: 'spacecraft',
                              systemId: assetSys.systemId,
                              spacecraftId: ship.id,
                            }
                            const shipKey = objectRefKey(shipRef)
                            return (
                              <li key={`asset-ship:${shipKey}`} className="nav-tree-row">
                                <span className="nav-tree-toggle nav-tree-leaf" aria-hidden="true">
                                  ▸
                                </span>
                                <button
                                  type="button"
                                  className={`nav-tree-item ${selectedKey === shipKey ? 'selected' : ''}`}
                                  title={`${ship.name} in ${assetSys.displayName} — tap to focus, double-click or hold for details`}
                                  {...rowHandlers(shipRef)}
                                >
                                  <span className="nav-tree-name">
                                    <span className="nav-kind-dot" style={{ background: '#87e4bd' }} aria-hidden="true" />
                                    <span>{ship.name}</span>
                                  </span>
                                  <span className="nav-tree-tag ship">ship</span>
                                </button>
                              </li>
                            )
                          })}

                          {assetSys.bodies.map((body) => {
                            const bodyRef: GlobalObjectRef = {
                              kind: 'body',
                              systemId: assetSys.systemId,
                              bodyId: body.bodyId,
                              sectorHint,
                            }
                            const bodyKey = `assets-body:${assetSys.systemId}:${body.bodyId}`
                            const bodyExpanded = !collapsed.has(bodyKey)
                            return (
                              <li key={bodyKey}>
                                <div className="nav-tree-row">
                                  <button
                                    type="button"
                                    className="nav-tree-toggle"
                                    aria-label={bodyExpanded ? `Collapse ${body.bodyName}` : `Expand ${body.bodyName}`}
                                    onClick={() => toggleCollapse(bodyKey)}
                                  >
                                    {bodyExpanded ? '▾' : '▸'}
                                  </button>
                                  <button
                                    type="button"
                                    className={`nav-tree-item ${selectedKey === objectRefKey(bodyRef) ? 'selected' : ''}`}
                                    title={`${body.bodyName} (${body.summary.totalEntities} surface) — tap to open planetary workspace`}
                                    onClick={() => onOpenDetails(bodyRef)}
                                  >
                                    <span className="nav-tree-name">
                                      <span className="nav-kind-dot" style={{ background: '#6ab2dc' }} aria-hidden="true" />
                                      <span>{body.bodyName}</span>
                                    </span>
                                    <span className="nav-tree-tag" style={{ color: '#efc46b' }}>
                                      ◆{body.summary.totalEntities}
                                    </span>
                                  </button>
                                </div>
                                {bodyExpanded && body.entries.length > 0 && (
                                  <ul className="nav-tree-children">
                                    {body.entries.map((entry) => renderTerrestrialRow(entry, sectorHint))}
                                  </ul>
                                )}
                              </li>
                            )
                          })}
                        </ul>
                      )}
                    </li>
                  )
                })}
              </ul>
            ) : (
              <p className="muted" style={{ margin: '0.15rem 0', fontSize: '0.73rem' }}>
                No deployed units match “{search}”.
              </p>
            )
          )}
        </section>
      )}

      {/* Active System Tree */}
      {activeSystem && systemTree && (
        <section className="nav-section" aria-label="Current system objects">
          <div className="nav-section-head">
            <span className="nav-section-label">{activeSystem.displayName}</span>
            <select
              className="nav-sort-select"
              aria-label="Sort system objects"
              value={objectSort}
              onChange={(e) => setObjectSort(e.target.value as ObjectSort)}
            >
              <option value="orbit">Sort: Orbit</option>
              <option value="name">Sort: Name</option>
              <option value="radius">Sort: Size</option>
              <option value="kind">Sort: Type</option>
            </select>
          </div>

          <div className="nav-chips" role="group" aria-label="Filter system objects">
            {(
              [
                ['all', 'All'],
                ['spacecraft', 'Ships'],
                ['terrestrial', 'Surface'],
                ['planet', 'Planets'],
                ['moon', 'Moons'],
                ['belt', 'Belts'],
              ] as const
            ).map(([id, label]) => (
              <button
                key={id}
                type="button"
                className={`nav-chip ${objectFilter === id ? 'active' : ''}`}
                onClick={() => setObjectFilter(id)}
              >
                {label}
              </button>
            ))}
          </div>

          {systemTree.ships.length > 0 && (
            <ul className="nav-tree-list">
              {systemTree.ships.map((ship) => {
                const key = objectRefKey(ship.ref)
                return (
                  <li key={key} className="nav-tree-row">
                    <span className="nav-tree-toggle nav-tree-leaf" aria-hidden="true">
                      ▸
                    </span>
                    <button
                      type="button"
                      className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                      title={`${ship.name} — tap to focus, double-click or hold for details`}
                      {...rowHandlers(ship.ref)}
                    >
                      <span className="nav-tree-name">
                        <span className="nav-kind-dot" style={{ background: '#87e4bd' }} aria-hidden="true" />
                        <span>{ship.name}</span>
                      </span>
                      <span className="nav-tree-tag ship">ship</span>
                    </button>
                  </li>
                )
              })}
            </ul>
          )}

          {systemTree.roots.length > 0 && (
            <ul className="nav-tree-list">{systemTree.roots.map(renderBranch)}</ul>
          )}

          {systemTree.belts.length > 0 && (
            <ul className="nav-tree-list">
              {systemTree.belts.map((belt) => {
                const key = objectRefKey(belt.ref)
                return (
                  <li key={key} className="nav-tree-row">
                    <span className="nav-tree-toggle nav-tree-leaf" aria-hidden="true">
                      ·
                    </span>
                    <button
                      type="button"
                      className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                      title={`${belt.name} — tap to focus, double-click or hold for details`}
                      {...rowHandlers(belt.ref)}
                    >
                      <span className="nav-tree-name">
                        <span className="nav-kind-dot" style={{ background: '#8ba4b8' }} aria-hidden="true" />
                        <span>{belt.name}</span>
                      </span>
                      <span className="nav-tree-tag">belt</span>
                    </button>
                  </li>
                )
              })}
            </ul>
          )}

          {objectFilter === 'terrestrial' && systemTree.matchingTerrestrial.length > 0 && (
            <ul className="nav-tree-list">
              {systemTree.matchingTerrestrial.map((entry) => renderTerrestrialRow(entry))}
            </ul>
          )}

          {systemTree.ships.length === 0 &&
            systemTree.roots.length === 0 &&
            systemTree.belts.length === 0 &&
            (objectFilter !== 'terrestrial' || systemTree.matchingTerrestrial.length === 0) && (
            <p className="muted" style={{ margin: '0.15rem 0', fontSize: '0.74rem' }}>
              No matching objects in {activeSystem.displayName}.
            </p>
          )}
        </section>
      )}

      {/* Galactic Region Systems Tree (Seeded Campaigns) */}
      {family === 'seeded' && (
        <section className="nav-section" aria-label="Known star systems">
          <div className="nav-section-head">
            <span className="nav-section-label">Star Systems</span>
            <select
              className="nav-sort-select"
              aria-label="Sort star systems"
              value={systemSort}
              onChange={(e) => setSystemSort(e.target.value as SystemSort)}
            >
              <option value="distance">Sort: Dist</option>
              <option value="assets">Sort: Assets</option>
              <option value="name">Sort: Name</option>
              <option value="planets">Sort: Planets</option>
              <option value="active">Sort: Active</option>
            </select>
          </div>

          <div className="nav-chips" role="group" aria-label="Filter star systems">
            {(
              [
                ['all', 'All'],
                ['assets', 'Assets'],
                ['wet', 'Wet'],
                ['planets', 'Planets'],
                ['active', 'Active'],
              ] as const
            ).map(([id, label]) => (
              <button
                key={id}
                type="button"
                className={`nav-chip ${systemFilter === id ? 'active' : ''}`}
                onClick={() => setSystemFilter(id)}
              >
                {label}
              </button>
            ))}
          </div>

          <ul className="nav-tree-list">
            {filteredSystems.slice(0, 150).map((sys) => {
              const ref: GlobalObjectRef = { kind: 'system', systemId: sys.systemId, sectorHint: sys.sectorHint }
              const key = objectRefKey(ref)
              const hasShips = (sys.spacecraftCount ?? 0) > 0
              const hasSurf = (sys.terrestrialCount ?? 0) > 0
              const hasAnyAsset = hasShips || hasSurf
              return (
                <li key={key} className="nav-tree-row">
                  <button
                    type="button"
                    className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                    title={`${sys.displayName} — tap to focus, double-click or hold for details`}
                    {...rowHandlers(ref, () => onExpandSystem?.(sys))}
                  >
                    <span className="nav-tree-name">
                      <span
                        className="nav-kind-dot"
                        style={{ background: hasAnyAsset || sys.isActive ? '#87e4bd' : '#efc46b' }}
                        aria-hidden="true"
                      />
                      <span>{sys.displayName}</span>
                    </span>
                    <span className={`nav-tree-tag ${hasAnyAsset || sys.isActive ? 'ship' : ''}`}>
                      {hasShips ? `▲${sys.spacecraftCount} ` : ''}
                      {hasSurf ? `◆${sys.terrestrialCount} ` : ''}
                      {sys.spectralClass ? `${sys.spectralClass} ` : ''}
                      {sys.distanceLightYears != null ? `${sys.distanceLightYears.toFixed(1)} ly` : ''}
                    </span>
                  </button>
                </li>
              )
            })}
            {filteredSystems.length === 0 && (
              <li className="muted" style={{ fontSize: '0.74rem', padding: '0.2rem 0' }}>
                No matching systems in current view.
              </li>
            )}
          </ul>
        </section>
      )}
    </div>
  )
}
