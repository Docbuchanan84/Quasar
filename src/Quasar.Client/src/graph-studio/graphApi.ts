import type {
  GraphDeletionImpact,
  GraphProjectDetail,
  GraphProjectDocument,
  GraphProjectSummary,
  GraphPublishJobRecord,
  GraphPublishPreviewResponse,
  GraphRevisionDiffResult,
  GraphRevisionSummary,
  GraphSchemaChangeImpact,
} from './types.ts'
import { normalizeDocument } from './graphModelUtils.ts'

export class ConcurrencyConflictError extends Error {
  readonly currentRevisionToken: string
  readonly currentContentRevision: number
  readonly updatedUtc: string

  constructor(message: string, currentRevisionToken: string, currentContentRevision: number, updatedUtc: string) {
    super(message)
    this.name = 'ConcurrencyConflictError'
    this.currentRevisionToken = currentRevisionToken
    this.currentContentRevision = currentContentRevision
    this.updatedUtc = updatedUtc
  }
}

export class UnsupportedFormatVersionError extends Error {
  readonly requiredFormatVersion: number

  constructor(message: string, requiredFormatVersion: number) {
    super(message)
    this.name = 'UnsupportedFormatVersionError'
    this.requiredFormatVersion = requiredFormatVersion
  }
}

async function requestJson<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, {
    ...init,
    headers: {
      ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
      ...(init?.headers ?? {}),
    },
  })
  const text = await response.text()
  const payload = text ? (JSON.parse(text) as Record<string, unknown>) : {}

  if (response.status === 409 && payload.code === 'concurrency-conflict') {
    throw new ConcurrencyConflictError(
      String(payload.error ?? 'Project changed in another session.'),
      String(payload.currentRevisionToken ?? ''),
      Number(payload.currentContentRevision ?? 0),
      String(payload.updatedUtc ?? ''),
    )
  }

  if (response.status === 400 && payload.code === 'unsupported-format-version') {
    throw new UnsupportedFormatVersionError(
      String(payload.error ?? 'Graph Studio client version is outdated. Reload before saving.'),
      Number(payload.requiredFormatVersion ?? 2),
    )
  }

  if (!response.ok) {
    throw new Error(String(payload.error ?? `Request failed with HTTP ${response.status}`))
  }

  return payload as T
}

