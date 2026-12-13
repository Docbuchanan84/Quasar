import type {
  GraphBoard,
  GraphBoardPresentation,
  GraphDefinition,
  GraphLayerPresentation,
  GraphPresentation,
} from './types.ts'

export type WorldPoint3 = { x: number; y: number; z: number }
export type LocalPoint2 = { x: number; y: number }

export type BoardWorldRect = {
  centerX: number
  centerY: number
  z: number
  width: number
  height: number
  minX: number
  maxX: number
  minY: number
  maxY: number
}

export type WorldBounds3 = {
  minX: number
  maxX: number
  minY: number
  maxY: number
  minZ: number
  maxZ: number
  centerX: number
  centerY: number
  centerZ: number
  width: number
  height: number
  depth: number
}

export type BoardOverlapPair = {
  layerId: string
  boardAId: string
  boardBId: string
}

const LAYER_PALETTE = ['#0369a1', '#b45309', '#047857', '#6d28d9', '#be185d', '#0f766e']
const OVERLAP_EPSILON = 1e-6

export function getDefaultLayerPresentation(index: number): GraphLayerPresentation {
  return {
    stackIndex: index,
    stackZ: index * 8,
    color: LAYER_PALETTE[index % LAYER_PALETTE.length],
    visible: true,
    locked: false,
  }
}

export function getDefaultBoardPresentation(index: number, color?: string): GraphBoardPresentation {
  return {
    originX: 0,
    originY: 0,
    width: 24,
    height: 16,
    color: color ?? LAYER_PALETTE[index % LAYER_PALETTE.length],
    opacity: 0.28,
    visible: true,
    locked: false,
  }
}

export function clampSpacingScale(spacingScale: number): number {
  return Number.isFinite(spacingScale) && spacingScale > 0.05 ? spacingScale : 1
}

/**
 * Single authoritative board-local -> world coordinate conversion.
 * Uniformly scales board origins and local coordinates in XY by spacingScale so gaps between
 * non-overlapping sibling boards are preserved at every spacing setting; Z is owned by the layer.
 */
export function boardLocalToWorld(
  localX: number,
  localY: number,
  boardPres: Pick<GraphBoardPresentation, 'originX' | 'originY'>,
  layerPres: Pick<GraphLayerPresentation, 'stackZ'>,
  spacingScale = 1,
  zOffset = 0,
): WorldPoint3 {
  const scale = clampSpacingScale(spacingScale)
  return {
    x: (boardPres.originX + localX) * scale,
    y: (boardPres.originY + localY) * scale,
    z: layerPres.stackZ + zOffset,
  }
}

/**
 * Exact algebraic inverse of boardLocalToWorld for ray hits, node drags, and tap-to-place.
 */
export function worldToBoardLocal(
  worldX: number,
  worldY: number,
  boardPres: Pick<GraphBoardPresentation, 'originX' | 'originY'>,
  spacingScale = 1,
): LocalPoint2 {
  const scale = clampSpacingScale(spacingScale)
  return {
    x: Math.round((worldX / scale - boardPres.originX) * 100) / 100,
    y: Math.round((worldY / scale - boardPres.originY) * 100) / 100,
  }
}

export function getBoardWorldRect(
  boardPres: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
  layerPres: Pick<GraphLayerPresentation, 'stackZ'>,
  spacingScale = 1,
): BoardWorldRect {
  const scale = clampSpacingScale(spacingScale)
  const centerX = boardPres.originX * scale
  const centerY = boardPres.originY * scale
  const width = boardPres.width * scale
  const height = boardPres.height * scale
  return {
    centerX,
    centerY,
    z: layerPres.stackZ,
    width,
    height,
    minX: centerX - width / 2,
    maxX: centerX + width / 2,
    minY: centerY - height / 2,
    maxY: centerY + height / 2,
  }
}

export function pointInBoardWorldRect(
  worldX: number,
  worldY: number,
  boardPres: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
  layerPres: Pick<GraphLayerPresentation, 'stackZ'>,
  spacingScale = 1,
  margin = 0,
): boolean {
  const rect = getBoardWorldRect(boardPres, layerPres, spacingScale)
  return (
    worldX >= rect.minX - margin &&
    worldX <= rect.maxX + margin &&
    worldY >= rect.minY - margin &&
    worldY <= rect.maxY + margin
  )
}

