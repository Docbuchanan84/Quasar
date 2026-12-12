import { visibleTerrainPlan, type TerrainPlan, type TerrainView, type TileAddress } from './terrainTiles.ts'

export type SurfaceImagery = {
  readonly root: string
  readonly overviewUrl: string
  readonly credit: string
  readonly sourceUrl: string
}

export type SurfaceImageryTile = { address: TileAddress; url: string }

// The detail tier has eight columns by four rows of 512-pixel textures.
const detailLevel = 2

function map(name: string, credit: string, sourceUrl: string): SurfaceImagery {
  const root = `/surface-imagery/v1/${name}`
  return { root, overviewUrl: `${root}/overview.webp`, credit, sourceUrl }
}

const surveys = new Map<string, SurfaceImagery>([
  ['planet-earth', map('earth', 'NASA Blue Marble', 'https://science.nasa.gov/earth/earth-observatory/blue-marble-next-generation/base-map/')],
  ['moon-moon', map('luna', 'NASA LRO / LROC WAC mosaic', 'https://data.lroc.im-ldi.com/lroc/view_rdr_product/WAC_GLOBAL_E000N0000_016P')],
  ['planet-mars', map('mars', 'NASA Viking colorized mosaic', 'https://astrogeology.usgs.gov/search/map/mars-viking-global-products')],
  ['planet-mercury', map('mercury', 'NASA MESSENGER enhanced color', 'https://astrogeology.usgs.gov/search/map/mercury-messenger-global-products')],
  ['planet-venus', map('venus', 'NASA / USGS Magellan radar mosaic', 'https://astrogeology.usgs.gov/search/map/venus_magellan_global_c3_mdir_mosaic_2025m')],
])

export const surveyedSurfaceImagery = (bodyId: string) => surveys.get(bodyId)

export function visibleSurfaceImagery(view: TerrainView): TerrainPlan | null {
  if (view.fullMapPixels < 1920) return null
  const plan = visibleTerrainPlan(view, detailLevel)
  return plan.level === detailLevel ? plan : null
}

export function imageryTiles(imagery: SurfaceImagery, plan: TerrainPlan): SurfaceImageryTile[] {
  return plan.tiles.map((address) => ({
    address, url: `${imagery.root}/${address.x}-${address.y}.webp`,
  }))
}
