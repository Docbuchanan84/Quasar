import { useEffect, useMemo, useState } from 'react'
import type { ArrivalKind, AutomaticCoursePreview, Snapshot, SpacecraftEndpointConfig } from './lab'

export type PlotInputs = {
  shipId: string
  destinationId: string
  arrivalKind: ArrivalKind
  preferredFlightSeconds?: number
  reservePercent?: number
  lockFlightTime?: boolean
  lockReserve?: boolean
}

export function courseSearchParameters(inputs: Omit<PlotInputs, 'destinationId'>) {
  const { shipId, arrivalKind, preferredFlightSeconds, reservePercent, lockFlightTime } = inputs
  return new URLSearchParams({
    shipId,
    arrivalKind,
    ...(preferredFlightSeconds === undefined ? {} : { preferredFlightSeconds: String(preferredFlightSeconds) }),
    ...(reservePercent === undefined ? {} : { reservePercent: String(reservePercent) }),
    ...(lockFlightTime ? { lockFlightTime: 'true' } : {}),
  })
}

// Preview requests are reads. Input/state changes hide old results immediately and abort late responses.
export function useCoursePreview(
  snapshot: Snapshot | null,
  inputs: PlotInputs | null,
  online: boolean,
  endpoint?: SpacecraftEndpointConfig,
) {
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<{
    key: object
    routes?: AutomaticCoursePreview
    error?: string
  } | null>(null)
  const instanceId = snapshot?.instanceId,
    revision = snapshot?.revision
  const ready = !!snapshot && !snapshot.running && online && !!inputs?.destinationId
  const previewBaseUrl = endpoint?.coursePreviewUrl ?? '/api/lab/course-preview'
  const extraQueryKey = endpoint?.extraQuery ? new URLSearchParams(endpoint.extraQuery).toString() : ''
  const headersJson = endpoint?.headers ? JSON.stringify(endpoint.headers) : ''
  // A return to earlier inputs still needs a fresh preview token.
  const key = useMemo(
    () => ready ? { instanceId, revision, inputs, attempt, previewBaseUrl, extraQueryKey } : null,
    [ready, instanceId, revision, inputs, attempt, previewBaseUrl, extraQueryKey],
  )
  const destinationId = inputs?.destinationId,
    shipId = inputs?.shipId
  const parameters = inputs ? courseSearchParameters(inputs).toString() : ''
  useEffect(() => {
    if (!key) return
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      void (async () => {
        try {
          const qs = new URLSearchParams(parameters)
          qs.set('destinationId', destinationId!)
          if (!endpoint) qs.set('mode', 'auto')
          if (extraQueryKey) {
            for (const [k, v] of new URLSearchParams(extraQueryKey)) qs.set(k, v)
          }
          const headers = headersJson ? (JSON.parse(headersJson) as Record<string, string>) : undefined
          const response = await fetch(
            `${previewBaseUrl}?${qs.toString()}`,
            {
              cache: 'no-store',
              headers,
              signal: AbortSignal.any([
                controller.signal,
                AbortSignal.timeout(10000),
              ]),
            },
          )
          const data = await response.json()
          if (!response.ok)
            throw new Error(data.error ?? 'Course planning failed.')
          const routes = data as AutomaticCoursePreview
          const stale = [routes.fastest, routes.lowestManeuverCost, routes.tuned, routes.mostDirect].some(
            (preview) => preview && (
              preview.instanceId !== instanceId ||
              preview.revision !== revision ||
              preview.shipId !== shipId ||
              preview.destinationId !== destinationId
            ),
          )
          if (stale)
            throw new Error(
              'State changed during planning. Refresh state and recalculate.',
            )
          if (!controller.signal.aborted) setResult({ key, routes })
        } catch (error) {
          if (!controller.signal.aborted)
            setResult({
              key,
              error:
                error instanceof Error
                  ? error.message
                  : 'Course planning failed.',
            })
        }
      })()
    }, 250)
    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [key, destinationId, instanceId, revision, shipId, parameters, endpoint, previewBaseUrl, extraQueryKey, headersJson])
  const current = result?.key === key ? result : null
  return {
    routes: current?.routes ?? null,
    error: current?.error,
    loading: ready && !current,
    recalculate: () => setAttempt((value) => value + 1),
  }
}
