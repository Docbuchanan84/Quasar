import { useMemo, useState } from 'react'
import type { MapStarSystemItem, MapSystemData, MapSystemObject } from '../map-multiscale/mapDataTypes.ts'
import { objectRefKey, type CampaignFamily, type GlobalObjectRef } from '../map-multiscale/types.ts'

type SystemFilter = 'all' | 'wet' | 'planets' | 'active'

export type ObjectNavigatorProps = {
  readonly family: CampaignFamily
  readonly systems: readonly MapStarSystemItem[]
  readonly activeSystem: MapSystemData | null
  readonly selectedRef: GlobalObjectRef | null
  readonly onSelect: (ref: GlobalObjectRef) => void
  readonly onFocus: (ref: GlobalObjectRef) => void
  readonly onExpandSystem?: (system: MapStarSystemItem) => void
}

function renderSystemObjectBranch(
  node: MapSystemObject,
  childrenByParent: Map<string, MapSystemObject[]>,
  expanded: ReadonlySet<string>,
  selectedKey: string | null,
  toggleExpand: (key: string) => void,
  onSelect: (ref: GlobalObjectRef) => void,
  onFocus: (ref: GlobalObjectRef) => void,
) {
  const key = objectRefKey(node.ref)
  const children = childrenByParent.get(node.localId) ?? []
  const isExpanded = expanded.has(key)

  return (
    <li key={key}>
      <div className="nav-tree-row">
        {children.length > 0 ? (
          <button
            type="button"
            className="nav-tree-toggle"
            aria-label={isExpanded ? `Collapse ${node.name}` : `Expand ${node.name}`}
            onClick={() => toggleExpand(key)}
          >
            {isExpanded ? '▾' : '▸'}
          </button>
        ) : (
          <span className="nav-tree-toggle" aria-hidden="true">
            ·
          </span>
        )}
        <button
          type="button"
          className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
          onClick={() => onSelect(node.ref)}
        >
          <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{node.name}</span>
          <span style={{ fontSize: '0.7rem', color: '#7ea1bc', textTransform: 'uppercase' }}>{node.kind}</span>
        </button>
        <button
          type="button"
          className="nav-tree-focus"
          title={`Focus ${node.name}`}
          onClick={() => onFocus(node.ref)}
        >
          Go
        </button>
      </div>
      {children.length > 0 && isExpanded && (
        <ul className="nav-tree-children">
          {children.map((child) =>
            renderSystemObjectBranch(child, childrenByParent, expanded, selectedKey, toggleExpand, onSelect, onFocus),
          )}
        </ul>
      )}
    </li>
  )
}

