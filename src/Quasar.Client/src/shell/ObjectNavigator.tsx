import { useMemo, useRef, useState } from 'react'
import type { MapStarSystemItem, MapSystemData, MapSystemObject } from '../map-multiscale/mapDataTypes.ts'
import { objectRefKey, type CampaignFamily, type GlobalObjectRef } from '../map-multiscale/types.ts'

type SystemFilter = 'all' | 'wet' | 'planets' | 'active'
type ObjectFilter = 'all' | 'spacecraft' | 'planet' | 'moon' | 'belt'
type SystemSort = 'distance' | 'name' | 'planets' | 'active'
type ObjectSort = 'orbit' | 'name' | 'radius' | 'kind'

const LONG_PRESS_MS = 480
const MOVE_CANCEL_PX = 8

export type ObjectNavigatorProps = {
  readonly family: CampaignFamily
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly selectedRef: GlobalObjectRef | null
  readonly onSelectAndFocus: (ref: GlobalObjectRef) => void
  readonly onOpenDetails: (ref: GlobalObjectRef) => void
  readonly onExpandSystem?: (system: MapStarSystemItem) => void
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
      if (systemFilter === 'wet' && (sys.wetWorldCount ?? 0) === 0) return false
      if (systemFilter === 'planets' && (sys.planetCount ?? 0) === 0) return false
      if (systemFilter === 'active' && !sys.isActive) return false
      if (query && !sys.displayName.toLowerCase().includes(query) && !sys.systemId.toLowerCase().includes(query)) {
        return false
      }
      return true
    })

    return list.sort((a, b) => {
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

  const systemTree = useMemo(() => {
    if (!activeSystem) return null
    const matchesSearch = (o: MapSystemObject) =>
      !query ||
      o.name.toLowerCase().includes(query) ||
      o.localId.toLowerCase().includes(query) ||
      o.kind.includes(query)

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
      const bodies = activeSystem.objects.filter((o) => o.kind !== 'spacecraft' && matchesSearch(o))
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
        .filter((o) => o.kind === objectFilter && matchesSearch(o))
        .sort((a, b) => compareObjects(a, b, objectSort))
    }

    return { roots, childrenByParent, ships, belts }
  }, [activeSystem, objectFilter, objectSort, query])

  const renderBranch = (node: MapSystemObject) => {
    const key = objectRefKey(node.ref)
    const children = systemTree?.childrenByParent.get(node.localId) ?? []
    const isExpanded = !collapsed.has(key)

    return (
      <li key={key}>
        <div className="nav-tree-row">
          {children.length > 0 ? (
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
            <span className="nav-tree-tag">{node.kind === 'small-body' ? 'body' : node.kind}</span>
          </button>
        </div>
        {children.length > 0 && isExpanded && (
          <ul className="nav-tree-children">{children.map(renderBranch)}</ul>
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
          placeholder={family === 'seeded' ? 'Filter systems, bodies, ships…' : 'Filter bodies or ships…'}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>

      <div className="nav-hint">Tap to focus · Double-click or hold for details</div>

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

          {systemTree.ships.length === 0 && systemTree.roots.length === 0 && systemTree.belts.length === 0 && (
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
              <option value="name">Sort: Name</option>
              <option value="planets">Sort: Planets</option>
              <option value="active">Sort: Active</option>
            </select>
          </div>

          <div className="nav-chips" role="group" aria-label="Filter star systems">
            {(
              [
                ['all', 'All'],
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
                        style={{ background: sys.isActive ? '#87e4bd' : '#efc46b' }}
                        aria-hidden="true"
                      />
                      <span>{sys.displayName}</span>
                    </span>
                    <span className={`nav-tree-tag ${sys.isActive ? 'ship' : ''}`}>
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
