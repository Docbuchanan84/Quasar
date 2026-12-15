import {
  detectCoplanarBoardOverlaps,
  detectOutOfBoundsChildBoards,
  getDefaultBoardPresentation,
  getDefaultLayerPresentation,
} from './graphCoordinates.ts'
import {
  CURRENT_GRAPH_FORMAT_VERSION,
  type GraphBoard,
  type GraphBoardPresentation,
  type GraphDefinition,
  type GraphEdge,
  type GraphEdgeLocationKind,
  type GraphEdgeType,
  type GraphLayer,
  type GraphLayerPresentation,
  type GraphNode,
  type GraphNodePresentation,
  type GraphNodeReference,
  type GraphProjectDocument,
  type GraphPropertyDefinition,
  type GraphValidationIssue,
  type GraphValidationReport,
  type JsonValue,
} from './types.ts'

export { getDefaultBoardPresentation, getDefaultLayerPresentation }

export const SUPPORTED_CSHARP_BINDINGS = new Set(['tech.prerequisite', 'tech.civilian-node'])

export function normalizeDocument(doc: GraphProjectDocument): GraphProjectDocument {
  return {
    pack: {
      ...doc.pack,
      dependencies: doc.pack.dependencies ?? [],
      tombstonedIds: doc.pack.tombstonedIds ?? [],
      metadata: doc.pack.metadata ?? undefined,
    },
    schema: {
      nodeTypes: (doc.schema?.nodeTypes ?? []).map((nt) => ({
        ...nt,
        propertyIds: nt.propertyIds ?? [],
      })),
      edgeTypes: (doc.schema?.edgeTypes ?? []).map((et) => ({
        ...et,
        allowedSourceNodeTypeIds: et.allowedSourceNodeTypeIds ?? [],
        allowedTargetNodeTypeIds: et.allowedTargetNodeTypeIds ?? [],
        propertyIds: et.propertyIds ?? [],
      })),
      propertyDefinitions: doc.schema?.propertyDefinitions ?? [],
    },
    graphs: (doc.graphs ?? []).map((g) => ({
      ...g,
      tags: g.tags ?? [],
      layers: (g.layers ?? []).map((l) => ({ ...l, tags: l.tags ?? [] })),
      boards: (g.boards ?? []).map((b) => ({
        ...b,
        parentBoardId: b.parentBoardId ?? null,
        tags: b.tags ?? [],
      })),
      nodes: (g.nodes ?? []).map((n) => ({ ...n, tags: n.tags ?? [], sources: n.sources ?? [] })),
      edges: g.edges ?? [],
    })),
    presentation: {
      layers: doc.presentation?.layers ?? {},
      boards: doc.presentation?.boards ?? {},
      nodes: doc.presentation?.nodes ?? {},
      references: doc.presentation?.references ?? [],
      edgeAnchors: doc.presentation?.edgeAnchors ?? {},
      savedViews: (doc.presentation?.savedViews ?? []).map((v) => ({
        ...v,
        isolatedLayerId: v.isolatedLayerId ?? null,
        isolatedBoardId: v.isolatedBoardId ?? null,
        hiddenLayerIds: v.hiddenLayerIds ?? [],
        hiddenBoardIds: v.hiddenBoardIds ?? [],
        hiddenEdgeTypeIds: v.hiddenEdgeTypeIds ?? [],
      })),
    },
    extensions: doc.extensions ?? undefined,
  }
}

export function classifyEdgeLocation(graph: GraphDefinition, edge: GraphEdge): GraphEdgeLocationKind {
  const src = graph.nodes.find((n) => n.id === edge.sourceNodeId)
  const dst = graph.nodes.find((n) => n.id === edge.targetNodeId)
  if (!src || !dst) return 'intra-board'
  if (src.homeBoardId === dst.homeBoardId) return 'intra-board'
  const srcBoard = graph.boards.find((b) => b.id === src.homeBoardId)
  const dstBoard = graph.boards.find((b) => b.id === dst.homeBoardId)
  if (srcBoard && dstBoard && srcBoard.layerId === dstBoard.layerId) {
    return 'same-layer-cross-board'
  }
  return 'cross-layer'
}

export function isCrossBoardEdge(graph: GraphDefinition, edge: GraphEdge): boolean {
  return classifyEdgeLocation(graph, edge) !== 'intra-board'
}

export function isCrossLayerEdge(graph: GraphDefinition, edge: GraphEdge): boolean {
  return classifyEdgeLocation(graph, edge) === 'cross-layer'
}

export function formatEdgeLocationLabel(location: GraphEdgeLocationKind): string {
  if (location === 'intra-board') return 'Intra-Board'
  if (location === 'same-layer-cross-board') return 'Sibling Board'
  return 'Cross-Layer'
}

export function isBoardEffectivelyLocked(
  doc: GraphProjectDocument,
  graph: GraphDefinition,
  boardId: string,
): boolean {
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
  const board = boardById.get(boardId)
  if (!board) return false
  if (doc.presentation.layers[board.layerId]?.locked) return true
  const visited = new Set<string>()
  let cursor: string | null | undefined = boardId
  while (cursor && !visited.has(cursor)) {
    visited.add(cursor)
    if (doc.presentation.boards[cursor]?.locked) return true
    cursor = boardById.get(cursor)?.parentBoardId
  }
  return false
}

export function isBoardEffectivelyVisible(
  doc: GraphProjectDocument,
  graph: GraphDefinition,
  boardId: string,
): boolean {
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
  const board = boardById.get(boardId)
  if (!board) return false
  if (!(doc.presentation.layers[board.layerId]?.visible ?? true)) return false
  const visited = new Set<string>()
  let cursor: string | null | undefined = boardId
  while (cursor && !visited.has(cursor)) {
    visited.add(cursor)
    if (!(doc.presentation.boards[cursor]?.visible ?? true)) return false
    cursor = boardById.get(cursor)?.parentBoardId
  }
  return true
}

export function isLayerEffectivelyLocked(
  doc: GraphProjectDocument,
  graph: GraphDefinition,
  layerId: string,
): boolean {
  if (doc.presentation.layers[layerId]?.locked) return true
  return graph.boards.some((b) => b.layerId === layerId && doc.presentation.boards[b.id]?.locked)
}

