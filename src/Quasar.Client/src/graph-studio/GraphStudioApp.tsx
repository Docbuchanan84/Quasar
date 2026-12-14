import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import ContextualInspector from './ContextualInspector.tsx'
import { ConcurrencyConflictError, UnsupportedFormatVersionError, graphStudioApi } from './graphApi.ts'
import {
  computeChildBoardLayout,
  computeExpandedParentToFitChildren,
  computeNonOverlappingBoardOrigin,
  getBoardDescendantIds,
  getDefaultBoardPresentation,
  getDefaultLayerPresentation,
  isBoardAncestorOf,
  packLayerBoardsWithoutOverlap,
} from './graphCoordinates.ts'
import {
  applyAssistedBoardLayout,
  canonicalizeUndirectedEdge,
  collectAllDocumentIds,
  generateScaleFixture,
  isBoardEffectivelyLocked,
  isLayerEffectivelyLocked,
  makeStableId,
  normalizeDocument,
  validateGraphDocument,
} from './graphModelUtils.ts'
import GraphViewport, { type GraphViewportHandle } from './GraphViewport.tsx'
import LayerNavigator from './LayerNavigator.tsx'
import SchemaDesigner from './SchemaDesigner.tsx'
import { TableDataView, ValidationHistoryPublishPanel } from './TableAndPublishPanels.tsx'
import type {
  EdgeVisibilityFilter,
  GraphBoard,
  GraphDeletionImpact,
  GraphEdge,
  GraphNode,
  GraphProjectDocument,
  GraphProjectSummary,
  GraphPublishJobRecord,
  GraphRevisionSummary,
  GraphSchemaChangeImpact,
  StudioSelection,
  StudioToolMode,
} from './types.ts'

type LeftTab = 'layers' | 'schema' | 'table'
type RightTab = 'inspector' | 'checks'
type MobileSheet = 'none' | 'layers' | 'schema' | 'table' | 'inspector' | 'checks'

type PendingDeleteAction =
  | { kind: 'node'; graphId: string; nodeId: string; impact: GraphDeletionImpact }
  | { kind: 'board'; graphId: string; boardId: string; impact: GraphDeletionImpact }
  | { kind: 'layer'; graphId: string; layerId: string; impact: GraphDeletionImpact }
  | { kind: 'schema'; elementKind: 'node-type' | 'edge-type' | 'property'; elementId: string; impact: GraphSchemaChangeImpact }

type PendingDuplicateAction =
  | { kind: 'layer'; layerId: string; boardCount: number; nodeCount: number }
  | { kind: 'board'; boardId: string; nodeCount: number }