export const graphStudioApi = {
  async listProjects(): Promise<GraphProjectSummary[]> {
    const res = await requestJson<{ projects: GraphProjectSummary[] }>('/api/graph-studio/projects')
    return res.projects
  },

  async createProject(body: {
    template: 'blank' | 'starter' | 'import-existing-tech' | 'sample-multilayer' | 'sample-multiboard' | 'import-json'
    name?: string
    projectId?: string
    namespace?: string
    importJson?: string
  }): Promise<GraphProjectDetail> {
    const res = await requestJson<GraphProjectDetail>('/api/graph-studio/projects', {
      method: 'POST',
      body: JSON.stringify(body),
    })
    return { ...res, document: normalizeDocument(res.document) }
  },

  async getProject(projectId: string): Promise<GraphProjectDetail> {
    const res = await requestJson<GraphProjectDetail>(`/api/graph-studio/projects/${encodeURIComponent(projectId)}`)
    return { ...res, document: normalizeDocument(res.document) }
  },

  async saveDraft(
    projectId: string,
    expectedRevisionToken: string,
    document: GraphProjectDocument,
  ): Promise<GraphProjectDetail> {
    const res = await requestJson<GraphProjectDetail>(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/draft`, {
      method: 'POST',
      headers: {
        'X-Quasar-GraphStudio-Format': '2',
      },
      body: JSON.stringify({ expectedRevisionToken, document, clientFormatVersion: 2 }),
    })
    return { ...res, document: normalizeDocument(res.document) }
  },

  async deleteProject(projectId: string): Promise<void> {
    await requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/delete`, {
      method: 'POST',
      body: JSON.stringify({}),
    })
  },

  async analyzeImpact(
    projectId: string,
    kind: 'node' | 'board' | 'layer' | 'node-type' | 'edge-type' | 'property',
    targetId: string,
    graphId?: string,
  ): Promise<GraphDeletionImpact | GraphSchemaChangeImpact> {
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/impact`, {
      method: 'POST',
      body: JSON.stringify({ kind, graphId: graphId ?? null, targetId }),
    })
  },

  async listRevisions(projectId: string): Promise<GraphRevisionSummary[]> {
    const res = await requestJson<{ revisions: GraphRevisionSummary[] }>(
      `/api/graph-studio/projects/${encodeURIComponent(projectId)}/revisions`,
    )
    return res.revisions
  },

  async createRevision(projectId: string, label: string, note?: string): Promise<GraphRevisionSummary> {
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/revisions`, {
      method: 'POST',
      body: JSON.stringify({ label, note: note ?? '' }),
    })
  },

  async diffRevisions(projectId: string, fromRef: string, toRef: string): Promise<GraphRevisionDiffResult> {
    const qs = new URLSearchParams({ from: fromRef, to: toRef }).toString()
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/revisions/diff?${qs}`)
  },

  async restoreRevision(
    projectId: string,
    revisionId: string,
    expectedRevisionToken: string,
  ): Promise<GraphProjectDetail> {
    const res = await requestJson<GraphProjectDetail>(
      `/api/graph-studio/projects/${encodeURIComponent(projectId)}/revisions/${encodeURIComponent(revisionId)}/restore`,
      {
        method: 'POST',
        body: JSON.stringify({ expectedRevisionToken }),
      },
    )
    return { ...res, document: normalizeDocument(res.document) }
  },

  exportUrl(projectId: string): string {
    return `/api/graph-studio/projects/${encodeURIComponent(projectId)}/export`
  },

  async previewPublish(projectId: string, targetSlug: string): Promise<GraphPublishPreviewResponse> {
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/publish/preview`, {
      method: 'POST',
      body: JSON.stringify({ targetSlug }),
    })
  },

  async submitPublish(
    projectId: string,
    body: { targetSlug: string; expectedBaseSha?: string; title?: string; notes?: string },
  ): Promise<GraphPublishJobRecord> {
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/publish/submit`, {
      method: 'POST',
      body: JSON.stringify(body),
    })
  },

  async listPublishJobs(projectId: string): Promise<GraphPublishJobRecord[]> {
    const res = await requestJson<{ jobs: GraphPublishJobRecord[] }>(
      `/api/graph-studio/projects/${encodeURIComponent(projectId)}/publish/jobs`,
    )
    return res.jobs
  },

  async refreshPublishJob(projectId: string, jobId: string): Promise<GraphPublishJobRecord> {
    return requestJson(
      `/api/graph-studio/projects/${encodeURIComponent(projectId)}/publish/jobs/${encodeURIComponent(jobId)}/refresh`,
      { method: 'POST', body: JSON.stringify({}) },
    )
  },

  async getRuntimeTechStatus(): Promise<{ usingOverride: boolean; sourceLabel: string; nodeCount: number }> {
    return requestJson('/api/graph-studio/runtime-tech-status')
  },

  async applyTestTech(projectId: string): Promise<{ applied: boolean; nodeCount: number; sourceNamespace: string; contentRevision: number }> {
    return requestJson(`/api/graph-studio/projects/${encodeURIComponent(projectId)}/apply-test-tech`, {
      method: 'POST',
      body: JSON.stringify({}),
    })
  },

  async resetRuntimeTech(): Promise<{ usingOverride: boolean; sourceLabel: string; nodeCount: number }> {
    return requestJson('/api/graph-studio/runtime-tech-reset', {
      method: 'POST',
      body: JSON.stringify({}),
    })
  },
}
