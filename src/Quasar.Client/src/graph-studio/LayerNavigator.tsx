import { useState } from 'react'
import {
  detectCoplanarBoardOverlaps,
  getDefaultBoardPresentation,
  getDefaultLayerPresentation,
} from './graphCoordinates.ts'
import { isBoardEffectivelyLocked, isBoardEffectivelyVisible } from './graphModelUtils.ts'
import type {
  GraphBoard,
  GraphDefinition,
  GraphProjectDocument,
  GraphProjectSummary,
  StudioSelection,
} from './types.ts'

export type LayerNavigatorProps = {
  projects: readonly GraphProjectSummary[]
  activeProjectId: string
  document: GraphProjectDocument
  graph: GraphDefinition
  activeLayerId: string | null
  activeBoardId: string | null
  mode: '3d' | '2d'
  isolatedLayerId: string | null
  isolatedBoardId: string | null
  selection: StudioSelection
  busy: boolean
  onSwitchProject: (projectId: string) => void
  onCreateProject: (
    template: 'blank' | 'starter' | 'import-existing-tech' | 'sample-multilayer' | 'sample-multiboard' | 'import-json',
    name?: string,
    importJson?: string,
  ) => void
  onDeleteProject: (projectId: string) => void
  onSelect: (sel: StudioSelection) => void
  onActivateLayer: (layerId: string) => void
  onActivateBoard: (boardId: string, layerId: string) => void
  onAddLayer: (name: string) => void
  onAddBoard: (layerId: string, name: string) => void
  onAddChildBoard: (parentBoardId: string, name?: string) => void
  onAddNodeToBoard: (boardId: string, name?: string, openInspector?: boolean) => void
  onAddChildNode: (parentNodeId: string, name?: string) => void
  onRequestDeleteNode: (nodeId: string) => void
  onDuplicateLayer: (layerId: string) => void
  onDuplicateBoard: (boardId: string) => void
  onRequestDeleteLayer: (layerId: string) => void
  onRequestDeleteBoard: (boardId: string) => void
  onReorderLayer: (layerId: string, direction: -1 | 1) => void
  onToggleLayerVisible: (layerId: string) => void
  onToggleLayerLocked: (layerId: string) => void
  onToggleBoardVisible: (boardId: string) => void
  onToggleBoardLocked: (boardId: string) => void
  onIsolateLayer2d: (layerId: string) => void
  onIsolateBoard2d: (boardId: string) => void
  onExitIsolated2d: () => void
  onFocusLayer: (layerId: string) => void
  onFocusBoard: (boardId: string) => void
  onResolveLayerOverlaps: (layerId: string) => void
  onSaveView: (name: string) => void
  onApplySavedView: (viewId: string) => void
  onDeleteSavedView: (viewId: string) => void
  onLoadScaleFixture: (nodeCount: number) => void
}

