import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import ContextualInspector from './ContextualInspector.tsx'
import { ConcurrencyConflictError, graphStudioApi } from './graphApi.ts'
import {
  applyAssistedLayerLayout,
  canonicalizeUndirectedEdge,
  collectAllDocumentIds,
  generateScaleFixture,
  getDefaultLayerPresentation,
  makeStableId,
  normalizeDocument,
  validateGraphDocument,
} from './graphModelUtils.ts'
import GraphViewport, { type GraphViewportHandle } from './GraphViewport.tsx'
import LayerNavigator from './LayerNavigator.tsx'
import SchemaDesigner from './SchemaDesigner.tsx'
import { TableDataView, ValidationHistoryPublishPanel } from './TableAndPublishPanels.tsx'
import type {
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
  | { kind: 'layer'; graphId: string; layerId: string; impact: GraphDeletionImpact }
  | { kind: 'schema'; elementKind: 'node-type' | 'edge-type' | 'property'; elementId: string; impact: GraphSchemaChangeImpact }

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
  const [activeLayerId, setActiveLayerId] = useState<string | null>(null)
  const [toolMode, setToolMode] = useState<StudioToolMode>('select')
  const [connectSource, setConnectSource] = useState<{ nodeId: string; referenceId?: string | null } | null>(null)
  const [connectEdgeTypeId, setConnectEdgeTypeId] = useState<string>('')
  const [selection, setSelection] = useState<StudioSelection>({ kind: 'project' })
  const [searchQuery, setSearchQuery] = useState('')
  const [edgeVisibility, setEdgeVisibility] = useState<'all' | 'local' | 'cross-layer' | 'selected'>('all')
  const [spacingScale, setSpacingScale] = useState(1.0)
  const [showLabels, setShowLabels] = useState(true)
  const [hiddenEdgeTypeIds, setHiddenEdgeTypeIds] = useState<string[]>([])

  // Layout panels (desktop sidebars + mobile collapsible sheets)
  const [leftTab, setLeftTab] = useState<LeftTab>('layers')
  const [rightTab, setRightTab] = useState<RightTab>('inspector')
  const [mobileSheet, setMobileSheet] = useState<MobileSheet>('none')
  const [pendingDelete, setPendingDelete] = useState<PendingDeleteAction | null>(null)
  const [reassignLayerId, setReassignLayerId] = useState('')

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
      setActiveLayerId(firstLayer)
      setIsolatedLayerId(null)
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
        if (err instanceof ConcurrencyConflictError) {
          setConflictBanner(err.message)
          setStatusMessage('Save paused: newer revision exists on server.')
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

  // Debounced autosave (1.2s after last edit; re-fires cleanly if edits occurred while a save was in flight)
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

  const handleAddLayer = (name: string) => {
    if (!doc || !activeGraph) return
    const newId = makeStableId(name, collectAllDocumentIds(doc), doc.pack.tombstonedIds)
    const nextIdx = activeGraph.layers.length
    const lp = getDefaultLayerPresentation(nextIdx)
    const maxZ = activeGraph.layers.reduce((m, l, i) => Math.max(m, (doc.presentation.layers[l.id] ?? getDefaultLayerPresentation(i)).stackZ), -6)
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id ? { ...g, layers: [...g.layers, { id: newId, name, description: '', tags: [] }] } : g,
      ),
      presentation: {
        ...d.presentation,
        layers: { ...d.presentation.layers, [newId]: { ...lp, stackIndex: nextIdx, stackZ: maxZ + 6 } },
      },
    }))
    setActiveLayerId(newId)
    setSelection({ kind: 'layer', graphId: activeGraph.id, layerId: newId })
    setStatusMessage(`Added layer "${name}".`)
  }

  const handleDuplicateLayer = (layerId: string) => {
    if (!doc || !activeGraph) return
    const orig = activeGraph.layers.find((l) => l.id === layerId)
    if (!orig) return
    const ids = collectAllDocumentIds(doc)
    const newLayerId = makeStableId(`${orig.name}-copy`, ids, doc.pack.tombstonedIds)
    ids.add(newLayerId)
    const origPres = doc.presentation.layers[layerId] ?? getDefaultLayerPresentation(activeGraph.layers.length)
    const nodeMap = new Map<string, string>()
    const copiedNodes: GraphNode[] = []
    const newPresNodes = { ...doc.presentation.nodes }
    for (const n of activeGraph.nodes.filter((x) => x.homeLayerId === layerId)) {
      const nid = makeStableId(n.name, ids, doc.pack.tombstonedIds)
      ids.add(nid)
      nodeMap.set(n.id, nid)
      copiedNodes.push({ ...n, id: nid, homeLayerId: newLayerId })
      const np = doc.presentation.nodes[n.id] ?? { x: 0, y: 0 }
      newPresNodes[nid] = { ...np }
    }
    const copiedEdges: GraphEdge[] = []
    for (const e of activeGraph.edges) {
      const ns = nodeMap.get(e.sourceNodeId)
      const nt = nodeMap.get(e.targetNodeId)
      if (ns && nt) {
        const eid = makeStableId('edge', ids, doc.pack.tombstonedIds)
        ids.add(eid)
        copiedEdges.push({ ...e, id: eid, sourceNodeId: ns, targetNodeId: nt })
      }
    }
    commitDocEdit((d) => ({
      ...d,
      graphs: d.graphs.map((g) =>
        g.id === activeGraph.id
          ? {
              ...g,
              layers: [...g.layers, { ...orig, id: newLayerId, name: `${orig.name} Copy` }],
              nodes: [...g.nodes, ...copiedNodes],
              edges: [...g.edges, ...copiedEdges],
            }
          : g,
      ),
      presentation: {
        ...d.presentation,
        layers: {
          ...d.presentation.layers,
          [newLayerId]: { ...origPres, stackIndex: activeGraph.layers.length, stackZ: origPres.stackZ + 6 },
        },
        nodes: newPresNodes,
      },
    }))
    setActiveLayerId(newLayerId)
    setSelection({ kind: 'layer', graphId: activeGraph.id, layerId: newLayerId })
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

  const handlePlaceNodeAt = (layerId: string, x: number, y: number) => {
    if (!doc || !activeGraph) return
    const lp = doc.presentation.layers[layerId]
    if (lp?.locked) {
      setStatusMessage('Layer is locked. Unlock it to add or move nodes.')
      return
    }
    const { doc: withType, nodeTypeId } = ensureNodeType(doc)
    const newId = makeStableId('node', collectAllDocumentIds(withType), withType.pack.tombstonedIds)
    const count = activeGraph.nodes.length + 1
    const newNode: GraphNode = {
      id: newId,
      homeLayerId: layerId,
      nodeTypeId,
      name: `Node ${count}`,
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
    setSelection({ kind: 'node', graphId: activeGraph.id, nodeId: newId })
    setToolMode('select')
    setStatusMessage(`Created node "${newNode.name}" on plane.`)
  }

  const handleQuickAddNode = () => {
    if (!doc || !activeGraph) return
    const targetLayer = isolatedLayerId ?? activeLayerId ?? activeGraph.layers[0]?.id
    if (!targetLayer) {
      setStatusMessage('Add a layer first before adding nodes.')
      return
    }
    const countOnLayer = activeGraph.nodes.filter((n) => n.homeLayerId === targetLayer).length
    const x = ((countOnLayer % 5) - 2) * 3.2
    const y = (1 - Math.floor(countOnLayer / 5)) * 2.8
    handlePlaceNodeAt(targetLayer, x, y)
  }

  const handleCreateEdgeExplicit = (
    sourceNodeId: string,
    targetNodeId: string,
    edgeTypeId: string,
    sourceRefId?: string | null,
    targetRefId?: string | null,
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
    setSelection({ kind: 'edge', graphId: activeGraph.id, edgeId: newId })
    setConnectSource(null)
    setToolMode('select')
    setStatusMessage(`Connected ${canonicalEdge.sourceNodeId} → ${canonicalEdge.targetNodeId}.`)
  }

  const handleConnectPick = (nodeId: string, referenceId?: string | null) => {
    if (!doc) return
    if (!connectSource) {
      setConnectSource({ nodeId, referenceId: referenceId ?? null })
      setStatusMessage(`Connect source selected (${nodeId}). Tap target node or shortcut reference.`)
      return
    }
    const etId = connectEdgeTypeId || doc.schema.edgeTypes[0]?.id
    if (!etId) {
      setStatusMessage('Define an edge type in Schema before connecting edges.')
      setConnectSource(null)
      return
    }
    handleCreateEdgeExplicit(connectSource.nodeId, nodeId, etId, connectSource.referenceId, referenceId ?? null)
  }

  const handlePlaceReference = (canonicalNodeId: string, hostLayerId: string) => {
    if (!doc || !activeGraph) return
    const canonical = activeGraph.nodes.find((n) => n.id === canonicalNodeId)
    if (!canonical || canonical.homeLayerId === hostLayerId) {
      setStatusMessage('Shortcut references must be placed on a layer other than the node’s home layer.')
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
          { id: refId, graphId: activeGraph.id, canonicalNodeId, hostLayerId, x: homePos.x, y: homePos.y },
        ],
      },
    }))
    setSelection({ kind: 'reference', graphId: activeGraph.id, referenceId: refId })
    setStatusMessage(`Placed shortcut reference for "${canonical.name}".`)
  }

  const requestDeleteNode = async (nodeId: string) => {
    if (!doc || !activeGraph) return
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
          affectedNodeIds: [],
          affectedEdgeIds: affectedEdges,
          affectedReferenceIds: affectedRefs,
          affectedMetadataOwners: [],
          hasImpact: affectedEdges.length > 0 || affectedRefs.length > 0,
        },
      })
    }
  }

  const requestDeleteLayer = async (layerId: string) => {
    if (!doc || !activeGraph) return
    if (dirty && !isBenchmarkOverlay) await saveNow(doc)
    const altLayer = activeGraph.layers.find((l) => l.id !== layerId)?.id ?? ''
    setReassignLayerId(altLayer)
    try {
      const impact = (await graphStudioApi.analyzeImpact(activeProjectId, 'layer', layerId, activeGraph.id)) as GraphDeletionImpact
      setPendingDelete({ kind: 'layer', graphId: activeGraph.id, layerId, impact })
    } catch {
      const nodesOnLayer = activeGraph.nodes.filter((n) => n.homeLayerId === layerId).map((n) => n.id)
      setPendingDelete({
        kind: 'layer',
        graphId: activeGraph.id,
        layerId,
        impact: {
          targetKind: 'layer',
          targetId: layerId,
          affectedNodeIds: nodesOnLayer,
          affectedEdgeIds: [],
          affectedReferenceIds: [],
          affectedMetadataOwners: [],
          hasImpact: nodesOnLayer.length > 0,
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
    } else if (pendingDelete.kind === 'layer') {
      const lid = pendingDelete.layerId
      commitDocEdit((d) => {
        const nextLayerPres = { ...d.presentation.layers }
        delete nextLayerPres[lid]
        if (modeChoice === 'reassign' && reassignLayerId) {
          const removedRefs = new Set(
            d.presentation.references
              .filter(
                (r) =>
                  r.hostLayerId === lid ||
                  (r.hostLayerId === reassignLayerId && pendingDelete.impact.affectedNodeIds.includes(r.canonicalNodeId)),
              )
              .map((r) => r.id),
          )
          return {
            ...d,
            pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), lid])] },
            graphs: d.graphs.map((g) =>
              g.id === pendingDelete.graphId
                ? {
                    ...g,
                    layers: g.layers.filter((l) => l.id !== lid),
                    nodes: g.nodes.map((n) => (n.homeLayerId === lid ? { ...n, homeLayerId: reassignLayerId } : n)),
                  }
                : g,
            ),
            presentation: {
              ...d.presentation,
              layers: nextLayerPres,
              references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
              edgeAnchors: stripDeletedReferenceAnchors(d.presentation.edgeAnchors, removedRefs),
            },
          }
        }
        const doomedNodes = new Set(activeGraph.nodes.filter((n) => n.homeLayerId === lid).map((n) => n.id))
        const removedRefs = new Set(
          d.presentation.references.filter((r) => r.hostLayerId === lid || doomedNodes.has(r.canonicalNodeId)).map((r) => r.id),
        )
        const nextNodePres = { ...d.presentation.nodes }
        for (const nid of doomedNodes) delete nextNodePres[nid]
        const nextAnchors = { ...d.presentation.edgeAnchors }
        for (const e of activeGraph.edges) {
          if (doomedNodes.has(e.sourceNodeId) || doomedNodes.has(e.targetNodeId)) delete nextAnchors[e.id]
        }
        return {
          ...d,
          pack: { ...d.pack, tombstonedIds: [...new Set([...(d.pack.tombstonedIds ?? []), lid, ...doomedNodes])] },
          graphs: d.graphs.map((g) =>
            g.id === pendingDelete.graphId
              ? {
                  ...g,
                  layers: g.layers.filter((l) => l.id !== lid),
                  nodes: g.nodes.filter((n) => !doomedNodes.has(n.id)),
                  edges: g.edges.filter((e) => !doomedNodes.has(e.sourceNodeId) && !doomedNodes.has(e.targetNodeId)),
                }
              : g,
          ),
          presentation: {
            ...d.presentation,
            layers: nextLayerPres,
            nodes: nextNodePres,
            references: d.presentation.references.filter((r) => !removedRefs.has(r.id)),
            edgeAnchors: stripDeletedReferenceAnchors(nextAnchors, removedRefs),
          },
        }
      })
      if (isolatedLayerId === lid) {
        setIsolatedLayerId(null)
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
    const targetLayer = isolatedLayerId ?? activeLayerId ?? activeGraph.layers[0]?.id
    if (!targetLayer) return
    const ids = collectAllDocumentIds(doc)
    const newNodes: GraphNode[] = []
    const newPres = { ...doc.presentation.nodes }
    for (const item of clipboardNodes) {
      const nid = makeStableId(`${item.node.name}-copy`, ids, doc.pack.tombstonedIds)
      ids.add(nid)
      newNodes.push({ ...item.node, id: nid, name: `${item.node.name} Copy`, homeLayerId: targetLayer })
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
    setStatusMessage(`Pasted ${newNodes.length} node(s) onto active layer.`)
  }

  const handleSelectIssueTarget = (entityId: string | null | undefined) => {
    if (!entityId || !doc || !activeGraph) return
    if (activeGraph.nodes.some((n) => n.id === entityId)) {
      setSelection({ kind: 'node', graphId: activeGraph.id, nodeId: entityId })
    } else if (activeGraph.edges.some((e) => e.id === entityId)) {
      setSelection({ kind: 'edge', graphId: activeGraph.id, edgeId: entityId })
    } else if (activeGraph.layers.some((l) => l.id === entityId)) {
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
        <h1>Quasar Graph Studio V1</h1>
        <p>{statusMessage}</p>
      </div>
    )
  }

  const errorCount = liveValidation.issues.filter((i) => i.severity === 'error').length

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
          <div className="gs-segmented">
            <button
              type="button"
              className={mode === '3d' ? 'active' : ''}
              onClick={() => {
                setMode('3d')
                setIsolatedLayerId(null)
              }}
            >
              3D Stack
            </button>
            <button
              type="button"
              className={mode === '2d' ? 'active' : ''}
              onClick={() => {
                const target = isolatedLayerId ?? activeLayerId ?? activeGraph.layers[0]?.id ?? null
                setIsolatedLayerId(target)
                setMode('2d')
              }}
            >
              2D Layer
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
              const target = isolatedLayerId ?? activeLayerId ?? activeGraph.layers[0]?.id
              if (target) commitDocEdit((d) => applyAssistedLayerLayout(d, activeGraph.id, target))
            }}
          >
            Auto-Layout
          </button>
          <button
            type="button"
            className="gs-btn small"
            onClick={() => viewportRef.current?.focusSelection()}
          >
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
        </div>
      </header>

      {/* Secondary Display Strip */}
      <div className="gs-subbar">
        <span>{statusMessage}</span>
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
            onChange={(e) => setEdgeVisibility(e.target.value as 'all' | 'local' | 'cross-layer' | 'selected')}
          >
            <option value="all">Edges: All</option>
            <option value="local">Edges: Local Only</option>
            <option value="cross-layer">Edges: Cross-Layer Only</option>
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
                mode={mode}
                isolatedLayerId={isolatedLayerId}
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
                }}
                onSelectLayer={setActiveLayerId}
                onAddLayer={handleAddLayer}
                onDuplicateLayer={handleDuplicateLayer}
                onRequestDeleteLayer={(lid) => void requestDeleteLayer(lid)}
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
                onIsolateLayer2d={(lid) => {
                  setActiveLayerId(lid)
                  setIsolatedLayerId(lid)
                  setMode('2d')
                  setMobileSheet('none')
                }}
                onExitIsolated2d={() => {
                  setIsolatedLayerId(null)
                  setMode('3d')
                }}
                onSaveView={(name) => {
                  const pose = viewportRef.current?.getCameraPose() ?? {
                    targetX: 0,
                    targetY: 0,
                    targetZ: 0,
                    alpha: Math.PI / 2,
                    beta: Math.PI / 3,
                    radius: 26,
                  }
                  const vid = makeStableId('view', collectAllDocumentIds(doc), doc.pack.tombstonedIds)
                  const hiddenLayers = activeGraph.layers
                    .filter((l) => !(doc.presentation.layers[l.id]?.visible ?? true))
                    .map((l) => l.id)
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
                          isolatedLayerId,
                          cameraTargetX: pose.targetX,
                          cameraTargetY: pose.targetY,
                          cameraTargetZ: pose.targetZ,
                          cameraAlpha: pose.alpha,
                          cameraBeta: pose.beta,
                          cameraRadius: pose.radius,
                          hiddenLayerIds: hiddenLayers,
                          hiddenEdgeTypeIds,
                        },
                      ],
                    },
                  }))
                }}
                onApplySavedView={(vid) => {
                  const view = doc.presentation.savedViews.find((v) => v.id === vid)
                  if (!view) return
                  setMode(view.mode)
                  setIsolatedLayerId(view.isolatedLayerId ?? null)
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
                  const fixture = normalizeDocument(generateScaleFixture(nodeCount))
                  setDoc(fixture)
                  setIsBenchmarkOverlay(true)
                  setDirty(false)
                  setActiveLayerId(fixture.graphs[0].layers[0]?.id ?? null)
                  setIsolatedLayerId(null)
                  setMode('3d')
                  setSelection({ kind: 'graph', graphId: fixture.graphs[0].id })
                  setMobileSheet('none')
                  setStatusMessage(`Loaded in-memory ${nodeCount.toLocaleString()}-node benchmark fixture (${fixture.graphs[0].edges.length.toLocaleString()} edges).`)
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
            activeLayerId={activeLayerId}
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

        {/* Right Sidebar: Contextual Inspector + Validation/History/Publish */}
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
                onStartConnectFrom={(nodeId, refId) => {
                  setToolMode('connect-edge')
                  setConnectSource({ nodeId, referenceId: refId ?? null })
                  setMobileSheet('none')
                  setStatusMessage(`Tap a target node or reference to connect from ${nodeId}.`)
                }}
                onCreateEdgeExplicit={handleCreateEdgeExplicit}
                onPlaceReference={handlePlaceReference}
                onRequestDeleteNode={(nid) => void requestDeleteNode(nid)}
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
                onAssistedLayoutLayer={(lid) => commitDocEdit((d) => applyAssistedLayerLayout(d, activeGraph.id, lid))}
                onFocusSelection={() => viewportRef.current?.focusSelection()}
                onBulkUpdateNodes={(nodeIds, patch) => {
                  const idSet = new Set(nodeIds)
                  commitDocEdit((d) => ({
                    ...d,
                    graphs: d.graphs.map((g) =>
                      g.id === activeGraph.id
                        ? {
                            ...g,
                            nodes: g.nodes.map((n) =>
                              idSet.has(n.id)
                                ? {
                                    ...n,
                                    nodeTypeId: patch.nodeTypeId ?? n.nodeTypeId,
                                    homeLayerId: patch.homeLayerId ?? n.homeLayerId,
                                    tags: patch.addTag && !n.tags.includes(patch.addTag) ? [...n.tags, patch.addTag] : n.tags,
                                  }
                                : n,
                            ),
                          }
                        : g,
                    ),
                  }))
                }}
                onBulkDeleteNodes={(nodeIds) => {
                  const idSet = new Set(nodeIds)
                  if (!window.confirm(`Delete ${nodeIds.length} nodes along with their incident edges and shortcut references?`)) return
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

            {pendingDelete.kind === 'layer' && (
              <>
                <p>
                  Layer <code>{pendingDelete.layerId}</code> currently owns{' '}
                  <strong>{pendingDelete.impact.affectedNodeIds.length}</strong> canonical node(s) and{' '}
                  <strong>{pendingDelete.impact.affectedReferenceIds.length}</strong> reference(s).
                </p>
                {activeGraph.layers.length > 1 && (
                  <label className="gs-field">
                    <span className="gs-field-label">Reassign nodes to layer instead of deleting them:</span>
                    <select
                      className="gs-input"
                      value={reassignLayerId}
                      onChange={(e) => setReassignLayerId(e.target.value)}
                    >
                      {activeGraph.layers
                        .filter((l) => l.id !== pendingDelete.layerId)
                        .map((l) => (
                          <option key={l.id} value={l.id}>
                            {l.name}
                          </option>
                        ))}
                    </select>
                  </label>
                )}
                <div className="gs-row-actions">
                  {activeGraph.layers.length > 1 && reassignLayerId && (
                    <button type="button" className="gs-btn primary" onClick={() => executePendingDelete('reassign')}>
                      Reassign Nodes &amp; Delete Layer
                    </button>
                  )}
                  <button type="button" className="gs-btn danger" onClick={() => executePendingDelete('cascade')}>
                    Cascade Delete Layer &amp; Nodes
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