export function makeStableId(prefix: string, usedIds: ReadonlySet<string>, tombstones: readonly string[] = []): string {
  const blocked = new Set([...usedIds, ...tombstones])
  const slug =
    prefix
      .trim()
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '') || 'item'
  let n = 1
  let candidate = `${slug}-${n}`
  while (blocked.has(candidate)) {
    n += 1
    candidate = `${slug}-${n}`
  }
  return candidate
}

export function collectAllDocumentIds(doc: GraphProjectDocument): Set<string> {
  const ids = new Set<string>()
  ids.add(doc.pack.projectId)
  for (const nt of doc.schema.nodeTypes) ids.add(nt.id)
  for (const et of doc.schema.edgeTypes) ids.add(et.id)
  for (const p of doc.schema.propertyDefinitions) ids.add(p.id)
  for (const g of doc.graphs) {
    ids.add(g.id)
    for (const l of g.layers) ids.add(l.id)
    for (const b of g.boards) ids.add(b.id)
    for (const n of g.nodes) ids.add(n.id)
    for (const e of g.edges) ids.add(e.id)
  }
  for (const r of doc.presentation.references) ids.add(r.id)
  for (const v of doc.presentation.savedViews) ids.add(v.id)
  return ids
}

export function canonicalizeUndirectedEdge(edge: GraphEdge, edgeType: GraphEdgeType | undefined): GraphEdge {
  if (edgeType?.directionality === 'undirected' && edge.sourceNodeId > edge.targetNodeId) {
    return {
      ...edge,
      sourceNodeId: edge.targetNodeId,
      targetNodeId: edge.sourceNodeId,
    }
  }
  return edge
}

/**
 * Instant client-side validator mirroring C# GraphStudioValidator V2 rules for immediate authoring
 * feedback. Server-side C# validation remains authoritative for saves and publication gates.
 */
