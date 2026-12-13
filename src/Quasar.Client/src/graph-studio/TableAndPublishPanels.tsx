import { useState } from 'react'
import { isCrossLayerEdge } from './graphModelUtils.ts'
import type {
  GraphDefinition,
  GraphProjectDocument,
  GraphPublishJobRecord,
  GraphPublishPreviewResponse,
  GraphRevisionDiffResult,
  GraphRevisionSummary,
  GraphValidationReport,
  StudioSelection,
} from './types.ts'

export type TableDataViewProps = {
  document: GraphProjectDocument
  graph: GraphDefinition
  selection: StudioSelection
  searchQuery: string
  onSearchChange: (q: string) => void
  onSelect: (sel: StudioSelection) => void
  onFocusSelection: () => void
  onRenameNode: (nodeId: string, name: string) => void
}

export function TableDataView({
  document,
  graph,
  selection,
  searchQuery,
  onSearchChange,
  onSelect,
  onFocusSelection,
  onRenameNode,
}: TableDataViewProps) {
  const [tableTab, setTableTab] = useState<'nodes' | 'edges' | 'refs'>('nodes')
  const [layerFilter, setLayerFilter] = useState('')
  const [crossOnly, setCrossOnly] = useState(false)

  const q = searchQuery.trim().toLowerCase()
  const selectedIds = new Set(
    selection.kind === 'multi-nodes' ? selection.nodeIds : selection.kind === 'node' ? [selection.nodeId] : [],
  )

  const filteredNodes = graph.nodes.filter((n) => {
    if (layerFilter && n.homeLayerId !== layerFilter) return false
    if (!q) return true
    return n.name.toLowerCase().includes(q) || n.id.toLowerCase().includes(q) || n.summary.toLowerCase().includes(q)
  })

  const filteredEdges = graph.edges.filter((e) => {
    if (crossOnly && !isCrossLayerEdge(graph, e)) return false
    if (!q) return true
    return (
      e.id.toLowerCase().includes(q) ||
      e.sourceNodeId.toLowerCase().includes(q) ||
      e.targetNodeId.toLowerCase().includes(q) ||
      e.edgeTypeId.toLowerCase().includes(q)
    )
  })

  const refs = document.presentation.references.filter((r) => r.graphId === graph.id)

  const toggleNodeCheck = (nodeId: string) => {
    const next = new Set(selectedIds)
    if (next.has(nodeId)) next.delete(nodeId)
    else next.add(nodeId)
    const arr = [...next]
    if (arr.length > 1) onSelect({ kind: 'multi-nodes', graphId: graph.id, nodeIds: arr })
    else if (arr.length === 1) onSelect({ kind: 'node', graphId: graph.id, nodeId: arr[0] })
    else onSelect({ kind: 'graph', graphId: graph.id })
  }

  return (
    <div className="gs-panel-stack">
      <input
        className="gs-input"
        placeholder="Search nodes, edges, IDs…"
        value={searchQuery}
        onChange={(e) => onSearchChange(e.target.value)}
      />
      <div className="gs-segmented">
        <button type="button" className={tableTab === 'nodes' ? 'active' : ''} onClick={() => setTableTab('nodes')}>
          Nodes ({filteredNodes.length})
        </button>
        <button type="button" className={tableTab === 'edges' ? 'active' : ''} onClick={() => setTableTab('edges')}>
          Edges ({filteredEdges.length})
        </button>
        <button type="button" className={tableTab === 'refs' ? 'active' : ''} onClick={() => setTableTab('refs')}>
          Refs ({refs.length})
        </button>
      </div>

      {tableTab === 'nodes' && (
        <>
          <select className="gs-input" value={layerFilter} onChange={(e) => setLayerFilter(e.target.value)}>
            <option value="">All Layers</option>
            {graph.layers.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name}
              </option>
            ))}
          </select>
          <div className="gs-table-wrap">
            <table className="gs-table">
              <thead>
                <tr>
                  <th />
                  <th>Node</th>
                  <th>Layer</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {filteredNodes.slice(0, 200).map((n) => (
                  <tr key={n.id} className={selectedIds.has(n.id) ? 'selected' : ''}>
                    <td>
                      <input type="checkbox" checked={selectedIds.has(n.id)} onChange={() => toggleNodeCheck(n.id)} />
                    </td>
                    <td>
                      <input
                        className="gs-inline-edit"
                        value={n.name}
                        aria-label={`Rename ${n.id}`}
                        onChange={(e) => onRenameNode(n.id, e.target.value)}
                      />
                    </td>
                    <td>{graph.layers.find((l) => l.id === n.homeLayerId)?.name ?? n.homeLayerId}</td>
                    <td>
                      <button
                        type="button"
                        className="gs-mini-btn"
                        onClick={() => {
                          onSelect({ kind: 'node', graphId: graph.id, nodeId: n.id })
                          queueMicrotask(onFocusSelection)
                        }}
                      >
                        Go
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {filteredNodes.length > 200 && <p className="gs-muted">Showing first 200 of {filteredNodes.length} matches.</p>}
          </div>
        </>
      )}

      {tableTab === 'edges' && (
        <>
          <label className="gs-check">
            <input type="checkbox" checked={crossOnly} onChange={(e) => setCrossOnly(e.target.checked)} />
            Cross-layer edges only
          </label>
          <div className="gs-table-wrap">
            <table className="gs-table">
              <thead>
                <tr>
                  <th>Source → Target</th>
                  <th>Type</th>
                </tr>
              </thead>
              <tbody>
                {filteredEdges.slice(0, 200).map((e) => (
                  <tr
                    key={e.id}
                    className={selection.kind === 'edge' && selection.edgeId === e.id ? 'selected' : ''}
                    onClick={() => onSelect({ kind: 'edge', graphId: graph.id, edgeId: e.id })}
                  >
                    <td>
                      {e.sourceNodeId} → {e.targetNodeId}
                    </td>
                    <td>{e.edgeTypeId}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}

      {tableTab === 'refs' && (
        <div className="gs-table-wrap">
          <table className="gs-table">
            <thead>
              <tr>
                <th>Canonical Node</th>
                <th>Host Layer</th>
              </tr>
            </thead>
            <tbody>
              {refs.map((r) => (
                <tr
                  key={r.id}
                  className={selection.kind === 'reference' && selection.referenceId === r.id ? 'selected' : ''}
                  onClick={() => onSelect({ kind: 'reference', graphId: graph.id, referenceId: r.id })}
                >
                  <td>{graph.nodes.find((n) => n.id === r.canonicalNodeId)?.name ?? r.canonicalNodeId}</td>
                  <td>{graph.layers.find((l) => l.id === r.hostLayerId)?.name ?? r.hostLayerId}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  )
}

export type ValidationHistoryPublishProps = {
  projectId: string
  document: GraphProjectDocument
  graph: GraphDefinition
  validation: GraphValidationReport
  technologyParityAvailable: boolean
  compiledTechnologyCount: number
  revisions: readonly GraphRevisionSummary[]
  publishJobs: readonly GraphPublishJobRecord[]
  runtimeTechStatus: { usingOverride: boolean; sourceLabel: string; nodeCount: number } | null
  busy: boolean
  onSelectIssueTarget: (entityId: string | null | undefined) => void
  onSaveNamedRevision: (label: string, note: string) => void
  onCompareRevisions: (fromRef: string, toRef: string) => Promise<GraphRevisionDiffResult>
  onRestoreRevision: (revisionId: string) => void
  onExportDownload: () => void
  onApplyToLiveTest: () => void
  onResetRuntimeTech: () => void
  onPreviewPublish: (targetSlug: string) => Promise<GraphPublishPreviewResponse>
  onSubmitPublish: (targetSlug: string, baseSha: string, title: string, notes: string) => Promise<void>
  onRefreshPublishJob: (jobId: string) => void
}

export function ValidationHistoryPublishPanel({
  document,
  validation,
  technologyParityAvailable,
  compiledTechnologyCount,
  revisions,
  publishJobs,
  runtimeTechStatus,
  busy,
  onSelectIssueTarget,
  onSaveNamedRevision,
  onCompareRevisions,
  onRestoreRevision,
  onExportDownload,
  onApplyToLiveTest,
  onResetRuntimeTech,
  onPreviewPublish,
  onSubmitPublish,
  onRefreshPublishJob,
}: ValidationHistoryPublishProps) {
  const [subTab, setSubTab] = useState<'validation' | 'history' | 'publish'>('validation')
  const [revLabel, setRevLabel] = useState('')
  const [revNote, setRevNote] = useState('')
  const [diffFrom, setDiffFrom] = useState('')
  const [diffResult, setDiffResult] = useState<GraphRevisionDiffResult | null>(null)

  const [targetSlug, setTargetSlug] = useState(document.pack.projectId)
  const [prTitle, setPrTitle] = useState('')
  const [prNotes, setPrNotes] = useState('')
  const [publishPreview, setPublishPreview] = useState<GraphPublishPreviewResponse | null>(null)
  const [publishError, setPublishError] = useState('')

  const errors = validation.issues.filter((i) => i.severity === 'error')
  const warnings = validation.issues.filter((i) => i.severity === 'warning')

  return (
    <div className="gs-panel-stack">
      <div className="gs-segmented">
        <button type="button" className={subTab === 'validation' ? 'active' : ''} onClick={() => setSubTab('validation')}>
          Checks ({errors.length}E/{warnings.length}W)
        </button>
        <button type="button" className={subTab === 'history' ? 'active' : ''} onClick={() => setSubTab('history')}>
          History ({revisions.length})
        </button>
        <button type="button" className={subTab === 'publish' ? 'active' : ''} onClick={() => setSubTab('publish')}>
          Play / PR
        </button>
      </div>

      {/* Validation Tab */}
      {subTab === 'validation' && (
        <section className="gs-section">
          <div className={`gs-status-banner ${errors.length > 0 ? 'error' : 'ok'}`}>
            {errors.length === 0
              ? `Valid (${warnings.length} warning${warnings.length === 1 ? '' : 's'})`
              : `${errors.length} blocking error${errors.length === 1 ? '' : 's'} · ${warnings.length} warning${warnings.length === 1 ? '' : 's'}`}
          </div>
          {technologyParityAvailable && (
            <div className="gs-status-banner ok">
              C# Technology Parity Ready: compiles cleanly to {compiledTechnologyCount} Quasar technologies.
            </div>
          )}
          {validation.issues.length === 0 && <p className="gs-muted">No errors or warnings detected.</p>}
          {validation.issues.map((issue, idx) => (
            <button
              key={`${issue.code}-${idx}`}
              type="button"
              className={`gs-issue-row ${issue.severity}`}
              onClick={() => onSelectIssueTarget(issue.entityId)}
            >
              <strong>
                [{issue.severity.toUpperCase()}] {issue.code}
              </strong>
              <span>{issue.message}</span>
            </button>
          ))}
        </section>
      )}

      {/* Revision History & Diff Tab */}
      {subTab === 'history' && (
        <section className="gs-section">
          <div className="gs-subcard">
            <input
              className="gs-input"
              placeholder="Named revision label…"
              value={revLabel}
              onChange={(e) => setRevLabel(e.target.value)}
            />
            <input
              className="gs-input"
              placeholder="Notes (optional)"
              value={revNote}
              onChange={(e) => setRevNote(e.target.value)}
            />
            <button
              type="button"
              className="gs-btn small primary"
              disabled={busy}
              onClick={() => {
                onSaveNamedRevision(revLabel.trim() || `Checkpoint r${document.pack.contentRevision}`, revNote.trim())
                setRevLabel('')
                setRevNote('')
              }}
            >
              Save Named Revision
            </button>
          </div>

          {revisions.length > 0 && (
            <div className="gs-subcard">
              <span className="gs-field-label">Compare Revision vs Current Draft</span>
              <div className="gs-inline-add">
                <select
                  className="gs-input"
                  value={diffFrom || revisions[0]?.revisionId || ''}
                  onChange={(e) => setDiffFrom(e.target.value)}
                >
                  {revisions.map((r) => (
                    <option key={r.revisionId} value={r.revisionId}>
                      #{r.sequence} · {r.label}
                    </option>
                  ))}
                </select>
                <button
                  type="button"
                  className="gs-btn small"
                  onClick={() => {
                    const target = diffFrom || revisions[0]?.revisionId
                    if (target) void onCompareRevisions(target, 'draft').then(setDiffResult)
                  }}
                >
                  Diff
                </button>
              </div>
              {diffResult && (
                <div className="gs-diff-box">
                  <div className="gs-muted">
                    {diffResult.identical
                      ? 'Draft is identical to selected revision.'
                      : `+${diffResult.semantic.addedNodes.length}/-${diffResult.semantic.removedNodes.length}/~${diffResult.semantic.modifiedNodes.length} nodes · +${diffResult.semantic.addedEdges.length}/-${diffResult.semantic.removedEdges.length} edges`}
                  </div>
                  <pre className="gs-pre">{diffResult.unifiedJsonDiff}</pre>
                </div>
              )}
            </div>
          )}

          {revisions.map((r) => (
            <div key={r.revisionId} className="gs-subcard">
              <div className="gs-section-head">
                <strong>
                  #{r.sequence} · {r.label}
                </strong>
                <button
                  type="button"
                  className="gs-mini-btn"
                  disabled={busy}
                  onClick={() => onRestoreRevision(r.revisionId)}
                >
                  Restore
                </button>
              </div>
              <span className="gs-muted">
                {new Date(r.createdUtc).toLocaleString()} · <code>{r.sha256.slice(0, 10)}</code>
              </span>
              {r.note && <span className="gs-muted">{r.note}</span>}
            </div>
          ))}
        </section>
      )}

      {/* Play Live & GitHub Publishing Tab */}
      {subTab === 'publish' && (
        <section className="gs-section">
          {/* Quick Play on This Host */}
          <div className="gs-subcard">
            <h4 style={{ margin: 0 }}>Play Changes on This Quasar Host</h4>
            <p className="gs-muted">
              Active catalog: <strong>{runtimeTechStatus?.sourceLabel ?? 'Built-in'}</strong>
            </p>
            <div className="gs-row-actions">
              <button
                type="button"
                className="gs-btn small primary"
                disabled={busy || !technologyParityAvailable}
                onClick={onApplyToLiveTest}
              >
                Apply to Live Test Game
              </button>
              {runtimeTechStatus?.usingOverride && (
                <button type="button" className="gs-btn small" disabled={busy} onClick={onResetRuntimeTech}>
                  Reset to Built-In
                </button>
              )}
              <a className="gs-btn small" href="/" style={{ textDecoration: 'none' }}>
                Open Quasar →
              </a>
            </div>
            {!technologyParityAvailable && (
              <p className="gs-muted">
                To play directly in Quasar&apos;s research screen, use nodes bound to <code>tech.civilian-node</code> and preserve the 14 core tech IDs.
              </p>
            )}
          </div>

          {/* Deterministic JSON Export */}
          <div className="gs-subcard">
            <h4 style={{ margin: 0 }}>Portable JSON Export</h4>
            <button type="button" className="gs-btn small" onClick={onExportDownload}>
              Download Deterministic .graph.json
            </button>
          </div>

          {/* GitHub PR Publishing */}
          <div className="gs-subcard">
            <h4 style={{ margin: 0 }}>Submit Pull Request to GitHub</h4>
            <p className="gs-muted">
              Allowlisted path: <code>content/graphs/{targetSlug || '<slug>'}.graph.json</code> · Branch prefix: <code>graph-studio/</code>
            </p>
            <label className="gs-field">
              <span className="gs-field-label">Content Pack Slug</span>
              <input className="gs-input" value={targetSlug} onChange={(e) => setTargetSlug(e.target.value)} />
            </label>
            <button
              type="button"
              className="gs-btn small"
              disabled={busy}
              onClick={() => {
                setPublishError('')
                void onPreviewPublish(targetSlug)
                  .then(setPublishPreview)
                  .catch((err) => setPublishError(err instanceof Error ? err.message : String(err)))
              }}
            >
              Validate &amp; Preview Diff vs main
            </button>

            {publishError && <div className="gs-status-banner error">{publishError}</div>}

            {publishPreview && (
              <div className="gs-diff-box">
                <div className={`gs-status-banner ${publishPreview.canSubmit ? 'ok' : 'warn'}`}>
                  {publishPreview.canSubmit
                    ? `Ready to open PR on ${publishPreview.repositorySlug} (${publishPreview.proposedBranchName})`
                    : publishPreview.blockerMessage ?? 'Submission blocked.'}
                </div>
                {publishPreview.developerReviewRequired && (
                  <div className="gs-status-banner warn">
                    Flagged for Developer Review: contains future/unimplemented behavior bindings.
                  </div>
                )}
                <pre className="gs-pre">{publishPreview.diff.unifiedJsonDiff}</pre>
                {publishPreview.canSubmit && (
                  <>
                    <input
                      className="gs-input"
                      placeholder="PR title (optional)"
                      value={prTitle}
                      onChange={(e) => setPrTitle(e.target.value)}
                    />
                    <textarea
                      className="gs-input"
                      rows={2}
                      placeholder="Author notes for PR description (optional)"
                      value={prNotes}
                      onChange={(e) => setPrNotes(e.target.value)}
                    />
                    <button
                      type="button"
                      className="gs-btn primary"
                      disabled={busy}
                      onClick={() => {
                        setPublishError('')
                        void onSubmitPublish(targetSlug, publishPreview.baseSha, prTitle, prNotes).catch((err) =>
                          setPublishError(err instanceof Error ? err.message : String(err)),
                        )
                      }}
                    >
                      Submit Pull Request to Quasar
                    </button>
                  </>
                )}
              </div>
            )}

            {publishJobs.length > 0 && (
              <div className="gs-panel-stack" style={{ marginTop: '0.5rem' }}>
                <strong>Submitted Pull Requests</strong>
                {publishJobs.map((job) => (
                  <div key={job.jobId} className="gs-view-row">
                    <div>
                      {job.prUrl ? (
                        <a href={job.prUrl} target="_blank" rel="noreferrer" className="gs-link-btn">
                          PR #{job.prNumber} ({job.status}) · CI: {job.ciStatus ?? 'pending'}
                        </a>
                      ) : (
                        <span className="gs-muted">
                          {job.branchName} ({job.status}) {job.errorMessage ?? ''}
                        </span>
                      )}
                    </div>
                    {job.prNumber && (
                      <button type="button" className="gs-mini-btn" onClick={() => onRefreshPublishJob(job.jobId)}>
                        Refresh CI
                      </button>
                    )}
                  </div>
                ))}
              </div>
            )}
          </div>
        </section>
      )}
    </div>
  )
}