export default function GraphStudioApp() {
  const viewportRef = useRef<GraphViewportHandle>(null)
  const editGenRef = useRef(0)
  const [projects, setProjects] = useState<GraphProjectSummary[]>([])
  const [activeProjectId, setActiveProjectId] = useState<string>('')
  const [doc, setDoc] = useState<GraphProjectDocument | null>(null)
  const [revisionToken, setRevisionToken] = useState('')
  const [revisions, setRevisions] = useState<GraphRevisionSummary[]>([])
  const [publishJobs, setPublishJobs] = useState<GraphPublishJobRecord[]>([])
  const [techParity, setTechParity] = useState({ available: false, count: 0 })
  const [runtimeTechStatus, setRuntimeTechStatus] = useState<{
    usingOverride: boolean
    sourceLabel: string
    nodeCount: number
  } | null>(null)

  const [isBenchmarkOverlay, setIsBenchmarkOverlay] = useState(false)
  const [dirty, setDirty] = useState(false)
  const [saving, setSaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [statusMessage, setStatusMessage] = useState('Loading Graph Studio…')
  const [conflictBanner, setConflictBanner] = useState<string | null>(null)

  // Undo / redo stacks
  const [past, setPast] = useState<GraphProjectDocument[]>([])
  const [future, setFuture] = useState<GraphProjectDocument[]>([])
  const [clipboardNodes, setClipboardNodes] = useState<Array<{ node: GraphNode; x: number; y: number }>>([])

  // Viewport & tool state
  const [mode, setMode] = useState<'3d' | '2d'>('3d')
  const [isolatedLayerId, setIsolatedLayerId] = useState<string | null>(null)
  const [isolatedBoardId, setIsolatedBoardId] = useState<string | null>(null)
  const [activeLayerId, setActiveLayerId] = useState<string | null>(null)
  const [activeBoardId, setActiveBoardId] = useState<string | null>(null)
  const [toolMode, setToolMode] = useState<StudioToolMode>('select')
  const [connectSource, setConnectSource] = useState<{
    nodeId: string
    referenceId?: string | null
    direction?: 'outgoing' | 'incoming'
  } | null>(null)
  const [connectEdgeTypeId, setConnectEdgeTypeId] = useState<string>('')
  const [selection, setSelection] = useState<StudioSelection>({ kind: 'project' })
  const [searchQuery, setSearchQuery] = useState('')
  const [edgeVisibility, setEdgeVisibility] = useState<EdgeVisibilityFilter>('all')
  const [spacingScale, setSpacingScale] = useState(1.0)
  const [showLabels, setShowLabels] = useState(true)
  const [hiddenEdgeTypeIds, setHiddenEdgeTypeIds] = useState<string[]>([])

  // Layout panels (desktop sidebars + mobile collapsible sheets)
  const [leftTab, setLeftTab] = useState<LeftTab>('layers')
  const [rightTab, setRightTab] = useState<RightTab>('inspector')
  const [mobileSheet, setMobileSheet] = useState<MobileSheet>('none')
  const [pendingDelete, setPendingDelete] = useState<PendingDeleteAction | null>(null)
  const [pendingDuplicate, setPendingDuplicate] = useState<PendingDuplicateAction | null>(null)
  const [reassignTargetId, setReassignTargetId] = useState('')

  const activeGraph = doc?.graphs[0] ?? null

  const liveValidation = useMemo(
    () => (doc ? validateGraphDocument(doc, false) : { issues: [], hasErrors: false, hasWarnings: false, isValidForDraft: true, requiresDeveloperReview: false }),
    [doc],
  )

  const refreshRuntimeTech = useCallback(async () => {
    try {
      const st = await graphStudioApi.getRuntimeTechStatus()
      setRuntimeTechStatus(st)
    } catch {
      // Ignore offline check
    }
  }, [])

  const loadProject = useCallback(async (projectId: string) => {
    setBusy(true)
    setConflictBanner(null)
    try {
      const [detail, revs, jobs, list] = await Promise.all([
        graphStudioApi.getProject(projectId),
        graphStudioApi.listRevisions(projectId),
        graphStudioApi.listPublishJobs(projectId),
        graphStudioApi.listProjects(),
      ])
      setProjects(list)
      setActiveProjectId(detail.document.pack.projectId)
      setDoc(detail.document)
      setRevisionToken(detail.revisionToken)
      setRevisions(revs)
      setPublishJobs(jobs)
      setTechParity({ available: detail.technologyParityAvailable, count: detail.compiledTechnologyCount })
      setIsBenchmarkOverlay(false)
      setDirty(false)
      setPast([])
      setFuture([])
      const firstGraph = detail.document.graphs[0]
      const firstLayer = firstGraph?.layers[0]?.id ?? null
      const firstBoard = firstGraph?.boards.find((b) => b.layerId === firstLayer)?.id ?? firstGraph?.boards[0]?.id ?? null
      setActiveLayerId(firstLayer)
      setActiveBoardId(firstBoard)
      setIsolatedLayerId(null)
      setIsolatedBoardId(null)
      setMode('3d')
      setSelection(firstGraph ? { kind: 'graph', graphId: firstGraph.id } : { kind: 'project' })
      setConnectSource(null)
      setConnectEdgeTypeId(detail.document.schema.edgeTypes[0]?.id ?? '')
      setStatusMessage(`Loaded "${detail.document.pack.name}" (r${detail.document.pack.contentRevision})`)
    } catch (err) {
      setStatusMessage(err instanceof Error ? err.message : 'Failed to load project.')
    } finally {
      setBusy(false)
    }
  }, [])

  useEffect(() => {
    let cancelled = false
    void (async () => {
      try {
        const list = await graphStudioApi.listProjects()
        if (cancelled) return
        setProjects(list)
        if (list.length > 0) {
          await loadProject(list[0].projectId)
        }
        await refreshRuntimeTech()
      } catch (err) {
        if (!cancelled) setStatusMessage(err instanceof Error ? err.message : 'Failed to connect to Graph Studio API.')
      }
    })()
    return () => {
      cancelled = true
    }
  }, [loadProject, refreshRuntimeTech])

  const commitDocEdit = useCallback(
    (updater: (prev: GraphProjectDocument) => GraphProjectDocument, recordUndo = true) => {
      setDoc((prev) => {
        if (!prev) return prev
        const next = updater(prev)
        if (next === prev) return prev
        editGenRef.current += 1
        if (recordUndo) {
          setPast((p) => [...p.slice(-60), prev])
          setFuture([])
        }
        setDirty(true)
        return next
      })
    },
    [],
  )

  const saveNow = useCallback(
    async (docToSave?: GraphProjectDocument): Promise<boolean> => {
      const targetDoc = docToSave ?? doc
      if (!targetDoc || !activeProjectId || !revisionToken || isBenchmarkOverlay) return true
      const savedGen = editGenRef.current
      setSaving(true)
      try {
        const saved = await graphStudioApi.saveDraft(activeProjectId, revisionToken, targetDoc)
        setRevisionToken(saved.revisionToken)
        setTechParity({ available: saved.technologyParityAvailable, count: saved.compiledTechnologyCount })
        if (editGenRef.current === savedGen) {
          setDirty(false)
        }
        setConflictBanner(null)
        setStatusMessage(`Saved r${saved.document.pack.contentRevision} (${new Date(saved.updatedUtc).toLocaleTimeString()})`)
        setProjects(await graphStudioApi.listProjects())
        return true
      } catch (err) {
        if (err instanceof ConcurrencyConflictError || err instanceof UnsupportedFormatVersionError) {
          setConflictBanner(err.message)
          setStatusMessage('Save paused: reload latest Graph Studio revision.')
        } else {
          setStatusMessage(err instanceof Error ? err.message : 'Save failed.')
        }
        return false
      } finally {
        setSaving(false)
      }
    },
    [activeProjectId, doc, isBenchmarkOverlay, revisionToken],
  )

  useEffect(() => {
    if (!dirty || saving || !doc || isBenchmarkOverlay || conflictBanner) return
    const timer = window.setTimeout(() => {
      void saveNow(doc)
    }, 1200)
    return () => window.clearTimeout(timer)
  }, [dirty, saving, doc, isBenchmarkOverlay, conflictBanner, saveNow])

  const handleUndo = useCallback(() => {
    if (past.length === 0 || !doc) return
    const previous = past[past.length - 1]
    setPast((p) => p.slice(0, -1))
    setFuture((f) => [doc, ...f.slice(0, 60)])
    setDoc(previous)
    setDirty(true)
    setStatusMessage('Undo applied.')
  }, [doc, past])

  const handleRedo = useCallback(() => {
    if (future.length === 0 || !doc) return
    const next = future[0]
    setFuture((f) => f.slice(1))
    setPast((p) => [...p.slice(-60), doc])
    setDoc(next)
    setDirty(true)
    setStatusMessage('Redo applied.')
  }, [doc, future])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null
      if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA' || target.tagName === 'SELECT')) return
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'z') {
        e.preventDefault()
        if (e.shiftKey) handleRedo()
        else handleUndo()
      } else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'y') {
        e.preventDefault()
        handleRedo()
      } else if (e.key === 'Escape') {
        setToolMode('select')
        setConnectSource(null)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [handleRedo, handleUndo])

  const ensureNodeType = (d: GraphProjectDocument): { doc: GraphProjectDocument; nodeTypeId: string } => {
    if (d.schema.nodeTypes.length > 0) return { doc: d, nodeTypeId: d.schema.nodeTypes[0].id }
    const id = makeStableId('node-type', collectAllDocumentIds(d), d.pack.tombstonedIds)
    return {
      nodeTypeId: id,
      doc: {
        ...d,
        schema: {
          ...d.schema,
          nodeTypes: [
            {
              id,
              name: 'Default Node',
              description: 'Auto-created editable node type.',
              defaultStyle: { color: '#38bdf8', shape: 'rounded-box', size: 1.0 },
              propertyIds: [],
            },
          ],
        },
      },
    }
  }

  const stripDeletedReferenceAnchors = (
    anchors: GraphProjectDocument['presentation']['edgeAnchors'],
    deletedRefIds: ReadonlySet<string>,
  ): GraphProjectDocument['presentation']['edgeAnchors'] => {
    if (deletedRefIds.size === 0) return anchors
    const next: GraphProjectDocument['presentation']['edgeAnchors'] = {}
    for (const [edgeId, anchor] of Object.entries(anchors)) {
      const src = anchor.sourceReferenceId && deletedRefIds.has(anchor.sourceReferenceId) ? null : anchor.sourceReferenceId ?? null
      const dst = anchor.targetReferenceId && deletedRefIds.has(anchor.targetReferenceId) ? null : anchor.targetReferenceId ?? null
      if (src || dst || anchor.styleOverride) {
        next[edgeId] = { ...anchor, sourceReferenceId: src, targetReferenceId: dst }
      }
    }
    return next
  }

  const handleAddLayer = (name: string) => {
    if (!doc || !activeGraph) return
    const ids = collectAllDocumentIds(doc)
    const newLayerId = makeStableId(`layer-${name}`, ids, doc.pack.tombstonedIds)
    ids.add(newLayerId)
    const newBoardId = makeStableId(`board-${name}`, ids, doc.pack.tombstonedIds)
    const nextIdx = activeGraph.layers.length
    const lp = getDefaultLayerPresentation(nextIdx)
    const maxZ = activeGraph.layers.reduce((m, l, i) => Math.max(m, (doc.presentation.layers[l.id] ?? getDefaultLayerPresentation(i)).stackZ), -8)
    const bp = getDefaultBoardPresentation(activeGraph.boards.length, lp.color)

    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              layers: [...g.layers, { id: newLayerId, name, description: '', tags: [] }],
              boards: [...g.boards, { id: newBoardId, layerId: newLayerId, name, description: '', tags: [] }],
            }
          : g,
      ),
      presentation: {
        ...d.presentation,
        layers: { ...d.presentation.layers, [newLayerId]: { ...lp, stackIndex: nextIdx, stackZ: maxZ + 8 } },
        boards: { ...d.presentation.boards, [newBoardId]: { ...bp, originX: 0, originY: 0 } },
      },
    }))
    setActiveLayerId(newLayerId)
    setActiveBoardId(newBoardId)
    setSelection({ kind: 'board', graphId: activeGraph.id, boardId: newBoardId })
    setStatusMessage(`Added layer "${name}" with initial board.`)
  }

  const handleAddBoard = (layerId: string, name: string) => {
    if (!doc || !activeGraph) return
    if (doc.presentation.layers[layerId]?.locked) {
      setStatusMessage('Parent layer is locked. Unlock it to add sibling boards.')
      return
    }
    const ids = collectAllDocumentIds(doc)
    const newBoardId = makeStableId(`board-${name}`, ids, doc.pack.tombstonedIds)
    const lp = doc.presentation.layers[layerId] ?? getDefaultLayerPresentation(0)
    const baseBp = getDefaultBoardPresentation(activeGraph.boards.length)
    const anchor = activeBoardId && activeGraph.boards.some((b) => b.id === activeBoardId && b.layerId === layerId) ? activeBoardId : null
    const origin = computeNonOverlappingBoardOrigin(layerId, activeGraph, doc.presentation, baseBp.width, baseBp.height, {
      anchorBoardId: anchor,
      direction: 'right',
    })

    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? { ...g, boards: [...g.boards, { id: newBoardId, layerId, name, description: '', tags: [] }] }
          : g,
      ),
      presentation: {
        ...d.presentation,
        boards: {
          ...d.presentation.boards,
          [newBoardId]: { ...baseBp, originX: origin.originX, originY: origin.originY },
        },
      },
    }))
    setActiveLayerId(layerId)
    setActiveBoardId(newBoardId)
    setSelection({ kind: 'board', graphId: activeGraph.id, boardId: newBoardId })
    setStatusMessage(`Added board "${name}" at (${origin.originX}, ${origin.originY}) on Z=${lp.stackZ}.`)
  }

  const executeDuplicateBoard = (boardId: string, copyNodes: boolean) => {
    if (!doc || !activeGraph) return
    const orig = activeGraph.boards.find((b) => b.id === boardId)
    if (!orig) return
    if (doc.presentation.layers[orig.layerId]?.locked) {
      setStatusMessage('Parent layer is locked.')
      return
    }
    const ids = collectAllDocumentIds(doc)
    const newBoardId = makeStableId(`${orig.name}-copy`, ids, doc.pack.tombstonedIds)
    ids.add(newBoardId)
    const origPres = doc.presentation.boards[boardId] ?? getDefaultBoardPresentation(activeGraph.boards.length)
    const origin = computeNonOverlappingBoardOrigin(orig.layerId, activeGraph, doc.presentation, origPres.width, origPres.height, {
      anchorBoardId: boardId,
      direction: 'right',
    })

    const copiedNodes: GraphNode[] = []
    const copiedEdges: GraphEdge[] = []
    const newPresNodes = { ...doc.presentation.nodes }
    if (copyNodes) {
      const nodeMap = new Map<string, string>()
      for (const n of activeGraph.nodes.filter((x) => x.homeBoardId === boardId)) {
        const nid = makeStableId(n.name, ids, doc.pack.tombstonedIds)
        ids.add(nid)
        nodeMap.set(n.id, nid)
        copiedNodes.push({ ...n, id: nid, homeBoardId: newBoardId })
        const np = doc.presentation.nodes[n.id] ?? { x: 0, y: 0 }
        newPresNodes[nid] = { ...np }
      }
      for (const e of activeGraph.edges) {
        const ns = nodeMap.get(e.sourceNodeId)
        const nt = nodeMap.get(e.targetNodeId)
        if (ns && nt) {
          const eid = makeStableId('edge', ids, doc.pack.tombstonedIds)
          ids.add(eid)
          copiedEdges.push({ ...e, id: eid, sourceNodeId: ns, targetNodeId: nt })
        }
      }
    }

    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              boards: [...g.boards, { ...orig, id: newBoardId, name: `${orig.name} Copy` }],
              nodes: [...g.nodes, ...copiedNodes],
              edges: [...g.edges, ...copiedEdges],
            }
          : g,
      ),
      presentation: {
        ...d.presentation,
        boards: {
          ...d.presentation.boards,
          [newBoardId]: { ...origPres, originX: origin.originX, originY: origin.originY, locked: false },
        },
        nodes: newPresNodes,
      },
    }))
    setActiveLayerId(orig.layerId)
    setActiveBoardId(newBoardId)
    setSelection({ kind: 'board', graphId: activeGraph.id, boardId: newBoardId })
    setStatusMessage(
      copyNodes
        ? `Duplicated board "${orig.name}" with ${copiedNodes.length} copied semantic node(s).`
        : `Duplicated empty board frame "${orig.name} Copy".`,
    )
  }

  const executeDuplicateLayer = (layerId: string, modeChoice: 'empty' | 'frames-only' | 'copy-semantic') => {
    if (!doc || !activeGraph) return
    const orig = activeGraph.layers.find((l) => l.id === layerId)
    if (!orig) return
    const ids = collectAllDocumentIds(doc)
    const newLayerId = makeStableId(`${orig.name}-copy`, ids, doc.pack.tombstonedIds)
    ids.add(newLayerId)
    const origPres = doc.presentation.layers[layerId] ?? getDefaultLayerPresentation(activeGraph.layers.length)
    const maxZ = activeGraph.layers.reduce((m, l, i) => Math.max(m, (doc.presentation.layers[l.id] ?? getDefaultLayerPresentation(i)).stackZ), 0)

    const copiedBoards: GraphBoard[] = []
    const copiedNodes: GraphNode[] = []
    const copiedEdges: GraphEdge[] = []
    const nextBoardPres = { ...doc.presentation.boards }
    const nextNodePres = { ...doc.presentation.nodes }

    if (modeChoice !== 'empty') {
      const boardIdMap = new Map<string, string>()
      const nodeIdMap = new Map<string, string>()
      const srcBoards = activeGraph.boards.filter((b) => b.layerId === layerId)
      for (const b of srcBoards) {
        const nbId = makeStableId(`${b.name}-copy`, ids, doc.pack.tombstonedIds)
        ids.add(nbId)
        boardIdMap.set(b.id, nbId)
        copiedBoards.push({ ...b, id: nbId, layerId: newLayerId })
        const bp = doc.presentation.boards[b.id] ?? getDefaultBoardPresentation(0)
        nextBoardPres[nbId] = { ...bp, locked: false }
      }
      if (modeChoice === 'copy-semantic') {
        for (const n of activeGraph.nodes.filter((x) => boardIdMap.has(x.homeBoardId))) {
          const nid = makeStableId(n.name, ids, doc.pack.tombstonedIds)
          ids.add(nid)
          nodeIdMap.set(n.id, nid)
          copiedNodes.push({ ...n, id: nid, homeBoardId: boardIdMap.get(n.homeBoardId)! })
          nextNodePres[nid] = { ...(doc.presentation.nodes[n.id] ?? { x: 0, y: 0 }) }
        }
        for (const e of activeGraph.edges) {
          const ns = nodeIdMap.get(e.sourceNodeId)
          const nt = nodeIdMap.get(e.targetNodeId)
          if (ns && nt) {
            const eid = makeStableId('edge', ids, doc.pack.tombstonedIds)
            ids.add(eid)
            copiedEdges.push({ ...e, id: eid, sourceNodeId: ns, targetNodeId: nt })
          }
        }
      }
    }

    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              layers: [...g.layers, { ...orig, id: newLayerId, name: `${orig.name} Copy` }],
              boards: [...g.boards, ...copiedBoards],
              nodes: [...g.nodes, ...copiedNodes],
              edges: [...g.edges, ...copiedEdges],
            }
          : g,
      ),
      presentation: {
        ...d.presentation,
        layers: {
          ...d.presentation.layers,
          [newLayerId]: { ...origPres, stackIndex: activeGraph.layers.length, stackZ: maxZ + 8, locked: false },
        },
        boards: nextBoardPres,
        nodes: nextNodePres,
      },
    }))
    setActiveLayerId(newLayerId)
    if (copiedBoards.length > 0) setActiveBoardId(copiedBoards[0].id)
    setSelection({ kind: 'layer', graphId: activeGraph.id, layerId: newLayerId })
    setStatusMessage(`Duplicated layer "${orig.name}" (${modeChoice}).`)
  }

  const handleRequestDuplicateLayer = (layerId: string) => {
    if (!doc || !activeGraph) return
    const boards = activeGraph.boards.filter((b) => b.layerId === layerId)
    const boardIds = new Set(boards.map((b) => b.id))
    const nodeCount = activeGraph.nodes.filter((n) => boardIds.has(n.homeBoardId)).length
    if (boards.length === 0) {
      executeDuplicateLayer(layerId, 'empty')
    } else {
      setPendingDuplicate({ kind: 'layer', layerId, boardCount: boards.length, nodeCount })
    }
  }

  const handleRequestDuplicateBoard = (boardId: string) => {
    if (!doc || !activeGraph) return
    const nodeCount = activeGraph.nodes.filter((n) => n.homeBoardId === boardId).length
    if (nodeCount === 0) {
      executeDuplicateBoard(boardId, false)
    } else {
      setPendingDuplicate({ kind: 'board', boardId, nodeCount })
    }
  }

  const handleReorderLayer = (layerId: string, delta: -1 | 1) => {
    if (!doc || !activeGraph) return
    const sorted = [...activeGraph.layers].sort((a, b) => {
      const pa = doc.presentation.layers[a.id] ?? getDefaultLayerPresentation(0)
      const pb = doc.presentation.layers[b.id] ?? getDefaultLayerPresentation(0)
      return pa.stackIndex - pb.stackIndex
    })
    const idx = sorted.findIndex((l) => l.id === layerId)
    const swapIdx = idx + delta
    if (idx < 0 || swapIdx < 0 || swapIdx >= sorted.length) return
    const a = sorted[idx]
    const b = sorted[swapIdx]
    const pa = doc.presentation.layers[a.id] ?? getDefaultLayerPresentation(idx)
    const pb = doc.presentation.layers[b.id] ?? getDefaultLayerPresentation(swapIdx)
    if (pa.locked || pb.locked) {
      setStatusMessage('Cannot reorder locked layers.')
      return
    }
    commitDocEdit((d) => ({
      ...d,
      presentation: {
        ...d.presentation,
        layers: {
          ...d.presentation.layers,
          [a.id]: { ...pa, stackIndex: pb.stackIndex, stackZ: pb.stackZ },
          [b.id]: { ...pb, stackIndex: pa.stackIndex, stackZ: pa.stackZ },
        },
      },
    }))
  }

  const handleAddChildBoard = (parentBoardId: string, name?: string) => {
    if (!doc || !activeGraph) return
    const parentBoard = activeGraph.boards.find((b) => b.id === parentBoardId)
    if (!parentBoard) return
    if (isBoardEffectivelyLocked(doc, activeGraph, parentBoardId)) {
      setStatusMessage('Cannot add child board: parent board or layer is locked.')
      return
    }
    const existingCount = activeGraph.boards.filter((b) => b.parentBoardId === parentBoardId).length
    const cleanName = name?.trim() || `${parentBoard.name} Sub ${existingCount + 1}`
    const boardId = makeStableId(`board-${cleanName}`, collectAllDocumentIds(doc), doc.pack.tombstonedIds)
    const layout = computeChildBoardLayout(parentBoardId, activeGraph, doc.presentation)
    const parentPres = doc.presentation.boards[parentBoardId]
    const lp = doc.presentation.layers[parentBoard.layerId]
    const palette = ['#0284c7', '#059669', '#d97706', '#7c3aed', '#db2777', '#0d9488']
    const color = palette[(activeGraph.boards.length + 1) % palette.length] ?? parentPres?.color ?? lp?.color ?? '#38bdf8'

    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              boards: [
                ...g.boards,
                {
                  id: boardId,
                  layerId: parentBoard.layerId,
                  parentBoardId,
                  name: cleanName,
                  description: '',
                  tags: [],
                },
              ],
            }
          : g,
      ),
      presentation: {
        ...d.presentation,
        boards: {
          ...d.presentation.boards,
          [boardId]: {
            originX: layout.originX,
            originY: layout.originY,
            width: layout.width,
            height: layout.height,
            color,
            opacity: 0.34,
            visible: true,
            locked: false,
          },
        },
      },
    }))
    setActiveLayerId(parentBoard.layerId)
    setActiveBoardId(boardId)
    setSelection({ kind: 'board', graphId: activeGraph.id, boardId })
    setStatusMessage(`Created nested child board "${cleanName}" inside "${parentBoard.name}".`)
  }

  const handleSetBoardParent = (boardId: string, parentBoardId: string | null) => {
    if (!doc || !activeGraph) return
    const boardById = new Map(activeGraph.boards.map((b) => [b.id, b]))
    const board = boardById.get(boardId)
    if (!board) return
    if ((board.parentBoardId ?? null) === parentBoardId) return
    if (isBoardEffectivelyLocked(doc, activeGraph, boardId)) {
      setStatusMessage('Cannot change nesting: board or an ancestor is locked.')
      return
    }
    if (parentBoardId) {
      const parent = boardById.get(parentBoardId)
      if (!parent || parent.layerId !== board.layerId || parent.id === board.id || isBoardAncestorOf(board.id, parent.id, boardById)) {
        setStatusMessage('Invalid parent board (must be a non-descendant board on the same layer).')
        return
      }
      if (isBoardEffectivelyLocked(doc, activeGraph, parentBoardId)) {
        setStatusMessage('Cannot nest inside a locked board.')
        return
      }
    }
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? { ...g, boards: g.boards.map((b) => (b.id === boardId ? { ...b, parentBoardId } : b)) }
          : g,
      ),
    }))
    const parentName = parentBoardId ? boardById.get(parentBoardId)?.name ?? parentBoardId : null
    setStatusMessage(
      parentName
        ? `Nested "${board.name}" inside "${parentName}" (position preserved).`
        : `Unnested "${board.name}" to layer root (position preserved).`,
    )
  }

  const handleGrowParentToFit = (parentBoardId: string) => {
    if (!doc || !activeGraph) return
    if (isBoardEffectivelyLocked(doc, activeGraph, parentBoardId)) {
      setStatusMessage('Cannot resize: board or an ancestor is locked.')
      return
    }
    const expanded = computeExpandedParentToFitChildren(parentBoardId, activeGraph, doc.presentation, 1.5)
    if (!expanded) return
    commitDocEdit((d) => {
      const prev = d.presentation.boards[parentBoardId]
      if (!prev) return d
      return {
        ...d,
        presentation: {
          ...d.presentation,
          boards: {
            ...d.presentation.boards,
            [parentBoardId]: {
              ...prev,
              originX: expanded.originX,
              originY: expanded.originY,
              width: expanded.width,
              height: expanded.height,
            },
          },
        },
      }
    })
    const parentName = activeGraph.boards.find((b) => b.id === parentBoardId)?.name ?? parentBoardId
    setStatusMessage(`Expanded "${parentName}" to enclose all nested children.`)
  }

  const handleReparentBoard = (boardId: string, targetLayerId: string) => {
    if (!doc || !activeGraph) return
    const board = activeGraph.boards.find((b) => b.id === boardId)
    if (!board || board.layerId === targetLayerId) return
    if (isBoardEffectivelyLocked(doc, activeGraph, boardId) || doc.presentation.layers[targetLayerId]?.locked) {
      setStatusMessage('Cannot reparent: board or source/target layer is locked.')
      return
    }
    const subtreeIds = new Set([boardId, ...getBoardDescendantIds(boardId, activeGraph.boards)])
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              boards: g.boards.map((b) => {
                if (b.id === boardId) return { ...b, layerId: targetLayerId, parentBoardId: null }
                if (subtreeIds.has(b.id)) return { ...b, layerId: targetLayerId }
                return b
              }),
            }
          : g,
      ),
    }))
    setActiveLayerId(targetLayerId)
    const subCount = subtreeIds.size - 1
    setStatusMessage(
      `Moved board "${board.name}"${subCount > 0 ? ` and ${subCount} child board(s)` : ''} to layer "${activeGraph.layers.find((l) => l.id === targetLayerId)?.name ?? targetLayerId}".`,
    )
  }

  const handleMoveNodeToBoard = (nodeId: string, targetBoardId: string) => {
    if (!doc || !activeGraph) return
    const node = activeGraph.nodes.find((n) => n.id === nodeId)
    if (!node || node.homeBoardId === targetBoardId) return
    if (isBoardEffectivelyLocked(doc, activeGraph, node.homeBoardId) || isBoardEffectivelyLocked(doc, activeGraph, targetBoardId)) {
      setStatusMessage('Cannot move node: source or destination board/layer is locked.')
      return
    }
    commitDocEdit((d) => {
      const invalidatedRefs = new Set(
        d.presentation.references
          .filter((r) => r.graphId === activeGraph.id && r.canonicalNodeId === nodeId && r.hostBoardId === targetBoardId)
          .map((r) => r.id),
      )
      return {
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === activeGraph.id
            ? { ...g, nodes: g.nodes.map((n) => (n.id === nodeId ? { ...n, homeBoardId: targetBoardId } : n)) }
            : g,
        ),
        presentation: {
          ...d.presentation,
          references: d.presentation.references.filter((r) => !invalidatedRefs.has(r.id)),
          edgeAnchors: stripDeletedReferenceAnchors(d.presentation.edgeAnchors, invalidatedRefs),
        },
      }
    })
    const targetBoard = activeGraph.boards.find((b) => b.id === targetBoardId)
    if (targetBoard) {
      setActiveBoardId(targetBoard.id)
      setActiveLayerId(targetBoard.layerId)
    }
    setStatusMessage(`Moved node "${node.name}" to board "${targetBoard?.name ?? targetBoardId}".`)
  }

  const handleResolveLayerOverlaps = (layerId: string) => {
    if (!doc || !activeGraph) return
    if (isLayerEffectivelyLocked(doc, activeGraph, layerId)) {
      setStatusMessage('Layer or a child board is locked; unlock before resolving overlaps.')
      return
    }
    commitDocEdit((d) => ({
      ...d,
      presentation: {
        ...d.presentation,
        boards: packLayerBoardsWithoutOverlap(layerId, activeGraph, d.presentation),
      },
    }))
    setStatusMessage('Packed sibling boards cleanly without altering local node coordinates.')
  }

  const handlePlaceNodeAt = (boardId: string, x: number, y: number, customName?: string, openInspector = false) => {
    if (!doc || !activeGraph) return
    if (isBoardEffectivelyLocked(doc, activeGraph, boardId)) {
      setStatusMessage('Board or parent layer is locked. Unlock it to add or move nodes.')
      return
    }
    const { doc: withType, nodeTypeId } = ensureNodeType(doc)
    const count = activeGraph.nodes.length + 1
    const cleanName = customName?.trim() || `Node ${count}`
    const newId = makeStableId(customName?.trim() || 'node', collectAllDocumentIds(withType), withType.pack.tombstonedIds)
    const newNode: GraphNode = {
      id: newId,
      homeBoardId: boardId,
      nodeTypeId,
      name: cleanName,
      summary: '',
      description: '',
      tags: [],
      sources: [],
      notes: '',
    }
    commitDocEdit(() => ({
      ...withType,
      graphs: withType.graphs.map((g) => (g.id === activeGraph.id ? { ...g, nodes: [...g.nodes, newNode] } : g)),
      presentation: {
        ...withType.presentation,
        nodes: { ...withType.presentation.nodes, [newId]: { x, y } },
      },
    }))
    const board = activeGraph.boards.find((b) => b.id === boardId)
    if (board) {
      setActiveBoardId(board.id)
      setActiveLayerId(board.layerId)
    }
    setSelection({ kind: 'node', graphId: activeGraph.id, nodeId: newId })
    if (openInspector) {
      setRightTab('inspector')
      setMobileSheet('inspector')
    }
    setToolMode('select')
    const boardName = board?.name ?? boardId
    setStatusMessage(`Created node "${newNode.name}" on "${boardName}" (${x}, ${y}).`)
  }

  const handleAddNodeToBoard = (boardId: string, customName?: string, openInspector = false) => {
    if (!doc || !activeGraph) return
    const bp = doc.presentation.boards[boardId] ?? getDefaultBoardPresentation(0)
    const countOnBoard = activeGraph.nodes.filter((n) => n.homeBoardId === boardId).length
    const cols = bp.width < 10 ? 2 : bp.width < 16 ? 3 : 5
    const stepX = Math.min(3.2, Math.max(1.4, (bp.width * 0.72) / Math.max(1, cols - 1)))
    const stepY = Math.min(2.8, Math.max(1.2, bp.height * 0.24))
    const col = countOnBoard % cols
    const row = Math.floor(countOnBoard / cols)
    const rawX = (col - (cols - 1) / 2) * stepX
    const rawY = (1 - row) * stepY
    const maxX = Math.max(0.5, bp.width * 0.42)
    const maxY = Math.max(0.5, bp.height * 0.38)
    const x = Math.round(Math.max(-maxX, Math.min(maxX, rawX)) * 100) / 100
    const y = Math.round(Math.max(-maxY, Math.min(maxY, rawY)) * 100) / 100
    handlePlaceNodeAt(boardId, x, y, customName, openInspector)
  }

  const handleQuickAddNode = () => {
    if (!doc || !activeGraph) return
    let targetBoard: string | undefined
    if (mode === '2d' && isolatedBoardId && activeGraph.boards.some((b) => b.id === isolatedBoardId)) {
      targetBoard = isolatedBoardId
    } else if (mode === '2d' && isolatedLayerId) {
      const activeInIsolatedLayer =
        activeBoardId && activeGraph.boards.some((b) => b.id === activeBoardId && b.layerId === isolatedLayerId)
          ? activeBoardId
          : undefined
      targetBoard = activeInIsolatedLayer ?? activeGraph.boards.find((b) => b.layerId === isolatedLayerId)?.id
    } else {
      targetBoard =
        (activeBoardId && activeGraph.boards.some((b) => b.id === activeBoardId) ? activeBoardId : undefined) ??
        activeGraph.boards[0]?.id
    }

    if (!targetBoard) {
      setStatusMessage(
        mode === '2d' && isolatedLayerId
          ? 'Add a board to the isolated layer first before adding nodes.'
          : 'Add a layer and board first before adding nodes.',
      )
      return
    }
    handleAddNodeToBoard(targetBoard)
  }

  const ensureStarterEdgeTypes = (baseDoc: GraphProjectDocument): { doc: GraphProjectDocument; defaultEdgeTypeId: string } => {
    if (baseDoc.schema.edgeTypes.length > 0) {
      return { doc: baseDoc, defaultEdgeTypeId: baseDoc.schema.edgeTypes[0].id }
    }
    const ids = collectAllDocumentIds(baseDoc)
    const reqId = makeStableId('requires', ids, baseDoc.pack.tombstonedIds)
    ids.add(reqId)
    const infId = makeStableId('influences', ids, baseDoc.pack.tombstonedIds)
    return {
      defaultEdgeTypeId: reqId,
      doc: {
        ...baseDoc,
        schema: {
          ...baseDoc.schema,
          edgeTypes: [
            {
              id: reqId,
              name: 'Requires',
              description: 'Prerequisite relationship in a progression tree.',
              directionality: 'directed',
              scope: 'both',
              participatesInProgression: true,
              allowCycles: false,
              behaviorBinding: { kind: 'informational' },
              defaultStyle: { color: '#38bdf8', lineStyle: 'solid', thickness: 2, arrowHead: 'arrow' },
              allowedSourceNodeTypeIds: [],
              allowedTargetNodeTypeIds: [],
              propertyIds: [],
            },
            {
              id: infId,
              name: 'Influences',
              description: 'Non-blocking influence or synergy between nodes.',
              directionality: 'directed',
              scope: 'both',
              participatesInProgression: false,
              allowCycles: true,
              behaviorBinding: { kind: 'informational' },
              defaultStyle: { color: '#f59e0b', lineStyle: 'dashed', thickness: 1.6, arrowHead: 'arrow' },
              allowedSourceNodeTypeIds: [],
              allowedTargetNodeTypeIds: [],
              propertyIds: [],
            },
          ],
        },
      },
    }
  }

  const handleEnsureStarterEdgeTypes = () => {
    if (!doc) return
    const { doc: withEdges } = ensureStarterEdgeTypes(doc)
    commitDocEdit(() => withEdges)
    setStatusMessage('Added "Requires" and "Influences" relationship types.')
  }

  const handleCreateConnectedNode = (
    anchorNodeId: string,
    direction: 'next' | 'prereq',
    customName?: string,
    edgeTypeId?: string,
  ) => {
    if (!doc || !activeGraph) return
    const anchor = activeGraph.nodes.find((n) => n.id === anchorNodeId)
    if (!anchor) return
    if (isBoardEffectivelyLocked(doc, activeGraph, anchor.homeBoardId)) {
      setStatusMessage('Board or parent layer is locked.')
      return
    }
    const { doc: withNodeType, nodeTypeId } = ensureNodeType(doc)
    const { doc: withEdgeType, defaultEdgeTypeId } = ensureStarterEdgeTypes(withNodeType)
    const chosenEtId = edgeTypeId && withEdgeType.schema.edgeTypes.some((e) => e.id === edgeTypeId) ? edgeTypeId : defaultEdgeTypeId
    const chosenEt = withEdgeType.schema.edgeTypes.find((e) => e.id === chosenEtId)

    const usedIds = collectAllDocumentIds(withEdgeType)
    const count = activeGraph.nodes.length + 1
    const cleanName = customName?.trim() || `Node ${count}`
    const newNodeId = makeStableId(customName?.trim() || 'node', usedIds, withEdgeType.pack.tombstonedIds)
    usedIds.add(newNodeId)
    const newEdgeId = makeStableId('edge', usedIds, withEdgeType.pack.tombstonedIds)

    const anchorPos = withEdgeType.presentation.nodes[anchor.id] ?? { x: 0, y: 0 }
    const bp = withEdgeType.presentation.boards[anchor.homeBoardId] ?? getDefaultBoardPresentation(0)
    const existingBranchCount = activeGraph.edges.filter((e) =>
      direction === 'next' ? e.sourceNodeId === anchor.id : e.targetNodeId === anchor.id,
    ).length
    const stepX = Math.min(4.0, Math.max(1.8, bp.width * 0.24))
    const stepY = Math.min(2.4, Math.max(1.2, bp.height * 0.22))
    const branchOffsetY = existingBranchCount === 0 ? 0 : (existingBranchCount % 2 === 1 ? 1 : -1) * Math.ceil(existingBranchCount / 2) * stepY
    const maxX = Math.max(0.5, bp.width * 0.44)
    const maxY = Math.max(0.5, bp.height * 0.4)
    const nx = Math.round(Math.max(-maxX, Math.min(maxX, anchorPos.x + (direction === 'next' ? stepX : -stepX))) * 100) / 100
    const ny = Math.round(Math.max(-maxY, Math.min(maxY, anchorPos.y + branchOffsetY)) * 100) / 100

    const newNode: GraphNode = {
      id: newNodeId,
      homeBoardId: anchor.homeBoardId,
      nodeTypeId,
      name: cleanName,
      summary: '',
      description: '',
      tags: [],
      sources: [],
      notes: '',
    }
    const rawEdge: GraphEdge = {
      id: newEdgeId,
      sourceNodeId: direction === 'next' ? anchor.id : newNodeId,
      targetNodeId: direction === 'next' ? newNodeId : anchor.id,
      edgeTypeId: chosenEtId,
      label: null,
      description: '',
    }
    const canonicalEdge = canonicalizeUndirectedEdge(rawEdge, chosenEt)

    commitDocEdit(() => ({
      ...withEdgeType,
      graphs: withEdgeType.graphs.map((g) =>
        g.id === activeGraph.id
          ? { ...g, nodes: [...g.nodes, newNode], edges: [...g.edges, canonicalEdge] }
          : g,
      ),
      presentation: {
        ...withEdgeType.presentation,
        nodes: { ...withEdgeType.presentation.nodes, [newNodeId]: { x: nx, y: ny } },
      },
    }))

    if (direction === 'next') {
      setSelection({ kind: 'node', graphId: activeGraph.id, nodeId: newNodeId })
      setStatusMessage(`Added "${cleanName}" after "${anchor.name}" (${chosenEt?.name ?? chosenEtId}).`)
    } else {
      setStatusMessage(`Added prerequisite "${cleanName}" → "${anchor.name}" (${chosenEt?.name ?? chosenEtId}).`)
    }
  }

  const handleCreateEdgeExplicit = (
    sourceNodeId: string,
    targetNodeId: string,
    edgeTypeId: string,
    sourceRefId?: string | null,
    targetRefId?: string | null,
    keepSelection = false,
  ) => {
    if (!doc || !activeGraph) return
    const et = doc.schema.edgeTypes.find((t) => t.id === edgeTypeId)
    const newId = makeStableId('edge', collectAllDocumentIds(doc), doc.pack.tombstonedIds)
    const rawEdge: GraphEdge = {
      id: newId,
      sourceNodeId,
      targetNodeId,
      edgeTypeId,
      label: null,
      description: '',
    }
    const canonicalEdge = canonicalizeUndirectedEdge(rawEdge, et)
    const alreadyExists = activeGraph.edges.some(
      (e) =>
        e.sourceNodeId === canonicalEdge.sourceNodeId &&
        e.targetNodeId === canonicalEdge.targetNodeId &&
        e.edgeTypeId === canonicalEdge.edgeTypeId,
    )
    if (alreadyExists) {
      setConnectSource(null)
      setToolMode('select')
      setStatusMessage('That exact connection already exists.')
      return
    }
    const swapped = canonicalEdge.sourceNodeId !== rawEdge.sourceNodeId
    const nextAnchors = { ...doc.presentation.edgeAnchors }
    if (sourceRefId || targetRefId) {
      nextAnchors[newId] = {
        sourceReferenceId: swapped ? targetRefId ?? null : sourceRefId ?? null,
        targetReferenceId: swapped ? sourceRefId ?? null : targetRefId ?? null,
      }
    }
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) => (g.id === activeGraph.id ? { ...g, edges: [...g.edges, canonicalEdge] } : g)),
      presentation: { ...d.presentation, edgeAnchors: nextAnchors },
    }))
    if (!keepSelection) {
      setSelection({ kind: 'edge', graphId: activeGraph.id, edgeId: newId })
    }
    setConnectSource(null)
    setToolMode('select')
    const srcName = activeGraph.nodes.find((n) => n.id === canonicalEdge.sourceNodeId)?.name ?? canonicalEdge.sourceNodeId
    const dstName = activeGraph.nodes.find((n) => n.id === canonicalEdge.targetNodeId)?.name ?? canonicalEdge.targetNodeId
    setStatusMessage(`Connected "${srcName}" → "${dstName}".`)
  }

  const handleConnectPick = (nodeId: string, referenceId?: string | null) => {
    if (!doc) return
    if (!connectSource) {
      setConnectSource({ nodeId, referenceId: referenceId ?? null, direction: 'outgoing' })
      setStatusMessage(`Connect source selected (${nodeId}). Switch boards/layers freely and tap target node or reference.`)
      return
    }
    const etId = connectEdgeTypeId || doc.schema.edgeTypes[0]?.id
    if (!etId) {
      setStatusMessage('Define an edge type in Schema before connecting edges.')
      setConnectSource(null)
      return
    }
    if (connectSource.direction === 'incoming') {
      handleCreateEdgeExplicit(nodeId, connectSource.nodeId, etId, referenceId ?? null, connectSource.referenceId, true)
    } else {
      handleCreateEdgeExplicit(connectSource.nodeId, nodeId, etId, connectSource.referenceId, referenceId ?? null, true)
    }
  }

  const handlePlaceReference = (canonicalNodeId: string, hostBoardId: string) => {
    if (!doc || !activeGraph) return
    const canonical = activeGraph.nodes.find((n) => n.id === canonicalNodeId)
    if (!canonical || canonical.homeBoardId === hostBoardId) {
      setStatusMessage('Shortcut references must be placed on a board other than the node’s home board.')
      return
    }
    if (isBoardEffectivelyLocked(doc, activeGraph, hostBoardId)) {
      setStatusMessage('Target host board or its layer is locked.')
      return
    }
    const refId = makeStableId(`ref-${canonicalNodeId}`, collectAllDocumentIds(doc), doc.pack.tombstonedIds)
    const homePos = doc.presentation.nodes[canonicalNodeId] ?? { x: 0, y: 0 }
    commitDocEdit((d) => ({
      ...d,
      presentation: {
        ...d.presentation,
        references: [
          ...d.presentation.references,
          { id: refId, graphId: activeGraph.id, canonicalNodeId, hostBoardId, x: homePos.x, y: homePos.y },
        ],
      },
    }))
    setSelection({ kind: 'reference', graphId: activeGraph.id, referenceId: refId })
    setStatusMessage(`Placed shortcut reference for "${canonical.name}".`)
  }

  const requestDeleteNode = async (nodeId: string) => {
    if (!doc || !activeGraph) return
    const node = activeGraph.nodes.find((n) => n.id === nodeId)
    if (node && isBoardEffectivelyLocked(doc, activeGraph, node.homeBoardId)) {
      setStatusMessage('Board or layer is locked.')
      return
    }
    if (dirty && !isBenchmarkOverlay) await saveNow(doc)
    try {
      const impact = (await graphStudioApi.analyzeImpact(activeProjectId, 'node', nodeId, activeGraph.id)) as GraphDeletionImpact
      setPendingDelete({ kind: 'node', graphId: activeGraph.id, nodeId, impact })
    } catch {
      const affectedEdges = activeGraph.edges.filter((e) => e.sourceNodeId === nodeId || e.targetNodeId === nodeId).map((e) => e.id)
      const affectedRefs = doc.presentation.references.filter((r) => r.canonicalNodeId === nodeId).map((r) => r.id)
      setPendingDelete({
        kind: 'node',
        graphId: activeGraph.id,
        nodeId,
        impact: {
          targetKind: 'node',
          targetId: nodeId,
          affectedBoardIds: [],
          affectedNodeIds: [],
          affectedEdgeIds: affectedEdges,
          affectedReferenceIds: affectedRefs,
          affectedMetadataOwners: [],
          affectedSavedViewIds: [],
          hasImpact: affectedEdges.length > 0 || affectedRefs.length > 0,
        },
      })
    }
  }

  const requestDeleteBoard = async (boardId: string) => {
    if (!doc || !activeGraph) return
    if (isBoardEffectivelyLocked(doc, activeGraph, boardId)) {
      setStatusMessage('Board or parent layer is locked.')
      return
    }
    if (dirty && !isBenchmarkOverlay) await saveNow(doc)
    const descSet = new Set(getBoardDescendantIds(boardId, activeGraph.boards))
    const altBoard =
      activeGraph.boards.find((b) => b.id !== boardId && !descSet.has(b.id) && !isBoardEffectivelyLocked(doc, activeGraph, b.id))?.id ?? ''
    setReassignTargetId(altBoard)
    try {
      const impact = (await graphStudioApi.analyzeImpact(activeProjectId, 'board', boardId, activeGraph.id)) as GraphDeletionImpact
      setPendingDelete({ kind: 'board', graphId: activeGraph.id, boardId, impact })
    } catch {
      const subtreeSet = new Set([boardId, ...descSet])
      const nodesOnSubtree = activeGraph.nodes.filter((n) => subtreeSet.has(n.homeBoardId)).map((n) => n.id)
      setPendingDelete({
        kind: 'board',
        graphId: activeGraph.id,
        boardId,
        impact: {
          targetKind: 'board',
          targetId: boardId,
          affectedBoardIds: [...descSet],
          affectedNodeIds: nodesOnSubtree,
          affectedEdgeIds: [],
          affectedReferenceIds: [],
          affectedMetadataOwners: [],
          affectedSavedViewIds: [],
          hasImpact: descSet.size > 0 || nodesOnSubtree.length > 0,
        },
      })
    }
  }

  const requestDeleteLayer = async (layerId: string) => {
    if (!doc || !activeGraph) return
    if (isLayerEffectivelyLocked(doc, activeGraph, layerId)) {
      setStatusMessage('Layer or one of its boards is locked. Unlock before deleting.')
      return
    }
    if (dirty && !isBenchmarkOverlay) await saveNow(doc)
    const altLayer = activeGraph.layers.find((l) => l.id !== layerId && !doc.presentation.layers[l.id]?.locked)?.id ?? ''
    setReassignTargetId(altLayer)
    try {
      const impact = (await graphStudioApi.analyzeImpact(activeProjectId, 'layer', layerId, activeGraph.id)) as GraphDeletionImpact
      setPendingDelete({ kind: 'layer', graphId: activeGraph.id, layerId, impact })
    } catch {
      const boardsOnLayer = activeGraph.boards.filter((b) => b.layerId === layerId).map((b) => b.id)
      const boardSet = new Set(boardsOnLayer)
      const nodesOnLayer = activeGraph.nodes.filter((n) => boardSet.has(n.homeBoardId)).map((n) => n.id)
      setPendingDelete({
        kind: 'layer',
        graphId: activeGraph.id,
        layerId,
        impact: {
          targetKind: 'layer',
          targetId: layerId,
          affectedBoardIds: boardsOnLayer,
          affectedNodeIds: nodesOnLayer,
          affectedEdgeIds: [],
          affectedReferenceIds: [],
          affectedMetadataOwners: [],
          affectedSavedViewIds: [],
          hasImpact: boardsOnLayer.length > 0 || nodesOnLayer.length > 0,
        },
      })
    }
  }

  const requestDeleteSchemaElement = async (elementKind: 'node-type' | 'edge-type' | 'property', elementId: string) => {
    if (!doc) return
    if (dirty && !isBenchmarkOverlay) await saveNow(doc)
    try {
      const impact = (await graphStudioApi.analyzeImpact(activeProjectId, elementKind, elementId)) as GraphSchemaChangeImpact
      setPendingDelete({ kind: 'schema', elementKind, elementId, impact })
    } catch {
      setPendingDelete({
        kind: 'schema',
        elementKind,
        elementId,
        impact: { schemaElementKind: elementKind, schemaElementId: elementId, affectedEntityIds: [], summary: 'Confirm removal.', hasImpact: false },
      })
    }
  }

  const executePendingDelete = (modeChoice: 'cascade' | 'reassign') => {
    if (!pendingDelete || !doc || !activeGraph) return
    if (pendingDelete.kind === 'node') {
      const nid = pendingDelete.nodeId
      commitDocEdit((d) => {
        const nextNodesPres = { ...d.presentation.nodes }
        delete nextNodesPres[nid]
        const remEdges = activeGraph.edges.filter((e) => e.sourceNodeId === nid || e.targetNodeId === nid).map((e) => e.id)
        const nextAnchors = { ...d.presentation.edgeAnchors }
        for (const eid of remEdges) delete nextAnchors[eid]
        const remRefs = new Set(d.presentation.references.filter((r) => r.canonicalNodeId === nid).map((r) => r.id))
        return {
          ...d,
          pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), nid])] },
          graphs: d.graphs.map((g) =>
            g.id === pendingDelete.graphId
              ? {
                  ...g,
                  nodes: g.nodes.filter((n) => n.id !== nid),
                  edges: g.edges.filter((e) => e.sourceNodeId !== nid && e.targetNodeId !== nid),
                }
              : g,
          ),
          presentation: {
            ...d.presentation,
            nodes: nextNodesPres,
            references: d.presentation.references.filter((r) => !remRefs.has(r.id)),
            edgeAnchors: stripDeletedReferenceAnchors(nextAnchors, remRefs),
          },
        }
      })
      setSelection({ kind: 'graph', graphId: activeGraph.id })
    } else if (pendingDelete.kind === 'board') {
      const bid = pendingDelete.boardId
      const targetBoardObj = activeGraph.boards.find((b) => b.id === bid)
      const promotedParentId = targetBoardObj?.parentBoardId ?? null
      const descendantIds = getBoardDescendantIds(bid, activeGraph.boards)
      const cascadeBoards = new Set([bid, ...descendantIds])

      commitDocEdit((d) => {
        if (modeChoice === 'reassign' && reassignTargetId) {
          const nextBoardPres = { ...d.presentation.boards }
          delete nextBoardPres[bid]
          const movedNodeIds = new Set(activeGraph.nodes.filter((n) => n.homeBoardId === bid).map((n) => n.id))
          const removedRefs = new Set(
            d.presentation.references
              .filter(
                (r) =>
                  r.hostBoardId === bid ||
                  (r.hostBoardId === reassignTargetId && movedNodeIds.has(r.canonicalNodeId)),
              )
              .map((r) => r.id),
          )
          return {
            ...d,
            pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), bid])] },
            graphs: d.graphs.map((g) =>
              g.id === pendingDelete.graphId
                ? {
                    ...g,
                    boards: g.boards
                      .filter((b) => b.id !== bid)
                      .map((b) => (b.parentBoardId === bid ? { ...b, parentBoardId: promotedParentId } : b)),
                    nodes: g.nodes.map((n) => (n.homeBoardId === bid ? { ...n, homeBoardId: reassignTargetId } : n)),
                  }
                : g,
            ),
            presentation: {
              ...d.presentation,
              boards: nextBoardPres,
              references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
              edgeAnchors: stripDeletedReferenceAnchors(d.presentation.edgeAnchors, removedRefs),
              savedViews: d.presentation.savedViews.map((v) => {
                const isoCleared = v.isolatedBoardId === bid
                return {
                  ...v,
                  mode: isoCleared ? ('2d' as const) : v.mode,
                  isolatedBoardId: isoCleared ? reassignTargetId : v.isolatedBoardId,
                  hiddenBoardIds: v.hiddenBoardIds.filter((id) => id !== bid),
                }
              }),
            },
          }
        }

        const nextBoardPres = { ...d.presentation.boards }
        for (const id of cascadeBoards) delete nextBoardPres[id]
        const doomedNodes = new Set(activeGraph.nodes.filter((n) => cascadeBoards.has(n.homeBoardId)).map((n) => n.id))
        const removedRefs = new Set(
          d.presentation.references
            .filter((r) => cascadeBoards.has(r.hostBoardId) || doomedNodes.has(r.canonicalNodeId))
            .map((r) => r.id),
        )
        const nextNodePres = { ...d.presentation.nodes }
        for (const nid of doomedNodes) delete nextNodePres[nid]
        const nextAnchors = { ...d.presentation.edgeAnchors }
        for (const e of activeGraph.edges) {
          if (doomedNodes.has(e.sourceNodeId) || doomedNodes.has(e.targetNodeId)) delete nextAnchors[e.id]
        }
        return {
          ...d,
          pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), ...cascadeBoards, ...doomedNodes])] },
          graphs: d.graphs.map((g) =>
            g.id === pendingDelete.graphId
              ? {
                  ...g,
                  boards: g.boards.filter((b) => !cascadeBoards.has(b.id)),
                  nodes: g.nodes.filter((n) => !doomedNodes.has(n.id)),
                  edges: g.edges.filter((e) => !doomedNodes.has(e.sourceNodeId) && !doomedNodes.has(e.targetNodeId)),
                }
              : g,
          ),
          presentation: {
            ...d.presentation,
            boards: nextBoardPres,
            nodes: nextNodePres,
            references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
            edgeAnchors: stripDeletedReferenceAnchors(nextAnchors, removedRefs),
            savedViews: d.presentation.savedViews.map((v) => {
              const isoCleared = Boolean(v.isolatedBoardId && cascadeBoards.has(v.isolatedBoardId))
              return {
                ...v,
                mode: isoCleared ? ('3d' as const) : v.mode,
                isolatedBoardId: isoCleared ? null : v.isolatedBoardId,
                hiddenBoardIds: v.hiddenBoardIds.filter((id) => !cascadeBoards.has(id)),
              }
            }),
          },
        }
      })
      if (isolatedBoardId && cascadeBoards.has(isolatedBoardId)) {
        setIsolatedBoardId(null)
        setMode('3d')
      }
      if (activeBoardId && cascadeBoards.has(activeBoardId)) {
        const nextBoard = activeGraph.boards.find((b) => !cascadeBoards.has(b.id)) ?? null
        setActiveBoardId(nextBoard?.id ?? null)
      }
      setSelection({ kind: 'graph', graphId: activeGraph.id })
    } else if (pendingDelete.kind === 'layer') {
      const lid = pendingDelete.layerId
      commitDocEdit((d) => {
        const nextLayerPres = { ...d.presentation.layers }
        delete nextLayerPres[lid]

        if (modeChoice === 'reassign' && reassignTargetId) {
          return {
            ...d,
            pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), lid])] },
            graphs: d.graphs.map((g) =>
              g.id === pendingDelete.graphId
                ? {
                    ...g,
                    layers: g.layers.filter((l) => l.id !== lid),
                    boards: g.boards.map((b) => (b.layerId === lid ? { ...b, layerId: reassignTargetId } : b)),
                  }
                : g,
            ),
            presentation: {
              ...d.presentation,
              layers: nextLayerPres,
              savedViews: d.presentation.savedViews.map((v) => ({
                ...v,
                isolatedLayerId: v.isolatedLayerId === lid ? reassignTargetId : v.isolatedLayerId,
                hiddenLayerIds: v.hiddenLayerIds.filter((id) => id !== lid),
              })),
            },
          }
        }

        const doomedBoards = new Set(activeGraph.boards.filter((b) => b.layerId === lid).map((b) => b.id))
        const doomedNodes = new Set(activeGraph.nodes.filter((n) => doomedBoards.has(n.homeBoardId)).map((n) => n.id))
        const removedRefs = new Set(
          d.presentation.references
            .filter((r) => doomedBoards.has(r.hostBoardId) || doomedNodes.has(r.canonicalNodeId))
            .map((r) => r.id),
        )
        const nextBoardPres = { ...d.presentation.boards }
        for (const bid of doomedBoards) delete nextBoardPres[bid]
        const nextNodePres = { ...d.presentation.nodes }
        for (const nid of doomedNodes) delete nextNodePres[nid]
        const nextAnchors = { ...d.presentation.edgeAnchors }
        for (const e of activeGraph.edges) {
          if (doomedNodes.has(e.sourceNodeId) || doomedNodes.has(e.targetNodeId)) delete nextAnchors[e.id]
        }
        return {
          ...d,
          pack: {
            ...d.pack,
            tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), lid, ...doomedBoards, ...doomedNodes])],
          },
          graphs: d.graphs.map((g) =>
            g.id === pendingDelete.graphId
              ? {
                  ...g,
                  layers: g.layers.filter((l) => l.id !== lid),
                  boards: g.boards.filter((b) => !doomedBoards.has(b.id)),
                  nodes: g.nodes.filter((n) => !doomedNodes.has(n.id)),
                  edges: g.edges.filter((e) => !doomedNodes.has(e.sourceNodeId) && !doomedNodes.has(e.targetNodeId)),
                }
              : g,
          ),
          presentation: {
            ...d.presentation,
            layers: nextLayerPres,
            boards: nextBoardPres,
            nodes: nextNodePres,
            references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
            edgeAnchors: stripDeletedReferenceAnchors(nextAnchors, removedRefs),
            savedViews: d.presentation.savedViews.map((v) => {
              const isoCleared = v.isolatedLayerId === lid || (v.isolatedBoardId !== null && v.isolatedBoardId !== undefined && doomedBoards.has(v.isolatedBoardId))
              return {
                ...v,
                mode: isoCleared ? ('3d' as const) : v.mode,
                isolatedLayerId: v.isolatedLayerId === lid ? null : v.isolatedLayerId,
                isolatedBoardId: v.isolatedBoardId && doomedBoards.has(v.isolatedBoardId) ? null : v.isolatedBoardId,
                hiddenLayerIds: v.hiddenLayerIds.filter((id) => id !== lid),
                hiddenBoardIds: v.hiddenBoardIds.filter((id) => !doomedBoards.has(id)),
              }
            }),
          },
        }
      })
      if (isolatedLayerId === lid || (isolatedBoardId && activeGraph.boards.some((b) => b.id === isolatedBoardId && b.layerId === lid))) {
        setIsolatedLayerId(null)
        setIsolatedBoardId(null)
        setMode('3d')
      }
      setSelection({ kind: 'graph', graphId: activeGraph.id })
    } else if (pendingDelete.kind === 'schema') {
      const { elementKind, elementId } = pendingDelete
      commitDocEdit((d) => ({
        ...d,
        schema: {
          nodeTypes:
            elementKind === 'node-type'
              ? d.schema.nodeTypes.filter((x) => x.id !== elementId)
              : elementKind === 'property'
                ? d.schema.nodeTypes.map((nt) => ({ ...nt, propertyIds: nt.propertyIds.filter((id) => id !== elementId) }))
                : d.schema.nodeTypes,
          edgeTypes:
            elementKind === 'edge-type'
              ? d.schema.edgeTypes.filter((x) => x.id !== elementId)
              : elementKind === 'property'
                ? d.schema.edgeTypes.map((et) => ({ ...et, propertyIds: et.propertyIds.filter((id) => id !== elementId) }))
                : d.schema.edgeTypes,
          propertyDefinitions:
            elementKind === 'property'
              ? d.schema.propertyDefinitions.filter((p) => p.id !== elementId)
              : d.schema.propertyDefinitions,
        },
      }))
    }
    setPendingDelete(null)
  }

  const handleCopySelection = () => {
    if (!doc || !activeGraph) return
    const ids =
      selection.kind === 'multi-nodes'
        ? selection.nodeIds
        : selection.kind === 'node'
          ? [selection.nodeId]
          : []
    if (ids.length === 0) return
    const copied = ids
      .map((id) => {
        const node = activeGraph.nodes.find((n) => n.id === id)
        if (!node) return null
        const np = doc.presentation.nodes[id] ?? { x: 0, y: 0 }
        return { node, x: np.x, y: np.y }
      })
      .filter((x): x is { node: GraphNode; x: number; y: number } => x !== null)
    setClipboardNodes(copied)
    setStatusMessage(`Copied ${copied.length} node(s).`)
  }

  const handlePasteClipboard = () => {
    if (!doc || !activeGraph || clipboardNodes.length === 0) return
    const targetBoard = isolatedBoardId ?? activeBoardId ?? activeGraph.boards[0]?.id
    if (!targetBoard) return
    if (isBoardEffectivelyLocked(doc, activeGraph, targetBoard)) {
      setStatusMessage('Active board or its layer is locked; unlock before pasting.')
      return
    }
    const ids = collectAllDocumentIds(doc)
    const newNodes: GraphNode[] = []
    const newPres = { ...doc.presentation.nodes }
    for (const item of clipboardNodes) {
      const nid = makeStableId(`${item.node.name}-copy`, ids, doc.pack.tombstonedIds)
      ids.add(nid)
      newNodes.push({ ...item.node, id: nid, name: `${item.node.name} Copy`, homeBoardId: targetBoard })
      newPres[nid] = { x: Math.round((item.x + 2) * 100) / 100, y: Math.round((item.y - 1.5) * 100) / 100 }
    }
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) => (g.id === activeGraph.id ? { ...g, nodes: [...g.nodes, ...newNodes] } : g)),
      presentation: { ...d.presentation, nodes: newPres },
    }))
    setSelection(
      newNodes.length > 1
        ? { kind: 'multi-nodes', graphId: activeGraph.id, nodeIds: newNodes.map((n) => n.id) }
        : { kind: 'node', graphId: activeGraph.id, nodeId: newNodes[0].id },
    )
    setStatusMessage(`Pasted ${newNodes.length} node(s) onto active board.`)
  }

  const handleSelectIssueTarget = (entityId: string | null | undefined) => {
    if (!entityId || !doc || !activeGraph) return
    if (activeGraph.nodes.some((n) => n.id === entityId)) {
      setSelection({ kind: 'node', graphId: activeGraph.id, nodeId: entityId })
    } else if (activeGraph.edges.some((e) => e.id === entityId)) {
      setSelection({ kind: 'edge', graphId: activeGraph.id, edgeId: entityId })
    } else if (activeGraph.boards.some((b) => b.id === entityId)) {
      const b = activeGraph.boards.find((x) => x.id === entityId)!
      setActiveBoardId(b.id)
      setActiveLayerId(b.layerId)
      setSelection({ kind: 'board', graphId: activeGraph.id, boardId: entityId })
    } else if (activeGraph.layers.some((l) => l.id === entityId)) {
      setActiveLayerId(entityId)
      setSelection({ kind: 'layer', graphId: activeGraph.id, layerId: entityId })
    } else if (doc.presentation.references.some((r) => r.id === entityId)) {
      setSelection({ kind: 'reference', graphId: activeGraph.id, referenceId: entityId })
    }
    setRightTab('inspector')
    queueMicrotask(() => viewportRef.current?.focusSelection())
  }

  if (!doc || !activeGraph) {
    return (
      <div className="gs-loading">
        <h1>Quasar Graph Studio</h1>
        <p>{statusMessage}</p>
      </div>
    )
  }

  const errorCount = liveValidation.issues.filter((i) => i.severity === 'error').length
  const targetBoardObj =
    activeGraph.boards.find((b) => b.id === (isolatedBoardId ?? activeBoardId)) ?? activeGraph.boards[0] ?? null
  const targetLayerObj = targetBoardObj ? activeGraph.layers.find((l) => l.id === targetBoardObj.layerId) : null
  const connectSourceNode = connectSource ? activeGraph.nodes.find((n) => n.id === connectSource.nodeId) : null

  return (
    <div className="gs-shell">
      {/* Top Toolbar */}
      <header className="gs-topbar">
        <div className="gs-brand">
          <a href="/" className="gs-home-link" title="Back to Quasar">
            ← Quasar
          </a>
          <span className="gs-title">Graph Studio</span>
          <span className={`gs-pill ${errorCount > 0 ? 'error' : 'ok'}`}>
            {isBenchmarkOverlay ? 'Benchmark Mode' : saving ? 'Saving…' : dirty ? 'Unsaved' : `Saved r${doc.pack.contentRevision}`}
          </span>
        </div>

        <div className="gs-toolbar-scroll">
          <div className="gs-segmented" role="group" aria-label="View isolation mode">
            <button
              type="button"
              className={mode === '3d' ? 'active' : ''}
              onClick={() => {
                setMode('3d')
                setIsolatedLayerId(null)
                setIsolatedBoardId(null)
              }}
            >
              3D Stack
            </button>
            <button
              type="button"
              className={mode === '2d' && !isolatedBoardId ? 'active' : ''}
              onClick={() => {
                const targetLayer = isolatedLayerId ?? activeLayerId ?? targetBoardObj?.layerId ?? activeGraph.layers[0]?.id ?? null
                setIsolatedLayerId(targetLayer)
                setIsolatedBoardId(null)
                setMode('2d')
              }}
            >
              2D Layer
            </button>
            <button
              type="button"
              className={mode === '2d' && Boolean(isolatedBoardId) ? 'active' : ''}
              onClick={() => {
                const targetBoard = isolatedBoardId ?? activeBoardId ?? activeGraph.boards[0]?.id ?? null
                const board = activeGraph.boards.find((b) => b.id === targetBoard)
                setIsolatedLayerId(board?.layerId ?? activeLayerId)
                setIsolatedBoardId(targetBoard)
                setMode('2d')
              }}
            >
              2D Board
            </button>
          </div>

          <div className="gs-segmented" role="group" aria-label="Edit tools">
            <button
              type="button"
              className={toolMode === 'select' ? 'active' : ''}
              onClick={() => {
                setToolMode('select')
                setConnectSource(null)
              }}
            >
              Select
            </button>
            <button
              type="button"
              className={toolMode === 'move' ? 'active' : ''}
              onClick={() => {
                setToolMode('move')
                setConnectSource(null)
              }}
            >
              Move
            </button>
            <button
              type="button"
              className={toolMode === 'add-node' ? 'active' : ''}
              onClick={() => {
                setToolMode('add-node')
                setConnectSource(null)
              }}
            >
              + Tap Node
            </button>
            <button
              type="button"
              className={toolMode === 'connect-edge' ? 'active' : ''}
              onClick={() => {
                setToolMode('connect-edge')
                setConnectSource(null)
              }}
            >
              Connect
            </button>
          </div>

          <button type="button" className="gs-btn small" onClick={handleQuickAddNode}>
            + Node
          </button>
          <button type="button" className="gs-btn small" disabled={past.length === 0} onClick={handleUndo} title="Undo (Ctrl+Z)">
            Undo
          </button>
          <button type="button" className="gs-btn small" disabled={future.length === 0} onClick={handleRedo} title="Redo (Ctrl+Y)">
            Redo
          </button>
          <button type="button" className="gs-btn small" onClick={handleCopySelection} title="Copy selected node(s)">
            Copy
          </button>
          <button type="button" className="gs-btn small" disabled={clipboardNodes.length === 0} onClick={handlePasteClipboard}>
            Paste
          </button>
          <button
            type="button"
            className="gs-btn small"
            onClick={() => {
              const target = isolatedBoardId ?? activeBoardId ?? activeGraph.boards[0]?.id
              if (target) commitDocEdit((d) => applyAssistedBoardLayout(d, activeGraph.id, target))
            }}
          >
            Auto-Layout
          </button>
          <button type="button" className="gs-btn small" onClick={() => viewportRef.current?.focusSelection()}>
            Focus
          </button>
          <button
            type="button"
            className="gs-btn small primary"
            disabled={saving || isBenchmarkOverlay}
            onClick={() => void saveNow()}
          >
            Save
          </button>
          <button
            type="button"
            className="gs-btn small"
            title="Reload Graph Studio app"
            onClick={() => window.location.reload()}
          >
            ↻
          </button>
        </div>
      </header>

      {/* Secondary Display Strip */}
      <div className="gs-subbar">
        <div className="gs-subbar-status">
          {targetBoardObj && (
            <span className="gs-target-pill">
              Target: {targetLayerObj?.name ?? targetBoardObj.layerId} ▸ {targetBoardObj.name}
            </span>
          )}
          <span>{statusMessage}</span>
        </div>
        <div className="gs-subbar-controls">
          {toolMode === 'connect-edge' && doc.schema.edgeTypes.length > 0 && (
            <select
              className="gs-mini-select"
              aria-label="Edge type for Connect tool"
              value={connectEdgeTypeId || doc.schema.edgeTypes[0].id}
              onChange={(e) => setConnectEdgeTypeId(e.target.value)}
            >
              {doc.schema.edgeTypes.map((et) => (
                <option key={et.id} value={et.id}>
                  Edge: {et.name}
                </option>
              ))}
            </select>
          )}
          <select
            className="gs-mini-select"
            aria-label="Edge visibility filter"
            value={edgeVisibility}
            onChange={(e) => setEdgeVisibility(e.target.value as EdgeVisibilityFilter)}
          >
            <option value="all">Edges: All</option>
            <option value="intra-board">Edges: Intra-Board</option>
            <option value="same-layer-cross-board">Edges: Sibling Boards</option>
            <option value="cross-layer">Edges: Cross-Layer</option>
            <option value="cross-board">Edges: All Cross-Board</option>
            <option value="selected">Edges: Selected Only</option>
          </select>
          <label className="gs-mini-range">
            Spacing
            <input
              type="range"
              min={0.6}
              max={1.8}
              step={0.1}
              value={spacingScale}
              onChange={(e) => setSpacingScale(parseFloat(e.target.value))}
            />
          </label>
          <label className="gs-check">
            <input type="checkbox" checked={showLabels} onChange={(e) => setShowLabels(e.target.checked)} />
            Labels
          </label>
          {isBenchmarkOverlay && (
            <button type="button" className="gs-btn small primary" onClick={() => void loadProject(activeProjectId)}>
              Exit Benchmark Fixture
            </button>
          )}
        </div>
      </div>

      {toolMode === 'connect-edge' && connectSourceNode && (
        <div className="gs-connect-bar" role="status">
          <span>
            {connectSource?.direction === 'incoming' ? (
              <>
                Linking prerequisite / input into <strong>{connectSourceNode.name}</strong> — tap the node it requires or is influenced by (any board/layer).
              </>
            ) : (
              <>
                Linking from <strong>{connectSourceNode.name}</strong> → target — switch boards/layers freely and tap a target node or reference.
              </>
            )}
          </span>
          <button
            type="button"
            className="gs-mini-btn"
            onClick={() => {
              setConnectSource(null)
              setToolMode('select')
            }}
          >
            Cancel
          </button>
        </div>
      )}

      {conflictBanner && (
        <div className="gs-conflict-bar" role="alert">
          <span>{conflictBanner}</span>
          <button type="button" className="gs-btn small primary" onClick={() => void loadProject(activeProjectId)}>
            Reload Latest Revision
          </button>
        </div>
      )}

      {/* Main 3-Pane Desktop Workbench (Collapses cleanly on iPhone) */}
      <main className="gs-workspace">
        {/* Left Sidebar */}
        <aside className={`gs-sidebar left${mobileSheet === 'layers' || mobileSheet === 'schema' || mobileSheet === 'table' ? ' mobile-open' : ''}`}>
          <div className="gs-sidebar-tabs">
            <button type="button" className={leftTab === 'layers' ? 'active' : ''} onClick={() => setLeftTab('layers')}>
              Layers
            </button>
            <button type="button" className={leftTab === 'schema' ? 'active' : ''} onClick={() => setLeftTab('schema')}>
              Schema
            </button>
            <button type="button" className={leftTab === 'table' ? 'active' : ''} onClick={() => setLeftTab('table')}>
              Table
            </button>
            <button type="button" className="gs-mobile-close" onClick={() => setMobileSheet('none')}>
              Done
            </button>
          </div>
          <div className="gs-sidebar-body">
            {leftTab === 'layers' && (
              <LayerNavigator
                projects={projects}
                activeProjectId={activeProjectId}
                document={doc}
                graph={activeGraph}
                activeLayerId={activeLayerId}
                activeBoardId={activeBoardId}
                mode={mode}
                isolatedLayerId={isolatedLayerId}
                isolatedBoardId={isolatedBoardId}
                selection={selection}
                busy={busy}
                onSwitchProject={(pid) => {
                  void (async () => {
                    if (dirty && !isBenchmarkOverlay) {
                      const savedOk = await saveNow()
                      if (!savedOk && !window.confirm('Could not save pending changes. Switch projects and discard unsaved edits?')) {
                        return
                      }
                    }
                    await loadProject(pid)
                  })()
                }}
                onCreateProject={(template, name, importJson) => {
                  setBusy(true)
                  void graphStudioApi
                    .createProject({ template, name, importJson })
                    .then((created) => loadProject(created.document.pack.projectId))
                    .catch((err) => {
                      setStatusMessage(err instanceof Error ? err.message : 'Failed to create project.')
                      setBusy(false)
                    })
                }}
                onDeleteProject={(pid) => {
                  setBusy(true)
                  void graphStudioApi
                    .deleteProject(pid)
                    .then(() => graphStudioApi.listProjects())
                    .then((list) => {
                      setProjects(list)
                      if (list.length > 0) return loadProject(list[0].projectId)
                    })
                    .finally(() => setBusy(false))
                }}
                onSelect={(sel) => {
                  setSelection(sel)
                  setRightTab('inspector')
                  if (sel.kind === 'node' && mobileSheet === 'layers') {
                    setMobileSheet('inspector')
                  }
                }}
                onActivateLayer={(lid) => {
                  setActiveLayerId(lid)
                  const firstChild = activeGraph.boards.find((b) => b.layerId === lid)
                  if (firstChild) setActiveBoardId(firstChild.id)
                }}
                onActivateBoard={(bid, lid) => {
                  setActiveBoardId(bid)
                  setActiveLayerId(lid)
                }}
                onAddLayer={handleAddLayer}
                onAddBoard={handleAddBoard}
                onAddChildBoard={handleAddChildBoard}
                onAddNodeToBoard={handleAddNodeToBoard}
                onDuplicateLayer={handleRequestDuplicateLayer}
                onDuplicateBoard={handleRequestDuplicateBoard}
                onRequestDeleteLayer={(lid) => void requestDeleteLayer(lid)}
                onRequestDeleteBoard={(bid) => void requestDeleteBoard(bid)}
                onReorderLayer={handleReorderLayer}
                onToggleLayerVisible={(lid) => {
                  const lp = doc.presentation.layers[lid] ?? getDefaultLayerPresentation(0)
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: { ...d.presentation, layers: { ...d.presentation.layers, [lid]: { ...lp, visible: !lp.visible } } },
                  }))
                }}
                onToggleLayerLocked={(lid) => {
                  const lp = doc.presentation.layers[lid] ?? getDefaultLayerPresentation(0)
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: { ...d.presentation, layers: { ...d.presentation.layers, [lid]: { ...lp, locked: !lp.locked } } },
                  }))
                }}
                onToggleBoardVisible={(bid) => {
                  const bp = doc.presentation.boards[bid] ?? getDefaultBoardPresentation(0)
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: { ...d.presentation, boards: { ...d.presentation.boards, [bid]: { ...bp, visible: !bp.visible } } },
                  }))
                }}
                onToggleBoardLocked={(bid) => {
                  const bp = doc.presentation.boards[bid] ?? getDefaultBoardPresentation(0)
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: { ...d.presentation, boards: { ...d.presentation.boards, [bid]: { ...bp, locked: !bp.locked } } },
                  }))
                }}
                onIsolateLayer2d={(lid) => {
                  setActiveLayerId(lid)
                  if (!activeGraph.boards.some((b) => b.id === activeBoardId && b.layerId === lid)) {
                    setActiveBoardId(activeGraph.boards.find((b) => b.layerId === lid)?.id ?? null)
                  }
                  setIsolatedLayerId(lid)
                  setIsolatedBoardId(null)
                  setMode('2d')
                  setMobileSheet('none')
                }}
                onIsolateBoard2d={(bid) => {
                  const b = activeGraph.boards.find((x) => x.id === bid)
                  if (b) setActiveLayerId(b.layerId)
                  setActiveBoardId(bid)
                  setIsolatedLayerId(b?.layerId ?? null)
                  setIsolatedBoardId(bid)
                  setMode('2d')
                  setMobileSheet('none')
                }}
                onExitIsolated2d={() => {
                  setIsolatedLayerId(null)
                  setIsolatedBoardId(null)
                  setMode('3d')
                }}
                onFocusLayer={(lid) => viewportRef.current?.focusLayer(lid)}
                onFocusBoard={(bid) => viewportRef.current?.focusBoard(bid)}
                onResolveLayerOverlaps={handleResolveLayerOverlaps}
                onSaveView={(name) => {
                  const pose = viewportRef.current?.getCameraPose() ?? {
                    targetX: 0,
                    targetY: 0,
                    targetZ: 0,
                    alpha: Math.PI / 2,
                    beta: Math.PI / 3,
                    radius: 30,
                  }
                  const vid = makeStableId('view', collectAllDocumentIds(doc), doc.pack.tombstonedIds)
                  const hiddenLayers = activeGraph.layers
                    .filter((l) => !(doc.presentation.layers[l.id]?.visible ?? true))
                    .map((l) => l.id)
                  const hiddenBoards = activeGraph.boards
                    .filter((b) => !(doc.presentation.boards[b.id]?.visible ?? true))
                    .map((b) => b.id)
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: {
                      ...d.presentation,
                      savedViews: [
                        ...d.presentation.savedViews,
                        {
                          id: vid,
                          name,
                          graphId: activeGraph.id,
                          mode,
                          isolatedLayerId: mode === '2d' && !isolatedBoardId ? isolatedLayerId : null,
                          isolatedBoardId: mode === '2d' ? isolatedBoardId : null,
                          cameraTargetX: pose.targetX,
                          cameraTargetY: pose.targetY,
                          cameraTargetZ: pose.targetZ,
                          cameraAlpha: pose.alpha,
                          cameraBeta: pose.beta,
                          cameraRadius: pose.radius,
                          hiddenLayerIds: hiddenLayers,
                          hiddenBoardIds: hiddenBoards,
                          hiddenEdgeTypeIds,
                        },
                      ],
                    },
                  }))
                }}
                onApplySavedView={(vid) => {
                  const view = doc.presentation.savedViews.find((v) => v.id === vid)
                  if (!view) return
                  const hiddenL = new Set(view.hiddenLayerIds)
                  const hiddenB = new Set(view.hiddenBoardIds)
                  commitDocEdit(
                    (d) => {
                      const nextLayers = { ...d.presentation.layers }
                      for (const l of activeGraph.layers) {
                        const prev = nextLayers[l.id] ?? getDefaultLayerPresentation(0)
                        nextLayers[l.id] = { ...prev, visible: !hiddenL.has(l.id) }
                      }
                      const nextBoards = { ...d.presentation.boards }
                      for (const b of activeGraph.boards) {
                        const prev = nextBoards[b.id] ?? getDefaultBoardPresentation(0)
                        nextBoards[b.id] = { ...prev, visible: !hiddenB.has(b.id) }
                      }
                      return { ...d, presentation: { ...d.presentation, layers: nextLayers, boards: nextBoards } }
                    },
                    false,
                  )
                  setMode(view.mode)
                  setIsolatedLayerId(view.isolatedLayerId ?? null)
                  setIsolatedBoardId(view.isolatedBoardId ?? null)
                  if (view.isolatedBoardId) {
                    const b = activeGraph.boards.find((x) => x.id === view.isolatedBoardId)
                    if (b) {
                      setActiveLayerId(b.layerId)
                      setActiveBoardId(b.id)
                    }
                  } else if (view.isolatedLayerId) {
                    setActiveLayerId(view.isolatedLayerId)
                    if (!activeGraph.boards.some((b) => b.id === activeBoardId && b.layerId === view.isolatedLayerId)) {
                      setActiveBoardId(activeGraph.boards.find((b) => b.layerId === view.isolatedLayerId)?.id ?? null)
                    }
                  }
                  setHiddenEdgeTypeIds(view.hiddenEdgeTypeIds)
                  queueMicrotask(() =>
                    viewportRef.current?.applyCameraPose({
                      targetX: view.cameraTargetX,
                      targetY: view.cameraTargetY,
                      targetZ: view.cameraTargetZ,
                      alpha: view.cameraAlpha,
                      beta: view.cameraBeta,
                      radius: view.cameraRadius,
                    }),
                  )
                }}
                onDeleteSavedView={(vid) =>
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: { ...d.presentation, savedViews: d.presentation.savedViews.filter((v) => v.id !== vid) },
                  }))
                }
                onLoadScaleFixture={(nodeCount) => {
                  const fixture = normalizeDocument(generateScaleFixture(nodeCount, 3, 3))
                  setDoc(fixture)
                  setIsBenchmarkOverlay(true)
                  setDirty(false)
                  setActiveLayerId(fixture.graphs[0].layers[0]?.id ?? null)
                  setActiveBoardId(fixture.graphs[0].boards[0]?.id ?? null)
                  setIsolatedLayerId(null)
                  setIsolatedBoardId(null)
                  setMode('3d')
                  setSelection({ kind: 'graph', graphId: fixture.graphs[0].id })
                  setMobileSheet('none')
                  setStatusMessage(
                    `Loaded in-memory ${nodeCount.toLocaleString()}-node multi-board benchmark (${fixture.graphs[0].layers.length}L / ${fixture.graphs[0].boards.length}B / ${fixture.graphs[0].edges.length.toLocaleString()}e).`,
                  )
                }}
              />
            )}

            {leftTab === 'schema' && (
              <SchemaDesigner
                document={doc}
                onUpdateDocument={(u) => commitDocEdit(u)}
                onRequestDeleteSchemaElement={(kind, id) => void requestDeleteSchemaElement(kind, id)}
              />
            )}

            {leftTab === 'table' && (
              <TableDataView
                document={doc}
                graph={activeGraph}
                selection={selection}
                searchQuery={searchQuery}
                onSearchChange={setSearchQuery}
                onSelect={(sel) => {
                  setSelection(sel)
                  setRightTab('inspector')
                  if (sel.kind === 'node' && mobileSheet === 'layers') {
                    setMobileSheet('inspector')
                  }
                }}
                onFocusSelection={() => viewportRef.current?.focusSelection()}
                onRenameNode={(nodeId, name) =>
                  commitDocEdit((d) => ({
                    ...d,
                    graphs: d.graphs.map((g) =>
                      g.id === activeGraph.id ? { ...g, nodes: g.nodes.map((n) => (n.id === nodeId ? { ...n, name } : n)) } : g,
                    ),
                  }))
                }
              />
            )}
          </div>
        </aside>

        {/* Center 3D/2D Viewport */}
        <section className="gs-center">
          <GraphViewport
            ref={viewportRef}
            document={doc}
            graph={activeGraph}
            mode={mode}
            isolatedLayerId={isolatedLayerId}
            isolatedBoardId={isolatedBoardId}
            activeLayerId={activeLayerId}
            activeBoardId={activeBoardId}
            toolMode={toolMode}
            selection={selection}
            connectSource={connectSource}
            searchQuery={searchQuery}
            hiddenEdgeTypeIds={hiddenEdgeTypeIds}
            edgeVisibility={edgeVisibility}
            spacingScale={spacingScale}
            showLabels={showLabels}
            onSelect={(sel) => {
              setSelection(sel)
              setRightTab('inspector')
            }}
            onActivateBoard={(bid, lid) => {
              setActiveBoardId(bid)
              setActiveLayerId(lid)
            }}
            onMoveNode={(nodeId, x, y, commit) =>
              commitDocEdit(
                (d) => ({
                  ...d,
                  presentation: {
                    ...d.presentation,
                    nodes: { ...d.presentation.nodes, [nodeId]: { ...d.presentation.nodes[nodeId], x, y } },
                  },
                }),
                commit,
              )
            }
            onMoveReference={(refId, x, y, commit) =>
              commitDocEdit(
                (d) => ({
                  ...d,
                  presentation: {
                    ...d.presentation,
                    references: d.presentation.references.map((r) => (r.id === refId ? { ...r, x, y } : r)),
                  },
                }),
                commit,
              )
            }
            onPlaceNodeAt={handlePlaceNodeAt}
            onConnectPick={handleConnectPick}
          />
        </section>

        {/* Right Sidebar */}
        <aside className={`gs-sidebar right${mobileSheet === 'inspector' || mobileSheet === 'checks' ? ' mobile-open' : ''}`}>
          <div className="gs-sidebar-tabs">
            <button type="button" className={rightTab === 'inspector' ? 'active' : ''} onClick={() => setRightTab('inspector')}>
              Inspector
            </button>
            <button type="button" className={rightTab === 'checks' ? 'active' : ''} onClick={() => setRightTab('checks')}>
              Checks &amp; Publish {errorCount > 0 ? `(${errorCount})` : ''}
            </button>
            <button type="button" className="gs-mobile-close" onClick={() => setMobileSheet('none')}>
              Done
            </button>
          </div>
          <div className="gs-sidebar-body">
            {rightTab === 'inspector' && (
              <ContextualInspector
                document={doc}
                graph={activeGraph}
                selection={selection}
                onSelect={setSelection}
                onUpdateDocument={(u) => commitDocEdit(u)}
                onStartConnectFrom={(nodeId, refId, direction, edgeTypeId) => {
                  setToolMode('connect-edge')
                  if (edgeTypeId) setConnectEdgeTypeId(edgeTypeId)
                  setConnectSource({ nodeId, referenceId: refId ?? null, direction: direction ?? 'outgoing' })
                  setMobileSheet('none')
                  setStatusMessage(
                    direction === 'incoming'
                      ? `Tap a prerequisite/source node on any board/layer to link into ${nodeId}.`
                      : `Tap a target node or reference on any board/layer to connect from ${nodeId}.`,
                  )
                }}
                onCreateEdgeExplicit={handleCreateEdgeExplicit}
                onCreateConnectedNode={handleCreateConnectedNode}
                onEnsureStarterEdgeTypes={handleEnsureStarterEdgeTypes}
                onPlaceReference={handlePlaceReference}
                onMoveNodeToBoard={handleMoveNodeToBoard}
                onReparentBoard={handleReparentBoard}
                onSetBoardParent={handleSetBoardParent}
                onAddBoardToLayer={handleAddBoard}
                onAddChildBoard={handleAddChildBoard}
                onGrowParentToFit={handleGrowParentToFit}
                onDuplicateBoard={handleRequestDuplicateBoard}
                onIsolateLayer2d={(lid) => {
                  setActiveLayerId(lid)
                  if (!activeGraph.boards.some((b) => b.id === activeBoardId && b.layerId === lid)) {
                    setActiveBoardId(activeGraph.boards.find((b) => b.layerId === lid)?.id ?? null)
                  }
                  setIsolatedLayerId(lid)
                  setIsolatedBoardId(null)
                  setMode('2d')
                  setMobileSheet('none')
                }}
                onIsolateBoard2d={(bid) => {
                  const b = activeGraph.boards.find((x) => x.id === bid)
                  if (b) setActiveLayerId(b.layerId)
                  setActiveBoardId(bid)
                  setIsolatedLayerId(b?.layerId ?? null)
                  setIsolatedBoardId(bid)
                  setMode('2d')
                  setMobileSheet('none')
                }}
                onResolveLayerOverlaps={handleResolveLayerOverlaps}
                onRequestDeleteNode={(nid) => void requestDeleteNode(nid)}
                onRequestDeleteBoard={(bid) => void requestDeleteBoard(bid)}
                onRequestDeleteLayer={(lid) => void requestDeleteLayer(lid)}
                onDeleteReference={(refId) => {
                  const deleted = new Set([refId])
                  commitDocEdit((d) => ({
                    ...d,
                    presentation: {
                      ...d.presentation,
                      references: d.presentation.references.filter((r) => r.id !== refId),
                      edgeAnchors: stripDeletedReferenceAnchors(d.presentation.edgeAnchors, deleted),
                    },
                  }))
                  setSelection({ kind: 'graph', graphId: activeGraph.id })
                }}
                onDeleteEdge={(edgeId) => {
                  commitDocEdit((d) => {
                    const nextAnchors = { ...d.presentation.edgeAnchors }
                    delete nextAnchors[edgeId]
                    return {
                      ...d,
                      graphs: d.graphs.map((g) =>
                        g.id === activeGraph.id ? { ...g, edges: g.edges.filter((e) => e.id !== edgeId) } : g,
                      ),
                      presentation: { ...d.presentation, edgeAnchors: nextAnchors },
                    }
                  })
                  setSelection({ kind: 'graph', graphId: activeGraph.id })
                }}
                onAssistedLayoutBoard={(bid) => commitDocEdit((d) => applyAssistedBoardLayout(d, activeGraph.id, bid))}
                onFocusSelection={() => viewportRef.current?.focusSelection()}
                onBulkUpdateNodes={(nodeIds, patch) => {
                  const idSet = new Set(nodeIds)
                  if (patch.homeBoardId && isBoardEffectivelyLocked(doc, activeGraph, patch.homeBoardId)) {
                    setStatusMessage('Destination board or its layer is locked.')
                    return
                  }
                  commitDocEdit((d) => {
                    const invalidatedRefs = patch.homeBoardId
                      ? new Set(
                          d.presentation.references
                            .filter((r) => r.graphId === activeGraph.id && idSet.has(r.canonicalNodeId) && r.hostBoardId === patch.homeBoardId)
                            .map((r) => r.id),
                        )
                      : new Set<string>()
                    return {
                      ...d,
                      graphs: d.graphs.map((g) =>
                        g.id === activeGraph.id
                          ? {
                              ...g,
                              nodes: g.nodes.map((n) =>
                                idSet.has(n.id) && !isBoardEffectivelyLocked(d, g, n.homeBoardId)
                                  ? {
                                      ...n,
                                      nodeTypeId: patch.nodeTypeId ?? n.nodeTypeId,
                                      homeBoardId: patch.homeBoardId ?? n.homeBoardId,
                                      tags: patch.addTag && !n.tags.includes(patch.addTag) ? [...n.tags, patch.addTag] : n.tags,
                                    }
                                  : n,
                              ),
                            }
                          : g,
                      ),
                      presentation: {
                        ...d.presentation,
                        references: d.presentation.references.filter((r) => !invalidatedRefs.has(r.id)),
                        edgeAnchors: stripDeletedReferenceAnchors(d.presentation.edgeAnchors, invalidatedRefs),
                      },
                    }
                  })
                }}
                onBulkDeleteNodes={(nodeIds) => {
                  const idSet = new Set(nodeIds.filter((id) => {
                    const n = activeGraph.nodes.find((x) => x.id === id)
                    return n && !isBoardEffectivelyLocked(doc, activeGraph, n.homeBoardId)
                  }))
                  if (idSet.size === 0) {
                    setStatusMessage('Selected nodes are on locked boards.')
                    return
                  }
                  if (!window.confirm(`Delete ${idSet.size} nodes along with their incident edges and shortcut references?`)) return
                  commitDocEdit((d) => {
                    const nextNodePres = { ...d.presentation.nodes }
                    for (const nid of idSet) delete nextNodePres[nid]
                    const removedRefs = new Set(d.presentation.references.filter((r) => idSet.has(r.canonicalNodeId)).map((r) => r.id))
                    const nextAnchors = { ...d.presentation.edgeAnchors }
                    for (const e of activeGraph.edges) {
                      if (idSet.has(e.sourceNodeId) || idSet.has(e.targetNodeId)) delete nextAnchors[e.id]
                    }
                    return {
                      ...d,
                      pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), ...idSet])] },
                      graphs: d.graphs.map((g) =>
                        g.id === activeGraph.id
                          ? {
                              ...g,
                              nodes: g.nodes.filter((n) => !idSet.has(n.id)),
                              edges: g.edges.filter((e) => !idSet.has(e.sourceNodeId) && !idSet.has(e.targetNodeId)),
                            }
                          : g,
                      ),
                      presentation: {
                        ...d.presentation,
                        nodes: nextNodePres,
                        references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
                        edgeAnchors: stripDeletedReferenceAnchors(nextAnchors, removedRefs),
                      },
                    }
                  })
                  setSelection({ kind: 'graph', graphId: activeGraph.id })
                }}
              />
            )}

            {rightTab === 'checks' && (
              <ValidationHistoryPublishPanel
                projectId={activeProjectId}
                document={doc}
                graph={activeGraph}
                validation={liveValidation}
                technologyParityAvailable={techParity.available}
                compiledTechnologyCount={techParity.count}
                revisions={revisions}
                publishJobs={publishJobs}
                runtimeTechStatus={runtimeTechStatus}
                busy={busy || saving}
                onSelectIssueTarget={handleSelectIssueTarget}
                onSaveNamedRevision={(label, note) => {
                  void (async () => {
                    if (dirty && !(await saveNow())) return
                    await graphStudioApi.createRevision(activeProjectId, label, note)
                    setRevisions(await graphStudioApi.listRevisions(activeProjectId))
                    setStatusMessage(`Saved revision "${label}".`)
                  })()
                }}
                onCompareRevisions={(fromRef, toRef) => graphStudioApi.diffRevisions(activeProjectId, fromRef, toRef)}
                onRestoreRevision={(revId) => {
                  void (async () => {
                    setBusy(true)
                    try {
                      const restored = await graphStudioApi.restoreRevision(activeProjectId, revId, revisionToken)
                      setDoc(restored.document)
                      setRevisionToken(restored.revisionToken)
                      setDirty(false)
                      setRevisions(await graphStudioApi.listRevisions(activeProjectId))
                      setStatusMessage('Restored revision (auto-backup created).')
                    } finally {
                      setBusy(false)
                    }
                  })()
                }}
                onExportDownload={() => {
                  window.location.href = graphStudioApi.exportUrl(activeProjectId)
                }}
                onApplyToLiveTest={() => {
                  void (async () => {
                    if (dirty && !(await saveNow())) return
                    try {
                      const res = await graphStudioApi.applyTestTech(activeProjectId)
                      await refreshRuntimeTech()
                      setStatusMessage(`Applied ${res.nodeCount} technologies live on this Quasar host!`)
                    } catch (err) {
                      setStatusMessage(err instanceof Error ? err.message : 'Unable to apply test catalog.')
                    }
                  })()
                }}
                onResetRuntimeTech={() => {
                  void (async () => {
                    await graphStudioApi.resetRuntimeTech()
                    await refreshRuntimeTech()
                    setStatusMessage('Reset Quasar runtime technology catalog to built-in defaults.')
                  })()
                }}
                onPreviewPublish={async (slug) => {
                  if (dirty && !(await saveNow())) {
                    throw new Error('Could not save your latest edits before previewing publication. Resolve the save error first.')
                  }
                  return graphStudioApi.previewPublish(activeProjectId, slug)
                }}
                onSubmitPublish={async (slug, baseSha, title, notes) => {
                  if (dirty && !(await saveNow())) {
                    throw new Error('Could not save your latest edits before submitting the pull request. Resolve the save error first.')
                  }
                  await graphStudioApi.submitPublish(activeProjectId, {
                    targetSlug: slug,
                    expectedBaseSha: baseSha,
                    title: title || undefined,
                    notes: notes || undefined,
                  })
                  setPublishJobs(await graphStudioApi.listPublishJobs(activeProjectId))
                  setStatusMessage('Pull request submitted to GitHub.')
                }}
                onRefreshPublishJob={(jobId) => {
                  void graphStudioApi.refreshPublishJob(activeProjectId, jobId).then(async () => {
                    setPublishJobs(await graphStudioApi.listPublishJobs(activeProjectId))
                  })
                }}
              />
            )}
          </div>
        </aside>
      </main>

      {/* Mobile Bottom Sheet Navigation Bar (iPhone Safari / Home Screen PWA) */}
      <nav className="gs-mobile-nav" aria-label="Graph Studio mobile panels">
        <button
          type="button"
          className={mobileSheet === 'layers' ? 'active' : ''}
          onClick={() => {
            setLeftTab('layers')
            setMobileSheet(mobileSheet === 'layers' ? 'none' : 'layers')
          }}
        >
          Layers
        </button>
        <button
          type="button"
          className={mobileSheet === 'schema' ? 'active' : ''}
          onClick={() => {
            setLeftTab('schema')
            setMobileSheet(mobileSheet === 'schema' ? 'none' : 'schema')
          }}
        >
          Schema
        </button>
        <button
          type="button"
          className={mobileSheet === 'table' ? 'active' : ''}
          onClick={() => {
            setLeftTab('table')
            setMobileSheet(mobileSheet === 'table' ? 'none' : 'table')
          }}
        >
          Table
        </button>
        <button
          type="button"
          className={mobileSheet === 'inspector' ? 'active' : ''}
          onClick={() => {
            setRightTab('inspector')
            setMobileSheet(mobileSheet === 'inspector' ? 'none' : 'inspector')
          }}
        >
          Inspect
        </button>
        <button
          type="button"
          className={mobileSheet === 'checks' ? 'active' : ''}
          onClick={() => {
            setRightTab('checks')
            setMobileSheet(mobileSheet === 'checks' ? 'none' : 'checks')
          }}
        >
          Publish{errorCount > 0 ? ` (${errorCount})` : ''}
        </button>
      </nav>

      {/* Safe Duplication Confirmation Modal */}
      {pendingDuplicate && (
        <div className="gs-modal-backdrop" role="dialog" aria-modal="true" aria-label="Confirm duplication scope">
          <div className="gs-modal">
            <h3>Confirm Duplication</h3>
            {pendingDuplicate.kind === 'board' && (
              <>
                <p>
                  This board contains <strong>{pendingDuplicate.nodeCount}</strong> canonical technology node(s). Copying them
                  creates <em>new</em> semantic technologies with new IDs. If you only want to show the same technologies on another
                  board, use <strong>Shortcut References</strong> instead.
                </p>
                <div className="gs-row-actions">
                  <button
                    type="button"
                    className="gs-btn primary"
                    onClick={() => {
                      executeDuplicateBoard(pendingDuplicate.boardId, false)
                      setPendingDuplicate(null)
                    }}
                  >
                    Duplicate Empty Board Frame
                  </button>
                  <button
                    type="button"
                    className="gs-btn"
                    onClick={() => {
                      executeDuplicateBoard(pendingDuplicate.boardId, true)
                      setPendingDuplicate(null)
                    }}
                  >
                    Copy Board &amp; {pendingDuplicate.nodeCount} Semantic Node(s)
                  </button>
                  <button type="button" className="gs-btn" onClick={() => setPendingDuplicate(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}
            {pendingDuplicate.kind === 'layer' && (
              <>
                <p>
                  This layer owns <strong>{pendingDuplicate.boardCount}</strong> board(s) and{' '}
                  <strong>{pendingDuplicate.nodeCount}</strong> canonical node(s). Copying semantic nodes creates new IDs; use
                  Shortcut References for visual reuse without duplicating technologies.
                </p>
                <div className="gs-row-actions">
                  <button
                    type="button"
                    className="gs-btn primary"
                    onClick={() => {
                      executeDuplicateLayer(pendingDuplicate.layerId, 'empty')
                      setPendingDuplicate(null)
                    }}
                  >
                    Create Empty Layer
                  </button>
                  <button
                    type="button"
                    className="gs-btn"
                    onClick={() => {
                      executeDuplicateLayer(pendingDuplicate.layerId, 'frames-only')
                      setPendingDuplicate(null)
                    }}
                  >
                    Copy Board Frames Only
                  </button>
                  {pendingDuplicate.nodeCount > 0 && (
                    <button
                      type="button"
                      className="gs-btn danger"
                      onClick={() => {
                        executeDuplicateLayer(pendingDuplicate.layerId, 'copy-semantic')
                        setPendingDuplicate(null)
                      }}
                    >
                      Copy All Boards &amp; {pendingDuplicate.nodeCount} Tech(s)
                    </button>
                  )}
                  <button type="button" className="gs-btn" onClick={() => setPendingDuplicate(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}
          </div>
        </div>
      )}

      {/* Safe Deletion / Schema Change Impact Modal */}
      {pendingDelete && (
        <div className="gs-modal-backdrop" role="dialog" aria-modal="true" aria-label="Confirm safe deletion">
          <div className="gs-modal">
            <h3>Confirm Safe Deletion</h3>
            {pendingDelete.kind === 'node' && (
              <>
                <p>
                  Deleting canonical node <code>{pendingDelete.nodeId}</code> will affect:
                </p>
                <ul>
                  <li>{pendingDelete.impact.affectedEdgeIds.length} incident edge(s)</li>
                  <li>{pendingDelete.impact.affectedReferenceIds.length} shortcut reference(s)</li>
                  <li>{pendingDelete.impact.affectedMetadataOwners.length} metadata reference pointer(s)</li>
                </ul>
                <div className="gs-row-actions">
                  <button type="button" className="gs-btn danger" onClick={() => executePendingDelete('cascade')}>
                    Delete Node &amp; Clean References
                  </button>
                  <button type="button" className="gs-btn" onClick={() => setPendingDelete(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}

            {pendingDelete.kind === 'board' && (
              <>
                <p>
                  Board <code>{pendingDelete.boardId}</code> owns:
                </p>
                <ul>
                  {pendingDelete.impact.affectedBoardIds.length > 0 && (
                    <li>{pendingDelete.impact.affectedBoardIds.length} nested child board(s) (promoted if reassigning, deleted if cascading)</li>
                  )}
                  <li>{pendingDelete.impact.affectedNodeIds.length} canonical node(s)</li>
                  <li>{pendingDelete.impact.affectedEdgeIds.length} incident edge(s)</li>
                  <li>{pendingDelete.impact.affectedReferenceIds.length} shortcut reference(s)</li>
                  <li>{pendingDelete.impact.affectedMetadataOwners.length} metadata reference pointer(s)</li>
                  <li>{pendingDelete.impact.affectedSavedViewIds.length} saved view(s)</li>
                </ul>
                {activeGraph.boards.length > 1 && (
                  <label className="gs-field">
                    <span className="gs-field-label">Reassign nodes to another board (preserves all node IDs &amp; promotes child boards):</span>
                    <select
                      className="gs-input"
                      value={reassignTargetId}
                      onChange={(e) => setReassignTargetId(e.target.value)}
                    >
                      {activeGraph.boards
                        .filter(
                          (b) =>
                            b.id !== pendingDelete.boardId &&
                            !pendingDelete.impact.affectedBoardIds.includes(b.id) &&
                            !isBoardEffectivelyLocked(doc, activeGraph, b.id),
                        )
                        .map((b) => (
                          <option key={b.id} value={b.id}>
                            {activeGraph.layers.find((l) => l.id === b.layerId)?.name ?? b.layerId} ▸ {b.name}
                          </option>
                        ))}
                    </select>
                  </label>
                )}
                <div className="gs-row-actions">
                  {activeGraph.boards.length > 1 && reassignTargetId && (
                    <button type="button" className="gs-btn primary" onClick={() => executePendingDelete('reassign')}>
                      Reassign Nodes &amp; Delete Board
                    </button>
                  )}
                  <button type="button" className="gs-btn danger" onClick={() => executePendingDelete('cascade')}>
                    Cascade Delete Board &amp; Nodes
                  </button>
                  <button type="button" className="gs-btn" onClick={() => setPendingDelete(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}

            {pendingDelete.kind === 'layer' && (
              <>
                <p>
                  Elevation layer <code>{pendingDelete.layerId}</code> currently contains:
                </p>
                <ul>
                  <li>{pendingDelete.impact.affectedBoardIds.length} board(s)</li>
                  <li>{pendingDelete.impact.affectedNodeIds.length} canonical node(s)</li>
                  <li>{pendingDelete.impact.affectedEdgeIds.length} incident edge(s)</li>
                  <li>{pendingDelete.impact.affectedReferenceIds.length} shortcut reference(s)</li>
                  <li>{pendingDelete.impact.affectedMetadataOwners.length} metadata reference pointer(s)</li>
                  <li>{pendingDelete.impact.affectedSavedViewIds.length} saved view(s)</li>
                </ul>
                {activeGraph.layers.length > 1 && pendingDelete.impact.affectedBoardIds.length > 0 && (
                  <label className="gs-field">
                    <span className="gs-field-label">Move child boards to another layer (preserves all board &amp; node IDs):</span>
                    <select
                      className="gs-input"
                      value={reassignTargetId}
                      onChange={(e) => setReassignTargetId(e.target.value)}
                    >
                      {activeGraph.layers
                        .filter((l) => l.id !== pendingDelete.layerId && !doc.presentation.layers[l.id]?.locked)
                        .map((l) => (
                          <option key={l.id} value={l.id}>
                            {l.name}
                          </option>
                        ))}
                    </select>
                  </label>
                )}
                <div className="gs-row-actions">
                  {activeGraph.layers.length > 1 && reassignTargetId && pendingDelete.impact.affectedBoardIds.length > 0 && (
                    <button type="button" className="gs-btn primary" onClick={() => executePendingDelete('reassign')}>
                      Move Boards &amp; Delete Layer
                    </button>
                  )}
                  <button type="button" className="gs-btn danger" onClick={() => executePendingDelete('cascade')}>
                    Cascade Delete Layer, Boards &amp; Nodes
                  </button>
                  <button type="button" className="gs-btn" onClick={() => setPendingDelete(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}

            {pendingDelete.kind === 'schema' && (
              <>
                <p>{pendingDelete.impact.summary}</p>
                {pendingDelete.impact.affectedEntityIds.length > 0 && (
                  <p className="gs-muted">
                    Existing metadata values will be preserved as warnings until explicitly removed or migrated.
                  </p>
                )}
                <div className="gs-row-actions">
                  <button type="button" className="gs-btn danger" onClick={() => executePendingDelete('cascade')}>
                    Remove Definition
                  </button>
                  <button type="button" className="gs-btn" onClick={() => setPendingDelete(null)}>
                    Cancel
                  </button>
                </div>
              </>
            )}
          </div>
        </div>
      )}
    </div>
  )
}