export function computeWorldBoundsForBoards(
  boards: readonly GraphBoard[],
  boardPresMap: ReadonlyMap<string, GraphBoardPresentation>,
  layerPresMap: ReadonlyMap<string, GraphLayerPresentation>,
  spacingScale = 1,
): WorldBounds3 | null {
  if (boards.length === 0) return null
  let minX = Infinity
  let maxX = -Infinity
  let minY = Infinity
  let maxY = -Infinity
  let minZ = Infinity
  let maxZ = -Infinity

  for (let i = 0; i < boards.length; i++) {
    const b = boards[i]
    const bp = boardPresMap.get(b.id) ?? getDefaultBoardPresentation(i)
    const lp = layerPresMap.get(b.layerId) ?? getDefaultLayerPresentation(0)
    const rect = getBoardWorldRect(bp, lp, spacingScale)
    minX = Math.min(minX, rect.minX)
    maxX = Math.max(maxX, rect.maxX)
    minY = Math.min(minY, rect.minY)
    maxY = Math.max(maxY, rect.maxY)
    minZ = Math.min(minZ, rect.z)
    maxZ = Math.max(maxZ, rect.z)
  }

  return {
    minX,
    maxX,
    minY,
    maxY,
    minZ,
    maxZ,
    centerX: (minX + maxX) / 2,
    centerY: (minY + maxY) / 2,
    centerZ: (minZ + maxZ) / 2,
    width: Math.max(1, maxX - minX),
    height: Math.max(1, maxY - minY),
    depth: Math.max(0, maxZ - minZ),
  }
}

/**
 * Aspect-ratio-aware orthographic half-height so wide multi-board rows fit cleanly on both
 * desktop widescreen and narrow portrait iPhone screens without horizontal clipping.
 */
export function computeOrthoHalfHeightForBounds(
  boundsWidth: number,
  boundsHeight: number,
  aspect: number,
  padding = 1.18,
): number {
  const safeAspect = Math.max(0.32, Number.isFinite(aspect) && aspect > 0 ? aspect : 1)
  const byHeight = (boundsHeight * padding) / 2
  const byWidth = (boundsWidth * padding) / (2 * safeAspect)
  return Math.max(6, byHeight, byWidth)
}

export function boardsOverlapPlanar(
  a: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
  b: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
): boolean {
  const overlapX = Math.abs(a.originX - b.originX) < (a.width + b.width) * 0.5 - OVERLAP_EPSILON
  const overlapY = Math.abs(a.originY - b.originY) < (a.height + b.height) * 0.5 - OVERLAP_EPSILON
  return overlapX && overlapY
}

export function detectCoplanarBoardOverlaps(
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
): BoardOverlapPair[] {
  const pairs: BoardOverlapPair[] = []
  const byLayer = new Map<string, GraphBoard[]>()
  for (const b of graph.boards) {
    let list = byLayer.get(b.layerId)
    if (!list) {
      list = []
      byLayer.set(b.layerId, list)
    }
    list.push(b)
  }

  for (const [layerId, boards] of byLayer.entries()) {
    const sorted = [...boards].sort((a, b) => a.id.localeCompare(b.id))
    for (let i = 0; i < sorted.length; i++) {
      const pa = presentation.boards[sorted[i].id]
      if (!pa || !Number.isFinite(pa.originX) || !Number.isFinite(pa.originY) || pa.width <= 0 || pa.height <= 0) continue
      for (let j = i + 1; j < sorted.length; j++) {
        const pb = presentation.boards[sorted[j].id]
        if (!pb || !Number.isFinite(pb.originX) || !Number.isFinite(pb.originY) || pb.width <= 0 || pb.height <= 0) continue
        if (boardsOverlapPlanar(pa, pb)) {
          pairs.push({ layerId, boardAId: sorted[i].id, boardBId: sorted[j].id })
        }
      }
    }
  }
  return pairs
}

export type RelativePlacementDirection = 'right' | 'left' | 'behind' | 'front'

/**
 * Computes a clean non-overlapping origin for a new or repositioned board on a layer.
 * Supports default side-by-side placement as well as explicit directional placement relative to a sibling.
 */
