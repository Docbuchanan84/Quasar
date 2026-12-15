import type { CampaignFamily, GlobalObjectRef, SectorAddress } from '../map-multiscale/types.ts'

export type EngineeringTab = 'components' | 'ships'

export type AppRoute =
  | { readonly view: 'menu' }
  | {
      readonly view: 'campaign-map'
      readonly family: CampaignFamily
      readonly campaignId: string
      readonly initialSelect?: GlobalObjectRef
      readonly legacySelectId?: string
    }
  | {
      readonly view: 'campaign-details'
      readonly family: CampaignFamily
      readonly campaignId: string
      readonly target: GlobalObjectRef
    }
  | {
      readonly view: 'campaign-engineering'
      readonly family: CampaignFamily | null
      readonly campaignId: string | null
      readonly tab: EngineeringTab
    }
  | {
      readonly view: 'campaign-economy'
      readonly family: CampaignFamily
      readonly campaignId: string
    }
  | {
      readonly view: 'campaign-operations'
      readonly family: CampaignFamily
      readonly campaignId: string
      readonly filterSystemId?: string
      readonly filterBodyId?: string
      readonly filterEntityId?: string
      readonly filterLabel?: string
    }
  | {
      readonly view: 'campaign-events'
      readonly family: CampaignFamily
      readonly campaignId: string
    }
  | {
      readonly view: 'tools'
      readonly family: CampaignFamily | null
      readonly campaignId: string | null
    }
  | {
      readonly view: 'legacy-body'
      readonly bodyId: string
    }

function parseFamily(raw: string | null): CampaignFamily | null {
  if (raw === 'legacy' || raw === 'seeded') return raw
  return null
}

function parseSectorHint(params: URLSearchParams): SectorAddress | undefined {
  const sx = params.get('sx')
  const sy = params.get('sy')
  const sz = params.get('sz')
  if (sx === null || sy === null || sz === null) return undefined
  const x = Number(sx)
  const y = Number(sy)
  const z = Number(sz)
  if (Number.isInteger(x) && Number.isInteger(y) && Number.isInteger(z)) {
    return { x, y, z }
  }
  return undefined
}

export function encodeObjectRefParams(ref: GlobalObjectRef, params: URLSearchParams): void {
  params.set('kind', ref.kind)
  switch (ref.kind) {
    case 'region':
      params.set('object', ref.regionId)
      break
    case 'system':
      params.set('system', ref.systemId)
      if (ref.sectorHint) {
        params.set('sx', String(ref.sectorHint.x))
        params.set('sy', String(ref.sectorHint.y))
        params.set('sz', String(ref.sectorHint.z))
      }
      break
    case 'body':
      params.set('system', ref.systemId)
      params.set('object', ref.bodyId)
      if (ref.bodyKind) params.set('bodyKind', ref.bodyKind)
      if (ref.sectorHint) {
        params.set('sx', String(ref.sectorHint.x))
        params.set('sy', String(ref.sectorHint.y))
        params.set('sz', String(ref.sectorHint.z))
      }
      break
    case 'belt':
      params.set('system', ref.systemId)
      params.set('object', ref.beltId)
      if (ref.sectorHint) {
        params.set('sx', String(ref.sectorHint.x))
        params.set('sy', String(ref.sectorHint.y))
        params.set('sz', String(ref.sectorHint.z))
      }
      break
    case 'spacecraft':
      if (ref.systemId) params.set('system', ref.systemId)
      params.set('object', ref.spacecraftId)
      break
    case 'installation':
      params.set('system', ref.systemId)
      params.set('object', ref.installationId)
      if (ref.bodyId) params.set('body', ref.bodyId)
      if (ref.sectorHint) {
        params.set('sx', String(ref.sectorHint.x))
        params.set('sy', String(ref.sectorHint.y))
        params.set('sz', String(ref.sectorHint.z))
      }
      break
    case 'surface-vehicle':
      params.set('system', ref.systemId)
      params.set('body', ref.bodyId)
      params.set('object', ref.vehicleId)
      if (ref.sectorHint) {
        params.set('sx', String(ref.sectorHint.x))
        params.set('sy', String(ref.sectorHint.y))
        params.set('sz', String(ref.sectorHint.z))
      }
      break
  }
}

export function decodeObjectRefParams(params: URLSearchParams): GlobalObjectRef | undefined {
  const kind = params.get('kind')
  const system = params.get('system')
  const object = params.get('object')
  const body = params.get('body')
  const sectorHint = parseSectorHint(params)

  switch (kind) {
    case 'region':
      return object ? { kind: 'region', regionId: object } : undefined
    case 'system':
      return system ? { kind: 'system', systemId: system, sectorHint } : undefined
    case 'body': {
      if (!system || !object) return undefined
      const bk = params.get('bodyKind')
      const bodyKind =
        bk === 'star' || bk === 'planet' || bk === 'moon' || bk === 'small-body' ? bk : undefined
      return { kind: 'body', systemId: system, bodyId: object, bodyKind, sectorHint }
    }
    case 'belt':
      return system && object ? { kind: 'belt', systemId: system, beltId: object, sectorHint } : undefined
    case 'spacecraft':
      return object ? { kind: 'spacecraft', systemId: system || null, spacecraftId: object } : undefined
    case 'installation':
      return system && object
        ? { kind: 'installation', systemId: system, bodyId: body || null, installationId: object, sectorHint }
        : undefined
    case 'surface-vehicle':
      return system && body && object
        ? { kind: 'surface-vehicle', systemId: system, bodyId: body, vehicleId: object, sectorHint }
        : undefined
    default:
      return undefined
  }
}

