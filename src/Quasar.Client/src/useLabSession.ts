import { useCallback, useEffect, useRef, useState } from 'react'
import { type Snapshot } from './lab'
import {
  CampaignError,
  campaignRequest,
  checkpointName,
  type CampaignAction,
  type CampaignSession,
  type CampaignStatus,
  type Checkpoint,
  type SessionVersion,
} from './campaigns'

type Message = { text: string; error?: boolean }

const runningRefreshMs = 250
const idleRefreshMs = 500
const campaignRefreshMs = 1000

class LabScopeUnavailable extends Error {}

async function readSnapshot<T>(path: string): Promise<T | null> {
  const response = await fetch(path, {
    cache: 'no-store',
    signal: AbortSignal.timeout(5000),
  })
  if (response.status === 409 || response.status === 422) return null
  if (response.status === 404 && path !== '/api/lab') {
    const problem = await response.json().catch(() => null)
    throw new LabScopeUnavailable(problem?.error ?? 'This body is unavailable in the active campaign.')
  }
  if (!response.ok) throw new Error('Host state unavailable')
  return await response.json() as T
}

type SessionTransport<T> = {
  snapshotPath: string
  commandPath: (operation: string) => string
  reconcile?: (previous: T, next: T) => void
}

const systemTransport: SessionTransport<Snapshot> = {
  snapshotPath: '/api/lab',
  commandPath: () => '/api/lab/commands',
  reconcile(previous, next) {
    // The maps share the same sampled path. Keep its identity stable across ticks.
    if (JSON.stringify(previous.world.trajectory) === JSON.stringify(next.world.trajectory))
      next.world.trajectory = previous.world.trajectory
  },
}

export function useLabSession(onInstanceChange: (next: Snapshot | null) => void) {
  return useVersionedLabSession(systemTransport, onInstanceChange)
}

