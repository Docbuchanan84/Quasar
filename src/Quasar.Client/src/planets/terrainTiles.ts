export type TerrainLayer = 'imagery' | 'elevation' | 'relief' | 'water' | 'geology' | 'resources'

export type TileAddress = { level: number; x: number; y: number }

export type TerrainTile = TileAddress & {
  side: number
  heightsMetres: (number | null)[]
  bedMetres?: (number | null)[] | null
  liquidSurfacesMetres?: (number | null)[] | null
  hydrologyClasses?: (string | null)[] | null
  riverLines?: number[][][] | null
  geologyUnits?: (string | null)[] | null
  resourceMaterials?: (string | null)[] | null
  worldVersion?: string | null
  source?: string | null
  verticalDatum?: string | null
  tileSpacingKm?: number | null
}

export type TerrainBounds = { west: number; east: number; north: number; south: number }

export type TerrainView = {
  bounds: TerrainBounds
  fullMapPixels: number
}

export type TerrainStyle = {
  layer: TerrainLayer
  contours: boolean
  bathymetry: boolean
  intervalMetres: number
}

export type TerrainVisual = { tile: TerrainTile; canvas: HTMLCanvasElement }

export type TerrainPlan = { level: number; tiles: TileAddress[]; key: string }

const maxVisibleTiles = 16

export const tileKey = ({ level, x, y }: TileAddress) => `${level}/${x}/${y}`

export function tileBounds({ level, x, y }: TileAddress): TerrainBounds {
  const step = 180 / 2 ** level
  return { west: -180 + x * step, east: -180 + (x + 1) * step, north: 90 - y * step, south: 90 - (y + 1) * step }
}

export function visibleTerrainPlan({ bounds, fullMapPixels }: TerrainView, maximumLevel: number): TerrainPlan {
  const targetLevel = Math.max(0, Math.min(maximumLevel, Math.floor(Math.log2(Math.max(1, fullMapPixels / 480)))))
  for (let level = targetLevel; level >= 0; level--) {
    const rows = 2 ** level
    const columns = 2 * rows
    const step = 180 / rows
    const firstX = Math.floor((bounds.west + 180) / step)
    const lastX = Math.max(firstX, Math.ceil((bounds.east + 180) / step) - 1)
    const firstY = Math.max(0, Math.min(rows - 1, Math.floor((90 - bounds.north) / step)))
    const lastY = Math.min(rows - 1, Math.max(firstY, Math.ceil((90 - bounds.south) / step) - 1))
    const countX = Math.min(columns, lastX - firstX + 1)
    if (countX * (lastY - firstY + 1) > maxVisibleTiles) continue
    const tiles: TileAddress[] = []
    for (let y = firstY; y <= lastY; y++) {
      for (let i = 0; i < countX; i++) {
        const x = ((firstX + i) % columns + columns) % columns
        tiles.push({ level, x, y })
      }
    }
    tiles.sort((left, right) => left.y - right.y || left.x - right.x)
    return { level, tiles, key: tiles.map(tileKey).join(',') }
  }
  // Level zero always has just two tiles.
  return { level: 0, tiles: [], key: '' }
}

export function contourStepAtLeast(value: number) {
  const magnitude = 10 ** Math.floor(Math.log10(Math.max(1, value)))
  return (value <= magnitude ? 1 : value <= 2 * magnitude ? 2 : value <= 5 * magnitude ? 5 : 10) * magnitude
}

export function contourValues(tile: TerrainTile, bathymetry: boolean) {
  if (!bathymetry) return tile.heightsMetres
  return (tile.bedMetres ?? []).map((bed, i) => {
    const surface = tile.liquidSurfacesMetres?.[i]
    return bed != null && surface != null && surface >= bed ? bed - surface : null
  })
}

export function automaticContourStep(tiles: TerrainTile[], uncertaintyMetres: number | null, previous: number, bathymetry: boolean) {
  let low = Infinity
  let high = -Infinity
  for (const tile of tiles) {
    for (const value of contourValues(tile, bathymetry)) {
      if (value == null) continue
      low = Math.min(low, value)
      high = Math.max(high, value)
    }
  }
  const minimum = contourStepAtLeast(uncertaintyMetres ?? 1)
  const desired = Math.max(minimum, (high - low) / 16)
  if (previous >= minimum && desired >= previous * 0.52 && desired <= previous * 1.3) return previous
  return contourStepAtLeast(desired)
}

export type ContourSegment = {
  x1: number; y1: number; x2: number; y2: number; metres: number; major: boolean
}
type EdgePoint = { x: number; y: number }