export function validateGraphDocument(
  rawDoc: GraphProjectDocument,
  forActiveSimulationPublication = false,
): GraphValidationReport {
  const doc = normalizeDocument(rawDoc)
  const issues: GraphValidationIssue[] = []
  const tombstones = new Set(doc.pack.tombstonedIds ?? [])

  const err = (code: string, message: string, graphId?: string, entityId?: string, propertyId?: string) =>
    issues.push({ severity: 'error', code, message, graphId: graphId ?? null, entityId: entityId ?? null, propertyId: propertyId ?? null })
  const warn = (code: string, message: string, graphId?: string, entityId?: string, propertyId?: string) =>
    issues.push({ severity: 'warning', code, message, graphId: graphId ?? null, entityId: entityId ?? null, propertyId: propertyId ?? null })

  if (doc.pack.formatVersion !== CURRENT_GRAPH_FORMAT_VERSION) {
    err('unsupported-format-version', `Unsupported formatVersion ${doc.pack.formatVersion}. Expected ${CURRENT_GRAPH_FORMAT_VERSION}.`)
  }
  if (!doc.pack.projectId.trim()) err('missing-project-id', 'Project ID is required.')
  if (!doc.pack.name.trim()) err('missing-project-name', 'Project name is required.')
  if (!doc.pack.namespace.trim()) err('missing-namespace', 'Pack namespace is required.')

  const propDefs = new Map<string, GraphPropertyDefinition>()
  for (const p of doc.schema.propertyDefinitions) {
    if (!p.id.trim()) {
      err('missing-property-id', 'Property definition is missing an ID.')
      continue
    }
    if (propDefs.has(p.id)) err('duplicate-property-id', `Duplicate property ID '${p.id}'.`, undefined, p.id)
    if (tombstones.has(p.id)) err('tombstoned-id-reused', `Property ID '${p.id}' is tombstoned.`, undefined, p.id)
    if (p.valueType === 'enum' && (!p.constraints?.allowedValues || p.constraints.allowedValues.length === 0)) {
      err('enum-missing-values', `Enum property '${p.id}' must declare allowedValues.`, undefined, p.id)
    }
    if (p.constraints?.pattern) {
      try {
        new RegExp(p.constraints.pattern)
      } catch {
        err('invalid-property-pattern', `Property '${p.id}' has an invalid regular expression.`, undefined, p.id)
      }
    }
    propDefs.set(p.id, p)
  }

  const nodeTypes = new Map(doc.schema.nodeTypes.map((nt) => [nt.id, nt]))
  const edgeTypes = new Map(doc.schema.edgeTypes.map((et) => [et.id, et]))

  for (const et of doc.schema.edgeTypes) {
    if (et.participatesInProgression && et.allowCycles) {
      err('progression-cannot-allow-cycles', `Edge type '${et.id}' participates in progression and cannot allow cycles.`, undefined, et.id)
    }
    if (et.participatesInProgression && et.directionality === 'undirected') {
      err('progression-must-be-directed', `Edge type '${et.id}' participates in progression and must be directed.`, undefined, et.id)
    }
    if (
      et.behaviorBinding.kind === 'supported-csharp' &&
      et.behaviorBinding.bindingKey === 'tech.prerequisite' &&
      (et.directionality !== 'directed' || !et.participatesInProgression || et.allowCycles)
    ) {
      err('invalid-prerequisite-binding-semantics', `Edge type '${et.id}' bound to tech.prerequisite must be directed and acyclic.`, undefined, et.id)
    }
  }

  const allGraphs = new Map<string, GraphDefinition>()
  const allLayerMaps = new Map<string, Map<string, GraphLayer>>()
  const allBoardMaps = new Map<string, Map<string, GraphBoard>>()
  const allNodeMaps = new Map<string, Map<string, GraphNode>>()
  const allEdgeMaps = new Map<string, Map<string, GraphEdge>>()

  for (const graph of doc.graphs) {
    allGraphs.set(graph.id, graph)
    const layerMap = new Map<string, GraphLayer>()
    for (const l of graph.layers) {
      if (!l.id.trim()) {
        err('missing-layer-id', `Graph '${graph.id}' contains a layer without an ID.`, graph.id)
        continue
      }
      if (layerMap.has(l.id)) err('duplicate-layer-id', `Duplicate layer ID '${l.id}'.`, graph.id, l.id)
      if (tombstones.has(l.id)) err('tombstoned-id-reused', `Layer ID '${l.id}' is tombstoned.`, graph.id, l.id)
      if (!l.name.trim()) err('missing-layer-name', `Layer '${l.id}' must have a name.`, graph.id, l.id)
      layerMap.set(l.id, l)
    }
    allLayerMaps.set(graph.id, layerMap)

    const boardMap = new Map<string, GraphBoard>()
    const boardsPerLayer = new Map<string, number>()
    for (const b of graph.boards) {
      if (!b.id.trim()) {
        err('missing-board-id', `Graph '${graph.id}' contains a board without an ID.`, graph.id)
        continue
      }
      if (boardMap.has(b.id)) err('duplicate-board-id', `Duplicate board ID '${b.id}'.`, graph.id, b.id)
      if (layerMap.has(b.id)) err('duplicate-entity-id', `Board ID '${b.id}' collides with a layer ID.`, graph.id, b.id)
      if (tombstones.has(b.id)) err('tombstoned-id-reused', `Board ID '${b.id}' is tombstoned.`, graph.id, b.id)
      if (!b.name.trim()) err('missing-board-name', `Board '${b.id}' must have a name.`, graph.id, b.id)
      if (!b.layerId || !layerMap.has(b.layerId)) {
        err('dangling-board-layer', `Board '${b.id}' references missing parent layer '${b.layerId}'.`, graph.id, b.id)
      } else {
        boardsPerLayer.set(b.layerId, (boardsPerLayer.get(b.layerId) ?? 0) + 1)
      }
      boardMap.set(b.id, b)
    }
    allBoardMaps.set(graph.id, boardMap)

    const childBoardsPerBoard = new Map<string, number>()
    for (const b of graph.boards) {
      if (!b.parentBoardId) continue
      if (b.parentBoardId === b.id) {
        err('self-parent-board', `Board '${b.name}' (${b.id}) cannot be nested inside itself.`, graph.id, b.id)
        continue
      }
      const parent = boardMap.get(b.parentBoardId)
      if (!parent) {
        err('dangling-parent-board', `Board '${b.name}' (${b.id}) references missing parent board '${b.parentBoardId}'.`, graph.id, b.id)
        continue
      }
      if (parent.layerId !== b.layerId) {
        err('cross-layer-parent-board', `Board '${b.name}' (${b.id}) cannot nest inside board '${parent.name}' on another layer.`, graph.id, b.id)
        continue
      }
      const visited = new Set<string>([b.id])
      let cur: string | null | undefined = b.parentBoardId
      let cyclic = false
      while (cur && boardMap.has(cur)) {
        if (visited.has(cur)) {
          cyclic = true
          break
        }
        visited.add(cur)
        cur = boardMap.get(cur)?.parentBoardId
      }
      if (cyclic) {
        err('parent-board-cycle', `Board '${b.name}' (${b.id}) participates in a circular parent-board nesting cycle.`, graph.id, b.id)
        continue
      }
      childBoardsPerBoard.set(parent.id, (childBoardsPerBoard.get(parent.id) ?? 0) + 1)
    }

    const nodeMap = new Map<string, GraphNode>()
    const nodesPerBoard = new Map<string, number>()
    for (const n of graph.nodes) {
      if (!n.id.trim()) {
        err('missing-node-id', `Graph '${graph.id}' contains a node without an ID.`, graph.id)
        continue
      }
      if (nodeMap.has(n.id)) err('duplicate-node-id', `Duplicate node ID '${n.id}'.`, graph.id, n.id)
      if (tombstones.has(n.id)) err('tombstoned-id-reused', `Node ID '${n.id}' is tombstoned.`, graph.id, n.id)
      if (!n.homeBoardId || !boardMap.has(n.homeBoardId)) {
        err('dangling-home-board', `Node '${n.id}' references missing home board '${n.homeBoardId}'.`, graph.id, n.id)
      } else {
        nodesPerBoard.set(n.homeBoardId, (nodesPerBoard.get(n.homeBoardId) ?? 0) + 1)
      }
      const nt = nodeTypes.get(n.nodeTypeId)
      if (!nt) err('dangling-node-type', `Node '${n.id}' uses unknown node type '${n.nodeTypeId}'.`, graph.id, n.id)
      else if (nt.behaviorBinding?.kind === 'future-unimplemented') {
        if (forActiveSimulationPublication) err('future-binding-blocked', `Node '${n.id}' uses future unimplemented binding.`, graph.id, n.id)
        else warn('future-binding-review', `Node '${n.id}' uses future binding (requires developer review).`, graph.id, n.id)
      }
      nodeMap.set(n.id, n)
    }
    allNodeMaps.set(graph.id, nodeMap)

    for (const l of graph.layers) {
      validateEntityMetadata(l.metadata ?? undefined, 'layer', null, propDefs, nodeMap, graph.id, l.id, err, warn)
      if ((boardsPerLayer.get(l.id) ?? 0) === 0) {
        warn('empty-layer', `Layer '${l.name}' (${l.id}) has no boards.`, graph.id, l.id)
      }
    }
    for (const b of graph.boards) {
      validateEntityMetadata(b.metadata ?? undefined, 'board', null, propDefs, nodeMap, graph.id, b.id, err, warn)
      if ((nodesPerBoard.get(b.id) ?? 0) === 0 && (childBoardsPerBoard.get(b.id) ?? 0) === 0) {
        warn('empty-board', `Board '${b.name}' (${b.id}) has no canonical nodes or child boards.`, graph.id, b.id)
      }
    }
    for (const n of graph.nodes) {
      const nt = nodeTypes.get(n.nodeTypeId)
      validateEntityMetadata(n.metadata ?? undefined, 'node', nt?.propertyIds ?? [], propDefs, nodeMap, graph.id, n.id, err, warn)
    }

    const edgeMap = new Map<string, GraphEdge>()
    for (const e of graph.edges) {
      if (edgeMap.has(e.id)) err('duplicate-edge-id', `Duplicate edge ID '${e.id}'.`, graph.id, e.id)
      edgeMap.set(e.id, e)
      if (tombstones.has(e.id)) err('tombstoned-id-reused', `Edge ID '${e.id}' is tombstoned.`, graph.id, e.id)

      const src = nodeMap.get(e.sourceNodeId)
      const dst = nodeMap.get(e.targetNodeId)
      if (!src) err('dangling-edge-source', `Edge '${e.id}' source '${e.sourceNodeId}' does not exist.`, graph.id, e.id)
      if (!dst) err('dangling-edge-target', `Edge '${e.id}' target '${e.targetNodeId}' does not exist.`, graph.id, e.id)

      const et = edgeTypes.get(e.edgeTypeId)
      if (!et) {
        err('dangling-edge-type', `Edge '${e.id}' references unknown edge type '${e.edgeTypeId}'.`, graph.id, e.id)
        continue
      }

      if (et.behaviorBinding.kind === 'future-unimplemented') {
        if (forActiveSimulationPublication) err('future-binding-blocked', `Edge '${e.id}' uses future unimplemented binding.`, graph.id, e.id)
        else warn('future-binding-review', `Edge '${e.id}' uses future binding (requires developer review).`, graph.id, e.id)
      }

      if (src && dst) {
        if (src.id === dst.id && (et.participatesInProgression || !et.allowCycles)) {
          err('invalid-self-loop', `Edge '${e.id}' creates a disallowed self-loop on '${src.id}'.`, graph.id, e.id)
        }
        const crossBoard = src.homeBoardId !== dst.homeBoardId
        if (et.scope === 'same-board-only' && crossBoard) {
          err('edge-scope-violation', `Edge '${e.id}' (${et.name}) is same-board-only but connects different boards.`, graph.id, e.id)
        } else if (et.scope === 'cross-board-only' && !crossBoard) {
          err('edge-scope-violation', `Edge '${e.id}' (${et.name}) is cross-board-only but stays within one board.`, graph.id, e.id)
        }
        const allowedSrc = et.allowedSourceNodeTypeIds
        const allowedDst = et.allowedTargetNodeTypeIds
        if (allowedSrc.length > 0 || allowedDst.length > 0) {
          const okForward =
            (allowedSrc.length === 0 || allowedSrc.includes(src.nodeTypeId)) &&
            (allowedDst.length === 0 || allowedDst.includes(dst.nodeTypeId))
          const okReverse =
            et.directionality === 'undirected' &&
            (allowedSrc.length === 0 || allowedSrc.includes(dst.nodeTypeId)) &&
            (allowedDst.length === 0 || allowedDst.includes(src.nodeTypeId))
          if (!okForward && !okReverse) {
            err('incompatible-edge-endpoint-types', `Edge '${e.id}' (${et.name}) forbids '${src.nodeTypeId}' -> '${dst.nodeTypeId}'.`, graph.id, e.id)
          }
        }
      }
      validateEntityMetadata(e.metadata ?? undefined, 'edge', et.propertyIds, propDefs, nodeMap, graph.id, e.id, err, warn)
    }
    allEdgeMaps.set(graph.id, edgeMap)

    // Progression DAG cycle detection across full canonical graph
    const progEdges = graph.edges.filter((e) => edgeTypes.get(e.edgeTypeId)?.participatesInProgression)
    findDirectedCycles(graph.id, nodeMap, progEdges, 'progression-cycle', 'Progression dependency cycle detected', err)

    const strictNonProg = graph.edges.filter((e) => {
      const et = edgeTypes.get(e.edgeTypeId)
      return et && !et.participatesInProgression && !et.allowCycles && et.directionality === 'directed'
    })
    findDirectedCycles(graph.id, nodeMap, strictNonProg, 'disallowed-edge-cycle', 'Disallowed directed cycle detected', err)

    // Coplanar board overlaps (warning only; ancestor/descendant pairs are valid nesting)
    for (const pair of detectCoplanarBoardOverlaps(graph, doc.presentation)) {
      const a = boardMap.get(pair.boardAId)
      const b = boardMap.get(pair.boardBId)
      warn(
        'board-overlap',
        `Board '${a?.name ?? pair.boardAId}' overlaps coplanar sibling '${b?.name ?? pair.boardBId}'.`,
        graph.id,
        pair.boardAId,
      )
    }
    for (const oob of detectOutOfBoundsChildBoards(graph, doc.presentation)) {
      const child = boardMap.get(oob.boardId)
      const parent = boardMap.get(oob.parentBoardId)
      warn(
        'child-board-out-of-bounds',
        `Nested board '${child?.name ?? oob.boardId}' extends outside parent board '${parent?.name ?? oob.parentBoardId}'.`,
        graph.id,
        oob.boardId,
      )
    }
  }

  // Presentation validation (references, anchors, layer/board/node coordinates, saved views)
  const refMap = new Map<string, GraphNodeReference>()
  for (const ref of doc.presentation.references) {
    if (!ref.id.trim()) {
      err('missing-reference-id', 'Reference is missing an ID.')
      continue
    }
    if (refMap.has(ref.id)) err('duplicate-reference-id', `Duplicate reference ID '${ref.id}'.`, ref.graphId, ref.id)
    if (tombstones.has(ref.id)) err('tombstoned-id-reused', `Reference ID '${ref.id}' is tombstoned.`, ref.graphId, ref.id)
    refMap.set(ref.id, ref)

    const boardMap = allBoardMaps.get(ref.graphId)
    const nodeMap = allNodeMaps.get(ref.graphId)
    if (!boardMap || !nodeMap) {
      err('dangling-reference-graph', `Reference '${ref.id}' targets missing graph '${ref.graphId}'.`, ref.graphId, ref.id)
      continue
    }
    if (!boardMap.has(ref.hostBoardId)) {
      err('dangling-reference-board', `Reference '${ref.id}' points to missing host board '${ref.hostBoardId}'.`, ref.graphId, ref.id)
    }
    const canonical = nodeMap.get(ref.canonicalNodeId)
    if (!canonical) {
      err('dangling-reference-node', `Reference '${ref.id}' points to missing canonical node '${ref.canonicalNodeId}'.`, ref.graphId, ref.id)
    } else if (canonical.homeBoardId === ref.hostBoardId) {
      err('reference-on-home-board', `Reference '${ref.id}' places '${canonical.id}' onto its own home board.`, ref.graphId, ref.id)
    }
    if (!Number.isFinite(ref.x) || !Number.isFinite(ref.y)) {
      err('invalid-reference-coordinates', `Reference '${ref.id}' has non-finite coordinates.`, ref.graphId, ref.id)
    }
  }

  for (const [edgeId, anchor] of Object.entries(doc.presentation.edgeAnchors)) {
    let foundEdge: GraphEdge | undefined
    let owningGraphId: string | undefined
    for (const [gid, em] of allEdgeMaps.entries()) {
      const e = em.get(edgeId)
      if (e) {
        foundEdge = e
        owningGraphId = gid
        break
      }
    }
    if (!foundEdge) {
      err('dangling-edge-anchor', `Edge anchor references missing edge '${edgeId}'.`, undefined, edgeId)
      continue
    }
    const isUndirected = edgeTypes.get(foundEdge.edgeTypeId)?.directionality === 'undirected'
    if (anchor.sourceReferenceId) {
      const sr = refMap.get(anchor.sourceReferenceId)
      if (!sr) err('dangling-anchor-reference', `Edge anchor '${edgeId}' references missing source ref '${anchor.sourceReferenceId}'.`, owningGraphId, edgeId)
      else if (sr.canonicalNodeId !== foundEdge.sourceNodeId && !(isUndirected && sr.canonicalNodeId === foundEdge.targetNodeId)) {
        err('mismatched-anchor-reference', `Edge anchor source ref '${anchor.sourceReferenceId}' does not match edge source.`, owningGraphId, edgeId)
      }
    }
    if (anchor.targetReferenceId) {
      const tr = refMap.get(anchor.targetReferenceId)
      if (!tr) err('dangling-anchor-reference', `Edge anchor '${edgeId}' references missing target ref '${anchor.targetReferenceId}'.`, owningGraphId, edgeId)
      else if (tr.canonicalNodeId !== foundEdge.targetNodeId && !(isUndirected && tr.canonicalNodeId === foundEdge.sourceNodeId)) {
        err('mismatched-anchor-reference', `Edge anchor target ref '${anchor.targetReferenceId}' does not match edge target.`, owningGraphId, edgeId)
      }
    }
  }

  for (const [lid, lp] of Object.entries(doc.presentation.layers)) {
    if (!Number.isFinite(lp.stackZ)) {
      err('invalid-layer-presentation', `Layer presentation '${lid}' has non-finite stackZ.`, undefined, lid)
    }
  }
  for (const [bid, bp] of Object.entries(doc.presentation.boards)) {
    if (
      !Number.isFinite(bp.originX) ||
      !Number.isFinite(bp.originY) ||
      !Number.isFinite(bp.width) ||
      !Number.isFinite(bp.height) ||
      bp.width <= 0 ||
      bp.height <= 0 ||
      !Number.isFinite(bp.opacity) ||
      bp.opacity < 0 ||
      bp.opacity > 1
    ) {
      err('invalid-board-presentation', `Board presentation '${bid}' has invalid origin, dimensions, or opacity.`, undefined, bid)
    }
  }
  for (const [nid, np] of Object.entries(doc.presentation.nodes)) {
    if (!Number.isFinite(np.x) || !Number.isFinite(np.y)) {
      err('invalid-node-presentation', `Node presentation '${nid}' has non-finite coordinates.`, undefined, nid)
    }
  }

  const savedViewIds = new Set<string>()
  for (const sv of doc.presentation.savedViews) {
    if (savedViewIds.has(sv.id)) err('duplicate-saved-view-id', `Duplicate saved view ID '${sv.id}'.`, sv.graphId, sv.id)
    savedViewIds.add(sv.id)
    if (tombstones.has(sv.id)) err('tombstoned-id-reused', `Saved view ID '${sv.id}' is tombstoned.`, sv.graphId, sv.id)
    if (!allGraphs.has(sv.graphId)) {
      err('dangling-saved-view-graph', `Saved view '${sv.id}' references missing graph '${sv.graphId}'.`, sv.graphId, sv.id)
    }
  }

  const hasErrors = issues.some((i) => i.severity === 'error')
  const hasWarnings = issues.some((i) => i.severity === 'warning')
  const requiresDeveloperReview = issues.some((i) => i.code === 'future-binding-review' || i.code === 'future-binding-blocked')
  return { issues, hasErrors, hasWarnings, isValidForDraft: !hasErrors, requiresDeveloperReview }
}

