import { useState } from 'react'
import {
  boardContainsPlanar,
  computeNonOverlappingBoardOrigin,
  detectCoplanarBoardOverlaps,
  findContainingBoards,
  getBoardBreadcrumbNames,
  getBoardDescendantIds,
  getDefaultBoardPresentation,
  getDefaultLayerPresentation,
  isBoardAncestorOf,
  type RelativePlacementDirection,
} from './graphCoordinates.ts'
import {
  classifyEdgeLocation,
  formatEdgeLocationLabel,
  isBoardEffectivelyLocked,
} from './graphModelUtils.ts'
import type {
  GraphBoard,
  GraphBoardPresentation,
  GraphDefinition,
  GraphEdge,
  GraphLayer,
  GraphLayerPresentation,
  GraphNode,
  GraphNodeReference,
  GraphProjectDocument,
  GraphPropertyDefinition,
  JsonValue,
  StudioSelection,
} from './types.ts'

export type ContextualInspectorProps = {
  document: GraphProjectDocument
  graph: GraphDefinition
  selection: StudioSelection
  onSelect: (sel: StudioSelection) => void
  onUpdateDocument: (updater: (doc: GraphProjectDocument) => GraphProjectDocument, label?: string) => void
  onStartConnectFrom: (
    nodeId: string,
    referenceId?: string | null,
    direction?: 'outgoing' | 'incoming',
    edgeTypeId?: string,
  ) => void
  onCreateEdgeExplicit: (
    sourceNodeId: string,
    targetNodeId: string,
    edgeTypeId: string,
    sourceRefId?: string | null,
    targetRefId?: string | null,
    keepSelection?: boolean,
  ) => void
  onCreateConnectedNode: (
    anchorNodeId: string,
    direction: 'next' | 'prereq',
    name?: string,
    edgeTypeId?: string,
  ) => void
  onEnsureStarterEdgeTypes: () => void
  onPlaceReference: (canonicalNodeId: string, hostBoardId: string) => void
  onMoveNodeToBoard: (nodeId: string, targetBoardId: string) => void
  onReparentBoard: (boardId: string, targetLayerId: string) => void
  onSetBoardParent: (boardId: string, parentBoardId: string | null) => void
  onAddBoardToLayer: (layerId: string, name: string) => void
  onAddChildBoard: (parentBoardId: string, name?: string) => void
  onGrowParentToFit: (parentBoardId: string) => void
  onDuplicateBoard: (boardId: string) => void
  onIsolateLayer2d: (layerId: string) => void
  onIsolateBoard2d: (boardId: string) => void
  onResolveLayerOverlaps: (layerId: string) => void
  onRequestDeleteNode: (nodeId: string) => void
  onRequestDeleteBoard: (boardId: string) => void
  onRequestDeleteLayer: (layerId: string) => void
  onDeleteReference: (referenceId: string) => void
  onDeleteEdge: (edgeId: string) => void
  onAssistedLayoutBoard: (boardId: string) => void
  onFocusSelection: () => void
  onBulkUpdateNodes: (nodeIds: string[], patch: { nodeTypeId?: string; homeBoardId?: string; addTag?: string }) => void
  onBulkDeleteNodes: (nodeIds: string[]) => void
}

const NODE_SHAPES: Array<{ id: string; label: string }> = [
  { id: 'rounded-box', label: '▢ Box' },
  { id: 'sphere', label: '● Sphere' },
  { id: 'octahedron', label: '◆ Diamond' },
  { id: 'cylinder', label: '⬬ Cylinder' },
]
const QUICK_COLORS = ['#38bdf8', '#22c55e', '#f59e0b', '#a855f7', '#ec4899', '#14b8a6', '#ef4444', '#e2e8f0']
const LINE_STYLES = ['solid', 'dashed', 'dotted']
const ARROW_HEADS = ['arrow', 'open', 'none']

function NumericInput({
  value,
  onCommit,
  min,
  max,
  disabled,
  ariaLabel,
  className = 'gs-input',
}: {
  value: number
  onCommit: (next: number) => void
  min?: number
  max?: number
  disabled?: boolean
  ariaLabel?: string
  className?: string
}) {
  const [draft, setDraft] = useState(String(value))
  const [focused, setFocused] = useState(false)

  const clampAndCommit = (raw: string) => {
    const parsed = parseFloat(raw.trim())
    if (!Number.isFinite(parsed)) {
      setDraft(String(value))
      return
    }
    let next = parsed
    if (min !== undefined) next = Math.max(min, next)
    if (max !== undefined) next = Math.min(max, next)
    next = Math.round(next * 100) / 100
    setDraft(String(next))
    if (next !== value) onCommit(next)
  }

  return (
    <input
      className={className}
      type="text"
      inputMode="decimal"
      aria-label={ariaLabel}
      disabled={disabled}
      value={focused ? draft : String(value)}
      onFocus={(e) => {
        setFocused(true)
        setDraft(String(value))
        e.currentTarget.select()
      }}
      onChange={(e) => {
        const raw = e.target.value
        setDraft(raw)
        if (/^-?\d+(\.\d+)?$/.test(raw.trim())) {
          const parsed = parseFloat(raw.trim())
          if (
            Number.isFinite(parsed) &&
            (min === undefined || parsed >= min) &&
            (max === undefined || parsed <= max)
          ) {
            onCommit(Math.round(parsed * 100) / 100)
          }
        }
      }}
      onBlur={() => {
        setFocused(false)
        clampAndCommit(draft)
      }}
      onKeyDown={(e) => {
        if (e.key === 'Enter') {
          clampAndCommit(draft)
          e.currentTarget.blur()
        } else if (e.key === 'Escape') {
          setDraft(String(value))
          setFocused(false)
          e.currentTarget.blur()
        }
      }}
    />
  )
}