export default function LayerNavigator({
  projects,
  activeProjectId,
  document,
  graph,
  activeLayerId,
  activeBoardId,
  mode,
  isolatedLayerId,
  isolatedBoardId,
  selection,
  busy,
  onSwitchProject,
  onCreateProject,
  onDeleteProject,
  onSelect,
  onActivateLayer,
  onActivateBoard,
  onAddLayer,
  onAddBoard,
  onAddChildBoard,
  onAddNodeToBoard,
  onAddChildNode,
  onRequestDeleteNode,
  onDuplicateLayer,
  onDuplicateBoard,
  onRequestDeleteLayer,
  onRequestDeleteBoard,
  onReorderLayer,
  onToggleLayerVisible,
  onToggleLayerLocked,
  onToggleBoardVisible,
  onToggleBoardLocked,
  onIsolateLayer2d,
  onIsolateBoard2d,
  onExitIsolated2d,
  onFocusLayer,
  onFocusBoard,
  onResolveLayerOverlaps,
  onSaveView,
  onApplySavedView,
  onDeleteSavedView,
  onLoadScaleFixture,
}: LayerNavigatorProps) {
  const [newProjectName, setNewProjectName] = useState('')
  const [newLayerName, setNewLayerName] = useState('')
  const [newBoardNames, setNewBoardNames] = useState<Record<string, string>>({})
  const [addingNodeBoardId, setAddingNodeBoardId] = useState<string | null>(null)
  const [newNodeName, setNewNodeName] = useState('')
  const [addingChildNodeId, setAddingChildNodeId] = useState<string | null>(null)
  const [newChildNodeName, setNewChildNodeName] = useState('')
  const [collapsedLayers, setCollapsedLayers] = useState<Record<string, boolean>>({})
  const [collapsedBoards, setCollapsedBoards] = useState<Record<string, boolean>>({})
  const [collapsedNodes, setCollapsedNodes] = useState<Record<string, boolean>>({})
  const [openMenuId, setOpenMenuId] = useState<string | null>(null)
  const [newViewName, setNewViewName] = useState('')
  const [showNewProject, setShowNewProject] = useState(false)

  const orderedLayers = [...graph.layers].sort((a, b) => {
    const pa = document.presentation.layers[a.id] ?? getDefaultLayerPresentation(0)
    const pb = document.presentation.layers[b.id] ?? getDefaultLayerPresentation(0)
    return pb.stackIndex - pa.stackIndex || a.name.localeCompare(b.name)
  })

  const overlapPairs = detectCoplanarBoardOverlaps(graph, document.presentation)
  const overlappingBoardIds = new Set<string>()
  const overlappingLayerIds = new Set<string>()
  for (const pair of overlapPairs) {
    overlappingBoardIds.add(pair.boardAId)
    overlappingBoardIds.add(pair.boardBId)
    overlappingLayerIds.add(pair.layerId)
  }

  return (
    <div className="gs-panel-stack">
      {/* Project Switcher */}
      <section className="gs-section">
        <div className="gs-section-head">
          <h3>Project</h3>
          <button type="button" className="gs-btn small" onClick={() => setShowNewProject((v) => !v)}>
            {showNewProject ? 'Close' : '+ New'}
          </button>
        </div>
        <select
          className="gs-input"
          aria-label="Active project"
          value={activeProjectId}
          disabled={busy}
          onChange={(e) => onSwitchProject(e.target.value)}
        >
          {projects.map((p) => (
            <option key={p.projectId} value={p.projectId}>
              {p.name} (r{p.contentRevision} · {p.layerCount}L/{p.boardCount}B · {p.nodeCount}n)
            </option>
          ))}
        </select>
        <div className="gs-row-actions">
          <button
            type="button"
            className={`gs-chip${selection.kind === 'project' ? ' active' : ''}`}
            onClick={() => onSelect({ kind: 'project' })}
          >
            Inspect Project
          </button>
          <button
            type="button"
            className={`gs-chip${selection.kind === 'graph' ? ' active' : ''}`}
            onClick={() => onSelect({ kind: 'graph', graphId: graph.id })}
          >
            Inspect Graph
          </button>
          {projects.length > 1 && (
            <button
              type="button"
              className="gs-chip danger"
              disabled={busy}
              onClick={() => {
                if (window.confirm(`Delete project "${document.pack.name}" and its local revisions?`)) {
                  onDeleteProject(activeProjectId)
                }
              }}
            >
              Delete
            </button>
          )}
        </div>

        {showNewProject && (
          <div className="gs-subcard">
            <input
              className="gs-input"
              placeholder="New project name (optional)"
              value={newProjectName}
              onChange={(e) => setNewProjectName(e.target.value)}
            />
            <div className="gs-btn-grid">
              <button
                type="button"
                className="gs-btn small primary"
                disabled={busy}
                onClick={() => {
                  onCreateProject('blank', newProjectName.trim() || 'Blank Project')
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                Blank (Empty Schema)
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={busy}
                onClick={() => {
                  onCreateProject('starter', newProjectName.trim() || 'Starter Project')
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                Starter Schema
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={busy}
                onClick={() => {
                  onCreateProject('import-existing-tech', newProjectName.trim() || undefined)
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                Import 14 Quasar Techs
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={busy}
                onClick={() => {
                  onCreateProject('sample-multiboard', newProjectName.trim() || undefined)
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                Multi-Board Demo
              </button>
              <button
                type="button"
                className="gs-btn small"
                disabled={busy}
                onClick={() => {
                  onCreateProject('sample-multilayer', newProjectName.trim() || undefined)
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                3-Layer Sample
              </button>
            </div>
            <label className="gs-file-btn">
              Import JSON File (V1 or V2)…
              <input
                type="file"
                accept=".json,application/json"
                hidden
                onChange={(e) => {
                  const file = e.target.files?.[0]
                  if (!file) return
                  void file.text().then((text) => {
                    onCreateProject('import-json', newProjectName.trim() || undefined, text)
                    setNewProjectName('')
                    setShowNewProject(false)
                  })
                }}
              />
            </label>
          </div>
        )}
      </section>

      {/* Nested Layer -> Board Cake Navigator */}
      <section className="gs-section">
        <div className="gs-section-head">
          <h3>
            Layer Cake ({graph.layers.length}L · {graph.boards.length}B)
          </h3>
          {mode === '2d' && (
            <button type="button" className="gs-btn small primary" onClick={onExitIsolated2d}>
              Exit 2D
            </button>
          )}
        </div>
        <div className="gs-inline-add">
          <input
            className="gs-input"
            placeholder="New elevation layer name…"
            value={newLayerName}
            onChange={(e) => setNewLayerName(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && newLayerName.trim()) {
                onAddLayer(newLayerName.trim())
                setNewLayerName('')
              }
            }}
          />
          <button
            type="button"
            className="gs-btn small primary"
            onClick={() => {
              onAddLayer(newLayerName.trim() || `Layer ${graph.layers.length + 1}`)
              setNewLayerName('')
            }}
          >
            + Layer
          </button>
        </div>

        <div className="gs-layer-list">
          {orderedLayers.length === 0 && (
            <p className="gs-muted">No layers yet. Add an elevation layer above to start building boards.</p>
          )}
          {orderedLayers.map((layer, idx) => {
            const lp = document.presentation.layers[layer.id] ?? getDefaultLayerPresentation(idx)
            const childBoards = graph.boards.filter((b) => b.layerId === layer.id)
            const childBoardIds = new Set(childBoards.map((b) => b.id))
            const layerNodeCount = graph.nodes.filter((n) => childBoardIds.has(n.homeBoardId)).length
            const isSelected = selection.kind === 'layer' && selection.layerId === layer.id
            const isLayerActive = activeLayerId === layer.id
            const isLayerIsolated = mode === '2d' && isolatedLayerId === layer.id && !isolatedBoardId
            const isCollapsed = Boolean(collapsedLayers[layer.id])
            const hasOverlap = overlappingLayerIds.has(layer.id)

            return (
              <div
                key={layer.id}
                className={`gs-layer-card${isSelected || isLayerActive ? ' active' : ''}${isLayerIsolated ? ' isolated' : ''}`}
              >
                <div className="gs-layer-top">
                  <button
                    type="button"
                    className="gs-collapse-btn"
                    aria-label={isCollapsed ? `Expand ${layer.name}` : `Collapse ${layer.name}`}
                    onClick={() => setCollapsedLayers((prev) => ({ ...prev, [layer.id]: !prev[layer.id] }))}
                  >
                    {isCollapsed ? '▸' : '▾'}
                  </button>
                  <button
                    type="button"
                    className="gs-layer-title-btn"
                    onClick={() => {
                      onActivateLayer(layer.id)
                      onSelect({ kind: 'layer', graphId: graph.id, layerId: layer.id })
                    }}
                  >
                    <span className="gs-color-dot" style={{ backgroundColor: lp.color }} />
                    <span className="gs-layer-name">{layer.name}</span>
                    <span className="gs-layer-meta">
                      {childBoards.length}B · {layerNodeCount}n
                    </span>
                  </button>
                  <div className="gs-row-actions">
                    <button
                      type="button"
                      className={`gs-mini-btn${isLayerIsolated ? ' active' : ''}`}
                      title="2D Layer view"
                      onClick={() => (isLayerIsolated ? onExitIsolated2d() : onIsolateLayer2d(layer.id))}
                    >
                      {isLayerIsolated ? '3D' : '2D'}
                    </button>
                    <button
                      type="button"
                      className={`gs-mini-btn${openMenuId === `layer:${layer.id}` ? ' active' : ''}`}
                      title="More layer actions"
                      aria-label={`More actions for ${layer.name}`}
                      onClick={() => setOpenMenuId((prev) => (prev === `layer:${layer.id}` ? null : `layer:${layer.id}`))}
                    >
                      ⋯
                    </button>
                  </div>
                </div>

                {openMenuId === `layer:${layer.id}` && (
                  <div className="gs-layer-actions">
                    <button
                      type="button"
                      className={`gs-mini-btn${!lp.visible ? ' muted' : ''}`}
                      onClick={() => onToggleLayerVisible(layer.id)}
                    >
                      {lp.visible ? 'Hide' : 'Show'}
                    </button>
                    <button
                      type="button"
                      className={`gs-mini-btn${lp.locked ? ' warn' : ''}`}
                      onClick={() => onToggleLayerLocked(layer.id)}
                    >
                      {lp.locked ? 'Unlock' : 'Lock'}
                    </button>
                    <button type="button" className="gs-mini-btn" onClick={() => onFocusLayer(layer.id)}>
                      Fit
                    </button>
                    <button type="button" className="gs-mini-btn" title="Move higher" onClick={() => onReorderLayer(layer.id, 1)}>
                      ↑
                    </button>
                    <button type="button" className="gs-mini-btn" title="Move lower" onClick={() => onReorderLayer(layer.id, -1)}>
                      ↓
                    </button>
                    <button type="button" className="gs-mini-btn" onClick={() => onDuplicateLayer(layer.id)}>
                      Dup
                    </button>
                    <button
                      type="button"
                      className="gs-mini-btn danger"
                      onClick={() => onRequestDeleteLayer(layer.id)}
                    >
                      Delete
                    </button>
                  </div>
                )}

                {hasOverlap && (
                  <div className="gs-overlap-strip">
                    <span>Sibling boards overlap</span>
                    <button
                      type="button"
                      className="gs-mini-btn warn"
                      disabled={lp.locked}
                      onClick={() => onResolveLayerOverlaps(layer.id)}
                    >
                      Resolve Overlaps
                    </button>
                  </div>
                )}

                {!isCollapsed && (
                  <div className="gs-board-tree">
                    {(() => {
                      const childrenByParent = new Map<string | null, GraphBoard[]>()
                      for (const b of childBoards) {
                        const key = b.parentBoardId && childBoardIds.has(b.parentBoardId) ? b.parentBoardId : null
                        const list = childrenByParent.get(key)
                        if (list) list.push(b)
                        else childrenByParent.set(key, [b])
                      }

                      const rendered = new Set<string>()
                      const renderSubtree = (parentKey: string | null, depth: number): React.ReactNode[] => {
                        const list = childrenByParent.get(parentKey) ?? []
                        const out: React.ReactNode[] = []
                        for (let bIdx = 0; bIdx < list.length; bIdx++) {
                          const board = list[bIdx]
                          if (rendered.has(board.id)) continue
                          rendered.add(board.id)
                          const bp = document.presentation.boards[board.id] ?? getDefaultBoardPresentation(bIdx, lp.color)
                          const boardNodes = graph.nodes.filter((n) => n.homeBoardId === board.id)
                          const nodeCount = boardNodes.length
                          const refCount = document.presentation.references.filter(
                            (r) => r.graphId === graph.id && r.hostBoardId === board.id,
                          ).length
                          const subBoards = childrenByParent.get(board.id) ?? []
                          const isSubCollapsed = Boolean(collapsedBoards[board.id])
                          const isBoardSelected = selection.kind === 'board' && selection.boardId === board.id
                          const isBoardActive = activeBoardId === board.id
                          const isBoardIsolated = mode === '2d' && isolatedBoardId === board.id
                          const isBoardOverlap = overlappingBoardIds.has(board.id)
                          const effectiveHidden = !isBoardEffectivelyVisible(document, graph, board.id)
                          const effectiveLocked = isBoardEffectivelyLocked(document, graph, board.id)

                          const hasBoardChildren = subBoards.length > 0 || boardNodes.length > 0

                          // Build intra-board progression tree for nodes on this board
                          const boardNodeMap = new Map(boardNodes.map((n) => [n.id, n]))
                          const progEdgeTypeIds = new Set(
                            document.schema.edgeTypes.filter((et) => et.participatesInProgression).map((et) => et.id),
                          )
                          const nodeChildren = new Map<string, string[]>()
                          const hasLocalPrereq = new Set<string>()
                          const externalPrereqCount = new Map<string, number>()

                          for (const e of graph.edges) {
                            const isTreeEdge =
                              progEdgeTypeIds.size === 0 || progEdgeTypeIds.has(e.edgeTypeId)
                            if (!isTreeEdge) continue
                            const srcInBoard = boardNodeMap.has(e.sourceNodeId)
                            const dstInBoard = boardNodeMap.has(e.targetNodeId)
                            if (srcInBoard && dstInBoard && e.sourceNodeId !== e.targetNodeId) {
                              const arr = nodeChildren.get(e.sourceNodeId)
                              if (arr) {
                                if (!arr.includes(e.targetNodeId)) arr.push(e.targetNodeId)
                              } else {
                                nodeChildren.set(e.sourceNodeId, [e.targetNodeId])
                              }
                              hasLocalPrereq.add(e.targetNodeId)
                            } else if (!srcInBoard && dstInBoard) {
                              externalPrereqCount.set(e.targetNodeId, (externalPrereqCount.get(e.targetNodeId) ?? 0) + 1)
                            }
                          }

                          const rootBoardNodes = boardNodes.filter((n) => !hasLocalPrereq.has(n.id))
                          const renderedNodes = new Set<string>()
                          const renderNodeTree = (nodeId: string, nodeDepth: number): React.ReactNode[] => {
                            if (renderedNodes.has(nodeId)) return []
                            const n = boardNodeMap.get(nodeId)
                            if (!n) return []
                            renderedNodes.add(nodeId)
                            const children = (nodeChildren.get(nodeId) ?? []).filter((cid) => !renderedNodes.has(cid))
                            const isNodeCollapsed = Boolean(collapsedNodes[n.id])
                            const isNodeSel = selection.kind === 'node' && selection.nodeId === n.id
                            const extCount = externalPrereqCount.get(n.id) ?? 0
                            const nodeColor =
                              document.presentation.nodes[n.id]?.styleOverride?.color ??
                              document.schema.nodeTypes.find((nt) => nt.id === n.nodeTypeId)?.defaultStyle.color ??
                              '#38bdf8'

                            const rows: React.ReactNode[] = [
                              <div
                                key={n.id}
                                style={{ marginLeft: `${Math.min(nodeDepth, 6) * 0.75}rem` }}
                                className={`gs-node-tree-row${isNodeSel ? ' active' : ''}`}
                              >
                                <div className="gs-layer-top">
                                  {children.length > 0 ? (
                                    <button
                                      type="button"
                                      className="gs-collapse-btn"
                                      aria-label={isNodeCollapsed ? `Expand ${n.name}` : `Collapse ${n.name}`}
                                      onClick={() => setCollapsedNodes((prev) => ({ ...prev, [n.id]: !prev[n.id] }))}
                                    >
                                      {isNodeCollapsed ? '▸' : '▾'}
                                    </button>
                                  ) : (
                                    <span className="gs-tree-leaf-spacer" />
                                  )}
                                  <button
                                    type="button"
                                    className="gs-node-title-btn"
                                    onClick={() => {
                                      onActivateBoard(board.id, layer.id)
                                      onSelect({ kind: 'node', graphId: graph.id, nodeId: n.id })
                                    }}
                                  >
                                    <span className="gs-node-dot" style={{ backgroundColor: nodeColor }} />
                                    <span className="gs-node-name">{n.name}</span>
                                    {extCount > 0 && <span className="gs-layer-meta">↗{extCount}</span>}
                                  </button>
                                  <div className="gs-row-actions">
                                    <button
                                      type="button"
                                      className={`gs-mini-btn${addingChildNodeId === n.id ? ' active' : ''}`}
                                      title={`Add node requiring "${n.name}"`}
                                      aria-label={`Add child node requiring ${n.name}`}
                                      disabled={effectiveLocked}
                                      onClick={() => {
                                        setAddingChildNodeId((prev) => (prev === n.id ? null : n.id))
                                        setNewChildNodeName('')
                                        setCollapsedNodes((prev) => ({ ...prev, [n.id]: false }))
                                      }}
                                    >
                                      +
                                    </button>
                                    <button
                                      type="button"
                                      className="gs-mini-btn danger"
                                      title={`Delete "${n.name}"`}
                                      disabled={effectiveLocked}
                                      onClick={() => onRequestDeleteNode(n.id)}
                                    >
                                      ×
                                    </button>
                                  </div>
                                </div>
                                {addingChildNodeId === n.id && (
                                  <div className="gs-inline-add gs-board-add" style={{ marginTop: '0.25rem' }}>
                                    <input
                                      className="gs-input gs-input-compact"
                                      placeholder={`Requires "${n.name}"…`}
                                      aria-label={`New node requiring ${n.name}`}
                                      autoFocus
                                      disabled={effectiveLocked}
                                      value={newChildNodeName}
                                      onChange={(e) => setNewChildNodeName(e.target.value)}
                                      onKeyDown={(e) => {
                                        if (e.key === 'Enter') {
                                          onAddChildNode(n.id, newChildNodeName.trim() || undefined)
                                          setNewChildNodeName('')
                                        } else if (e.key === 'Escape') {
                                          setAddingChildNodeId(null)
                                          setNewChildNodeName('')
                                        }
                                      }}
                                    />
                                    <button
                                      type="button"
                                      className="gs-btn small primary"
                                      disabled={effectiveLocked}
                                      onClick={() => {
                                        onAddChildNode(n.id, newChildNodeName.trim() || undefined)
                                        setNewChildNodeName('')
                                      }}
                                    >
                                      Add
                                    </button>
                                  </div>
                                )}
                              </div>,
                            ]

                            if (!isNodeCollapsed) {
                              for (const cid of children) {
                                rows.push(...renderNodeTree(cid, nodeDepth + 1))
                              }
                            }
                            return rows
                          }

                          const renderedBoardNodeRows: React.ReactNode[] = []
                          if (!isSubCollapsed && boardNodes.length > 0) {
                            for (const rn of rootBoardNodes) {
                              renderedBoardNodeRows.push(...renderNodeTree(rn.id, 0))
                            }
                            for (const leftover of boardNodes) {
                              if (!renderedNodes.has(leftover.id)) {
                                renderedBoardNodeRows.push(...renderNodeTree(leftover.id, 0))
                              }
                            }
                          }

                          out.push(
                            <div
                              key={board.id}
                              style={depth > 0 ? { marginLeft: `${Math.min(depth, 5) * 0.65}rem`, borderLeft: '2px solid rgba(56, 189, 248, 0.35)' } : undefined}
                              className={`gs-board-row${isBoardSelected || isBoardActive ? ' active' : ''}${isBoardIsolated ? ' isolated' : ''}${isBoardOverlap ? ' overlap' : ''}`}
                            >
                              <div className="gs-layer-top">
                                {hasBoardChildren && (
                                  <button
                                    type="button"
                                    className="gs-collapse-btn"
                                    aria-label={isSubCollapsed ? `Expand ${board.name}` : `Collapse ${board.name}`}
                                    onClick={() => setCollapsedBoards((prev) => ({ ...prev, [board.id]: !prev[board.id] }))}
                                  >
                                    {isSubCollapsed ? '▸' : '▾'}
                                  </button>
                                )}
                                <button
                                  type="button"
                                  className="gs-board-title-btn"
                                  onClick={() => {
                                    onActivateBoard(board.id, layer.id)
                                    onSelect({ kind: 'board', graphId: graph.id, boardId: board.id })
                                  }}
                                >
                                  <span className="gs-color-dot small" style={{ backgroundColor: bp.color }} />
                                  <span className="gs-board-name">{board.name}</span>
                                  <span className="gs-layer-meta">
                                    {nodeCount}n{refCount > 0 ? ` +${refCount}r` : ''}
                                  </span>
                                </button>
                              </div>
                              <div className="gs-layer-actions">
                                <button
                                  type="button"
                                  className={`gs-mini-btn${addingNodeBoardId === board.id ? ' active' : ''}`}
                                  title="Add node onto this board"
                                  disabled={effectiveLocked}
                                  onClick={() => {
                                    setAddingNodeBoardId((prev) => (prev === board.id ? null : board.id))
                                    setNewNodeName('')
                                    setCollapsedBoards((prev) => ({ ...prev, [board.id]: false }))
                                  }}
                                >
                                  + Node
                                </button>
                                <button
                                  type="button"
                                  className="gs-mini-btn"
                                  title="Add nested sub-board"
                                  disabled={effectiveLocked}
                                  onClick={() => onAddChildBoard(board.id)}
                                >
                                  + Sub
                                </button>
                                <button
                                  type="button"
                                  className={`gs-mini-btn${isBoardIsolated ? ' active' : ''}`}
                                  title="2D Board view"
                                  onClick={() => (isBoardIsolated ? onExitIsolated2d() : onIsolateBoard2d(board.id))}
                                >
                                  {isBoardIsolated ? '3D' : '2D'}
                                </button>
                                <button
                                  type="button"
                                  className={`gs-mini-btn${openMenuId === `board:${board.id}` ? ' active' : ''}`}
                                  title="More board actions"
                                  aria-label={`More actions for ${board.name}`}
                                  onClick={() => setOpenMenuId((prev) => (prev === `board:${board.id}` ? null : `board:${board.id}`))}
                                >
                                  ⋯
                                </button>
                              </div>
                              {openMenuId === `board:${board.id}` && (
                                <div className="gs-layer-actions">
                                  <button
                                    type="button"
                                    className={`gs-mini-btn${effectiveHidden ? ' muted' : ''}`}
                                    onClick={() => onToggleBoardVisible(board.id)}
                                  >
                                    {bp.visible ? (effectiveHidden ? 'P-Hid' : 'Hide') : 'Show'}
                                  </button>
                                  <button
                                    type="button"
                                    className={`gs-mini-btn${effectiveLocked ? ' warn' : ''}`}
                                    onClick={() => onToggleBoardLocked(board.id)}
                                  >
                                    {bp.locked ? 'Unlock' : effectiveLocked ? 'P-Lock' : 'Lock'}
                                  </button>
                                  <button type="button" className="gs-mini-btn" onClick={() => onFocusBoard(board.id)}>
                                    Fit
                                  </button>
                                  <button type="button" className="gs-mini-btn" onClick={() => onDuplicateBoard(board.id)}>
                                    Dup
                                  </button>
                                  <button
                                    type="button"
                                    className="gs-mini-btn danger"
                                    onClick={() => onRequestDeleteBoard(board.id)}
                                  >
                                    Delete
                                  </button>
                                </div>
                              )}
                              {addingNodeBoardId === board.id && (
                                <div className="gs-inline-add gs-board-add" style={{ marginTop: '0.3rem' }}>
                                  <input
                                    className="gs-input gs-input-compact"
                                    placeholder={`New node on ${board.name}…`}
                                    aria-label={`New node name for ${board.name}`}
                                    autoFocus
                                    disabled={effectiveLocked}
                                    value={newNodeName}
                                    onChange={(e) => setNewNodeName(e.target.value)}
                                    onKeyDown={(e) => {
                                      if (e.key === 'Enter') {
                                        onAddNodeToBoard(board.id, newNodeName.trim() || undefined, false)
                                        setNewNodeName('')
                                      } else if (e.key === 'Escape') {
                                        setAddingNodeBoardId(null)
                                        setNewNodeName('')
                                      }
                                    }}
                                  />
                                  <button
                                    type="button"
                                    className="gs-btn small primary"
                                    disabled={effectiveLocked}
                                    onClick={() => {
                                      onAddNodeToBoard(board.id, newNodeName.trim() || undefined, false)
                                      setNewNodeName('')
                                    }}
                                  >
                                    Add
                                  </button>
                                </div>
                              )}
                              {renderedBoardNodeRows.length > 0 && (
                                <div className="gs-node-tree">{renderedBoardNodeRows}</div>
                              )}
                            </div>,
                          )

                          if (subBoards.length > 0 && !isSubCollapsed) {
                            out.push(...renderSubtree(board.id, depth + 1))
                          }
                        }
                        return out
                      }

                      return renderSubtree(null, 0)
                    })()}

                    <div className="gs-inline-add gs-board-add">
                      <input
                        className="gs-input gs-input-compact"
                        placeholder={`Add board on ${layer.name}…`}
                        aria-label={`New board name for ${layer.name}`}
                        disabled={lp.locked}
                        value={newBoardNames[layer.id] ?? ''}
                        onChange={(e) => setNewBoardNames((prev) => ({ ...prev, [layer.id]: e.target.value }))}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter' && !lp.locked) {
                            const label = (newBoardNames[layer.id] ?? '').trim() || `Board ${childBoards.length + 1}`
                            onAddBoard(layer.id, label)
                            setNewBoardNames((prev) => ({ ...prev, [layer.id]: '' }))
                          }
                        }}
                      />
                      <button
                        type="button"
                        className="gs-mini-btn active"
                        disabled={lp.locked}
                        onClick={() => {
                          const label = (newBoardNames[layer.id] ?? '').trim() || `Board ${childBoards.length + 1}`
                          onAddBoard(layer.id, label)
                          setNewBoardNames((prev) => ({ ...prev, [layer.id]: '' }))
                        }}
                      >
                        + Board
                      </button>
                    </div>
                  </div>
                )}
              </div>
            )
          })}
        </div>
      </section>

      {/* Saved Views (Compact collapsible) */}
      <details className="gs-section gs-collapsible">
        <summary className="gs-summary-head">Saved Views ({document.presentation.savedViews.length})</summary>
        <div className="gs-inline-add" style={{ marginTop: '0.4rem' }}>
          <input
            className="gs-input gs-input-compact"
            placeholder="View name…"
            value={newViewName}
            onChange={(e) => setNewViewName(e.target.value)}
          />
          <button
            type="button"
            className="gs-btn small"
            onClick={() => {
              onSaveView(newViewName.trim() || `View ${document.presentation.savedViews.length + 1}`)
              setNewViewName('')
            }}
          >
            Save
          </button>
        </div>
        {document.presentation.savedViews.map((v) => (
          <div key={v.id} className="gs-view-row">
            <button type="button" className="gs-link-btn" onClick={() => onApplySavedView(v.id)}>
              {v.name} ({v.mode === '3d' ? '3D' : v.isolatedBoardId ? '2D Board' : '2D Layer'})
            </button>
            <button type="button" className="gs-mini-btn danger" onClick={() => onDeleteSavedView(v.id)}>
              ×
            </button>
          </div>
        ))}
      </details>

      {/* Benchmarks (Single compact row) */}
      <section className="gs-section">
        <div className="gs-row-actions">
          <span className="gs-field-label">Bench:</span>
          <button type="button" className="gs-chip" onClick={() => onLoadScaleFixture(100)}>
            100 Nodes
          </button>
          <button type="button" className="gs-chip" onClick={() => onLoadScaleFixture(1000)}>
            1,000 Nodes
          </button>
          <button type="button" className="gs-chip" onClick={() => onLoadScaleFixture(10000)}>
            10,000 Nodes
          </button>
        </div>
      </section>
    </div>
  )
}
