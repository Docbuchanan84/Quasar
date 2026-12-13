import type {
  GraphDefinition,
  GraphEdge,
  GraphEdgeType,
  GraphLayer,
  GraphLayerPresentation,
  GraphNode,
  GraphNodePresentation,
  GraphNodeReference,
  GraphProjectDocument,
  GraphPropertyDefinition,
  GraphValidationIssue,
  GraphValidationReport,
  JsonValue,
} from './types.ts'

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
      nodes: (g.nodes ?? []).map((n) => ({ ...n, tags: n.tags ?? [], sources: n.sources ?? [] })),
      edges: g.edges ?? [],
    })),
    presentation: {
      layers: doc.presentation?.layers ?? {},
      nodes: doc.presentation?.nodes ?? {},
      references: doc.presentation?.references ?? [],
      edgeAnchors: doc.presentation?.edgeAnchors ?? {},
      savedViews: (doc.presentation?.savedViews ?? []).map((v) => ({
        ...v,
        hiddenLayerIds: v.hiddenLayerIds ?? [],
        hiddenEdgeTypeIds: v.hiddenEdgeTypeIds ?? [],
      })),
    },
    extensions: doc.extensions ?? undefined,
  }
}

export function getDefaultLayerPresentation(index: number): GraphLayerPresentation {
  const palette = ['#0369a1', '#b45309', '#047857', '#6d28d9', '#be185d', '#0f766e']
  return {
    stackIndex: index,
    stackZ: index * 6,
    width: 24,
    height: 16,
    color: palette[index % palette.length],
    opacity: 0.28,
    visible: true,
    locked: false,
  }
}

