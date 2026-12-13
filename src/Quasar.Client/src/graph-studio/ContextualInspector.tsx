import { useState } from 'react'
import { getDefaultLayerPresentation, isCrossLayerEdge } from './graphModelUtils.ts'
import type {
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
  onStartConnectFrom: (nodeId: string, referenceId?: string | null) => void
  onCreateEdgeExplicit: (
    sourceNodeId: string,
    targetNodeId: string,
    edgeTypeId: string,
    sourceRefId?: string | null,
    targetRefId?: string | null,
  ) => void
  onPlaceReference: (canonicalNodeId: string, hostLayerId: string) => void
  onRequestDeleteNode: (nodeId: string) => void
  onRequestDeleteLayer: (layerId: string) => void
  onDeleteReference: (referenceId: string) => void
  onDeleteEdge: (edgeId: string) => void
  onAssistedLayoutLayer: (layerId: string) => void
  onFocusSelection: () => void
  onBulkUpdateNodes: (nodeIds: string[], patch: { nodeTypeId?: string; homeLayerId?: string; addTag?: string }) => void
  onBulkDeleteNodes: (nodeIds: string[]) => void
}

const NODE_SHAPES = ['rounded-box', 'sphere', 'octahedron', 'cylinder']
const LINE_STYLES = ['solid', 'dashed', 'dotted']
const ARROW_HEADS = ['arrow', 'open', 'none']