function validateEntityMetadata(
  metadata: Record<string, JsonValue> | undefined,
  targetKind: string,
  attachedProps: readonly string[] | null,
  propDefs: Map<string, GraphPropertyDefinition>,
  nodeMap: Map<string, GraphNode>,
  graphId: string,
  entityId: string,
  err: (code: string, msg: string, g?: string, e?: string, p?: string) => void,
  warn: (code: string, msg: string, g?: string, e?: string, p?: string) => void,
) {
  const reqDefs =
    attachedProps !== null
      ? attachedProps.map((pid) => propDefs.get(pid)).filter((d): d is GraphPropertyDefinition => Boolean(d && d.required))
      : [...propDefs.values()].filter((d) => d.targetKind === targetKind && d.required)

  for (const def of reqDefs) {
    const hasVal = metadata && metadata[def.id] !== undefined && metadata[def.id] !== null
    const hasDef = def.defaultValue !== undefined && def.defaultValue !== null
    if (!hasVal && !hasDef) {
      err('missing-required-property', `Entity '${entityId}' is missing required property '${def.name}'.`, graphId, entityId, def.id)
    }
  }
  if (!metadata) return
  for (const [key, val] of Object.entries(metadata)) {
    const def = propDefs.get(key)
    if (!def || def.targetKind !== targetKind) {
      warn('unknown-metadata-property', `Entity '${entityId}' has preserved unknown metadata '${key}'.`, graphId, entityId, key)
      continue
    }
    if (val === null || val === undefined) continue
    validatePropVal(def, val, nodeMap, graphId, entityId, err)
  }
}