export default function ObjectNavigator({
  family,
  systems,
  activeSystem,
  selectedRef,
  onSelect,
  onFocus,
  onExpandSystem,
}: ObjectNavigatorProps) {
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState<SystemFilter>('all')
  const [expanded, setExpanded] = useState<Set<string>>(() => {
    const initial = new Set<string>(['group:spacecraft', 'group:belts', 'group:interstellar'])
    if (activeSystem) {
      initial.add(`system:${activeSystem.systemId}`)
      if (activeSystem.primaryBodyId) {
        initial.add(`body:${activeSystem.systemId}:${activeSystem.primaryBodyId}`)
      }
    }
    return initial
  })

  const toggleExpand = (key: string, sys?: MapStarSystemItem) => {
    setExpanded((prev) => {
      const next = new Set(prev)
      if (next.has(key)) next.delete(key)
      else {
        next.add(key)
        if (sys) onExpandSystem?.(sys)
      }
      return next
    })
  }

  const query = search.trim().toLowerCase()
  const selectedKey = selectedRef ? objectRefKey(selectedRef) : null

  const filteredSystems = useMemo(() => {
    return systems.filter((sys) => {
      if (filter === 'wet' && (sys.wetWorldCount ?? 0) === 0) return false
      if (filter === 'planets' && (sys.planetCount ?? 0) === 0) return false
      if (filter === 'active' && !sys.isActive) return false
      if (query && !sys.displayName.toLowerCase().includes(query) && !sys.systemId.toLowerCase().includes(query)) {
        return false
      }
      return true
    })
  }, [systems, filter, query])

  const systemTree = useMemo(() => {
    if (!activeSystem) return null
    const matching = query
      ? activeSystem.objects.filter(
          (o) => o.name.toLowerCase().includes(query) || o.localId.toLowerCase().includes(query) || o.kind.includes(query),
        )
      : activeSystem.objects

    const ships = matching.filter((o) => o.kind === 'spacecraft')
    const bodies = matching.filter((o) => o.kind !== 'spacecraft')
    const childrenByParent = new Map<string, MapSystemObject[]>()
    const roots: MapSystemObject[] = []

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

    const belts = query
      ? activeSystem.belts.filter((b) => b.name.toLowerCase().includes(query))
      : activeSystem.belts

    return { roots, childrenByParent, ships, belts }
  }, [activeSystem, query])

  return (
    <div className="workbench-pane-scroll" aria-label="Object navigator">
      <div className="shell-row">
        <strong style={{ fontSize: '0.84rem', letterSpacing: '0.06em', textTransform: 'uppercase', color: '#9cbcd3' }}>
          Objects
        </strong>
        {family === 'seeded' && (
          <span style={{ fontSize: '0.72rem', color: '#7ea2bd' }}>{filteredSystems.length} systems</span>
        )}
      </div>

      <div className="nav-search-row">
        <input
          type="search"
          aria-label="Search objects and systems"
          placeholder={family === 'seeded' ? 'Filter systems or bodies…' : 'Filter bodies or ships…'}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>

      {family === 'seeded' && (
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
              className={`nav-chip ${filter === id ? 'active' : ''}`}
              onClick={() => setFilter(id)}
            >
              {label}
            </button>
          ))}
        </div>
      )}

      {/* Active System Tree */}
      {activeSystem && systemTree && (
        <div>
          <div
            style={{
              fontSize: '0.72rem',
              color: '#7fa4bf',
              textTransform: 'uppercase',
              letterSpacing: '0.08em',
              marginBottom: '0.3rem',
            }}
          >
            Current System · {activeSystem.displayName}
          </div>

          {systemTree.ships.length > 0 && (
            <div style={{ marginBottom: '0.45rem' }}>
              <div style={{ fontSize: '0.72rem', color: '#87e4bd', marginBottom: '0.2rem' }}>
                Spacecraft ({systemTree.ships.length})
              </div>
              <ul className="nav-tree-list">
                {systemTree.ships.map((ship) => {
                  const key = objectRefKey(ship.ref)
                  return (
                    <li key={key} className="nav-tree-row">
                      <button
                        type="button"
                        className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                        onClick={() => onSelect(ship.ref)}
                      >
                        <span>{ship.name}</span>
                        <span style={{ fontSize: '0.7rem', color: '#87e4bd' }}>SHIP</span>
                      </button>
                      <button
                        type="button"
                        className="nav-tree-focus"
                        onClick={() => onFocus(ship.ref)}
                      >
                        Go
                      </button>
                    </li>
                  )
                })}
              </ul>
            </div>
          )}

          <ul className="nav-tree-list">
            {systemTree.roots.map((root) =>
              renderSystemObjectBranch(
                root,
                systemTree.childrenByParent,
                expanded,
                selectedKey,
                toggleExpand,
                onSelect,
                onFocus,
              ),
            )}
          </ul>

          {systemTree.belts.length > 0 && (
            <div style={{ marginTop: '0.45rem' }}>
              <div style={{ fontSize: '0.72rem', color: '#8da9be', marginBottom: '0.2rem' }}>
                Belts ({systemTree.belts.length})
              </div>
              <ul className="nav-tree-list">
                {systemTree.belts.map((belt) => {
                  const key = objectRefKey(belt.ref)
                  return (
                    <li key={key} className="nav-tree-row">
                      <button
                        type="button"
                        className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                        onClick={() => onSelect(belt.ref)}
                      >
                        <span>{belt.name}</span>
                        <span style={{ fontSize: '0.7rem', color: '#7ea1bc' }}>BELT</span>
                      </button>
                    </li>
                  )
                })}
              </ul>
            </div>
          )}
        </div>
      )}

      {/* Galactic Region Systems Tree (Seeded Campaigns) */}
      {family === 'seeded' && (
        <div style={{ marginTop: '0.35rem' }}>
          <div
            style={{
              fontSize: '0.72rem',
              color: '#7fa4bf',
              textTransform: 'uppercase',
              letterSpacing: '0.08em',
              marginBottom: '0.3rem',
            }}
          >
            Known Star Systems
          </div>
          <ul className="nav-tree-list">
            {filteredSystems.slice(0, 120).map((sys) => {
              const ref: GlobalObjectRef = { kind: 'system', systemId: sys.systemId, sectorHint: sys.sectorHint }
              const key = objectRefKey(ref)
              return (
                <li key={key} className="nav-tree-row">
                  <button
                    type="button"
                    className={`nav-tree-item ${selectedKey === key ? 'selected' : ''}`}
                    onClick={() => onSelect(ref)}
                  >
                    <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                      {sys.displayName}
                    </span>
                    <span style={{ fontSize: '0.7rem', color: sys.isActive ? '#87e4bd' : '#85a6bf' }}>
                      {sys.spectralClass ? `${sys.spectralClass} · ` : ''}
                      {sys.distanceLightYears != null ? `${sys.distanceLightYears.toFixed(1)} ly` : ''}
                    </span>
                  </button>
                  <button
                    type="button"
                    className="nav-tree-focus"
                    title={`Focus ${sys.displayName}`}
                    onClick={() => {
                      onExpandSystem?.(sys)
                      onFocus(ref)
                    }}
                  >
                    Go
                  </button>
                </li>
              )
            })}
            {filteredSystems.length === 0 && (
              <li className="muted" style={{ fontSize: '0.78rem', padding: '0.35rem 0' }}>
                No matching systems in current view.
              </li>
            )}
          </ul>

          <div style={{ marginTop: '0.6rem', fontSize: '0.74rem', color: '#7898b0' }}>
            Interstellar Contacts: None detected
          </div>
        </div>
      )}
    </div>
  )
}
