import { useEffect, useState } from 'react'
import type { BodyDefinition } from './planetary'

export function useBodyDefinition(bodyId: string, instanceId: string, online: boolean) {
  const key = `${instanceId}:${bodyId}`
  const [result, setResult] = useState<{ key: string; definition?: BodyDefinition; error?: string }>()
  const [retry, setRetry] = useState(0)
  const current = result?.key === key ? result : undefined
  const loaded = !!current?.definition

  useEffect(() => {
    if (!instanceId || !online || loaded) return
    const request = new AbortController()
    const read = async () => {
      try {
        const response = await fetch(`/api/lab/celestial/${encodeURIComponent(bodyId)}/definition`, {
          cache: 'no-store',
          signal: AbortSignal.any([request.signal, AbortSignal.timeout(5000)]),
        })
        if (!response.ok) throw new Error('Body definition could not be read.')
        const definition: BodyDefinition = await response.json()
        if (request.signal.aborted) return
        if (definition.bodyId !== bodyId || definition.instanceId !== instanceId)
          throw new Error('The campaign changed. Refresh this body to inspect its definition.')
        setResult({ key, definition })
      } catch (error) {
        if (!request.signal.aborted)
          setResult({ key, error: error instanceof Error ? error.message : 'Body definition could not be read.' })
      }
    }
    void read()
    return () => request.abort()
  }, [bodyId, instanceId, key, loaded, online, retry])

  return { ...current, refresh: () => setRetry((value) => value + 1) }
}
