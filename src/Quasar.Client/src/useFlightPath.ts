import { useEffect, useMemo, useRef, useState } from 'react'
import type { CourseLayer, FlightForecast, LabObject, Snapshot, SpacecraftEndpointConfig } from './lab'

const dayTicks = 864_000_000_000n

export function useFlightPath(
  snapshot: Snapshot | null,
  ship: LabObject | undefined,
  enabled: boolean,
  endpoint?: SpacecraftEndpointConfig,
) {
  const [result, setResult] = useState<{ key: string; data?: FlightForecast; tick?: string } | null>(null)
  const [retry, setRetry] = useState(0)
  const tick = snapshot?.world.elapsedTicks
  const requestTick = useRef(tick)
  useEffect(() => { requestTick.current = tick }, [tick])
  const instance = snapshot?.instanceId
  const shipId = ship?.id
  const version = shipId ? snapshot?.flightPathVersions?.[shipId] : undefined
  const pathUrl = shipId
    ? (endpoint ? endpoint.flightPathUrl(shipId) : `/api/lab/spacecraft/${encodeURIComponent(shipId)}/flight-path`)
    : null
  const headersJson = endpoint?.headers ? JSON.stringify(endpoint.headers) : ''
  const key = enabled && instance && shipId && version && pathUrl ? JSON.stringify([instance, shipId, version, pathUrl]) : null
  const current = key && result?.key === key ? result : null
  const path = current?.data?.path
  const now = tick === undefined ? null : BigInt(tick)
  const end = path ? BigInt(path.endTicks) : null
  const needsRefresh = path && now !== null && end !== null &&
    (now >= end || now - BigInt(path.startTicks) >= 5n * dayTicks)
  const failedAt = current && !path ? current.tick : undefined
  // Stable between polls while one request is running. Large clock jumps can refresh immediately after it.
  const requestKey = key && (!current || needsRefresh || failedAt !== undefined && failedAt !== tick)
    ? JSON.stringify([key, path?.startTicks ?? failedAt, retry]) : null
  useEffect(() => {
    if (!key || !current || path) return
    const timer = window.setTimeout(() => {
      setResult((previous) => previous === current ? null : previous)
      setRetry((value) => value + 1)
    }, 3000)
    return () => clearTimeout(timer)
  }, [key, current, path])
  useEffect(() => {
    if (!requestKey || !shipId || !key || !pathUrl) return
    const targetUrl = pathUrl
    const responseKey = key
    const controller = new AbortController()
    const headers = headersJson ? (JSON.parse(headersJson) as Record<string, string>) : undefined
    let started = false
    function start() {
      if (document.hidden) return
      if (started) return
      started = true
      void (async () => {
        try {
          const response = await fetch(targetUrl, {
            cache: 'no-store',
            headers,
            signal: AbortSignal.any([controller.signal, AbortSignal.timeout(5000)]),
          })
          if (!response.ok) throw new Error('Flight forecast unavailable')
          const data: FlightForecast = await response.json()
          if (!controller.signal.aborted) {
            const returnedKey = JSON.stringify([data.instanceId, data.shipId, data.pathVersion, targetUrl])
            setResult({ key: returnedKey, data })
          }
        } catch {
          if (!controller.signal.aborted) setResult({ key: responseKey, tick: requestTick.current })
        }
      })()
    }
    const timer = window.setTimeout(start, 150)
    document.addEventListener('visibilitychange', start)
    return () => {
      clearTimeout(timer)
      document.removeEventListener('visibilitychange', start)
      controller.abort()
    }
  }, [requestKey, key, shipId, pathUrl, headersJson])

  const position = ship?.position
  const velocity = ship?.velocityKmPerSecond
  const followsOrder = ship?.navigation?.hasCourse
  const layer = useMemo<CourseLayer | null>(() => {
    if (!path || now === null || now < BigInt(path.startTicks) || !tick || !position || !velocity) return null
    const remaining = path.points.filter((point) => BigInt(point.atTicks) > now)
    if (!remaining.length) return null
    return {
      kind: 'forecast',
      followsOrder,
      trajectory: { points: [{ atTicks: tick, positionKm: position, velocityKmPerSecond: velocity }, ...remaining] },
      transitionTicks: new Set(path.gravityTransitions.map((transition) => transition.atTicks)),
    }
  }, [path, now, tick, position, velocity, followsOrder])
  return {
    layer,
    endTicks: layer ? path?.endTicks : undefined,
    unavailable: !!current && !path,
    loading: !!key && !current,
    refresh: () => {
      setResult(null)
      setRetry((value) => value + 1)
    },
  }
}