export default function ContextualInspector({
  document,
  graph,
  selection,
  onSelect,
  onUpdateDocument,
  onStartConnectFrom,
  onCreateEdgeExplicit,
  onCreateConnectedNode,
  onEnsureStarterEdgeTypes,
  onPlaceReference,
  onMoveNodeToBoard,
  onReparentBoard,
  onSetBoardParent,
  onAddBoardToLayer,
  onAddChildBoard,
  onGrowParentToFit,
  onDuplicateBoard,
  onIsolateLayer2d,
  onIsolateBoard2d,
  onResolveLayerOverlaps,
  onRequestDeleteNode,
  onRequestDeleteBoard,
  onRequestDeleteLayer,
  onDeleteReference,
  onDeleteEdge,
  onAssistedLayoutBoard,
  onFocusSelection,
  onBulkUpdateNodes,
  onBulkDeleteNodes,
}: ContextualInspectorProps) {
  const [refTargetBoard, setRefTargetBoard] = useState('')
  const [quickEdgeTarget, setQuickEdgeTarget] = useState('')
  const [quickEdgeType, setQuickEdgeType] = useState('')
  const [quickEdgeDirection, setQuickEdgeDirection] = useState<'outgoing' | 'incoming'>('outgoing')
  const [quickEdgeSearch, setQuickEdgeSearch] = useState('')
  const [branchNodeName, setBranchNodeName] = useState('')
  const [nodeNudgeStep, setNodeNudgeStep] = useState(1)
  const [boardNudgeStep, setBoardNudgeStep] = useState(2)
  const [bulkNodeType, setBulkNodeType] = useState('')
  const [bulkBoard, setBulkBoard] = useState('')
  const [bulkTag, setBulkTag] = useState('')
  const [anchorSiblingId, setAnchorSiblingId] = useState('')

  const layerById = new Map(graph.layers.map((l) => [l.id, l]))
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))

  const boardBreadcrumb = (boardId: string) => {
    const b = boardById.get(boardId)
    if (!b) return boardId
    const l = layerById.get(b.layerId)
    return l ? `${l.name} ▸ ${b.name}` : b.name
  }

  const renderGroupedBoardOptions = (excludeBoardId?: string) =>
    graph.layers.map((layer) => {
      const boards = graph.boards.filter((b) => b.layerId === layer.id && b.id !== excludeBoardId)
      if (boards.length === 0) return null
      return (
        <optgroup key={layer.id} label={layer.name}>
          {boards.map((b) => (
            <option key={b.id} value={b.id}>
              {b.name}
            </option>
          ))}
        </optgroup>
      )
    })

  const renderMetadataEditor = (
    targetKind: GraphPropertyDefinition['targetKind'],
    attachedPropIds: readonly string[] | null,
    metadata: Record<string, JsonValue> | null | undefined,
    onChange: (nextMeta: Record<string, JsonValue>) => void,
  ) => {
    const defs = document.schema.propertyDefinitions.filter(
      (p) => p.targetKind === targetKind && (attachedPropIds === null || attachedPropIds.includes(p.id)),
    )
    const extraKeys = Object.keys(metadata ?? {}).filter((k) => !defs.some((d) => d.id === k))

    if (defs.length === 0 && extraKeys.length === 0) {
      return <p className="gs-muted">No custom metadata properties attached. Add them in the Schema tab.</p>
    }

    const setField = (propId: string, val: JsonValue | undefined) => {
      const next: Record<string, JsonValue> = { ...(metadata ?? {}) }
      if (val === undefined) delete next[propId]
      else next[propId] = val
      onChange(next)
    }

    return (
      <div className="gs-meta-list">
        {defs.map((prop) => {
          const rawVal = metadata?.[prop.id]
          const effectiveVal = rawVal !== undefined ? rawVal : prop.defaultValue
          return (
            <label key={prop.id} className="gs-field">
              <span className="gs-field-label">
                {prop.name}
                {prop.unit ? ` (${prop.unit})` : ''}
                {prop.required ? ' *' : ''}
              </span>
              {prop.valueType === 'text' && (
                <input
                  className="gs-input"
                  value={typeof effectiveVal === 'string' ? effectiveVal : ''}
                  onChange={(e) => setField(prop.id, e.target.value)}
                />
              )}
              {(prop.valueType === 'integer' || prop.valueType === 'decimal') && (
                <input
                  className="gs-input"
                  type="number"
                  step={prop.valueType === 'integer' ? 1 : 'any'}
                  value={typeof effectiveVal === 'number' ? effectiveVal : ''}
                  onChange={(e) => {
                    if (e.target.value === '') setField(prop.id, undefined)
                    else {
                      const num = prop.valueType === 'integer' ? parseInt(e.target.value, 10) : parseFloat(e.target.value)
                      if (Number.isFinite(num)) setField(prop.id, num)
                    }
                  }}
                />
              )}
              {prop.valueType === 'boolean' && (
                <input
                  type="checkbox"
                  checked={Boolean(effectiveVal)}
                  onChange={(e) => setField(prop.id, e.target.checked)}
                />
              )}
              {prop.valueType === 'enum' && (
                <select
                  className="gs-input"
                  value={typeof effectiveVal === 'string' ? effectiveVal : ''}
                  onChange={(e) => setField(prop.id, e.target.value || undefined)}
                >
                  <option value="">(unset)</option>
                  {(prop.constraints?.allowedValues ?? []).map((opt) => (
                    <option key={opt} value={opt}>
                      {opt}
                    </option>
                  ))}
                </select>
              )}
              {prop.valueType === 'reference' && (
                <select
                  className="gs-input"
                  value={typeof effectiveVal === 'string' ? effectiveVal : ''}
                  onChange={(e) => setField(prop.id, e.target.value || undefined)}
                >
                  <option value="">(none)</option>
                  {graph.nodes
                    .filter(
                      (n) =>
                        !prop.constraints?.targetNodeTypeIds?.length ||
                        prop.constraints.targetNodeTypeIds.includes(n.nodeTypeId),
                    )
                    .map((n) => (
                      <option key={n.id} value={n.id}>
                        {n.name} ({boardBreadcrumb(n.homeBoardId)})
                      </option>
                    ))}
                </select>
              )}
              {prop.valueType === 'range' && (
                <div className="gs-two-col">
                  <input
                    className="gs-input"
                    type="number"
                    placeholder="min"
                    value={
                      effectiveVal && typeof effectiveVal === 'object' && !Array.isArray(effectiveVal) && typeof effectiveVal.min === 'number'
                        ? effectiveVal.min
                        : ''
                    }
                    onChange={(e) => {
                      const cur =
                        effectiveVal && typeof effectiveVal === 'object' && !Array.isArray(effectiveVal)
                          ? effectiveVal
                          : { min: 0, max: 0 }
                      setField(prop.id, { min: parseFloat(e.target.value) || 0, max: Number(cur.max ?? 0) })
                    }}
                  />
                  <input
                    className="gs-input"
                    type="number"
                    placeholder="max"
                    value={
                      effectiveVal && typeof effectiveVal === 'object' && !Array.isArray(effectiveVal) && typeof effectiveVal.max === 'number'
                        ? effectiveVal.max
                        : ''
                    }
                    onChange={(e) => {
                      const cur =
                        effectiveVal && typeof effectiveVal === 'object' && !Array.isArray(effectiveVal)
                          ? effectiveVal
                          : { min: 0, max: 0 }
                      setField(prop.id, { min: Number(cur.min ?? 0), max: parseFloat(e.target.value) || 0 })
                    }}
                  />
                </div>
              )}
              {prop.valueType === 'list' && (
                <textarea
                  className="gs-input"
                  rows={3}
                  placeholder="One item per line"
                  value={Array.isArray(effectiveVal) ? effectiveVal.map((x) => String(x)).join('\n') : ''}
                  onChange={(e) => {
                    const items = e.target.value
                      .split('\n')
                      .map((s) => s.trim())
                      .filter(Boolean)
                    setField(prop.id, items)
                  }}
                />
              )}
            </label>
          )
        })}

        {extraKeys.length > 0 && (
          <div className="gs-subcard warn">
            <strong>Preserved orphaned metadata ({extraKeys.length})</strong>
            {extraKeys.map((k) => (
              <div key={k} className="gs-view-row">
                <code>
                  {k}: {JSON.stringify(metadata?.[k])}
                </code>
                <button type="button" className="gs-mini-btn danger" onClick={() => setField(k, undefined)}>
                  Drop
                </button>
              </div>
            ))}
          </div>
        )}
      </div>
    )
  }

  // Project Inspector
  if (selection.kind === 'project') {
    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <h3>Project Pack</h3>
          <label className="gs-field">
            <span className="gs-field-label">Stable Project ID</span>
            <input className="gs-input" value={document.pack.projectId} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input
              className="gs-input"
              value={document.pack.name}
              onChange={(e) => onUpdateDocument((d) => ({ ...d, pack: { ...d.pack, name: e.target.value } }))}
            />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Namespace</span>
            <input
              className="gs-input"
              value={document.pack.namespace}
              onChange={(e) => onUpdateDocument((d) => ({ ...d, pack: { ...d.pack, namespace: e.target.value } }))}
            />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Pack Version</span>
              <input
                className="gs-input"
                value={document.pack.packVersion}
                onChange={(e) => onUpdateDocument((d) => ({ ...d, pack: { ...d.pack, packVersion: e.target.value } }))}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Format / Rev</span>
              <input className="gs-input" value={`v${document.pack.formatVersion} · r${document.pack.contentRevision}`} disabled />
            </label>
          </div>
          <label className="gs-field">
            <span className="gs-field-label">Description</span>
            <textarea
              className="gs-input"
              rows={3}
              value={document.pack.description}
              onChange={(e) => onUpdateDocument((d) => ({ ...d, pack: { ...d.pack, description: e.target.value } }))}
            />
          </label>
          {renderMetadataEditor('project', null, document.pack.metadata, (meta) =>
            onUpdateDocument((d) => ({ ...d, pack: { ...d.pack, metadata: meta } })),
          )}
        </section>
      </div>
    )
  }

  // Graph Inspector
  if (selection.kind === 'graph') {
    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <h3>Graph</h3>
          <label className="gs-field">
            <span className="gs-field-label">Stable Graph ID</span>
            <input className="gs-input" value={graph.id} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input
              className="gs-input"
              value={graph.name}
              onChange={(e) =>
                onUpdateDocument((d) => ({
                  ...d,
                  graphs: d.graphs.map((g) => (g.id === graph.id ? { ...g, name: e.target.value } : g)),
                }))
              }
            />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Description</span>
            <textarea
              className="gs-input"
              rows={3}
              value={graph.description}
              onChange={(e) =>
                onUpdateDocument((d) => ({
                  ...d,
                  graphs: d.graphs.map((g) => (g.id === graph.id ? { ...g, description: e.target.value } : g)),
                }))
              }
            />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Tags (comma-separated)</span>
            <input
              className="gs-input"
              value={graph.tags.join(', ')}
              onChange={(e) =>
                onUpdateDocument((d) => ({
                  ...d,
                  graphs: d.graphs.map((g) =>
                    g.id === graph.id
                      ? { ...g, tags: e.target.value.split(',').map((t) => t.trim()).filter(Boolean) }
                      : g,
                  ),
                }))
              }
            />
          </label>
          {renderMetadataEditor('graph', null, graph.metadata, (meta) =>
            onUpdateDocument((d) => ({
              ...d,
              graphs: d.graphs.map((g) => (g.id === graph.id ? { ...g, metadata: meta } : g)),
            })),
          )}
        </section>
      </div>
    )
  }

  // Elevation Layer Inspector
  if (selection.kind === 'layer') {
    const layer = graph.layers.find((l) => l.id === selection.layerId)
    if (!layer) return <p className="gs-muted">Layer not found.</p>
    const lp = document.presentation.layers[layer.id] ?? getDefaultLayerPresentation(0)
    const childBoards = graph.boards.filter((b) => b.layerId === layer.id)
    const overlaps = detectCoplanarBoardOverlaps(graph, document.presentation).filter((o) => o.layerId === layer.id)

    const updateLayer = (patch: Partial<GraphLayer>) =>
      onUpdateDocument((d) => ({
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === graph.id ? { ...g, layers: g.layers.map((l) => (l.id === layer.id ? { ...l, ...patch } : l)) } : g,
        ),
      }))

    const updateLayerPres = (patch: Partial<GraphLayerPresentation>) =>
      onUpdateDocument((d) => ({
        ...d,
        presentation: {
          ...d.presentation,
          layers: { ...d.presentation.layers, [layer.id]: { ...lp, ...patch } },
        },
      }))

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Elevation Layer</h3>
            <div className="gs-row-actions">
              <button type="button" className="gs-btn small" onClick={onFocusSelection}>
                Fit
              </button>
              <button type="button" className="gs-btn small primary" onClick={() => onIsolateLayer2d(layer.id)}>
                2D Layer
              </button>
            </div>
          </div>
          <label className="gs-field">
            <span className="gs-field-label">Stable Layer ID</span>
            <input className="gs-input" value={layer.id} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input className="gs-input" value={layer.name} disabled={lp.locked} onChange={(e) => updateLayer({ name: e.target.value })} />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Description / Notes</span>
            <textarea
              className="gs-input"
              rows={2}
              value={layer.description}
              disabled={lp.locked}
              onChange={(e) => updateLayer({ description: e.target.value })}
            />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Accent Color</span>
              <input className="gs-input" type="color" value={lp.color} disabled={lp.locked} onChange={(e) => updateLayerPres({ color: e.target.value })} />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Elevation (Stack Z)</span>
              <NumericInput
                value={lp.stackZ}
                disabled={lp.locked}
                ariaLabel="Elevation Stack Z"
                onCommit={(next) => updateLayerPres({ stackZ: next })}
              />
            </label>
          </div>
          <div className="gs-row-actions">
            <label className="gs-check">
              <input type="checkbox" checked={lp.visible} onChange={(e) => updateLayerPres({ visible: e.target.checked })} />
              Visible (applies to {childBoards.length} board{childBoards.length === 1 ? '' : 's'})
            </label>
            <label className="gs-check">
              <input type="checkbox" checked={lp.locked} onChange={(e) => updateLayerPres({ locked: e.target.checked })} />
              Locked
            </label>
          </div>

          {overlaps.length > 0 && (
            <div className="gs-status-banner warn">
              {overlaps.length} coplanar board overlap{overlaps.length === 1 ? '' : 's'} detected on this layer.
              <div style={{ marginTop: '0.35rem' }}>
                <button type="button" className="gs-btn small" disabled={lp.locked} onClick={() => onResolveLayerOverlaps(layer.id)}>
                  Resolve Overlaps (Pack Layer)
                </button>
              </div>
            </div>
          )}

          <div className="gs-row-actions">
            <button
              type="button"
              className="gs-btn small primary"
              disabled={lp.locked}
              onClick={() => onAddBoardToLayer(layer.id, `Board ${childBoards.length + 1}`)}
            >
              + Add Sibling Board
            </button>
            {childBoards.length > 1 && (
              <button type="button" className="gs-btn small" disabled={lp.locked} onClick={() => onResolveLayerOverlaps(layer.id)}>
                Pack Boards
              </button>
            )}
            <button type="button" className="gs-btn small danger" disabled={lp.locked} onClick={() => onRequestDeleteLayer(layer.id)}>
              Safe Delete Layer
            </button>
          </div>

          <div className="gs-subcard">
            <strong>Boards on this Layer ({childBoards.length})</strong>
            {childBoards.length === 0 && <p className="gs-muted">No boards yet.</p>}
            {childBoards.map((b) => {
              const bp = document.presentation.boards[b.id] ?? getDefaultBoardPresentation(0, lp.color)
              return (
                <div key={b.id} className="gs-view-row">
                  <button
                    type="button"
                    className="gs-link-btn"
                    onClick={() => onSelect({ kind: 'board', graphId: graph.id, boardId: b.id })}
                  >
                    {b.name} ({bp.originX}, {bp.originY}) · {bp.width}×{bp.height}
                  </button>
                </div>
              )
            })}
          </div>

          {renderMetadataEditor('layer', null, layer.metadata, (meta) => updateLayer({ metadata: meta }))}
        </section>
      </div>
    )
  }

  // Coplanar Board Inspector
  if (selection.kind === 'board') {
    const board = graph.boards.find((b) => b.id === selection.boardId)
    if (!board) return <p className="gs-muted">Board not found.</p>
    const parentLayer = layerById.get(board.layerId)
    const lp = document.presentation.layers[board.layerId] ?? getDefaultLayerPresentation(0)
    const bp = document.presentation.boards[board.id] ?? getDefaultBoardPresentation(0, lp.color)
    const effectiveLocked = isBoardEffectivelyLocked(document, graph, board.id)
    const parentBoard = board.parentBoardId ? boardById.get(board.parentBoardId) : undefined
    const parentBoardPres = parentBoard ? document.presentation.boards[parentBoard.id] : undefined
    const isOutOfBounds = Boolean(parentBoard && parentBoardPres && !boardContainsPlanar(parentBoardPres, bp))
    const directChildren = graph.boards.filter((b) => b.parentBoardId === board.id)
    const descendantIds = getBoardDescendantIds(board.id, graph.boards)
    const validParentCandidates = graph.boards.filter(
      (b) => b.layerId === board.layerId && b.id !== board.id && !isBoardAncestorOf(board.id, b.id, boardById),
    )
    const containingCandidates = findContainingBoards(board.id, graph, document.presentation).filter(
      (c) => c.id !== board.parentBoardId,
    )
    const breadcrumbs = getBoardBreadcrumbNames(board.id, graph)
    const siblings = graph.boards.filter(
      (b) => b.layerId === board.layerId && (b.parentBoardId ?? null) === (board.parentBoardId ?? null) && b.id !== board.id,
    )
    const overlaps = detectCoplanarBoardOverlaps(graph, document.presentation).filter(
      (o) => o.boardAId === board.id || o.boardBId === board.id,
    )

    const updateBoard = (patch: Partial<GraphBoard>) => {
      if (effectiveLocked) return
      onUpdateDocument((d) => ({
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === graph.id ? { ...g, boards: g.boards.map((b) => (b.id === board.id ? { ...b, ...patch } : b)) } : g,
        ),
      }))
    }

    const updateBoardPres = (patch: Partial<GraphBoardPresentation>, allowWhenLocked = false) => {
      if (effectiveLocked && !allowWhenLocked) return
      const dx = patch.originX !== undefined ? patch.originX - bp.originX : 0
      const dy = patch.originY !== undefined ? patch.originY - bp.originY : 0
      onUpdateDocument((d) => {
        const nextBoards: Record<string, GraphBoardPresentation> = {
          ...d.presentation.boards,
          [board.id]: { ...bp, ...patch },
        }
        if (Math.abs(dx) > 1e-6 || Math.abs(dy) > 1e-6) {
          for (const did of descendantIds) {
            const dp = nextBoards[did]
            if (dp) {
              nextBoards[did] = {
                ...dp,
                originX: Math.round((dp.originX + dx) * 100) / 100,
                originY: Math.round((dp.originY + dy) * 100) / 100,
              }
            }
          }
        }
        return {
          ...d,
          presentation: {
            ...d.presentation,
            boards: nextBoards,
          },
        }
      })
    }

    const placeRelative = (dir: RelativePlacementDirection) => {
      if (effectiveLocked) return
      const targetAnchor = anchorSiblingId && siblings.some((s) => s.id === anchorSiblingId) ? anchorSiblingId : siblings[0]?.id
      const origin = computeNonOverlappingBoardOrigin(board.layerId, graph, document.presentation, bp.width, bp.height, {
        excludeBoardId: board.id,
        anchorBoardId: targetAnchor ?? null,
        direction: dir,
      })
      updateBoardPres(origin)
    }

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>{board.name}</h3>
            <div className="gs-row-actions">
              <button type="button" className="gs-btn small" onClick={onFocusSelection}>
                Fit
              </button>
              <button type="button" className="gs-btn small primary" onClick={() => onIsolateBoard2d(board.id)}>
                2D
              </button>
            </div>
          </div>
          <p className="gs-muted">
            {parentLayer?.name ?? board.layerId} → {breadcrumbs.join(' → ')}
          </p>
          {effectiveLocked && !bp.locked && (
            <div className="gs-status-banner warn">An ancestor layer or parent board is locked. Unlock it to edit this board.</div>
          )}

          {containingCandidates.length > 0 && (
            <div className="gs-status-banner info">
              This board sits inside <strong>{containingCandidates[0].name}</strong>.
              <div className="gs-row-actions" style={{ marginTop: '0.35rem' }}>
                {containingCandidates.slice(0, 3).map((c) => (
                  <button
                    key={c.id}
                    type="button"
                    className="gs-btn small primary"
                    disabled={effectiveLocked}
                    onClick={() => onSetBoardParent(board.id, c.id)}
                  >
                    Nest inside {c.name}
                  </button>
                ))}
              </div>
            </div>
          )}

          {isOutOfBounds && parentBoard && (
            <div className="gs-status-banner warn">
              Extends outside parent board <strong>{parentBoard.name}</strong>.
              <div className="gs-row-actions" style={{ marginTop: '0.35rem' }}>
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => onGrowParentToFit(parentBoard.id)}
                >
                  Grow {parentBoard.name} to Fit
                </button>
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => onSetBoardParent(board.id, parentBoard.parentBoardId ?? null)}
                >
                  Unnest
                </button>
              </div>
            </div>
          )}

          {overlaps.length > 0 && (
            <div className="gs-status-banner warn">
              Overlaps{' '}
              {overlaps
                .map((o) => {
                  const otherId = o.boardAId === board.id ? o.boardBId : o.boardAId
                  return boardById.get(otherId)?.name ?? otherId
                })
                .join(', ')}
              .
              <div style={{ marginTop: '0.35rem' }}>
                <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => onResolveLayerOverlaps(board.layerId)}>
                  Resolve Overlaps
                </button>
              </div>
            </div>
          )}

          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input className="gs-input" value={board.name} disabled={effectiveLocked} onChange={(e) => updateBoard({ name: e.target.value })} />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Layer</span>
              <select
                className="gs-input"
                aria-label="Parent layer for board"
                disabled={effectiveLocked}
                value={board.layerId}
                onChange={(e) => onReparentBoard(board.id, e.target.value)}
              >
                {graph.layers.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Parent Board</span>
              <select
                className="gs-input"
                aria-label="Parent board for nesting"
                disabled={effectiveLocked}
                value={board.parentBoardId ?? ''}
                onChange={(e) => onSetBoardParent(board.id, e.target.value || null)}
              >
                <option value="">None (Top-level)</option>
                {validParentCandidates.map((c) => (
                  <option key={c.id} value={c.id}>
                    {getBoardBreadcrumbNames(c.id, graph).join(' → ')}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <div className="gs-row-actions">
            <button
              type="button"
              className="gs-btn small primary"
              disabled={effectiveLocked}
              onClick={() => onAddChildBoard(board.id)}
            >
              + Child Board
            </button>
            {board.parentBoardId && (
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => onSetBoardParent(board.id, parentBoard?.parentBoardId ?? null)}
              >
                Unnest
              </button>
            )}
            {directChildren.length > 0 && (
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => onGrowParentToFit(board.id)}
              >
                Fit Children
              </button>
            )}
          </div>
          <label className="gs-field">
            <span className="gs-field-label">Description</span>
            <textarea
              className="gs-input"
              rows={2}
              value={board.description}
              disabled={effectiveLocked}
              onChange={(e) => updateBoard({ description: e.target.value })}
            />
          </label>

          {/* Exact Planar Origin & Dimensions */}
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Origin X (Left / Right)</span>
              <NumericInput
                value={bp.originX}
                disabled={effectiveLocked}
                ariaLabel="Origin X (Left / Right)"
                onCommit={(next) => updateBoardPres({ originX: next })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Origin Y (Up / Down)</span>
              <NumericInput
                value={bp.originY}
                disabled={effectiveLocked}
                ariaLabel="Origin Y (Up / Down)"
                onCommit={(next) => updateBoardPres({ originY: next })}
              />
            </label>
          </div>

          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Width (Nodes stay local)</span>
              <div className="gs-stepper-row">
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => updateBoardPres({ width: Math.max(3, Math.round((bp.width - 2) * 100) / 100) })}
                >
                  −
                </button>
                <NumericInput
                  value={bp.width}
                  min={3}
                  disabled={effectiveLocked}
                  ariaLabel="Width (Nodes stay local)"
                  onCommit={(next) => updateBoardPres({ width: next })}
                />
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => updateBoardPres({ width: Math.round((bp.width + 2) * 100) / 100 })}
                >
                  +
                </button>
              </div>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Height (Nodes stay local)</span>
              <div className="gs-stepper-row">
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => updateBoardPres({ height: Math.max(3, Math.round((bp.height - 2) * 100) / 100) })}
                >
                  −
                </button>
                <NumericInput
                  value={bp.height}
                  min={3}
                  disabled={effectiveLocked}
                  ariaLabel="Height (Nodes stay local)"
                  onCommit={(next) => updateBoardPres({ height: next })}
                />
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={effectiveLocked}
                  onClick={() => updateBoardPres({ height: Math.round((bp.height + 2) * 100) / 100 })}
                >
                  +
                </button>
              </div>
            </label>
          </div>

          {/* Touch-Friendly Exact Placement Controls */}
          <div className="gs-subcard">
            <div className="gs-section-head">
              <span className="gs-field-label">Move Board (±{boardNudgeStep})</span>
              <div className="gs-row-actions">
                {[1, 2, 5].map((st) => (
                  <button
                    key={st}
                    type="button"
                    className={`gs-mini-btn${boardNudgeStep === st ? ' active' : ''}`}
                    onClick={() => setBoardNudgeStep(st)}
                  >
                    ±{st}
                  </button>
                ))}
              </div>
            </div>
            <div className="gs-nudge-grid">
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => updateBoardPres({ originX: Math.round((bp.originX - boardNudgeStep) * 100) / 100 })}
              >
                ← Left
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => updateBoardPres({ originY: Math.round((bp.originY + boardNudgeStep) * 100) / 100 })}
              >
                ↑ Up
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => updateBoardPres({ originY: Math.round((bp.originY - boardNudgeStep) * 100) / 100 })}
              >
                ↓ Down
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={effectiveLocked}
                onClick={() => updateBoardPres({ originX: Math.round((bp.originX + boardNudgeStep) * 100) / 100 })}
              >
                Right →
              </button>
            </div>
            {siblings.length > 0 && (
              <>
                <span className="gs-field-label">Snap Non-Overlapping Relative to Sibling</span>
                <select
                  className="gs-input"
                  aria-label="Reference sibling board"
                  disabled={effectiveLocked}
                  value={anchorSiblingId || siblings[0].id}
                  onChange={(e) => setAnchorSiblingId(e.target.value)}
                >
                  {siblings.map((s) => (
                    <option key={s.id} value={s.id}>
                      {s.name}
                    </option>
                  ))}
                </select>
                <div className="gs-btn-grid">
                  <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => placeRelative('right')}>
                    Place Right
                  </button>
                  <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => placeRelative('left')}>
                    Place Left
                  </button>
                  <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => placeRelative('behind')}>
                    Place Above (↑ Up)
                  </button>
                  <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => placeRelative('front')}>
                    Place Below (↓ Down)
                  </button>
                </div>
              </>
            )}
          </div>

          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Color</span>
              <input className="gs-input" type="color" value={bp.color} disabled={effectiveLocked} onChange={(e) => updateBoardPres({ color: e.target.value })} />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Opacity ({Math.round(bp.opacity * 100)}%)</span>
              <input
                type="range"
                min={0.08}
                max={0.85}
                step={0.02}
                disabled={effectiveLocked}
                value={bp.opacity}
                onChange={(e) => updateBoardPres({ opacity: parseFloat(e.target.value) })}
              />
            </label>
          </div>
          <div className="gs-row-actions">
            <label className="gs-check">
              <input type="checkbox" checked={bp.visible} onChange={(e) => updateBoardPres({ visible: e.target.checked }, true)} />
              Visible
            </label>
            <label className="gs-check">
              <input type="checkbox" checked={bp.locked} onChange={(e) => updateBoardPres({ locked: e.target.checked }, true)} />
              Locked
            </label>
          </div>
          <div className="gs-row-actions">
            <button type="button" className="gs-btn small" disabled={effectiveLocked} onClick={() => onAssistedLayoutBoard(board.id)}>
              Auto-Layout Board
            </button>
            <button type="button" className="gs-btn small" disabled={lp.locked} onClick={() => onDuplicateBoard(board.id)}>
              Duplicate Board
            </button>
            <button type="button" className="gs-btn small danger" disabled={effectiveLocked} onClick={() => onRequestDeleteBoard(board.id)}>
              Safe Delete Board
            </button>
          </div>
          {renderMetadataEditor('board', null, board.metadata, (meta) => updateBoard({ metadata: meta }))}
        </section>
      </div>
    )
  }

  // Canonical Node Inspector
  if (selection.kind === 'node') {
    const node = graph.nodes.find((n) => n.id === selection.nodeId)
    if (!node) return <p className="gs-muted">Node not found.</p>
    const np = document.presentation.nodes[node.id] ?? { x: 0, y: 0 }
    const nodeType = document.schema.nodeTypes.find((nt) => nt.id === node.nodeTypeId)
    const refsForNode = document.presentation.references.filter(
      (r) => r.graphId === graph.id && r.canonicalNodeId === node.id,
    )
    const incidentEdges = graph.edges.filter((e) => e.sourceNodeId === node.id || e.targetNodeId === node.id)
    const otherBoards = graph.boards.filter((b) => b.id !== node.homeBoardId)
    const locked = isBoardEffectivelyLocked(document, graph, node.homeBoardId)

    const updateNode = (patch: Partial<GraphNode>) => {
      if (locked) return
      onUpdateDocument((d) => ({
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === graph.id ? { ...g, nodes: g.nodes.map((n) => (n.id === node.id ? { ...n, ...patch } : n)) } : g,
        ),
      }))
    }

    const updatePos = (patch: { x?: number; y?: number; color?: string | null; shape?: string | null; size?: number | null }) => {
      if (locked) return
      onUpdateDocument((d) => ({
        ...d,
        presentation: {
          ...d.presentation,
          nodes: {
            ...d.presentation.nodes,
            [node.id]: {
              x: patch.x ?? np.x,
              y: patch.y ?? np.y,
              styleOverride:
                patch.color !== undefined || patch.shape !== undefined || patch.size !== undefined
                  ? {
                      color: patch.color !== undefined ? patch.color : np.styleOverride?.color,
                      shape: patch.shape !== undefined ? patch.shape : np.styleOverride?.shape,
                      size: patch.size !== undefined ? patch.size : np.styleOverride?.size,
                    }
                  : np.styleOverride,
            },
          },
        },
      }))
    }

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>{node.name}</h3>
            <div className="gs-row-actions">
              <button type="button" className="gs-btn small" onClick={onFocusSelection}>
                Focus
              </button>
              <button type="button" className="gs-btn small danger" disabled={locked} onClick={() => onRequestDeleteNode(node.id)}>
                Delete
              </button>
            </div>
          </div>
          <p className="gs-muted">
            {boardBreadcrumb(node.homeBoardId)}
          </p>
          {locked && <div className="gs-status-banner warn">Locked.</div>}

          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input className="gs-input" value={node.name} disabled={locked} onChange={(e) => updateNode({ name: e.target.value })} />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Home Board</span>
              <select
                className="gs-input"
                aria-label="Home board for node"
                disabled={locked}
                value={node.homeBoardId}
                onChange={(e) => onMoveNodeToBoard(node.id, e.target.value)}
              >
                {renderGroupedBoardOptions()}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Node Type</span>
              <select
                className="gs-input"
                disabled={locked}
                value={node.nodeTypeId}
                onChange={(e) => updateNode({ nodeTypeId: e.target.value })}
              >
                {document.schema.nodeTypes.map((nt) => (
                  <option key={nt.id} value={nt.id}>
                    {nt.name}
                  </option>
                ))}
              </select>
            </label>
          </div>
        </section>

        {/* Top-Level Tree Builder & Connections (Plain-English Incoming & Outgoing) */}
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Tree &amp; Connections ({incidentEdges.length})</h3>
            {document.schema.edgeTypes.length > 0 && (
              <button
                type="button"
                className="gs-btn small"
                onClick={() =>
                  onStartConnectFrom(
                    node.id,
                    null,
                    quickEdgeDirection,
                    quickEdgeType || document.schema.edgeTypes[0]?.id,
                  )
                }
              >
                Pick on Map
              </button>
            )}
          </div>

          {document.schema.edgeTypes.length === 0 ? (
            <div className="gs-status-banner info">
              No relationship (edge) types defined yet.
              <div style={{ marginTop: '0.35rem' }}>
                <button type="button" className="gs-btn small primary" onClick={onEnsureStarterEdgeTypes}>
                  + Add “Requires” &amp; “Influences” Types
                </button>
              </div>
            </div>
          ) : (
            <div className="gs-subcard">
              <span className="gs-field-label">Relationship Type</span>
              <div className="gs-row-actions">
                {document.schema.edgeTypes.map((et) => {
                  const activeEtId = quickEdgeType || document.schema.edgeTypes[0]?.id || ''
                  const isActive = activeEtId === et.id
                  return (
                    <button
                      key={et.id}
                      type="button"
                      className={`gs-chip${isActive ? ' active' : ''}`}
                      onClick={() => setQuickEdgeType(et.id)}
                    >
                      <span className="gs-color-dot small" style={{ backgroundColor: et.defaultStyle.color }} />
                      {et.name}
                    </button>
                  )
                })}
              </div>

              <span className="gs-field-label" style={{ marginTop: '0.3rem' }}>
                Grow Tree Directly from “{node.name}”
              </span>
              <input
                className="gs-input"
                placeholder="New tech / node name…"
                aria-label="New connected node name"
                disabled={locked}
                value={branchNodeName}
                onChange={(e) => setBranchNodeName(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === 'Enter' && !locked) {
                    const etId = quickEdgeType || document.schema.edgeTypes[0]?.id
                    onCreateConnectedNode(node.id, 'next', branchNodeName.trim() || undefined, etId)
                    setBranchNodeName('')
                  }
                }}
              />
              <div className="gs-two-col">
                <button
                  type="button"
                  className="gs-btn small primary"
                  disabled={locked}
                  onClick={() => {
                    const etId = quickEdgeType || document.schema.edgeTypes[0]?.id
                    onCreateConnectedNode(node.id, 'next', branchNodeName.trim() || undefined, etId)
                    setBranchNodeName('')
                  }}
                >
                  + Add Next (Unlocks →)
                </button>
                <button
                  type="button"
                  className="gs-btn small"
                  disabled={locked}
                  onClick={() => {
                    const etId = quickEdgeType || document.schema.edgeTypes[0]?.id
                    onCreateConnectedNode(node.id, 'prereq', branchNodeName.trim() || undefined, etId)
                    setBranchNodeName('')
                  }}
                >
                  + Add Prereq (← Requires)
                </button>
              </div>
            </div>
          )}

          {document.schema.edgeTypes.length > 0 && graph.nodes.length > 1 && (
            <div className="gs-subcard">
              <span className="gs-field-label">Link to Existing Node (Any Board or Layer)</span>
              <div className="gs-two-col">
                <button
                  type="button"
                  className={`gs-btn small${quickEdgeDirection === 'incoming' ? ' primary' : ''}`}
                  onClick={() => setQuickEdgeDirection('incoming')}
                >
                  ← Requires / In
                </button>
                <button
                  type="button"
                  className={`gs-btn small${quickEdgeDirection === 'outgoing' ? ' primary' : ''}`}
                  onClick={() => setQuickEdgeDirection('outgoing')}
                >
                  → Unlocks / Out
                </button>
              </div>
              <input
                className="gs-input gs-input-compact"
                placeholder="Filter nodes by name or board…"
                value={quickEdgeSearch}
                onChange={(e) => setQuickEdgeSearch(e.target.value)}
              />
              <select
                className="gs-input"
                aria-label="Target node for new edge"
                value={quickEdgeTarget}
                onChange={(e) => setQuickEdgeTarget(e.target.value)}
              >
                <option value="">
                  {quickEdgeDirection === 'incoming'
                    ? `Pick node that "${node.name}" requires / comes from…`
                    : `Pick node that "${node.name}" unlocks / influences…`}
                </option>
                {graph.nodes
                  .filter((n) => {
                    if (n.id === node.id) return false
                    const f = quickEdgeSearch.trim().toLowerCase()
                    if (!f) return true
                    return n.name.toLowerCase().includes(f) || boardBreadcrumb(n.homeBoardId).toLowerCase().includes(f)
                  })
                  .map((n) => (
                    <option key={n.id} value={n.id}>
                      {n.name} ({boardBreadcrumb(n.homeBoardId)})
                    </option>
                  ))}
              </select>
              <button
                type="button"
                className="gs-btn small primary"
                disabled={!quickEdgeTarget}
                onClick={() => {
                  const etId = quickEdgeType || document.schema.edgeTypes[0]?.id
                  if (quickEdgeTarget && etId) {
                    if (quickEdgeDirection === 'incoming') {
                      onCreateEdgeExplicit(quickEdgeTarget, node.id, etId, null, null, true)
                    } else {
                      onCreateEdgeExplicit(node.id, quickEdgeTarget, etId, null, null, true)
                    }
                    setQuickEdgeTarget('')
                  }
                }}
              >
                + Connect Edge
              </button>
            </div>
          )}

          {(() => {
            const incomingEdges = incidentEdges.filter((e) => e.targetNodeId === node.id && e.sourceNodeId !== node.id)
            const outgoingEdges = incidentEdges.filter((e) => e.sourceNodeId === node.id)
            return (
              <>
                <div className="gs-subcard">
                  <strong>← Requires / Incoming ({incomingEdges.length})</strong>
                  {incomingEdges.length === 0 && <p className="gs-muted">None yet — root / starting node.</p>}
                  {incomingEdges.map((edge) => {
                    const other = graph.nodes.find((n) => n.id === edge.sourceNodeId)
                    const et = document.schema.edgeTypes.find((t) => t.id === edge.edgeTypeId)
                    const loc = classifyEdgeLocation(graph, edge)
                    return (
                      <div key={edge.id} className="gs-view-row">
                        <button
                          type="button"
                          className="gs-link-btn"
                          onClick={() => onSelect({ kind: 'node', graphId: graph.id, nodeId: edge.sourceNodeId })}
                        >
                          ← [{et?.name ?? edge.edgeTypeId}] <strong>{other?.name ?? edge.sourceNodeId}</strong>
                          <span className="gs-layer-meta"> · {formatEdgeLocationLabel(loc)}</span>
                        </button>
                        <div className="gs-row-actions">
                          <button
                            type="button"
                            className="gs-mini-btn"
                            title="Inspect edge properties"
                            onClick={() => onSelect({ kind: 'edge', graphId: graph.id, edgeId: edge.id })}
                          >
                            Edit
                          </button>
                          <button
                            type="button"
                            className="gs-mini-btn danger"
                            title="Disconnect edge"
                            onClick={() => onDeleteEdge(edge.id)}
                          >
                            ×
                          </button>
                        </div>
                      </div>
                    )
                  })}
                </div>
                <div className="gs-subcard">
                  <strong>→ Unlocks / Outgoing ({outgoingEdges.length})</strong>
                  {outgoingEdges.length === 0 && <p className="gs-muted">None yet — use “+ Add Next” above to branch.</p>}
                  {outgoingEdges.map((edge) => {
                    const other = graph.nodes.find((n) => n.id === edge.targetNodeId)
                    const et = document.schema.edgeTypes.find((t) => t.id === edge.edgeTypeId)
                    const loc = classifyEdgeLocation(graph, edge)
                    return (
                      <div key={edge.id} className="gs-view-row">
                        <button
                          type="button"
                          className="gs-link-btn"
                          onClick={() => onSelect({ kind: 'node', graphId: graph.id, nodeId: edge.targetNodeId })}
                        >
                          → [{et?.name ?? edge.edgeTypeId}] <strong>{other?.name ?? edge.targetNodeId}</strong>
                          <span className="gs-layer-meta"> · {formatEdgeLocationLabel(loc)}</span>
                        </button>
                        <div className="gs-row-actions">
                          <button
                            type="button"
                            className="gs-mini-btn"
                            title="Inspect edge properties"
                            onClick={() => onSelect({ kind: 'edge', graphId: graph.id, edgeId: edge.id })}
                          >
                            Edit
                          </button>
                          <button
                            type="button"
                            className="gs-mini-btn danger"
                            title="Disconnect edge"
                            onClick={() => onDeleteEdge(edge.id)}
                          >
                            ×
                          </button>
                        </div>
                      </div>
                    )
                  })}
                </div>
              </>
            )
          })()}
        </section>

        <section className="gs-section">
          <h3>Move &amp; Style Node</h3>

          <div className="gs-subcard">
            <div className="gs-section-head">
              <span className="gs-field-label">Move Node (±{nodeNudgeStep})</span>
              <div className="gs-row-actions">
                {[0.5, 1, 2].map((st) => (
                  <button
                    key={st}
                    type="button"
                    className={`gs-mini-btn${nodeNudgeStep === st ? ' active' : ''}`}
                    onClick={() => setNodeNudgeStep(st)}
                  >
                    ±{st}
                  </button>
                ))}
              </div>
            </div>
            <div className="gs-nudge-grid">
              <button
                type="button"
                className="gs-btn small"
                disabled={locked}
                onClick={() => updatePos({ x: Math.round((np.x - nodeNudgeStep) * 100) / 100 })}
              >
                ← Left
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={locked}
                onClick={() => updatePos({ y: Math.round((np.y + nodeNudgeStep) * 100) / 100 })}
              >
                ↑ Up
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={locked}
                onClick={() => updatePos({ y: Math.round((np.y - nodeNudgeStep) * 100) / 100 })}
              >
                ↓ Down
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={locked}
                onClick={() => updatePos({ x: Math.round((np.x + nodeNudgeStep) * 100) / 100 })}
              >
                Right →
              </button>
            </div>
            <div className="gs-two-col">
              <label className="gs-field">
                <span className="gs-field-label">X (Left / Right)</span>
                <NumericInput
                  value={np.x}
                  disabled={locked}
                  ariaLabel="Node local X"
                  onCommit={(next) => updatePos({ x: next })}
                />
              </label>
              <label className="gs-field">
                <span className="gs-field-label">Y (Up / Down)</span>
                <NumericInput
                  value={np.y}
                  disabled={locked}
                  ariaLabel="Node local Y"
                  onCommit={(next) => updatePos({ y: next })}
                />
              </label>
            </div>
          </div>

          <div className="gs-subcard">
            <span className="gs-field-label">Shape</span>
            <div className="gs-row-actions">
              <button
                type="button"
                className={`gs-chip${!np.styleOverride?.shape ? ' active' : ''}`}
                disabled={locked}
                onClick={() => updatePos({ shape: null })}
              >
                Default
              </button>
              {NODE_SHAPES.map((s) => (
                <button
                  key={s.id}
                  type="button"
                  className={`gs-chip${np.styleOverride?.shape === s.id ? ' active' : ''}`}
                  disabled={locked}
                  onClick={() => updatePos({ shape: s.id })}
                >
                  {s.label}
                </button>
              ))}
            </div>

            <span className="gs-field-label">Size</span>
            {(() => {
              const curSize = np.styleOverride?.size ?? nodeType?.defaultStyle.size ?? 1.0
              return (
                <>
                  <div className="gs-stepper-row">
                    <button
                      type="button"
                      className="gs-btn small"
                      disabled={locked}
                      onClick={() => updatePos({ size: Math.max(0.4, Math.round((curSize - 0.2) * 100) / 100) })}
                    >
                      −
                    </button>
                    <NumericInput
                      value={curSize}
                      min={0.4}
                      max={4}
                      disabled={locked}
                      ariaLabel="Node size"
                      onCommit={(next) => updatePos({ size: next })}
                    />
                    <button
                      type="button"
                      className="gs-btn small"
                      disabled={locked}
                      onClick={() => updatePos({ size: Math.min(4, Math.round((curSize + 0.2) * 100) / 100) })}
                    >
                      +
                    </button>
                  </div>
                  <div className="gs-row-actions">
                    {[
                      { label: 'S (0.7)', val: 0.7 },
                      { label: 'M (1.0)', val: 1.0 },
                      { label: 'L (1.4)', val: 1.4 },
                      { label: 'XL (1.8)', val: 1.8 },
                    ].map((preset) => (
                      <button
                        key={preset.label}
                        type="button"
                        className={`gs-mini-btn${Math.abs(curSize - preset.val) < 0.05 ? ' active' : ''}`}
                        disabled={locked}
                        onClick={() => updatePos({ size: preset.val })}
                      >
                        {preset.label}
                      </button>
                    ))}
                  </div>
                </>
              )
            })()}

            <span className="gs-field-label">Color</span>
            <div className="gs-swatch-row">
              {QUICK_COLORS.map((hex) => {
                const activeHex = (np.styleOverride?.color ?? nodeType?.defaultStyle.color ?? '#38bdf8').toLowerCase()
                return (
                  <button
                    key={hex}
                    type="button"
                    className={`gs-swatch${activeHex === hex ? ' active' : ''}`}
                    style={{ backgroundColor: hex }}
                    aria-label={`Color ${hex}`}
                    disabled={locked}
                    onClick={() => updatePos({ color: hex })}
                  />
                )
              })}
              <input
                className="gs-swatch-picker"
                type="color"
                aria-label="Custom node color"
                disabled={locked}
                value={np.styleOverride?.color ?? nodeType?.defaultStyle.color ?? '#38bdf8'}
                onChange={(e) => updatePos({ color: e.target.value })}
              />
              {np.styleOverride?.color && (
                <button
                  type="button"
                  className="gs-mini-btn"
                  disabled={locked}
                  onClick={() => updatePos({ color: null })}
                >
                  Reset
                </button>
              )}
            </div>
          </div>

          <details className="gs-collapsible" style={{ marginTop: '0.35rem' }}>
            <summary className="gs-summary-head">Details, Notes &amp; Metadata</summary>
            <div className="gs-panel-stack" style={{ marginTop: '0.45rem' }}>
              <label className="gs-field">
                <span className="gs-field-label">ID</span>
                <input className="gs-input" value={node.id} disabled />
              </label>
              <label className="gs-field">
                <span className="gs-field-label">Summary</span>
                <input className="gs-input" disabled={locked} value={node.summary} onChange={(e) => updateNode({ summary: e.target.value })} />
              </label>
              <label className="gs-field">
                <span className="gs-field-label">Description</span>
                <textarea
                  className="gs-input"
                  rows={2}
                  disabled={locked}
                  value={node.description}
                  onChange={(e) => updateNode({ description: e.target.value })}
                />
              </label>
              <label className="gs-field">
                <span className="gs-field-label">Tags</span>
                <input
                  className="gs-input"
                  disabled={locked}
                  value={node.tags.join(', ')}
                  onChange={(e) =>
                    updateNode({ tags: e.target.value.split(',').map((t) => t.trim()).filter(Boolean) })
                  }
                />
              </label>
              <label className="gs-field">
                <span className="gs-field-label">Notes</span>
                <textarea
                  className="gs-input"
                  rows={2}
                  disabled={locked}
                  value={node.notes}
                  onChange={(e) => updateNode({ notes: e.target.value })}
                />
              </label>
              {renderMetadataEditor('node', nodeType?.propertyIds ?? [], node.metadata, (meta) => updateNode({ metadata: meta }))}
            </div>
          </details>
        </section>

        {/* Shortcut References on Other Boards (Compact collapsible) */}
        <details className="gs-section gs-collapsible">
          <summary className="gs-summary-head">Shortcut References ({refsForNode.length})</summary>
          {otherBoards.length > 0 && (
            <div className="gs-inline-add">
              <select
                className="gs-input"
                aria-label="Host board for shortcut reference"
                value={refTargetBoard || otherBoards[0]?.id || ''}
                onChange={(e) => setRefTargetBoard(e.target.value)}
              >
                {renderGroupedBoardOptions(node.homeBoardId)}
              </select>
              <button
                type="button"
                className="gs-btn small"
                onClick={() => {
                  const target = refTargetBoard || otherBoards[0]?.id
                  if (target) onPlaceReference(node.id, target)
                }}
              >
                + Place Ref
              </button>
            </div>
          )}
          {refsForNode.map((r) => (
            <div key={r.id} className="gs-view-row">
              <button
                type="button"
                className="gs-link-btn"
                onClick={() => onSelect({ kind: 'reference', graphId: graph.id, referenceId: r.id })}
              >
                ↗ On {boardBreadcrumb(r.hostBoardId)} ({r.x}, {r.y})
              </button>
              <button type="button" className="gs-mini-btn danger" onClick={() => onDeleteReference(r.id)}>
                ×
              </button>
            </div>
          ))}
        </details>
      </div>
    )
  }

  // Shortcut Reference Inspector
  if (selection.kind === 'reference') {
    const refObj = document.presentation.references.find((r) => r.id === selection.referenceId)
    if (!refObj) return <p className="gs-muted">Reference not found.</p>
    const canonical = graph.nodes.find((n) => n.id === refObj.canonicalNodeId)
    const hostLocked = isBoardEffectivelyLocked(document, graph, refObj.hostBoardId)

    const updateRef = (patch: Partial<GraphNodeReference>) => {
      if (hostLocked) return
      onUpdateDocument((d) => ({
        ...d,
        presentation: {
          ...d.presentation,
          references: d.presentation.references.map((r) => (r.id === refObj.id ? { ...r, ...patch } : r)),
        },
      }))
    }

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Shortcut Reference</h3>
            <button type="button" className="gs-btn small danger" disabled={hostLocked} onClick={() => onDeleteReference(refObj.id)}>
              Remove Ref
            </button>
          </div>
          <p className="gs-muted">
            Shortcut to <strong>{canonical?.name ?? refObj.canonicalNodeId}</strong>
            {canonical ? ` (Home: ${boardBreadcrumb(canonical.homeBoardId)})` : ''} hosted on{' '}
            <strong>{boardBreadcrumb(refObj.hostBoardId)}</strong>.
          </p>
          <div className="gs-row-actions">
            <button
              type="button"
              className="gs-btn small primary"
              onClick={() => onSelect({ kind: 'node', graphId: graph.id, nodeId: refObj.canonicalNodeId })}
            >
              Jump to Home Node →
            </button>
            <button
              type="button"
              className="gs-btn small"
              onClick={() => onStartConnectFrom(refObj.canonicalNodeId, refObj.id)}
            >
              Connect Edge via Ref
            </button>
          </div>

          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Board-Local X</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
                disabled={hostLocked}
                value={refObj.x}
                onChange={(e) => updateRef({ x: parseFloat(e.target.value) || 0 })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Board-Local Y</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
                disabled={hostLocked}
                value={refObj.y}
                onChange={(e) => updateRef({ y: parseFloat(e.target.value) || 0 })}
              />
            </label>
          </div>

          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Ring Color</span>
              <input
                className="gs-input"
                type="color"
                disabled={hostLocked}
                value={refObj.styleOverride?.color ?? '#facc15'}
                onChange={(e) => updateRef({ styleOverride: { ...refObj.styleOverride, color: e.target.value } })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Size</span>
              <input
                className="gs-input"
                type="number"
                min={0.4}
                max={3}
                step={0.1}
                disabled={hostLocked}
                value={refObj.styleOverride?.size ?? 1.0}
                onChange={(e) =>
                  updateRef({ styleOverride: { ...refObj.styleOverride, size: Math.max(0.4, parseFloat(e.target.value) || 1) } })
                }
              />
            </label>
          </div>

          {document.schema.edgeTypes.length > 0 && (
            <div className="gs-subcard">
              <span className="gs-field-label">Create edge anchored via this shortcut</span>
              <select
                className="gs-input"
                value={quickEdgeTarget}
                onChange={(e) => setQuickEdgeTarget(e.target.value)}
              >
                <option value="">Select target node…</option>
                {graph.nodes
                  .filter((n) => n.id !== refObj.canonicalNodeId)
                  .map((n) => (
                    <option key={n.id} value={n.id}>
                      {n.name} ({boardBreadcrumb(n.homeBoardId)})
                    </option>
                  ))}
              </select>
              <div className="gs-two-col">
                <select
                  className="gs-input"
                  value={quickEdgeType || document.schema.edgeTypes[0]?.id || ''}
                  onChange={(e) => setQuickEdgeType(e.target.value)}
                >
                  {document.schema.edgeTypes.map((et) => (
                    <option key={et.id} value={et.id}>
                      {et.name}
                    </option>
                  ))}
                </select>
                <button
                  type="button"
                  className="gs-btn small primary"
                  disabled={!quickEdgeTarget}
                  onClick={() => {
                    const etId = quickEdgeType || document.schema.edgeTypes[0]?.id
                    if (quickEdgeTarget && etId) {
                      onCreateEdgeExplicit(refObj.canonicalNodeId, quickEdgeTarget, etId, refObj.id, null)
                      setQuickEdgeTarget('')
                    }
                  }}
                >
                  + Connect
                </button>
              </div>
            </div>
          )}
        </section>
      </div>
    )
  }

  // Edge Inspector
  if (selection.kind === 'edge') {
    const edge = graph.edges.find((e) => e.id === selection.edgeId)
    if (!edge) return <p className="gs-muted">Edge not found.</p>
    const edgeType = document.schema.edgeTypes.find((et) => et.id === edge.edgeTypeId)
    const anchor = document.presentation.edgeAnchors[edge.id]
    const edgeLoc = classifyEdgeLocation(graph, edge)

    const updateEdge = (patch: Partial<GraphEdge>) =>
      onUpdateDocument((d) => ({
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === graph.id ? { ...g, edges: g.edges.map((e) => (e.id === edge.id ? { ...e, ...patch } : e)) } : g,
        ),
      }))

    const updateAnchorStyle = (patch: { color?: string; lineStyle?: string; arrowHead?: string }) =>
      onUpdateDocument((d) => ({
        ...d,
        presentation: {
          ...d.presentation,
          edgeAnchors: {
            ...d.presentation.edgeAnchors,
            [edge.id]: {
              ...anchor,
              styleOverride: { ...anchor?.styleOverride, ...patch },
            },
          },
        },
      }))

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Relationship ({formatEdgeLocationLabel(edgeLoc)})</h3>
            <button type="button" className="gs-btn small danger" onClick={() => onDeleteEdge(edge.id)}>
              Delete
            </button>
          </div>

          <label className="gs-field">
            <span className="gs-field-label">Stable Edge ID</span>
            <input className="gs-input" value={edge.id} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Edge Type</span>
            <select
              className="gs-input"
              value={edge.edgeTypeId}
              onChange={(e) => updateEdge({ edgeTypeId: e.target.value })}
            >
              {document.schema.edgeTypes.map((et) => (
                <option key={et.id} value={et.id}>
                  {et.name} ({et.directionality})
                </option>
              ))}
            </select>
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Source Node (Canonical)</span>
              <select
                className="gs-input"
                value={edge.sourceNodeId}
                onChange={(e) => updateEdge({ sourceNodeId: e.target.value })}
              >
                {graph.nodes.map((n) => (
                  <option key={n.id} value={n.id}>
                    {n.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Target Node (Canonical)</span>
              <select
                className="gs-input"
                value={edge.targetNodeId}
                onChange={(e) => updateEdge({ targetNodeId: e.target.value })}
              >
                {graph.nodes.map((n) => (
                  <option key={n.id} value={n.id}>
                    {n.name}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <label className="gs-field">
            <span className="gs-field-label">Label</span>
            <input
              className="gs-input"
              value={edge.label ?? ''}
              onChange={(e) => updateEdge({ label: e.target.value || null })}
            />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Description</span>
            <textarea
              className="gs-input"
              rows={2}
              value={edge.description}
              onChange={(e) => updateEdge({ description: e.target.value })}
            />
          </label>

          <div className="gs-three-col">
            <label className="gs-field">
              <span className="gs-field-label">Color</span>
              <input
                className="gs-input"
                type="color"
                value={anchor?.styleOverride?.color ?? edgeType?.defaultStyle.color ?? '#7dd3fc'}
                onChange={(e) => updateAnchorStyle({ color: e.target.value })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Line</span>
              <select
                className="gs-input"
                value={anchor?.styleOverride?.lineStyle ?? edgeType?.defaultStyle.lineStyle ?? 'solid'}
                onChange={(e) => updateAnchorStyle({ lineStyle: e.target.value })}
              >
                {LINE_STYLES.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Arrow</span>
              <select
                className="gs-input"
                value={anchor?.styleOverride?.arrowHead ?? edgeType?.defaultStyle.arrowHead ?? 'arrow'}
                onChange={(e) => updateAnchorStyle({ arrowHead: e.target.value })}
              >
                {ARROW_HEADS.map((a) => (
                  <option key={a} value={a}>
                    {a}
                  </option>
                ))}
              </select>
            </label>
          </div>

          {renderMetadataEditor('edge', edgeType?.propertyIds ?? [], edge.metadata, (meta) => updateEdge({ metadata: meta }))}
        </section>
      </div>
    )
  }

  // Multi-Select Bulk Editor
  if (selection.kind === 'multi-nodes') {
    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <h3>Bulk Edit ({selection.nodeIds.length} nodes)</h3>
          <label className="gs-field">
            <span className="gs-field-label">Set Node Type</span>
            <select className="gs-input" value={bulkNodeType} onChange={(e) => setBulkNodeType(e.target.value)}>
              <option value="">(unchanged)</option>
              {document.schema.nodeTypes.map((nt) => (
                <option key={nt.id} value={nt.id}>
                  {nt.name}
                </option>
              ))}
            </select>
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Move Home Board</span>
            <select className="gs-input" value={bulkBoard} onChange={(e) => setBulkBoard(e.target.value)}>
              <option value="">(unchanged)</option>
              {renderGroupedBoardOptions()}
            </select>
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Add Tag</span>
            <input className="gs-input" value={bulkTag} onChange={(e) => setBulkTag(e.target.value)} placeholder="e.g. tier-2" />
          </label>
          <div className="gs-row-actions">
            <button
              type="button"
              className="gs-btn small primary"
              onClick={() => {
                onBulkUpdateNodes(selection.nodeIds, {
                  nodeTypeId: bulkNodeType || undefined,
                  homeBoardId: bulkBoard || undefined,
                  addTag: bulkTag.trim() || undefined,
                })
                setBulkNodeType('')
                setBulkBoard('')
                setBulkTag('')
              }}
            >
              Apply to {selection.nodeIds.length} Nodes
            </button>
            <button
              type="button"
              className="gs-btn small danger"
              onClick={() => onBulkDeleteNodes(selection.nodeIds)}
            >
              Delete All
            </button>
          </div>
        </section>
      </div>
    )
  }

  return null
}