function validatePropVal(
  def: GraphPropertyDefinition,
  val: JsonValue,
  nodeMap: Map<string, GraphNode>,
  graphId: string,
  entityId: string,
  err: (code: string, msg: string, g?: string, e?: string, p?: string) => void,
) {
  const c = def.constraints
  switch (def.valueType) {
    case 'text':
      if (typeof val !== 'string') err('invalid-property-type', `Property '${def.id}' must be text.`, graphId, entityId, def.id)
      else if (c?.pattern) {
        try {
          if (!new RegExp(c.pattern).test(val)) {
            err('property-constraint-violation', `Property '${def.id}' does not match '${c.pattern}'.`, graphId, entityId, def.id)
          }
        } catch {
          // Reported at schema level
        }
      }
      break
    case 'integer':
      if (typeof val !== 'number' || !Number.isInteger(val)) err('invalid-property-type', `Property '${def.id}' must be an integer.`, graphId, entityId, def.id)
      else {
        if (c?.min != null && val < c.min) err('property-constraint-violation', `Property '${def.id}' below min ${c.min}.`, graphId, entityId, def.id)
        if (c?.max != null && val > c.max) err('property-constraint-violation', `Property '${def.id}' above max ${c.max}.`, graphId, entityId, def.id)
      }
      break
    case 'decimal':
      if (typeof val !== 'number' || !Number.isFinite(val)) err('invalid-property-type', `Property '${def.id}' must be a decimal.`, graphId, entityId, def.id)
      else {
        if (c?.min != null && val < c.min) err('property-constraint-violation', `Property '${def.id}' below min ${c.min}.`, graphId, entityId, def.id)
        if (c?.max != null && val > c.max) err('property-constraint-violation', `Property '${def.id}' above max ${c.max}.`, graphId, entityId, def.id)
      }
      break
    case 'boolean':
      if (typeof val !== 'boolean') err('invalid-property-type', `Property '${def.id}' must be boolean.`, graphId, entityId, def.id)
      break
    case 'enum':
      if (typeof val !== 'string' || (c?.allowedValues?.length && !c.allowedValues.includes(val))) {
        err('invalid-enum-value', `Enum property '${def.id}' has disallowed value.`, graphId, entityId, def.id)
      }
      break
    case 'reference':
      if (typeof val !== 'string' || !nodeMap.has(val)) {
        err('dangling-metadata-reference', `Reference property '${def.id}' points to missing node '${String(val)}'.`, graphId, entityId, def.id)
      }
      break
    case 'range':
      if (!val || typeof val !== 'object' || Array.isArray(val) || typeof val.min !== 'number' || typeof val.max !== 'number') {
        err('invalid-property-type', `Range property '${def.id}' must have numeric min and max.`, graphId, entityId, def.id)
      } else if (val.min > val.max) {
        err('invalid-range-order', `Range property '${def.id}' has min > max.`, graphId, entityId, def.id)
      }
      break
    case 'list':
      if (!Array.isArray(val)) err('invalid-property-type', `List property '${def.id}' must be an array.`, graphId, entityId, def.id)
      break
  }
}