export default function ContextualInspector({
  document,
  graph,
  selection,
  onSelect,
  onUpdateDocument,
  onStartConnectFrom,
  onCreateEdgeExplicit,
  onPlaceReference,
  onRequestDeleteNode,
  onRequestDeleteLayer,
  onDeleteReference,
  onDeleteEdge,
  onAssistedLayoutLayer,
  onFocusSelection,
  onBulkUpdateNodes,
  onBulkDeleteNodes,
}: ContextualInspectorProps) {
  const [refTargetLayer, setRefTargetLayer] = useState('')
  const [quickEdgeTarget, setQuickEdgeTarget] = useState('')
  const [quickEdgeType, setQuickEdgeType] = useState('')
  const [bulkNodeType, setBulkNodeType] = useState('')
  const [bulkLayer, setBulkLayer] = useState('')
  const [bulkTag, setBulkTag] = useState('')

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
                        {n.name} ({n.id})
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

  // Layer Inspector
  if (selection.kind === 'layer') {
    const layer = graph.layers.find((l) => l.id === selection.layerId)
    if (!layer) return <p className="gs-muted">Layer not found.</p>
    const lp = document.presentation.layers[layer.id] ?? getDefaultLayerPresentation(0)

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
            <h3>Layer</h3>
            <button type="button" className="gs-btn small" onClick={onFocusSelection}>
              Focus
            </button>
          </div>
          <label className="gs-field">
            <span className="gs-field-label">Stable Layer ID</span>
            <input className="gs-input" value={layer.id} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input className="gs-input" value={layer.name} onChange={(e) => updateLayer({ name: e.target.value })} />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Description / Notes</span>
            <textarea
              className="gs-input"
              rows={2}
              value={layer.description}
              onChange={(e) => updateLayer({ description: e.target.value })}
            />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Color</span>
              <input className="gs-input" type="color" value={lp.color} onChange={(e) => updateLayerPres({ color: e.target.value })} />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Opacity ({Math.round(lp.opacity * 100)}%)</span>
              <input
                type="range"
                min={0.08}
                max={0.85}
                step={0.02}
                value={lp.opacity}
                onChange={(e) => updateLayerPres({ opacity: parseFloat(e.target.value) })}
              />
            </label>
          </div>
          <div className="gs-three-col">
            <label className="gs-field">
              <span className="gs-field-label">Stack Z</span>
              <input
                className="gs-input"
                type="number"
                step={1}
                value={lp.stackZ}
                onChange={(e) => updateLayerPres({ stackZ: parseFloat(e.target.value) || 0 })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Width</span>
              <input
                className="gs-input"
                type="number"
                min={6}
                step={2}
                value={lp.width}
                onChange={(e) => updateLayerPres({ width: Math.max(6, parseFloat(e.target.value) || 20) })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Height</span>
              <input
                className="gs-input"
                type="number"
                min={6}
                step={2}
                value={lp.height}
                onChange={(e) => updateLayerPres({ height: Math.max(6, parseFloat(e.target.value) || 14) })}
              />
            </label>
          </div>
          <div className="gs-row-actions">
            <label className="gs-check">
              <input type="checkbox" checked={lp.visible} onChange={(e) => updateLayerPres({ visible: e.target.checked })} />
              Visible
            </label>
            <label className="gs-check">
              <input type="checkbox" checked={lp.locked} onChange={(e) => updateLayerPres({ locked: e.target.checked })} />
              Locked
            </label>
          </div>
          <div className="gs-row-actions">
            <button type="button" className="gs-btn small" onClick={() => onAssistedLayoutLayer(layer.id)}>
              Auto-Layout Plane
            </button>
            <button type="button" className="gs-btn small danger" onClick={() => onRequestDeleteLayer(layer.id)}>
              Safe Delete Layer
            </button>
          </div>
          {renderMetadataEditor('layer', null, layer.metadata, (meta) => updateLayer({ metadata: meta }))}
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
    const otherLayers = graph.layers.filter((l) => l.id !== node.homeLayerId)

    const updateNode = (patch: Partial<GraphNode>) =>
      onUpdateDocument((d) => ({
        ...d,
        graphs: d.graphs.map((g) =>
          g.id === graph.id ? { ...g, nodes: g.nodes.map((n) => (n.id === node.id ? { ...n, ...patch } : n)) } : g,
        ),
      }))

    const updatePos = (patch: { x?: number; y?: number; color?: string | null; shape?: string | null; size?: number | null }) =>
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

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Canonical Node</h3>
            <div className="gs-row-actions">
              <button type="button" className="gs-btn small" onClick={onFocusSelection}>
                Focus
              </button>
              <button type="button" className="gs-btn small danger" onClick={() => onRequestDeleteNode(node.id)}>
                Delete
              </button>
            </div>
          </div>

          <label className="gs-field">
            <span className="gs-field-label">Stable Canonical ID</span>
            <input className="gs-input" value={node.id} disabled />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Name</span>
            <input className="gs-input" value={node.name} onChange={(e) => updateNode({ name: e.target.value })} />
          </label>
          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Home Layer</span>
              <select
                className="gs-input"
                value={node.homeLayerId}
                onChange={(e) => updateNode({ homeLayerId: e.target.value })}
              >
                {graph.layers.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Node Type</span>
              <select
                className="gs-input"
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

          <div className="gs-two-col">
            <label className="gs-field">
              <span className="gs-field-label">Plane X</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
                value={np.x}
                onChange={(e) => updatePos({ x: parseFloat(e.target.value) || 0 })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Plane Y</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
                value={np.y}
                onChange={(e) => updatePos({ y: parseFloat(e.target.value) || 0 })}
              />
            </label>
          </div>

          <div className="gs-three-col">
            <label className="gs-field">
              <span className="gs-field-label">Color Override</span>
              <input
                className="gs-input"
                type="color"
                value={np.styleOverride?.color ?? nodeType?.defaultStyle.color ?? '#38bdf8'}
                onChange={(e) => updatePos({ color: e.target.value })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Shape</span>
              <select
                className="gs-input"
                value={np.styleOverride?.shape ?? ''}
                onChange={(e) => updatePos({ shape: e.target.value || null })}
              >
                <option value="">Type default ({nodeType?.defaultStyle.shape ?? 'box'})</option>
                {NODE_SHAPES.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Size</span>
              <input
                className="gs-input"
                type="number"
                min={0.4}
                max={3}
                step={0.1}
                value={np.styleOverride?.size ?? nodeType?.defaultStyle.size ?? 1.0}
                onChange={(e) => updatePos({ size: Math.max(0.4, parseFloat(e.target.value) || 1) })}
              />
            </label>
          </div>

          <label className="gs-field">
            <span className="gs-field-label">Summary</span>
            <input className="gs-input" value={node.summary} onChange={(e) => updateNode({ summary: e.target.value })} />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Description &amp; Rationale</span>
            <textarea
              className="gs-input"
              rows={2}
              value={node.description}
              onChange={(e) => updateNode({ description: e.target.value })}
            />
          </label>
          <label className="gs-field">
            <span className="gs-field-label">Tags (comma-separated)</span>
            <input
              className="gs-input"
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
              value={node.notes}
              onChange={(e) => updateNode({ notes: e.target.value })}
            />
          </label>
        </section>

        {/* Custom Typed Metadata */}
        <section className="gs-section">
          <h3>Typed Metadata</h3>
          {renderMetadataEditor('node', nodeType?.propertyIds ?? [], node.metadata, (meta) => updateNode({ metadata: meta }))}
        </section>

        {/* Touch-Safe Explicit Edge Creation */}
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Edges ({incidentEdges.length})</h3>
            <button type="button" className="gs-btn small primary" onClick={() => onStartConnectFrom(node.id, null)}>
              Pick Target on Map
            </button>
          </div>
          {document.schema.edgeTypes.length > 0 && graph.nodes.length > 1 && (
            <div className="gs-subcard">
              <span className="gs-field-label">Explicitly connect from this node → target</span>
              <select
                className="gs-input"
                aria-label="Target node for new edge"
                value={quickEdgeTarget}
                onChange={(e) => setQuickEdgeTarget(e.target.value)}
              >
                <option value="">Select target node…</option>
                {graph.nodes
                  .filter((n) => n.id !== node.id)
                  .map((n) => (
                    <option key={n.id} value={n.id}>
                      {n.name} ({graph.layers.find((l) => l.id === n.homeLayerId)?.name ?? n.homeLayerId})
                    </option>
                  ))}
              </select>
              <div className="gs-two-col">
                <select
                  className="gs-input"
                  aria-label="Edge type for new edge"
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
                      onCreateEdgeExplicit(node.id, quickEdgeTarget, etId)
                      setQuickEdgeTarget('')
                    }
                  }}
                >
                  + Connect Edge
                </button>
              </div>
            </div>
          )}
          {incidentEdges.map((edge) => {
            const otherId = edge.sourceNodeId === node.id ? edge.targetNodeId : edge.sourceNodeId
            const other = graph.nodes.find((n) => n.id === otherId)
            const dir = edge.sourceNodeId === node.id ? '→' : '←'
            const et = document.schema.edgeTypes.find((t) => t.id === edge.edgeTypeId)
            return (
              <div key={edge.id} className="gs-view-row">
                <button
                  type="button"
                  className="gs-link-btn"
                  onClick={() => onSelect({ kind: 'edge', graphId: graph.id, edgeId: edge.id })}
                >
                  {dir} [{et?.name ?? edge.edgeTypeId}] {other?.name ?? otherId}
                  {isCrossLayerEdge(graph, edge) ? ' · Cross' : ''}
                </button>
              </div>
            )
          })}
        </section>

        {/* Shortcut References on Other Layers */}
        <section className="gs-section">
          <h3>Shortcut References ({refsForNode.length})</h3>
          {otherLayers.length > 0 && (
            <div className="gs-inline-add">
              <select
                className="gs-input"
                aria-label="Host layer for shortcut reference"
                value={refTargetLayer || otherLayers[0]?.id || ''}
                onChange={(e) => setRefTargetLayer(e.target.value)}
              >
                {otherLayers.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
              <button
                type="button"
                className="gs-btn small"
                onClick={() => {
                  const target = refTargetLayer || otherLayers[0]?.id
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
                ↗ On {graph.layers.find((l) => l.id === r.hostLayerId)?.name ?? r.hostLayerId} ({r.x}, {r.y})
              </button>
              <button type="button" className="gs-mini-btn danger" onClick={() => onDeleteReference(r.id)}>
                ×
              </button>
            </div>
          ))}
        </section>
      </div>
    )
  }

  // Shortcut Reference Inspector
  if (selection.kind === 'reference') {
    const refObj = document.presentation.references.find((r) => r.id === selection.referenceId)
    if (!refObj) return <p className="gs-muted">Reference not found.</p>
    const canonical = graph.nodes.find((n) => n.id === refObj.canonicalNodeId)

    const updateRef = (patch: Partial<GraphNodeReference>) =>
      onUpdateDocument((d) => ({
        ...d,
        presentation: {
          ...d.presentation,
          references: d.presentation.references.map((r) => (r.id === refObj.id ? { ...r, ...patch } : r)),
        },
      }))

    return (
      <div className="gs-panel-stack">
        <section className="gs-section">
          <div className="gs-section-head">
            <h3>Shortcut Reference</h3>
            <button type="button" className="gs-btn small danger" onClick={() => onDeleteReference(refObj.id)}>
              Remove Ref
            </button>
          </div>
          <p className="gs-muted">
            Shortcut to canonical node <strong>{canonical?.name ?? refObj.canonicalNodeId}</strong> (ID:{' '}
            <code>{refObj.canonicalNodeId}</code>). Edges attached here resolve to the same canonical node.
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
              <span className="gs-field-label">Plane X</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
                value={refObj.x}
                onChange={(e) => updateRef({ x: parseFloat(e.target.value) || 0 })}
              />
            </label>
            <label className="gs-field">
              <span className="gs-field-label">Plane Y</span>
              <input
                className="gs-input"
                type="number"
                step={0.5}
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
                      {n.name}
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
            <h3>Relationship ({isCrossLayerEdge(graph, edge) ? 'Cross-Layer' : 'Local'})</h3>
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
            <span className="gs-field-label">Move Home Layer</span>
            <select className="gs-input" value={bulkLayer} onChange={(e) => setBulkLayer(e.target.value)}>
              <option value="">(unchanged)</option>
              {graph.layers.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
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
                  homeLayerId: bulkLayer || undefined,
                  addTag: bulkTag.trim() || undefined,
                })
                setBulkNodeType('')
                setBulkLayer('')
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