export function contourSegments(values: (number | null)[], side: number, interval: number): ContourSegment[] {
  const result: ContourSegment[] = []
  const divisions = side - 1
  if (divisions < 1 || !Number.isFinite(interval) || interval <= 0) return result
  const majorEvery = 5
  for (let row = 0; row < divisions; row++) {
    for (let column = 0; column < divisions; column++) {
      const i = row * side + column
      const a = values[i], b = values[i + 1], c = values[i + side + 1], d = values[i + side]
      if (a == null || b == null || c == null || d == null) continue
      const first = Math.ceil(Math.min(a, b, c, d) / interval)
      const last = Math.floor(Math.max(a, b, c, d) / interval)
      if (last < first) continue
      for (let index = first; index <= last; index++) {
        const metres = index * interval
        const aHigh = a >= metres, bHigh = b >= metres, cHigh = c >= metres, dHigh = d >= metres
        const edges: EdgePoint[] = []
        const across = (start: number, end: number) => (metres - start) / (end - start)
        // Shared horizontal edges run west to east and shared vertical edges run north to south.
        if (aHigh !== bHigh) edges.push({ x: column + across(a, b), y: row })
        if (bHigh !== cHigh) edges.push({ x: column + 1, y: row + across(b, c) })
        if (dHigh !== cHigh) edges.push({ x: column + across(d, c), y: row + 1 })
        if (aHigh !== dHigh) edges.push({ x: column, y: row + across(a, d) })
        const add = (start: EdgePoint, end: EdgePoint) => {
          if (start.x === end.x && start.y === end.y) return
          result.push({ x1: start.x / divisions, y1: start.y / divisions, x2: end.x / divisions,
            y2: end.y / divisions, metres, major: index % majorEvery === 0 })
        }
        if (edges.length === 2) add(edges[0], edges[1])
        if (edges.length === 4) {
          // The sign of this determinant determines which corners of the bilinear saddle connect.
          if ((a - metres) * (c - metres) >= (b - metres) * (d - metres)) {
            add(edges[0], edges[1])
            add(edges[2], edges[3])
          } else {
            add(edges[0], edges[3])
            add(edges[1], edges[2])
          }
        }
      }
    }
  }
  return result
}

const ramp = [
  { metres: -11000, rgb: [38, 30, 58] },
  { metres: -2000, rgb: [83, 66, 112] },
  { metres: -1, rgb: [111, 119, 114] },
  { metres: 0, rgb: [42, 91, 68] },
  { metres: 700, rgb: [105, 143, 85] },
  { metres: 2000, rgb: [181, 166, 108] },
  { metres: 4000, rgb: [158, 111, 84] },
  { metres: 9000, rgb: [224, 229, 224] },
  { metres: 22000, rgb: [247, 244, 236] },
]
const geologyPalette = [
  [186, 163, 112], [130, 169, 159], [191, 122, 104], [156, 148, 195],
  [102, 155, 112], [194, 153, 94], [129, 154, 190], [171, 125, 151],
]
const resourcePalette = [
  [246, 207, 87], [156, 218, 250], [255, 146, 103], [188, 244, 159], [238, 168, 240],
]

function categoryColor(value: string, palette: number[][]) {
  let hash = 0
  for (let i = 0; i < value.length; i++) hash = Math.imul(hash, 31) + value.charCodeAt(i) | 0
  return palette[(hash >>> 0) % palette.length]
}

function elevationColor(metres: number) {
  const upper = ramp.findIndex((stop) => stop.metres >= metres)
  if (upper < 0) return ramp[ramp.length - 1].rgb
  if (upper === 0) return ramp[0].rgb
  const a = ramp[upper - 1], b = ramp[upper]
  const fraction = (metres - a.metres) / (b.metres - a.metres)
  return a.rgb.map((color, i) => color + fraction * (b.rgb[i] - color))
}

const textureSize = 256
const labelSize = 11
const maxLabels = 3