export function useVersionedLabSession<T extends SessionVersion & { running: boolean }>(
  { snapshotPath, commandPath, reconcile }: SessionTransport<T>,
  onInstanceChange?: (next: T | null) => void,
) {
  const [snapshot, setSnapshot] = useState<T | null>(null)
  const [status, setStatus] = useState<CampaignStatus | null>(null)
  const [online, setOnline] = useState(false)
  const [pending, setPending] = useState(false)
  const [notice, setNotice] = useState('')
  const [scopeNotice, setScopeNotice] = useState('')
  const [campaignMessage, setCampaignMessage] = useState<Message | null>(null)
  const latest = useRef<T | null>(null)
  const latestStatus = useRef<CampaignStatus | null>(null)
  const clientId = useRef<string | null>(null)
  const busy = useRef(false)
  const polling = useRef(false)
  const lastCampaignRefresh = useRef(-Infinity)
  // A poll started before a mutation must never reinstall the old world.
  const generation = useRef(0)

  const accept = useCallback(
    (next: T | null) => {
      const previous = latest.current
      if (previous?.instanceId !== next?.instanceId) {
        clientId.current = next ? crypto.randomUUID() : null
        onInstanceChange?.(next)
      }
      if (
        !next ||
        previous?.instanceId !== next.instanceId ||
        next.revision > previous.revision
      ) {
        if (next && previous?.instanceId === next.instanceId)
          reconcile?.(previous, next)
        latest.current = next
        setSnapshot(next)
      }
    },
    [onInstanceChange, reconcile],
  )

  const refresh = useCallback(
    async (duringMutation = false, allowSnapshotOnly = false) => {
      if (!duringMutation && (polling.current || busy.current)) return
      const requestGeneration = generation.current
      if (!duringMutation) polling.current = true
      try {
        const previous = latest.current
        if (allowSnapshotOnly && previous?.running &&
            performance.now() - lastCampaignRefresh.current < campaignRefreshMs) {
          const next = await readSnapshot<T>(snapshotPath)
          if (requestGeneration !== generation.current) return
          if (next?.instanceId === previous.instanceId) {
            accept(next)
            setOnline(true)
            if (next.running) return
          }
        }
        const nextStatus = await campaignRequest<CampaignStatus>('/status')
        let unavailable = ''
        const next = nextStatus.campaign
          ? await readSnapshot<T>(snapshotPath).catch((error: unknown) => {
              if (!(error instanceof LabScopeUnavailable)) throw error
              unavailable = error.message
              return null
            })
          : null
        if (nextStatus.campaign && !unavailable && next?.instanceId !== nextStatus.instanceId)
          throw new Error('Campaign changed while refreshing')
        if (requestGeneration !== generation.current) return
        accept(next)
        setScopeNotice(unavailable)
        lastCampaignRefresh.current = performance.now()
        // A paused, unchanged campaign needs no React update or map redraw.
        if (
          JSON.stringify(latestStatus.current) !== JSON.stringify(nextStatus)
        ) {
          latestStatus.current = nextStatus
          setStatus(nextStatus)
        }
        setOnline(true)
      } catch {
        if (requestGeneration === generation.current) setOnline(false)
      } finally {
        if (!duringMutation) polling.current = false
      }
    },
    [accept, snapshotPath],
  )

  useEffect(() => {
    let timer: number
    const poll = (allowSnapshotOnly: boolean) => {
      if (document.hidden) return
      void refresh(false, allowSnapshotOnly)
      timer = window.setTimeout(() => poll(true),
        latest.current?.running ? runningRefreshMs : idleRefreshMs)
    }
    const resume = () => {
      clearTimeout(timer)
      poll(false)
    }
    const invalidate = () => {
      ++generation.current
    }
    const offline = () => {
      invalidate()
      setOnline(false)
    }
    timer = window.setTimeout(resume, 0)
    document.addEventListener('visibilitychange', resume)
    window.addEventListener('online', resume)
    window.addEventListener('offline', offline)
    return () => {
      invalidate()
      clearTimeout(timer)
      document.removeEventListener('visibilitychange', resume)
      window.removeEventListener('online', resume)
      window.removeEventListener('offline', offline)
    }
  }, [refresh])

  function beginMutation() {
    busy.current = true
    ++generation.current
    setPending(true)
  }

  async function finishMutation() {
    await refresh(true)
    busy.current = false
    setPending(false)
  }

  async function command(
    operation: string,
    extra: Record<string, unknown> = {},
    expected?: SessionVersion,
    onSnapshot?: (result: T) => void,
  ) {
    const state = latest.current
    if (!online || !state || busy.current) return false
    if (expected && (expected.instanceId !== state.instanceId || expected.revision !== state.revision)) {
      setNotice('State changed. Review the refreshed view before trying again.')
      return false
    }
    beginMutation()
    setNotice('')
    try {
      const path = commandPath(operation)
      const response = await fetch(path, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          instanceId: state.instanceId,
          revision: state.revision,
          clientId: clientId.current,
          operation,
          ...extra,
        }),
        signal: AbortSignal.timeout(5000),
      })
      const result = await response.json()
      if (!response.ok) setNotice(result.error ?? 'Command rejected.')
      else if (path === `${snapshotPath}/commands`) {
        accept(result)
        onSnapshot?.(result)
      }
      return response.ok
    } catch {
      setNotice(
        'Command outcome uncertain. Check the refreshed state before trying again.',
      )
      return false
    } finally {
      await finishMutation()
    }
  }

  async function campaignAction(
    { route, ...fields }: CampaignAction,
    expectedInstance: string,
  ) {
    const current = latestStatus.current
    if (!online || !current || busy.current) return false
    if (current.instanceId !== expectedInstance) {
      setCampaignMessage({
        error: true,
        text: 'The active session changed. Review the current campaign before trying again.',
      })
      return false
    }
    beginMutation()
    setCampaignMessage(null)
    let submitted = false
    try {
      // Continuous processing can advance between polls. Check the version
      // immediately before sending, without renewing a confirmation for another world.
      const version = await campaignRequest<CampaignStatus>('/status')
      if (version.instanceId !== expectedInstance)
        throw new CampaignError(
          'The active session changed. Review the current campaign before trying again.',
        )
      submitted = true
      const result = await campaignRequest<Checkpoint | CampaignSession>(
        `/${route}`,
        AbortSignal.timeout(15000),
        { instanceId: expectedInstance, revision: version.revision, ...fields },
      )
      if ('kind' in result) {
        setCampaignMessage({ text: `Saved “${checkpointName(result)}”.` })
      } else {
        // Hold all lab commands until a fresh authoritative snapshot arrives.
        accept(null)
        const replacement = { ...result, autosave: version.autosave }
        latestStatus.current = replacement
        setStatus(replacement)
        setNotice('')
        setCampaignMessage({
          text:
            route === 'new'
              ? 'Campaign created. Time is paused.'
              : route === 'save-as'
                ? 'Saved as new campaign. Time is paused.'
                : 'Campaign loaded. Time is paused.',
        })
      }
      return true
    } catch (error) {
      setCampaignMessage({
        error: true,
        text:
          error instanceof CampaignError
            ? error.message
            : submitted
              ? 'Campaign operation outcome uncertain. Check the refreshed campaign and saves before trying again.'
              : 'Could not check the current session. Refresh state before trying again.',
      })
      return false
    } finally {
      await finishMutation()
    }
  }

  return {
    snapshot,
    status,
    online,
    pending,
    notice,
    scopeNotice,
    campaignMessage,
    refresh,
    command,
    campaignAction,
  }
}