export function isCrossLayerEdge(graph: GraphDefinition, edge: GraphEdge): boolean {
  const src = graph.nodes.find((n) => n.id === edge.sourceNodeId)
  const dst = graph.nodes.find((n) => n.id === edge.targetNodeId)
  return Boolean(src && dst && src.homeLayerId !== dst.homeLayerId)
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
 * Instant client-side validator mirroring C# GraphStudioValidator rules for immediate authoring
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

  if (doc.pack.formatVersion !== 1) err('unsupported-format-version', `Unsupported formatVersion ${doc.pack.formatVersion}.`)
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

  for (const graph of doc.graphs) {
    const layerMap = new Map<string, GraphLayer>()
    for (const l of graph.layers) {
      if (layerMap.has(l.id)) err('duplicate-layer-id', `Duplicate layer ID '${l.id}'.`, graph.id, l.id)
      if (tombstones.has(l.id)) err('tombstoned-id-reused', `Layer ID '${l.id}' is tombstoned.`, graph.id, l.id)
      layerMap.set(l.id, l)
    }

    const nodeMap = new Map<string, GraphNode>()
    for (const n of graph.nodes) {
      if (nodeMap.has(n.id)) err('duplicate-node-id', `Duplicate node ID '${n.id}'.`, graph.id, n.id)
      if (tombstones.has(n.id)) err('tombstoned-id-reused', `Node ID '${n.id}' is tombstoned.`, graph.id, n.id)
      if (!layerMap.has(n.homeLayerId)) err('dangling-home-layer', `Node '${n.id}' references missing home layer '${n.homeLayerId}'.`, graph.id, n.id)
      const nt = nodeTypes.get(n.nodeTypeId)
      if (!nt) err('dangling-node-type', `Node '${n.id}' uses unknown node type '${n.nodeTypeId}'.`, graph.id, n.id)
      else if (nt.behaviorBinding?.kind === 'future-unimplemented') {
        if (forActiveSimulationPublication) err('future-binding-blocked', `Node '${n.id}' uses future unimplemented binding.`, graph.id, n.id)
        else warn('future-binding-review', `Node '${n.id}' uses future binding (requires developer review).`, graph.id, n.id)
      }
      nodeMap.set(n.id, n)
    }

    for (const n of graph.nodes) {
      const nt = nodeTypes.get(n.nodeTypeId)
      validateEntityMetadata(n.metadata ?? undefined, 'node', nt?.propertyIds ?? [], propDefs, nodeMap, graph.id, n.id, err, warn)
    }

    const edgeIds = new Set<string>()
    for (const e of graph.edges) {
      if (edgeIds.has(e.id)) err('duplicate-edge-id', `Duplicate edge ID '${e.id}'.`, graph.id, e.id)
      edgeIds.add(e.id)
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
        const cross = src.homeLayerId !== dst.homeLayerId
        if (et.scope === 'local-only' && cross) {
          err('edge-scope-violation', `Edge '${e.id}' (${et.name}) is local-only but crosses layers.`, graph.id, e.id)
        } else if (et.scope === 'cross-layer-only' && !cross) {
          err('edge-scope-violation', `Edge '${e.id}' (${et.name}) is cross-layer-only but stays within one layer.`, graph.id, e.id)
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

    // Progression DAG cycle detection across full canonical graph (local + cross-layer + ref-mediated)
    const progEdges = graph.edges.filter((e) => edgeTypes.get(e.edgeTypeId)?.participatesInProgression)
    findDirectedCycles(graph.id, nodeMap, progEdges, 'progression-cycle', 'Progression dependency cycle detected', err)

    // Non-progression strict directed edges
    const strictNonProg = graph.edges.filter((e) => {
      const et = edgeTypes.get(e.edgeTypeId)
      return et && !et.participatesInProgression && !et.allowCycles && et.directionality === 'directed'
    })
    findDirectedCycles(graph.id, nodeMap, strictNonProg, 'disallowed-edge-cycle', 'Disallowed directed cycle detected', err)

    // Shortcut references for this graph
    for (const ref of doc.presentation.references) {
      if (ref.graphId !== graph.id) continue
      if (!layerMap.has(ref.hostLayerId)) {
        err('dangling-reference-layer', `Reference '${ref.id}' points to missing host layer '${ref.hostLayerId}'.`, graph.id, ref.id)
      }
      const canonical = nodeMap.get(ref.canonicalNodeId)
      if (!canonical) {
        err('dangling-reference-node', `Reference '${ref.id}' points to missing canonical node '${ref.canonicalNodeId}'.`, graph.id, ref.id)
      } else if (canonical.homeLayerId === ref.hostLayerId) {
        err('reference-on-home-layer', `Reference '${ref.id}' places '${canonical.id}' onto its own home layer.`, graph.id, ref.id)
      }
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
  attachedProps: readonly string[],
  propDefs: Map<string, GraphPropertyDefinition>,
  nodeMap: Map<string, GraphNode>,
  graphId: string,
  entityId: string,
  err: (code: string, msg: string, g?: string, e?: string, p?: string) => void,
  warn: (code: string, msg: string, g?: string, e?: string, p?: string) => void,
) {
  for (const pid of attachedProps) {
    const def = propDefs.get(pid)
    if (!def || !def.required) continue
    const hasVal = metadata && metadata[pid] !== undefined && metadata[pid] !== null
    const hasDef = def.defaultValue !== undefined && def.defaultValue !== null
    if (!hasVal && !hasDef) {
      err('missing-required-property', `Entity '${entityId}' is missing required property '${def.name}'.`, graphId, entityId, pid)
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
 * Assisted 2D topological tier layout for a single layer plane. Computes longest-path depth from
 * local progression roots and distributes siblings cleanly without overlapping, keeping nodes coplanar.
 */
export function applyAssistedLayerLayout(
  doc: GraphProjectDocument,
  graphId: string,
  layerId: string,
): GraphProjectDocument {
  const graph = doc.graphs.find((g) => g.id === graphId)
  if (!graph) return doc

  const layerNodes = graph.nodes.filter((n) => n.homeLayerId === layerId)
  if (layerNodes.length === 0) return doc
  const layerNodeIds = new Set(layerNodes.map((n) => n.id))

  const progTypes = new Set(doc.schema.edgeTypes.filter((et) => et.participatesInProgression).map((et) => et.id))
  const incoming = new Map<string, string[]>()
  const outgoing = new Map<string, string[]>()
  for (const id of layerNodeIds) {
    incoming.set(id, [])
    outgoing.set(id, [])
  }

  for (const e of graph.edges) {
    if (layerNodeIds.has(e.sourceNodeId) && layerNodeIds.has(e.targetNodeId)) {
      if (progTypes.size === 0 || progTypes.has(e.edgeTypeId)) {
        outgoing.get(e.sourceNodeId)!.push(e.targetNodeId)
        incoming.get(e.targetNodeId)!.push(e.sourceNodeId)
      }
    }
  }

  // Kahn topological depth assignment (gracefully handles any cyclic draft nodes)
  const inDegree = new Map<string, number>()
  const depth = new Map<string, number>()
  const queue: string[] = []
  for (const n of layerNodes) {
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
  for (const n of layerNodes) {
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

  let maxCols = Math.max(1, sortedCols.length)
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

  const layerPres = doc.presentation.layers[layerId] ?? getDefaultLayerPresentation(0)
  const updatedLayerPres: GraphLayerPresentation = {
    ...layerPres,
    width: Math.max(layerPres.width, maxCols * colSpacing + 6),
    height: Math.max(layerPres.height, maxRows * rowSpacing + 5),
  }

  return {
    ...doc,
    presentation: {
      ...doc.presentation,
      layers: { ...doc.presentation.layers, [layerId]: updatedLayerPres },
      nodes: updatedNodes,
    },
  }
}

/**
 * Generates deterministic representative multilayer scale fixtures (100, 1,000, 10,000 nodes)
 * with disclosed edge counts, cross-layer relationships, and shortcut references for empirical benchmarking.
 */
export function generateScaleFixture(nodeCount: number, layerCount = 5): GraphProjectDocument {
  const safeNodes = Math.max(1, Math.floor(nodeCount))
  const safeLayers = Math.max(1, Math.min(20, Math.floor(layerCount)))
  const graphId = `scale-${safeNodes}`
  const layers: GraphLayer[] = []
  const layerPres: Record<string, GraphLayerPresentation> = {}
  const nodes: GraphNode[] = []
  const nodePres: Record<string, GraphNodePresentation> = {}
  const edges: GraphEdge[] = []
  const references: GraphNodeReference[] = []

  const perLayer = Math.ceil(safeNodes / safeLayers)
  const colsPerLayer = Math.max(4, Math.ceil(Math.sqrt(perLayer * 1.4)))
  const rowsPerLayer = Math.ceil(perLayer / colsPerLayer)
  const spacing = safeNodes >= 1000 ? 2.4 : 3.2
  const planeW = colsPerLayer * spacing + 6
  const planeH = rowsPerLayer * spacing + 6

  for (let l = 0; l < safeLayers; l++) {
    const lid = `layer-${l + 1}`
    layers.push({ id: lid, name: `Topic Layer ${l + 1}`, description: `Benchmark plane ${l + 1}`, tags: ['benchmark'] })
    const base = getDefaultLayerPresentation(l)
    layerPres[lid] = { ...base, stackZ: l * 8, width: planeW, height: planeH }
  }

  const layerNodeLists: string[][] = Array.from({ length: safeLayers }, () => [])
  let created = 0
  for (let l = 0; l < safeLayers && created < safeNodes; l++) {
    const lid = layers[l].id
    for (let i = 0; i < perLayer && created < safeNodes; i++) {
      const nid = `n-${l + 1}-${i + 1}`
      const col = i % colsPerLayer
      const row = Math.floor(i / colsPerLayer)
      nodes.push({
        id: nid,
        homeLayerId: lid,
        nodeTypeId: i % 5 === 0 ? 'breakthrough' : i % 2 === 0 ? 'capability' : 'concept',
        name: `Node L${l + 1}.${i + 1}`,
        summary: `Benchmark node ${created + 1}`,
        description: '',
        tags: [],
        sources: [],
        notes: '',
      })
      nodePres[nid] = {
        x: Math.round(((col - (colsPerLayer - 1) / 2) * spacing) * 100) / 100,
        y: Math.round((((rowsPerLayer - 1) / 2 - row) * spacing) * 100) / 100,
      }
      layerNodeLists[l].push(nid)

      // Branching & converging planar progression edges (guaranteed acyclic: lower index -> higher index)
      if (col > 0) {
        const prev = layerNodeLists[l][i - 1]
        edges.push({ id: `e-loc-${edges.length + 1}`, sourceNodeId: prev, targetNodeId: nid, edgeTypeId: 'requires', description: '' })
      }
      if (row > 0 && i % 3 === 0) {
        const above = layerNodeLists[l][i - colsPerLayer]
        edges.push({ id: `e-conv-${edges.length + 1}`, sourceNodeId: above, targetNodeId: nid, edgeTypeId: 'requires', description: '' })
      }
      created++
    }
  }

  // Cross-layer progression edges (lower layer -> higher layer so full graph stays strictly acyclic)
  for (let l = 0; l < safeLayers - 1; l++) {
    const srcList = layerNodeLists[l]
    const dstList = layerNodeLists[l + 1]
    const step = Math.max(1, Math.floor(srcList.length / Math.min(srcList.length, 40)))
    for (let i = 0; i < srcList.length && i < dstList.length; i += step) {
      edges.push({
        id: `e-cross-${edges.length + 1}`,
        sourceNodeId: srcList[i],
        targetNodeId: dstList[i],
        edgeTypeId: i % 2 === 0 ? 'enables' : 'informs',
        description: '',
      })
      if (references.length < Math.min(200, Math.floor(safeNodes * 0.05))) {
        const targetPos = nodePres[dstList[i]]
        references.push({
          id: `ref-${references.length + 1}`,
          graphId,
          canonicalNodeId: srcList[i],
          hostLayerId: layers[l + 1].id,
          x: Math.round((targetPos.x - 1.2) * 100) / 100,
          y: Math.round((targetPos.y - 1.2) * 100) / 100,
        })
      }
    }
  }

  return {
    pack: {
      formatVersion: 1,
      projectId: `benchmark-${safeNodes}`,
      name: `Scale Fixture (${safeNodes.toLocaleString()} nodes)`,
      description: `Deterministic ${safeNodes}-node, ${edges.length}-edge multilayer benchmark fixture.`,
      namespace: 'quasar.benchmark',
      packVersion: '1.0.0',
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
          scope: 'cross-layer-only',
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
    graphs: [{ id: graphId, name: `Benchmark ${safeNodes}`, description: '', tags: ['benchmark'], layers, nodes, edges }],
    presentation: { layers: layerPres, nodes: nodePres, references, edgeAnchors: {}, savedViews: [] },
  }
}
