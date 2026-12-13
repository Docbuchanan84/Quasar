import { useState } from 'react'
import { collectAllDocumentIds, makeStableId } from './graphModelUtils.ts'
import type {
  GraphBehaviorBindingKind,
  GraphEdgeDirectionality,
  GraphEdgeScope,
  GraphEdgeType,
  GraphEntityTargetKind,
  GraphNodeType,
  GraphProjectDocument,
  GraphPropertyDefinition,
  GraphPropertyValueType,
} from './types.ts'

export type SchemaDesignerProps = {
  document: GraphProjectDocument
  onUpdateDocument: (updater: (doc: GraphProjectDocument) => GraphProjectDocument) => void
  onRequestDeleteSchemaElement: (kind: 'node-type' | 'edge-type' | 'property', id: string) => void
}

const VALUE_TYPES: GraphPropertyValueType[] = ['text', 'integer', 'decimal', 'boolean', 'enum', 'reference', 'range', 'list']
const TARGET_KINDS: GraphEntityTargetKind[] = ['node', 'edge', 'board', 'layer', 'graph', 'project', 'reference']
const NODE_SHAPES = ['rounded-box', 'sphere', 'octahedron', 'cylinder']

export default function SchemaDesigner({
  document,
  onUpdateDocument,
  onRequestDeleteSchemaElement,
}: SchemaDesignerProps) {
  const [subTab, setSubTab] = useState<'nodes' | 'edges' | 'props'>('nodes')
  const [newName, setNewName] = useState('')
  const [newPropType, setNewPropType] = useState<GraphPropertyValueType>('text')
  const [newPropTarget, setNewPropTarget] = useState<GraphEntityTargetKind>('node')

  const addNodeType = () => {
    const label = newName.trim() || `Node Type ${document.schema.nodeTypes.length + 1}`
    const id = makeStableId(label, collectAllDocumentIds(document), document.pack.tombstonedIds)
    const created: GraphNodeType = {
      id,
      name: label,
      description: '',
      defaultStyle: { color: '#38bdf8', shape: 'rounded-box', size: 1.0 },
      propertyIds: [],
      behaviorBinding: { kind: 'informational' },
    }
    onUpdateDocument((d) => ({ ...d, schema: { ...d.schema, nodeTypes: [...d.schema.nodeTypes, created] } }))
    setNewName('')
  }

  const duplicateNodeType = (nt: GraphNodeType) => {
    const id = makeStableId(`${nt.id}-copy`, collectAllDocumentIds(document), document.pack.tombstonedIds)
    onUpdateDocument((d) => ({
      ...d,
      schema: { ...d.schema, nodeTypes: [...d.schema.nodeTypes, { ...nt, id, name: `${nt.name} Copy` }] },
    }))
  }

  const addEdgeType = () => {
    const label = newName.trim() || `Edge Type ${document.schema.edgeTypes.length + 1}`
    const id = makeStableId(label, collectAllDocumentIds(document), document.pack.tombstonedIds)
    const created: GraphEdgeType = {
      id,
      name: label,
      description: '',
      directionality: 'directed',
      scope: 'both',
      participatesInProgression: false,
      allowCycles: true,
      behaviorBinding: { kind: 'informational' },
      defaultStyle: { color: '#a78bfa', lineStyle: 'solid', thickness: 1.8, arrowHead: 'arrow' },
      allowedSourceNodeTypeIds: [],
      allowedTargetNodeTypeIds: [],
      propertyIds: [],
    }
    onUpdateDocument((d) => ({ ...d, schema: { ...d.schema, edgeTypes: [...d.schema.edgeTypes, created] } }))
    setNewName('')
  }

  const duplicateEdgeType = (et: GraphEdgeType) => {
    const id = makeStableId(`${et.id}-copy`, collectAllDocumentIds(document), document.pack.tombstonedIds)
    onUpdateDocument((d) => ({
      ...d,
      schema: { ...d.schema, edgeTypes: [...d.schema.edgeTypes, { ...et, id, name: `${et.name} Copy` }] },
    }))
  }

  const addPropertyDef = () => {
    const label = newName.trim() || `Property ${document.schema.propertyDefinitions.length + 1}`
    const id = makeStableId(label, collectAllDocumentIds(document), document.pack.tombstonedIds)
    const created: GraphPropertyDefinition = {
      id,
      name: label,
      description: '',
      targetKind: newPropTarget,
      valueType: newPropType,
      unit: null,
      required: false,
      constraints:
        newPropType === 'enum'
          ? { allowedValues: ['option-a', 'option-b'] }
          : newPropType === 'list'
            ? { listItemType: 'text' }
            : null,
    }
    onUpdateDocument((d) => ({
      ...d,
      schema: {
        ...d.schema,
        propertyDefinitions: [...d.schema.propertyDefinitions, created],
        // Convenience: auto-attach new node/edge properties to existing types of that target kind if none attached yet
        nodeTypes:
          newPropTarget === 'node'
            ? d.schema.nodeTypes.map((nt) => ({ ...nt, propertyIds: [...nt.propertyIds, id] }))
            : d.schema.nodeTypes,
        edgeTypes:
          newPropTarget === 'edge'
            ? d.schema.edgeTypes.map((et) => ({ ...et, propertyIds: [...et.propertyIds, id] }))
            : d.schema.edgeTypes,
      },
    }))
    setNewName('')
  }

  return (
    <div className="gs-panel-stack">
      <div className="gs-segmented">
        <button type="button" className={subTab === 'nodes' ? 'active' : ''} onClick={() => setSubTab('nodes')}>
          Node Types ({document.schema.nodeTypes.length})
        </button>
        <button type="button" className={subTab === 'edges' ? 'active' : ''} onClick={() => setSubTab('edges')}>
          Edge Types ({document.schema.edgeTypes.length})
        </button>
        <button type="button" className={subTab === 'props' ? 'active' : ''} onClick={() => setSubTab('props')}>
          Properties ({document.schema.propertyDefinitions.length})
        </button>
      </div>

      {/* Node Types */}
      {subTab === 'nodes' && (
        <section className="gs-section">
          <div className="gs-inline-add">
            <input
              className="gs-input"
              placeholder="New node type name…"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
            />
            <button type="button" className="gs-btn small primary" onClick={addNodeType}>
              + Type
            </button>
          </div>
          {document.schema.nodeTypes.map((nt) => {
            const updateNt = (patch: Partial<GraphNodeType>) =>
              onUpdateDocument((d) => ({
                ...d,
                schema: {
                  ...d.schema,
                  nodeTypes: d.schema.nodeTypes.map((x) => (x.id === nt.id ? { ...x, ...patch } : x)),
                },
              }))
            const nodeProps = document.schema.propertyDefinitions.filter((p) => p.targetKind === 'node')
            return (
              <div key={nt.id} className="gs-subcard">
                <div className="gs-section-head">
                  <code>{nt.id}</code>
                  <div className="gs-row-actions">
                    <button type="button" className="gs-mini-btn" onClick={() => duplicateNodeType(nt)}>
                      Dup
                    </button>
                    <button
                      type="button"
                      className="gs-mini-btn danger"
                      onClick={() => onRequestDeleteSchemaElement('node-type', nt.id)}
                    >
                      Del
                    </button>
                  </div>
                </div>
                <input className="gs-input" value={nt.name} onChange={(e) => updateNt({ name: e.target.value })} />
                <div className="gs-three-col">
                  <input
                    className="gs-input"
                    type="color"
                    value={nt.defaultStyle.color}
                    onChange={(e) => updateNt({ defaultStyle: { ...nt.defaultStyle, color: e.target.value } })}
                  />
                  <select
                    className="gs-input"
                    value={nt.defaultStyle.shape}
                    onChange={(e) => updateNt({ defaultStyle: { ...nt.defaultStyle, shape: e.target.value } })}
                  >
                    {NODE_SHAPES.map((s) => (
                      <option key={s} value={s}>
                        {s}
                      </option>
                    ))}
                  </select>
                  <input
                    className="gs-input"
                    type="number"
                    min={0.4}
                    max={3}
                    step={0.1}
                    value={nt.defaultStyle.size}
                    onChange={(e) =>
                      updateNt({ defaultStyle: { ...nt.defaultStyle, size: Math.max(0.4, parseFloat(e.target.value) || 1) } })
                    }
                  />
                </div>
                <label className="gs-field">
                  <span className="gs-field-label">Behavior Binding</span>
                  <select
                    className="gs-input"
                    value={nt.behaviorBinding?.kind ?? 'informational'}
                    onChange={(e) => {
                      const kind = e.target.value as GraphBehaviorBindingKind
                      updateNt({
                        behaviorBinding: {
                          kind,
                          bindingKey: kind === 'supported-csharp' ? 'tech.civilian-node' : nt.behaviorBinding?.bindingKey ?? null,
                        },
                      })
                    }}
                  >
                    <option value="informational">Informational Only</option>
                    <option value="supported-csharp">Supported C# (tech.civilian-node)</option>
                    <option value="future-unimplemented">Future / Unimplemented</option>
                  </select>
                </label>
                {nodeProps.length > 0 && (
                  <div className="gs-pill-wrap">
                    {nodeProps.map((p) => {
                      const attached = nt.propertyIds.includes(p.id)
                      return (
                        <label key={p.id} className="gs-check">
                          <input
                            type="checkbox"
                            checked={attached}
                            onChange={(e) =>
                              updateNt({
                                propertyIds: e.target.checked
                                  ? [...nt.propertyIds, p.id]
                                  : nt.propertyIds.filter((id) => id !== p.id),
                              })
                            }
                          />
                          {p.name}
                        </label>
                      )
                    })}
                  </div>
                )}
              </div>
            )
          })}
        </section>
      )}

      {/* Edge Types */}
      {subTab === 'edges' && (
        <section className="gs-section">
          <div className="gs-inline-add">
            <input
              className="gs-input"
              placeholder="New edge type name…"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
            />
            <button type="button" className="gs-btn small primary" onClick={addEdgeType}>
              + Edge Type
            </button>
          </div>
          {document.schema.edgeTypes.map((et) => {
            const updateEt = (patch: Partial<GraphEdgeType>) =>
              onUpdateDocument((d) => ({
                ...d,
                schema: {
                  ...d.schema,
                  edgeTypes: d.schema.edgeTypes.map((x) => (x.id === et.id ? { ...x, ...patch } : x)),
                },
              }))
            return (
              <div key={et.id} className="gs-subcard">
                <div className="gs-section-head">
                  <code>{et.id}</code>
                  <div className="gs-row-actions">
                    <button type="button" className="gs-mini-btn" onClick={() => duplicateEdgeType(et)}>
                      Dup
                    </button>
                    <button
                      type="button"
                      className="gs-mini-btn danger"
                      onClick={() => onRequestDeleteSchemaElement('edge-type', et.id)}
                    >
                      Del
                    </button>
                  </div>
                </div>
                <input className="gs-input" value={et.name} onChange={(e) => updateEt({ name: e.target.value })} />
                <div className="gs-two-col">
                  <select
                    className="gs-input"
                    value={et.directionality}
                    onChange={(e) => updateEt({ directionality: e.target.value as GraphEdgeDirectionality })}
                  >
                    <option value="directed">Directed</option>
                    <option value="undirected">Undirected</option>
                    <option value="reciprocal">Reciprocal</option>
                  </select>
                  <select
                    className="gs-input"
                    value={et.scope}
                    onChange={(e) => updateEt({ scope: e.target.value as GraphEdgeScope })}
                  >
                    <option value="both">Any (Same-Board, Sibling &amp; Cross-Layer)</option>
                    <option value="same-board-only">Same Board Only (Intra-Board)</option>
                    <option value="cross-board-only">Different Boards Only (Sibling or Cross-Layer)</option>
                  </select>
                </div>
                <div className="gs-row-actions">
                  <label className="gs-check">
                    <input
                      type="checkbox"
                      checked={et.participatesInProgression}
                      onChange={(e) =>
                        updateEt({
                          participatesInProgression: e.target.checked,
                          allowCycles: e.target.checked ? false : et.allowCycles,
                        })
                      }
                    />
                    Progression DAG
                  </label>
                  <label className="gs-check">
                    <input
                      type="checkbox"
                      disabled={et.participatesInProgression}
                      checked={et.allowCycles}
                      onChange={(e) => updateEt({ allowCycles: e.target.checked })}
                    />
                    Allow Cycles
                  </label>
                </div>
                <div className="gs-three-col">
                  <input
                    className="gs-input"
                    type="color"
                    value={et.defaultStyle.color}
                    onChange={(e) => updateEt({ defaultStyle: { ...et.defaultStyle, color: e.target.value } })}
                  />
                  <select
                    className="gs-input"
                    value={et.defaultStyle.lineStyle}
                    onChange={(e) => updateEt({ defaultStyle: { ...et.defaultStyle, lineStyle: e.target.value } })}
                  >
                    <option value="solid">solid</option>
                    <option value="dashed">dashed</option>
                    <option value="dotted">dotted</option>
                  </select>
                  <select
                    className="gs-input"
                    value={et.defaultStyle.arrowHead}
                    onChange={(e) => updateEt({ defaultStyle: { ...et.defaultStyle, arrowHead: e.target.value } })}
                  >
                    <option value="arrow">arrow</option>
                    <option value="open">open</option>
                    <option value="none">none</option>
                  </select>
                </div>
                <label className="gs-field">
                  <span className="gs-field-label">Behavior Binding</span>
                  <select
                    className="gs-input"
                    value={et.behaviorBinding.kind}
                    onChange={(e) => {
                      const kind = e.target.value as GraphBehaviorBindingKind
                      updateEt({
                        behaviorBinding: {
                          kind,
                          bindingKey: kind === 'supported-csharp' ? 'tech.prerequisite' : et.behaviorBinding.bindingKey ?? null,
                        },
                      })
                    }}
                  >
                    <option value="informational">Informational Only</option>
                    <option value="supported-csharp">Supported C# (tech.prerequisite)</option>
                    <option value="future-unimplemented">Future / Unimplemented</option>
                  </select>
                </label>
              </div>
            )
          })}
        </section>
      )}

      {/* Property Definitions */}
      {subTab === 'props' && (
        <section className="gs-section">
          <div className="gs-subcard">
            <input
              className="gs-input"
              placeholder="New property name…"
              value={newName}
              onChange={(e) => setNewName(e.target.value)}
            />
            <div className="gs-two-col">
              <select
                className="gs-input"
                value={newPropType}
                onChange={(e) => setNewPropType(e.target.value as GraphPropertyValueType)}
              >
                {VALUE_TYPES.map((vt) => (
                  <option key={vt} value={vt}>
                    {vt}
                  </option>
                ))}
              </select>
              <select
                className="gs-input"
                value={newPropTarget}
                onChange={(e) => setNewPropTarget(e.target.value as GraphEntityTargetKind)}
              >
                {TARGET_KINDS.map((tk) => (
                  <option key={tk} value={tk}>
                    Target: {tk}
                  </option>
                ))}
              </select>
            </div>
            <button type="button" className="gs-btn small primary" onClick={addPropertyDef}>
              + Add Property Definition
            </button>
          </div>

          {document.schema.propertyDefinitions.map((prop) => {
            const updateProp = (patch: Partial<GraphPropertyDefinition>) =>
              onUpdateDocument((d) => ({
                ...d,
                schema: {
                  ...d.schema,
                  propertyDefinitions: d.schema.propertyDefinitions.map((p) => (p.id === prop.id ? { ...p, ...patch } : p)),
                },
              }))

            return (
              <div key={prop.id} className="gs-subcard">
                <div className="gs-section-head">
                  <code>
                    {prop.id} · {prop.valueType} ({prop.targetKind})
                  </code>
                  <button
                    type="button"
                    className="gs-mini-btn danger"
                    onClick={() => onRequestDeleteSchemaElement('property', prop.id)}
                  >
                    Del
                  </button>
                </div>
                <input className="gs-input" value={prop.name} onChange={(e) => updateProp({ name: e.target.value })} />
                <div className="gs-two-col">
                  <input
                    className="gs-input"
                    placeholder="Unit (optional)"
                    value={prop.unit ?? ''}
                    onChange={(e) => updateProp({ unit: e.target.value || null })}
                  />
                  <label className="gs-check">
                    <input
                      type="checkbox"
                      checked={prop.required}
                      onChange={(e) => updateProp({ required: e.target.checked })}
                    />
                    Required
                  </label>
                </div>
                {prop.valueType === 'enum' && (
                  <label className="gs-field">
                    <span className="gs-field-label">Allowed Values (comma-separated)</span>
                    <input
                      className="gs-input"
                      value={(prop.constraints?.allowedValues ?? []).join(', ')}
                      onChange={(e) =>
                        updateProp({
                          constraints: {
                            ...prop.constraints,
                            allowedValues: e.target.value.split(',').map((s) => s.trim()).filter(Boolean),
                          },
                        })
                      }
                    />
                  </label>
                )}
                {(prop.valueType === 'integer' || prop.valueType === 'decimal' || prop.valueType === 'range') && (
                  <div className="gs-two-col">
                    <input
                      className="gs-input"
                      type="number"
                      placeholder="Min"
                      value={prop.constraints?.min ?? ''}
                      onChange={(e) =>
                        updateProp({
                          constraints: {
                            ...prop.constraints,
                            min: e.target.value === '' ? null : parseFloat(e.target.value),
                          },
                        })
                      }
                    />
                    <input
                      className="gs-input"
                      type="number"
                      placeholder="Max"
                      value={prop.constraints?.max ?? ''}
                      onChange={(e) =>
                        updateProp({
                          constraints: {
                            ...prop.constraints,
                            max: e.target.value === '' ? null : parseFloat(e.target.value),
                          },
                        })
                      }
                    />
                  </div>
                )}
              </div>
            )
          })}
        </section>
      )}
    </div>
  )
}