export function parseRouteUrl(pathname: string, search: string): AppRoute {
  const params = new URLSearchParams(search)
  const cleanPath = pathname.replace(/\/+$/, '') || '/'

  // Legacy compatibility: /?body=<id> (including planet-geography-test)
  const legacyBody = params.get('body')
  if (cleanPath === '/' && legacyBody) {
    return { view: 'legacy-body', bodyId: legacyBody }
  }

  // Legacy compatibility: /?select=<id> opens legacy active campaign map with item selected
  const legacySelect = params.get('select')
  if (cleanPath === '/' && legacySelect) {
    return {
      view: 'campaign-map',
      family: 'legacy',
      campaignId: 'active',
      legacySelectId: legacySelect,
    }
  }

  if (cleanPath === '/campaign/map') {
    const family = parseFamily(params.get('family'))
    const campaignId = params.get('campaign')
    if (family && campaignId) {
      return {
        view: 'campaign-map',
        family,
        campaignId,
        initialSelect: decodeObjectRefParams(params),
      }
    }
    return { view: 'menu' }
  }

  if (cleanPath === '/campaign/details') {
    const family = parseFamily(params.get('family'))
    const campaignId = params.get('campaign')
    const target = decodeObjectRefParams(params)
    if (family && campaignId && target) {
      return { view: 'campaign-details', family, campaignId, target }
    }
    return { view: 'menu' }
  }

  if (cleanPath === '/campaign/engineering' || cleanPath === '/torch-designer') {
    const tabRaw = params.get('tab')
    return {
      view: 'campaign-engineering',
      family: parseFamily(params.get('family')),
      campaignId: params.get('campaign'),
      tab: tabRaw === 'ships' ? 'ships' : 'components',
    }
  }

  if (cleanPath === '/campaign/economy') {
    const family = parseFamily(params.get('family'))
    const campaignId = params.get('campaign')
    if (family && campaignId) {
      return { view: 'campaign-economy', family, campaignId }
    }
    return { view: 'menu' }
  }

  if (cleanPath === '/campaign/operations') {
    const family = parseFamily(params.get('family'))
    const campaignId = params.get('campaign')
    if (family && campaignId) {
      return {
        view: 'campaign-operations',
        family,
        campaignId,
        filterSystemId: params.get('system') ?? undefined,
        filterBodyId: params.get('body') ?? undefined,
        filterEntityId: params.get('entity') ?? undefined,
        filterLabel: params.get('label') ?? undefined,
      }
    }
    return { view: 'menu' }
  }

  if (cleanPath === '/campaign/events') {
    const family = parseFamily(params.get('family'))
    const campaignId = params.get('campaign')
    if (family && campaignId) {
      return { view: 'campaign-events', family, campaignId }
    }
    return { view: 'menu' }
  }

  if (cleanPath === '/tools') {
    return {
      view: 'tools',
      family: parseFamily(params.get('family')),
      campaignId: params.get('campaign'),
    }
  }

  return { view: 'menu' }
}

export function buildRouteUrl(route: AppRoute): string {
  switch (route.view) {
    case 'menu':
      return '/'
    case 'legacy-body':
      return `/?body=${encodeURIComponent(route.bodyId)}`
    case 'campaign-map': {
      const params = new URLSearchParams({ family: route.family, campaign: route.campaignId })
      if (route.initialSelect) encodeObjectRefParams(route.initialSelect, params)
      return `/campaign/map?${params.toString()}`
    }
    case 'campaign-details': {
      const params = new URLSearchParams({ family: route.family, campaign: route.campaignId })
      encodeObjectRefParams(route.target, params)
      return `/campaign/details?${params.toString()}`
    }
    case 'campaign-engineering': {
      const params = new URLSearchParams()
      if (route.family) params.set('family', route.family)
      if (route.campaignId) params.set('campaign', route.campaignId)
      if (route.tab !== 'components') params.set('tab', route.tab)
      const qs = params.toString()
      return qs ? `/campaign/engineering?${qs}` : '/campaign/engineering'
    }
    case 'campaign-economy': {
      const params = new URLSearchParams({ family: route.family, campaign: route.campaignId })
      return `/campaign/economy?${params.toString()}`
    }
    case 'campaign-operations': {
      const params = new URLSearchParams({ family: route.family, campaign: route.campaignId })
      if (route.filterSystemId) params.set('system', route.filterSystemId)
      if (route.filterBodyId) params.set('body', route.filterBodyId)
      if (route.filterEntityId) params.set('entity', route.filterEntityId)
      if (route.filterLabel) params.set('label', route.filterLabel)
      return `/campaign/operations?${params.toString()}`
    }
    case 'campaign-events': {
      const params = new URLSearchParams({ family: route.family, campaign: route.campaignId })
      return `/campaign/events?${params.toString()}`
    }
    case 'tools': {
      const params = new URLSearchParams()
      if (route.family) params.set('family', route.family)
      if (route.campaignId) params.set('campaign', route.campaignId)
      const qs = params.toString()
      return qs ? `/tools?${qs}` : '/tools'
    }
  }
}