export function computeNonOverlappingBoardOrigin(
  layerId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
  width: number,
  height: number,
  options?: {
    excludeBoardId?: string
    anchorBoardId?: string | null
    direction?: RelativePlacementDirection
    gap?: number
  },
): { originX: number; originY: number } {
  const gap = options?.gap ?? 4
  const siblings = graph.boards
    .filter((b) => b.layerId === layerId && b.id !== options?.excludeBoardId)
    .map((b, i) => ({ board: b, pres: presentation.boards[b.id] ?? getDefaultBoardPresentation(i) }))

  if (siblings.length === 0) return { originX: 0, originY: 0 }

  const anchor =
    (options?.anchorBoardId ? siblings.find((s) => s.board.id === options.anchorBoardId) : undefined) ??
    siblings[siblings.length - 1]
  const dir = options?.direction ?? 'right'

  let candidateX = anchor.pres.originX
  let candidateY = anchor.pres.originY
  if (dir === 'right') {
    candidateX = anchor.pres.originX + (anchor.pres.width + width) / 2 + gap
  } else if (dir === 'left') {
    candidateX = anchor.pres.originX - (anchor.pres.width + width) / 2 - gap
  } else if (dir === 'behind') {
    candidateY = anchor.pres.originY + (anchor.pres.height + height) / 2 + gap
  } else {
    candidateY = anchor.pres.originY - (anchor.pres.height + height) / 2 - gap
  }

  // Advance step-by-step along the chosen direction until completely free of sibling overlap.
  let guard = 0
  while (guard < 64) {
    const candidate = { originX: candidateX, originY: candidateY, width, height }
    const hit = siblings.find((s) => boardsOverlapPlanar(candidate, s.pres))
    if (!hit) break
    if (dir === 'right') candidateX = hit.pres.originX + (hit.pres.width + width) / 2 + gap
    else if (dir === 'left') candidateX = hit.pres.originX - (hit.pres.width + width) / 2 - gap
    else if (dir === 'behind') candidateY = hit.pres.originY + (hit.pres.height + height) / 2 + gap
    else candidateY = hit.pres.originY - (hit.pres.height + height) / 2 - gap
    guard++
  }

  return {
    originX: Math.round(candidateX * 100) / 100,
    originY: Math.round(candidateY * 100) / 100,
  }
}

/**
 * Explicit, non-destructive overlap resolver for a single layer: arranges sibling boards into
 * clean non-overlapping rows while keeping every board's dimensions and local node coordinates intact.
 */
export function packLayerBoardsWithoutOverlap(
  layerId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
  gap = 4,
): Record<string, GraphBoardPresentation> {
  const boards = graph.boards.filter((b) => b.layerId === layerId)
  if (boards.length <= 1) return { ...presentation.boards }

  const entries = boards
    .map((b, idx) => ({
      board: b,
      pres: presentation.boards[b.id] ?? getDefaultBoardPresentation(idx),
    }))
    .sort((a, b) => a.pres.originY - b.pres.originY || a.pres.originX - b.pres.originX || a.board.id.localeCompare(b.board.id))

  const colsPerRow = Math.max(2, Math.ceil(Math.sqrt(entries.length)))
  const nextBoards: Record<string, GraphBoardPresentation> = { ...presentation.boards }

  // Group into rows and compute centered non-overlapping positions
  const rows: Array<typeof entries> = []
  for (let i = 0; i < entries.length; i += colsPerRow) {
    rows.push(entries.slice(i, i + colsPerRow))
  }

  let cursorY = 0
  for (let r = 0; r < rows.length; r++) {
    const row = rows[r]
    const rowHeight = Math.max(...row.map((e) => e.pres.height))
    const totalWidth = row.reduce((sum, e) => sum + e.pres.width, 0) + gap * (row.length - 1)
    let cursorX = -totalWidth / 2
    for (const item of row) {
      const ox = Math.round((cursorX + item.pres.width / 2) * 100) / 100
      const oy = Math.round(cursorY * 100) / 100
      nextBoards[item.board.id] = {
        ...item.pres,
        originX: ox,
        originY: oy,
      }
      cursorX += item.pres.width + gap
    }
    const nextRowHeight = r + 1 < rows.length ? Math.max(...rows[r + 1].map((e) => e.pres.height)) : 0
    cursorY += rowHeight / 2 + gap + nextRowHeight / 2
  }

  return nextBoards
}