function findDirectedCycles(
  graphId: string,
  nodeMap: Map<string, GraphNode>,
  edges: readonly GraphEdge[],
  code: string,
  prefix: string,
  err: (code: string, msg: string, g?: string, e?: string) => void,
) {
  const adj = new Map<string, string[]>()
  for (const e of edges) {
    if (!nodeMap.has(e.sourceNodeId) || !nodeMap.has(e.targetNodeId)) continue
    let list = adj.get(e.sourceNodeId)
    if (!list) {
      list = []
      adj.set(e.sourceNodeId, list)
    }
    list.push(e.targetNodeId)
  }

  const state = new Map<string, number>()
  const stack: string[] = []
  const reported = new Set<string>()

  const dfs = (id: string) => {
    state.set(id, 1)
    stack.push(id)
    for (const next of adj.get(id) ?? []) {
      const st = state.get(next) ?? 0
      if (st === 0) dfs(next)
      else if (st === 1) {
        const start = stack.indexOf(next)
        const path = [...stack.slice(start), next].join(' -> ')
        if (!reported.has(path)) {
          reported.add(path)
          err(code, `${prefix}: ${path}.`, graphId, next)
        }
      }
    }
    stack.pop()
    state.set(id, 2)
  }

  for (const id of [...nodeMap.keys()].sort()) {
    if ((state.get(id) ?? 0) === 0) dfs(id)
  }
}

/**
 * Assisted 2D topological tier layout for a single board. Keeps nodes board-local and grows the
 * board's width/height if needed without moving any sibling boards.
 */
export function applyAssistedBoardLayout(
  doc: GraphProjectDocument,
  graphId: string,
  boardId: string,
): GraphProjectDocument {
  const graph = doc.graphs.find((g) => g.id === graphId)
  if (!graph) return doc
  if (isBoardEffectivelyLocked(doc, graph, boardId)) return doc

  const boardNodes = graph.nodes.filter((n) => n.homeBoardId === boardId)
  if (boardNodes.length === 0) return doc
  const boardNodeIds = new Set(boardNodes.map((n) => n.id))

  const progTypes = new Set(doc.schema.edgeTypes.filter((et) => et.participatesInProgression).map((et) => et.id))
  const incoming = new Map<string, string[]>()
  const outgoing = new Map<string, string[]>()
  for (const id of boardNodeIds) {
    incoming.set(id, [])
    outgoing.set(id, [])
  }

  for (const e of graph.edges) {
    if (boardNodeIds.has(e.sourceNodeId) && boardNodeIds.has(e.targetNodeId)) {
      if (progTypes.size === 0 || progTypes.has(e.edgeTypeId)) {
        outgoing.get(e.sourceNodeId)!.push(e.targetNodeId)
        incoming.get(e.targetNodeId)!.push(e.sourceNodeId)
      }
    }
  }

  const inDegree = new Map<string, number>()
  const depth = new Map<string, number>()
  const queue: string[] = []
  for (const n of boardNodes) {
    const deg = incoming.get(n.id)!.length
    inDegree.set(n.id, deg)
    depth.set(n.id, 0)
    if (deg === 0) queue.push(n.id)
  }

  let head = 0
  while (head < queue.length) {
    const curr = queue[head++]
    const d = depth.get(curr) ?? 0
    for (const next of outgoing.get(curr) ?? []) {
      depth.set(next, Math.max(depth.get(next) ?? 0, d + 1))
      const rem = (inDegree.get(next) ?? 1) - 1
      inDegree.set(next, rem)
      if (rem === 0) queue.push(next)
    }
  }

  const columns = new Map<number, GraphNode[]>()
  for (const n of boardNodes) {
    const col = depth.get(n.id) ?? 0
    let list = columns.get(col)
    if (!list) {
      list = []
      columns.set(col, list)
    }
    list.push(n)
  }

  const sortedCols = [...columns.keys()].sort((a, b) => a - b)
  const colSpacing = 5.4
  const rowSpacing = 3.2
  const updatedNodes: Record<string, GraphNodePresentation> = { ...doc.presentation.nodes }

  const maxCols = Math.max(1, sortedCols.length)
  let maxRows = 1
  for (let cIdx = 0; cIdx < sortedCols.length; cIdx++) {
    const colNodes = columns.get(sortedCols[cIdx])!.sort((a, b) => a.name.localeCompare(b.name))
    maxRows = Math.max(maxRows, colNodes.length)
    const x = (cIdx - (sortedCols.length - 1) / 2) * colSpacing
    for (let rIdx = 0; rIdx < colNodes.length; rIdx++) {
      const y = ((colNodes.length - 1) / 2 - rIdx) * rowSpacing
      const prev = updatedNodes[colNodes[rIdx].id]
      updatedNodes[colNodes[rIdx].id] = {
        ...prev,
        x: Math.round(x * 100) / 100,
        y: Math.round(y * 100) / 100,
      }
    }
  }

  const boardPres = doc.presentation.boards[boardId] ?? getDefaultBoardPresentation(0)
  const updatedBoardPres: GraphBoardPresentation = {
    ...boardPres,
    width: Math.max(boardPres.width, maxCols * colSpacing + 6),
    height: Math.max(boardPres.height, maxRows * rowSpacing + 5),
  }

  return {
    ...doc,
    presentation: {
      ...doc.presentation,
      boards: { ...doc.presentation.boards, [boardId]: updatedBoardPres },
      nodes: updatedNodes,
    },
  }
}