export function makeTerrainVisual(tile: TerrainTile, style: TerrainStyle, equatorialRadiusKm: number): TerrainVisual {
  const canvas = document.createElement('canvas')
  canvas.width = canvas.height = textureSize
  const context = canvas.getContext('2d')!
  const { side, heightsMetres, bedMetres, geologyUnits, hydrologyClasses, liquidSurfacesMetres, resourceMaterials } = tile
  const cells = side - 1
  const bounds = tileBounds(tile)
  if (style.layer !== 'imagery' && cells > 0) {
    const pixelCanvas = document.createElement('canvas')
    pixelCanvas.width = pixelCanvas.height = cells
    const pixelContext = pixelCanvas.getContext('2d')!
    const image = pixelContext.createImageData(cells, cells)
    const northSouthDistance = equatorialRadiusKm * 1000 * Math.PI / (2 ** tile.level * cells)
    for (let row = 0; row < cells; row++) {
      const latitude = bounds.north - (row + 0.5) / cells * (bounds.north - bounds.south)
      const eastWestDistance = northSouthDistance * Math.max(0.03, Math.cos(latitude * Math.PI / 180))
      for (let column = 0; column < cells; column++) {
        const i = row * side + column
        const a = heightsMetres[i], b = heightsMetres[i + 1], c = heightsMetres[i + side + 1], d = heightsMetres[i + side]
        let rgb: number[] | undefined
        let alpha = 225
        if (style.layer === 'water') {
          const waterClass = hydrologyClasses?.[i]?.toLowerCase() ?? ''
          const liquid = liquidSurfacesMetres?.[i]
          if (waterClass.includes('ice')) rgb = [205, 234, 244]
          else if (waterClass === 'ocean' || waterClass === 'inlandliquid' || waterClass === 'river' || liquid != null) {
            const bed = bedMetres?.[i]
            const depth = bed == null || liquid == null ? 0 : liquid - bed
            rgb = depth > 500 ? [53, 136, 196] : [89, 197, 222]
          }
        } else if (style.layer === 'geology' && geologyUnits?.[i]) rgb = categoryColor(geologyUnits[i], geologyPalette)
        else if (style.layer === 'resources' && resourceMaterials?.[i]) rgb = categoryColor(resourceMaterials[i], resourcePalette)
        else if (a != null && b != null && c != null && d != null) {
          if (style.layer === 'elevation') rgb = elevationColor((a + b + c + d) / 4)
          if (style.layer === 'relief') {
            const eastGradient = (b + c - a - d) / (2 * eastWestDistance)
            const northGradient = (a + b - c - d) / (2 * northSouthDistance)
            const incidence = (eastGradient - northGradient + 1) / Math.hypot(1, eastGradient, northGradient)
            const tone = 95 + 110 * Math.min(1, Math.max(0, incidence * 0.72))
            rgb = [tone, tone + 8, tone + 15]
            alpha = 183
          }
        }
        if (!rgb) continue
        const destination = (row * cells + column) * 4
        image.data[destination] = rgb[0]
        image.data[destination + 1] = rgb[1]
        image.data[destination + 2] = rgb[2]
        image.data[destination + 3] = alpha
      }
    }
    pixelContext.putImageData(image, 0, 0)
    context.imageSmoothingEnabled = style.layer === 'elevation' || style.layer === 'relief'
    context.drawImage(pixelCanvas, 0, 0, textureSize, textureSize)
  }
  if (style.layer === 'water' && tile.riverLines?.length) {
    context.beginPath()
    for (const line of tile.riverLines) {
      if (line.length < 2) continue
      context.moveTo(line[0][0] * textureSize, line[0][1] * textureSize)
      for (const [x, y] of line.slice(1)) context.lineTo(x * textureSize, y * textureSize)
    }
    context.strokeStyle = '#91cdeb'
    context.lineWidth = 1.25
    context.stroke()
  }
  if (style.contours) {
    drawContours(context, contourSegments(contourValues(tile, style.bathymetry), side, style.intervalMetres), style)
  }
  return { tile, canvas }
}

function drawContours(context: CanvasRenderingContext2D, segments: ContourSegment[], style: TerrainStyle) {
  const labels: Array<{ x: number; y: number }> = []
  const levels = new Set<number>()
  for (const major of [false, true]) {
    context.beginPath()
    for (const segment of segments) {
      if (segment.major !== major) continue
      context.moveTo(segment.x1 * textureSize, segment.y1 * textureSize)
      context.lineTo(segment.x2 * textureSize, segment.y2 * textureSize)
    }
    context.lineWidth = major ? 1.45 : 0.75
    context.strokeStyle = major ? (style.bathymetry ? '#90d4f2' : '#e9debc') : (style.bathymetry ? '#568bb8' : '#bbaa86')
    context.stroke()
  }
  context.textAlign = 'center'
  context.textBaseline = 'middle'
  context.font = `600 ${labelSize}px system-ui, sans-serif`
  context.lineJoin = 'round'
  context.lineWidth = 3
  for (const segment of segments) {
    if (!segment.major || levels.has(segment.metres)) continue
    const x = (segment.x1 + segment.x2) * textureSize / 2
    const y = (segment.y1 + segment.y2) * textureSize / 2
    const caption = `${segment.metres} m`
    const textWidth = context.measureText(caption).width
    const padding = textWidth / 2 + 2
    if (x < padding || x > textureSize - padding || y < labelSize || y > textureSize - labelSize) continue
    if (Math.hypot(segment.x2 - segment.x1, segment.y2 - segment.y1) * textureSize < 3) continue
    if (labels.some((label) => Math.abs(label.x - x) < textWidth + 9 && Math.abs(label.y - y) < labelSize + 3)) continue
    context.strokeStyle = '#18252f'
    context.fillStyle = '#faf8ee'
    context.strokeText(caption, x, y)
    context.fillText(caption, x, y)
    levels.add(segment.metres)
    labels.push({ x, y })
    if (labels.length >= maxLabels) break
  }
}
