import { useState } from 'react'
import { getDefaultLayerPresentation } from './graphModelUtils.ts'
import type {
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
  mode: '3d' | '2d'
  isolatedLayerId: string | null
  selection: StudioSelection
  busy: boolean
  onSwitchProject: (projectId: string) => void
  onCreateProject: (
    template: 'blank' | 'starter' | 'import-existing-tech' | 'sample-multilayer' | 'import-json',
    name?: string,
    importJson?: string,
  ) => void
  onDeleteProject: (projectId: string) => void
  onSelect: (sel: StudioSelection) => void
  onSelectLayer: (layerId: string) => void
  onAddLayer: (name: string) => void
  onDuplicateLayer: (layerId: string) => void
  onRequestDeleteLayer: (layerId: string) => void
  onReorderLayer: (layerId: string, direction: -1 | 1) => void
  onToggleLayerVisible: (layerId: string) => void
  onToggleLayerLocked: (layerId: string) => void
  onIsolateLayer2d: (layerId: string) => void
  onExitIsolated2d: () => void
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
  mode,
  isolatedLayerId,
  selection,
  busy,
  onSwitchProject,
  onCreateProject,
  onDeleteProject,
  onSelect,
  onSelectLayer,
  onAddLayer,
  onDuplicateLayer,
  onRequestDeleteLayer,
  onReorderLayer,
  onToggleLayerVisible,
  onToggleLayerLocked,
  onIsolateLayer2d,
  onExitIsolated2d,
  onSaveView,
  onApplySavedView,
  onDeleteSavedView,
  onLoadScaleFixture,
}: LayerNavigatorProps) {
  const [newProjectName, setNewProjectName] = useState('')
  const [newLayerName, setNewLayerName] = useState('')
  const [newViewName, setNewViewName] = useState('')
  const [showNewProject, setShowNewProject] = useState(false)

  const orderedLayers = [...graph.layers].sort((a, b) => {
    const pa = document.presentation.layers[a.id] ?? getDefaultLayerPresentation(0)
    const pb = document.presentation.layers[b.id] ?? getDefaultLayerPresentation(0)
    return pb.stackIndex - pa.stackIndex || a.name.localeCompare(b.name)
  })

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
              {p.name} (r{p.contentRevision} · {p.nodeCount}n)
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
                  onCreateProject('sample-multilayer', newProjectName.trim() || undefined)
                  setNewProjectName('')
                  setShowNewProject(false)
                }}
              >
                3-Layer Sample
              </button>
            </div>
            <label className="gs-file-btn">
              Import JSON File…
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

      {/* Layer Stack Navigator */}
      <section className="gs-section">
        <div className="gs-section-head">
          <h3>Layer Cake ({graph.layers.length})</h3>
          {mode === '2d' && (
            <button type="button" className="gs-btn small primary" onClick={onExitIsolated2d}>
              Exit 2D
            </button>
          )}
        </div>
        <div className="gs-inline-add">
          <input
            className="gs-input"
            placeholder="New topic layer name…"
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
            <p className="gs-muted">No layers yet. Add a topic layer above to start building your stack.</p>
          )}
          {orderedLayers.map((layer, idx) => {
            const lp = document.presentation.layers[layer.id] ?? getDefaultLayerPresentation(idx)
            const nodeCount = graph.nodes.filter((n) => n.homeLayerId === layer.id).length
            const refCount = document.presentation.references.filter(
              (r) => r.graphId === graph.id && r.hostLayerId === layer.id,
            ).length
            const isSelected = selection.kind === 'layer' && selection.layerId === layer.id
            const isActive = activeLayerId === layer.id
            const isIsolated = mode === '2d' && isolatedLayerId === layer.id

            return (
              <div
                key={layer.id}
                className={`gs-layer-card${isSelected || isActive ? ' active' : ''}${isIsolated ? ' isolated' : ''}`}
              >
                <div className="gs-layer-top">
                  <button
                    type="button"
                    className="gs-layer-title-btn"
                    onClick={() => {
                      onSelectLayer(layer.id)
                      onSelect({ kind: 'layer', graphId: graph.id, layerId: layer.id })
                    }}
                  >
                    <span className="gs-color-dot" style={{ backgroundColor: lp.color }} />
                    <span className="gs-layer-name">{layer.name}</span>
                    <span className="gs-layer-meta">
                      Z={lp.stackZ} · {nodeCount}n{refCount > 0 ? ` +${refCount}r` : ''}
                    </span>
                  </button>
                </div>
                <div className="gs-layer-actions">
                  <button
                    type="button"
                    className={`gs-mini-btn${isIsolated ? ' active' : ''}`}
                    title="Edit isolated in 2D top-down view"
                    onClick={() => (isIsolated ? onExitIsolated2d() : onIsolateLayer2d(layer.id))}
                  >
                    {isIsolated ? '3D' : '2D'}
                  </button>
                  <button
                    type="button"
                    className={`gs-mini-btn${!lp.visible ? ' muted' : ''}`}
                    title={lp.visible ? 'Hide layer' : 'Show layer'}
                    onClick={() => onToggleLayerVisible(layer.id)}
                  >
                    {lp.visible ? 'Show' : 'Hid'}
                  </button>
                  <button
                    type="button"
                    className={`gs-mini-btn${lp.locked ? ' warn' : ''}`}
                    title={lp.locked ? 'Unlock layer' : 'Lock layer'}
                    onClick={() => onToggleLayerLocked(layer.id)}
                  >
                    {lp.locked ? 'Lock' : 'Open'}
                  </button>
                  <button
                    type="button"
                    className="gs-mini-btn"
                    title="Move layer higher in stack"
                    onClick={() => onReorderLayer(layer.id, 1)}
                  >
                    ↑
                  </button>
                  <button
                    type="button"
                    className="gs-mini-btn"
                    title="Move layer lower in stack"
                    onClick={() => onReorderLayer(layer.id, -1)}
                  >
                    ↓
                  </button>
                  <button
                    type="button"
                    className="gs-mini-btn"
                    title="Duplicate layer"
                    onClick={() => onDuplicateLayer(layer.id)}
                  >
                    Dup
                  </button>
                  <button
                    type="button"
                    className="gs-mini-btn danger"
                    title="Safe-delete layer"
                    onClick={() => onRequestDeleteLayer(layer.id)}
                  >
                    ×
                  </button>
                </div>
              </div>
            )
          })}
        </div>
      </section>

      {/* Saved Views */}
      <section className="gs-section">
        <div className="gs-section-head">
          <h3>Saved Views ({document.presentation.savedViews.length})</h3>
        </div>
        <div className="gs-inline-add">
          <input
            className="gs-input"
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
              {v.name} ({v.mode.toUpperCase()})
            </button>
            <button type="button" className="gs-mini-btn danger" onClick={() => onDeleteSavedView(v.id)}>
              ×
            </button>
          </div>
        ))}
      </section>

      {/* Scale Fixture Loader (Benchmarking) */}
      <section className="gs-section">
        <div className="gs-section-head">
          <h3>Scale Benchmark Fixtures</h3>
        </div>
        <p className="gs-muted">Load an in-memory representative multilayer fixture to measure live rendering performance:</p>
        <div className="gs-row-actions">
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