/**
 * Generates deterministic representative multi-board layer-cake scale fixtures (100, 1,000, 10,000 nodes)
 * across multiple layers with multiple non-overlapping coplanar boards per layer, intra-board,
 * same-layer sibling-board, and cross-elevation edges plus shortcut references.
 */
export function generateScaleFixture(nodeCount: number, layerCount = 3, boardsPerLayer = 3): GraphProjectDocument {
  const safeNodes = Math.max(1, Math.floor(nodeCount))
  const safeLayers = Math.max(1, Math.min(10, Math.floor(layerCount)))
  const safeBoardsPerLayer = Math.max(1, Math.min(6, Math.floor(boardsPerLayer)))
  const totalBoards = safeLayers * safeBoardsPerLayer
  const graphId = `scale-${safeNodes}`

  const layers: GraphLayer[] = []
  const boards: GraphBoard[] = []
  const layerPres: Record<string, GraphLayerPresentation> = {}
  const boardPres: Record<string, GraphBoardPresentation> = {}
  const nodes: GraphNode[] = []
  const nodePres: Record<string, GraphNodePresentation> = {}
  const edges: GraphEdge[] = []
  const references: GraphNodeReference[] = []

  const perBoard = Math.ceil(safeNodes / totalBoards)
  const colsPerBoard = Math.max(3, Math.ceil(Math.sqrt(perBoard * 1.35)))
  const rowsPerBoard = Math.ceil(perBoard / colsPerBoard)
  const spacing = safeNodes >= 1000 ? 2.4 : 3.0
  const boardW = Math.round((colsPerBoard * spacing + 5) * 100) / 100
  const boardH = Math.round((rowsPerBoard * spacing + 5) * 100) / 100
  const gap = 5

  const boardNodeLists: string[][] = []
  let created = 0

  for (let l = 0; l < safeLayers; l++) {
    const lid = `layer-${l + 1}`
    const lpBase = getDefaultLayerPresentation(l)
    layers.push({ id: lid, name: `Elevation Layer ${l + 1}`, description: `Benchmark elevation ${l + 1}`, tags: ['benchmark'] })
    layerPres[lid] = { ...lpBase, stackIndex: l, stackZ: l * 10 }

    const gridCols = Math.ceil(Math.sqrt(safeBoardsPerLayer))
    const gridRows = Math.ceil(safeBoardsPerLayer / gridCols)
    for (let b = 0; b < safeBoardsPerLayer; b++) {
      const bid = `board-${l + 1}-${b + 1}`
      const gCol = b % gridCols
      const gRow = Math.floor(b / gridCols)
      const originX = Math.round((gCol - (gridCols - 1) / 2) * (boardW + gap) * 100) / 100
      const originY = Math.round(((gridRows - 1) / 2 - gRow) * (boardH + gap) * 100) / 100

      boards.push({
        id: bid,
        layerId: lid,
        name: `Board L${l + 1}.${b + 1}`,
        description: `Coplanar benchmark board ${b + 1} on Layer ${l + 1}`,
        tags: ['benchmark'],
      })
      boardPres[bid] = {
        ...getDefaultBoardPresentation(l * safeBoardsPerLayer + b),
        originX,
        originY,
        width: boardW,
        height: boardH,
      }

      const list: string[] = []
      boardNodeLists.push(list)

      for (let i = 0; i < perBoard && created < safeNodes; i++) {
        const nid = `n-${l + 1}-${b + 1}-${i + 1}`
        const col = i % colsPerBoard
        const row = Math.floor(i / colsPerBoard)
        nodes.push({
          id: nid,
          homeBoardId: bid,
          nodeTypeId: i % 5 === 0 ? 'breakthrough' : i % 2 === 0 ? 'capability' : 'concept',
          name: `Node L${l + 1}B${b + 1}.${i + 1}`,
          summary: `Benchmark node ${created + 1}`,
          description: '',
          tags: [],
          sources: [],
          notes: '',
        })
        nodePres[nid] = {
          x: Math.round(((col - (colsPerBoard - 1) / 2) * spacing) * 100) / 100,
          y: Math.round((((rowsPerBoard - 1) / 2 - row) * spacing) * 100) / 100,
        }
        list.push(nid)

        if (col > 0) {
          edges.push({ id: `e-loc-${edges.length + 1}`, sourceNodeId: list[i - 1], targetNodeId: nid, edgeTypeId: 'requires', description: '' })
        }
        if (row > 0 && i % 3 === 0) {
          edges.push({ id: `e-conv-${edges.length + 1}`, sourceNodeId: list[i - colsPerBoard], targetNodeId: nid, edgeTypeId: 'requires', description: '' })
        }
        created++
      }
    }
  }

  // Same-layer sibling-board edges (strictly lower board index -> higher board index -> acyclic)
  for (let l = 0; l < safeLayers; l++) {
    for (let b = 0; b < safeBoardsPerLayer - 1; b++) {
      const srcList = boardNodeLists[l * safeBoardsPerLayer + b]
      const dstList = boardNodeLists[l * safeBoardsPerLayer + b + 1]
      const dstBoardId = boards[l * safeBoardsPerLayer + b + 1].id
      const step = Math.max(1, Math.floor(srcList.length / Math.min(Math.max(1, srcList.length), 12)))
      for (let i = 0; i < srcList.length && i < dstList.length; i += step) {
        edges.push({
          id: `e-sib-${edges.length + 1}`,
          sourceNodeId: srcList[i],
          targetNodeId: dstList[i],
          edgeTypeId: i % 2 === 0 ? 'requires' : 'informs',
          description: '',
        })
        if (references.length < Math.min(200, Math.max(4, Math.floor(safeNodes * 0.05)))) {
          const targetPos = nodePres[dstList[i]]
          references.push({
            id: `ref-${references.length + 1}`,
            graphId,
            canonicalNodeId: srcList[i],
            hostBoardId: dstBoardId,
            x: Math.round((targetPos.x - 1.1) * 100) / 100,
            y: Math.round((targetPos.y - 1.1) * 100) / 100,
          })
        }
      }
    }
  }

  // Cross-layer edges (lower layer -> higher layer -> strictly acyclic)
  for (let l = 0; l < safeLayers - 1; l++) {
    for (let b = 0; b < safeBoardsPerLayer; b++) {
      const srcList = boardNodeLists[l * safeBoardsPerLayer + b]
      const dstList = boardNodeLists[(l + 1) * safeBoardsPerLayer + b]
      const dstBoardId = boards[(l + 1) * safeBoardsPerLayer + b].id
      const step = Math.max(1, Math.floor(srcList.length / Math.min(Math.max(1, srcList.length), 15)))
      for (let i = 0; i < srcList.length && i < dstList.length; i += step) {
        edges.push({
          id: `e-elev-${edges.length + 1}`,
          sourceNodeId: srcList[i],
          targetNodeId: dstList[i],
          edgeTypeId: i % 2 === 0 ? 'enables' : 'requires',
          description: '',
        })
        if (references.length < Math.min(200, Math.max(6, Math.floor(safeNodes * 0.05)))) {
          const targetPos = nodePres[dstList[i]]
          references.push({
            id: `ref-${references.length + 1}`,
            graphId,
            canonicalNodeId: srcList[i],
            hostBoardId: dstBoardId,
            x: Math.round((targetPos.x - 1.2) * 100) / 100,
            y: Math.round((targetPos.y + 1.1) * 100) / 100,
          })
        }
      }
    }
  }

  return {
    pack: {
      formatVersion: CURRENT_GRAPH_FORMAT_VERSION,
      projectId: `benchmark-${safeNodes}`,
      name: `Multi-Board Scale Fixture (${safeNodes.toLocaleString()} nodes)`,
      description: `Deterministic ${safeNodes}-node, ${totalBoards}-board (${safeLayers} layers × ${safeBoardsPerLayer} boards), ${edges.length}-edge benchmark fixture.`,
      namespace: 'quasar.benchmark',
      packVersion: '2.0.0',
      contentRevision: 1,
      dependencies: [],
      tombstonedIds: [],
    },
    schema: {
      nodeTypes: [
        { id: 'concept', name: 'Concept', description: '', defaultStyle: { color: '#60a5fa', shape: 'sphere', size: 0.9 }, propertyIds: [] },
        { id: 'capability', name: 'Capability', description: '', defaultStyle: { color: '#34d399', shape: 'rounded-box', size: 1.0 }, propertyIds: [] },
        { id: 'breakthrough', name: 'Breakthrough', description: '', defaultStyle: { color: '#f59e0b', shape: 'octahedron', size: 1.15 }, propertyIds: [] },
      ],
      edgeTypes: [
        {
          id: 'requires',
          name: 'Requires',
          description: '',
          directionality: 'directed',
          scope: 'both',
          participatesInProgression: true,
          allowCycles: false,
          behaviorBinding: { kind: 'informational' },
          defaultStyle: { color: '#7dd3fc', lineStyle: 'solid', thickness: 1.6, arrowHead: 'arrow' },
          allowedSourceNodeTypeIds: [],
          allowedTargetNodeTypeIds: [],
          propertyIds: [],
        },
        {
          id: 'enables',
          name: 'Enables',
          description: '',
          directionality: 'directed',
          scope: 'cross-board-only',
          participatesInProgression: true,
          allowCycles: false,
          behaviorBinding: { kind: 'informational' },
          defaultStyle: { color: '#fbbf24', lineStyle: 'dashed', thickness: 1.6, arrowHead: 'arrow' },
          allowedSourceNodeTypeIds: [],
          allowedTargetNodeTypeIds: [],
          propertyIds: [],
        },
        {
          id: 'informs',
          name: 'Informs',
          description: '',
          directionality: 'reciprocal',
          scope: 'both',
          participatesInProgression: false,
          allowCycles: true,
          behaviorBinding: { kind: 'informational' },
          defaultStyle: { color: '#a78bfa', lineStyle: 'dotted', thickness: 1.4, arrowHead: 'open' },
          allowedSourceNodeTypeIds: [],
          allowedTargetNodeTypeIds: [],
          propertyIds: [],
        },
      ],
      propertyDefinitions: [],
    },
    graphs: [{ id: graphId, name: `Benchmark ${safeNodes}`, description: '', tags: ['benchmark'], layers, boards, nodes, edges }],
    presentation: { layers: layerPres, boards: boardPres, nodes: nodePres, references, edgeAnchors: {}, savedViews: [] },
  }
}
