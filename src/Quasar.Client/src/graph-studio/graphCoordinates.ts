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
const CONTAINMENT_EPSILON = 0.05

export function isBoardAncestorOf(
  ancestorId: string,
  descendantId: string,
  boardById: ReadonlyMap<string, GraphBoard>,
): boolean {
  if (ancestorId === descendantId) return false
  const visited = new Set<string>([descendantId])
  let cursor = boardById.get(descendantId)?.parentBoardId ?? null
  while (cursor && boardById.has(cursor)) {
    if (cursor === ancestorId) return true
    if (visited.has(cursor)) break
    visited.add(cursor)
    cursor = boardById.get(cursor)?.parentBoardId ?? null
  }
  return false
}

export function getBoardDepth(boardId: string, boardById: ReadonlyMap<string, GraphBoard>): number {
  const visited = new Set<string>([boardId])
  let depth = 0
  let cursor = boardById.get(boardId)?.parentBoardId ?? null
  while (cursor && boardById.has(cursor) && !visited.has(cursor)) {
    visited.add(cursor)
    depth += 1
    cursor = boardById.get(cursor)?.parentBoardId ?? null
  }
  return depth
}

export function getBoardDescendantIds(rootBoardId: string, boards: readonly GraphBoard[]): string[] {
  const result = new Set<string>()
  const queue = [rootBoardId]
  while (queue.length > 0) {
    const cur = queue.shift()!
    for (const b of boards) {
      if (b.parentBoardId === cur && b.id !== rootBoardId && !result.has(b.id)) {
        result.add(b.id)
        queue.push(b.id)
      }
    }
  }
  return [...result]
}

export function getBoardBreadcrumbNames(boardId: string, graph: GraphDefinition): string[] {
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
  const visited = new Set<string>()
  const names: string[] = []
  let cursor: string | null | undefined = boardId
  while (cursor && !visited.has(cursor)) {
    visited.add(cursor)
    const b: GraphBoard | undefined = boardById.get(cursor)
    if (!b) break
    names.unshift(b.name)
    cursor = b.parentBoardId
  }
  return names
}

export function boardContainsPlanar(
  outer: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
  inner: Pick<GraphBoardPresentation, 'originX' | 'originY' | 'width' | 'height'>,
  epsilon = CONTAINMENT_EPSILON,
): boolean {
  const outerArea = outer.width * outer.height
  const innerArea = inner.width * inner.height
  if (outerArea <= innerArea + epsilon) return false

  const outerMinX = outer.originX - outer.width / 2
  const outerMaxX = outer.originX + outer.width / 2
  const outerMinY = outer.originY - outer.height / 2
  const outerMaxY = outer.originY + outer.height / 2

  const innerMinX = inner.originX - inner.width / 2
  const innerMaxX = inner.originX + inner.width / 2
  const innerMinY = inner.originY - inner.height / 2
  const innerMaxY = inner.originY + inner.height / 2

  return (
    innerMinX >= outerMinX - epsilon &&
    innerMaxX <= outerMaxX + epsilon &&
    innerMinY >= outerMinY - epsilon &&
    innerMaxY <= outerMaxY + epsilon
  )
}

export function findContainingBoards(
  boardId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
): GraphBoard[] {
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
  const target = boardById.get(boardId)
  const targetPres = presentation.boards[boardId]
  if (!target || !targetPres) return []

  const candidates: Array<{ board: GraphBoard; area: number }> = []
  for (const candidate of graph.boards) {
    if (candidate.id === boardId || candidate.layerId !== target.layerId) continue
    if (isBoardAncestorOf(boardId, candidate.id, boardById)) continue
    const pres = presentation.boards[candidate.id]
    if (!pres || pres.width <= 0 || pres.height <= 0) continue
    if (boardContainsPlanar(pres, targetPres)) {
      candidates.push({ board: candidate, area: pres.width * pres.height })
    }
  }
  candidates.sort((a, b) => a.area - b.area || a.board.id.localeCompare(b.board.id))
  return candidates.map((c) => c.board)
}

export function findSmallestContainingBoard(
  boardId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
): GraphBoard | null {
  return findContainingBoards(boardId, graph, presentation)[0] ?? null
}

export function detectOutOfBoundsChildBoards(
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
): Array<{ boardId: string; parentBoardId: string }> {
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
  const out: Array<{ boardId: string; parentBoardId: string }> = []
  for (const b of graph.boards) {
    if (!b.parentBoardId) continue
    const parent = boardById.get(b.parentBoardId)
    if (!parent || parent.layerId !== b.layerId) continue
    const bp = presentation.boards[b.id]
    const pp = presentation.boards[parent.id]
    if (!bp || !pp) continue
    if (!boardContainsPlanar(pp, bp)) {
      out.push({ boardId: b.id, parentBoardId: parent.id })
    }
  }
  return out
}

export function computeChildBoardLayout(
  parentBoardId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
): { originX: number; originY: number; width: number; height: number } {
  const parentPres = presentation.boards[parentBoardId] ?? getDefaultBoardPresentation(0)
  const existingChildren = graph.boards
    .filter((b) => b.parentBoardId === parentBoardId)
    .map((b, i) => presentation.boards[b.id] ?? getDefaultBoardPresentation(i))

  const margin = Math.min(1.4, Math.min(parentPres.width, parentPres.height) * 0.08)
  const innerW = Math.max(4, parentPres.width - margin * 2)
  const innerH = Math.max(3, parentPres.height - margin * 2 - 0.8)
  const width = Math.round(Math.max(4, Math.min(innerW * 0.46, Math.max(6, innerW * 0.44))) * 10) / 10
  const height = Math.round(Math.max(3, Math.min(innerH * 0.46, Math.max(4, innerH * 0.44))) * 10) / 10

  const idx = existingChildren.length
  const cols = Math.max(1, Math.floor((innerW + 0.8) / (width + 0.8)))
  const col = idx % cols
  const row = Math.floor(idx / cols)
  const startX = parentPres.originX - innerW / 2 + width / 2
  const startY = parentPres.originY + innerH / 2 - height / 2 - 0.4
  const ox = Math.min(
    parentPres.originX + innerW / 2 - width / 2,
    Math.max(parentPres.originX - innerW / 2 + width / 2, startX + col * (width + 0.8)),
  )
  const oy = Math.max(
    parentPres.originY - innerH / 2 + height / 2,
    Math.min(parentPres.originY + innerH / 2 - height / 2, startY - row * (height + 0.8)),
  )

  return {
    originX: Math.round(ox * 100) / 100,
    originY: Math.round(oy * 100) / 100,
    width,
    height,
  }
}

export function computeExpandedParentToFitChildren(
  parentBoardId: string,
  graph: GraphDefinition,
  presentation: Pick<GraphPresentation, 'boards'>,
  padding = 1.5,
): { originX: number; originY: number; width: number; height: number } | null {
  const parentPres = presentation.boards[parentBoardId]
  if (!parentPres) return null
  const descendants = getBoardDescendantIds(parentBoardId, graph.boards)
  if (descendants.length === 0) return null

  let minX = parentPres.originX - parentPres.width / 2
  let maxX = parentPres.originX + parentPres.width / 2
  let minY = parentPres.originY - parentPres.height / 2
  let maxY = parentPres.originY + parentPres.height / 2

  for (const did of descendants) {
    const dp = presentation.boards[did]
    if (!dp) continue
    minX = Math.min(minX, dp.originX - dp.width / 2 - padding)
    maxX = Math.max(maxX, dp.originX + dp.width / 2 + padding)
    minY = Math.min(minY, dp.originY - dp.height / 2 - padding)
    maxY = Math.max(maxY, dp.originY + dp.height / 2 + padding)
  }

  return {
    originX: Math.round(((minX + maxX) / 2) * 100) / 100,
    originY: Math.round(((minY + maxY) / 2) * 100) / 100,
    width: Math.round((maxX - minX) * 100) / 100,
    height: Math.round((maxY - minY) * 100) / 100,
  }
}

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
  const boardById = new Map(graph.boards.map((b) => [b.id, b]))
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
        if (
          isBoardAncestorOf(sorted[i].id, sorted[j].id, boardById) ||
          isBoardAncestorOf(sorted[j].id, sorted[i].id, boardById)
        ) {
          continue
        }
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
    .filter((b) => b.layerId === layerId && !b.parentBoardId && b.id !== options?.excludeBoardId)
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
  const layerBoards = graph.boards.filter((b) => b.layerId === layerId)
  const layerBoardIds = new Set(layerBoards.map((b) => b.id))
  const rootBoards = layerBoards.filter((b) => !b.parentBoardId || !layerBoardIds.has(b.parentBoardId))
  if (rootBoards.length <= 1) return { ...presentation.boards }

  const entries = rootBoards
    .map((b, idx) => ({
      board: b,
      pres: presentation.boards[b.id] ?? getDefaultBoardPresentation(idx),
    }))
    .sort((a, b) => a.pres.originY - b.pres.originY || a.pres.originX - b.pres.originX || a.board.id.localeCompare(b.board.id))

  const colsPerRow = Math.max(2, Math.ceil(Math.sqrt(entries.length)))
  const nextBoards: Record<string, GraphBoardPresentation> = { ...presentation.boards }

  // Group into rows and compute centered non-overlapping positions, translating descendant subtrees together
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
      const dx = ox - item.pres.originX
      const dy = oy - item.pres.originY
      nextBoards[item.board.id] = {
        ...item.pres,
        originX: ox,
        originY: oy,
      }
      if (Math.abs(dx) > 1e-6 || Math.abs(dy) > 1e-6) {
        for (const descId of getBoardDescendantIds(item.board.id, layerBoards)) {
          const dp = nextBoards[descId]
          if (dp) {
            nextBoards[descId] = {
              ...dp,
              originX: Math.round((dp.originX + dx) * 100) / 100,
              originY: Math.round((dp.originY + dy) * 100) / 100,
            }
          }
        }
      }
      cursorX += item.pres.width + gap
    }
    const nextRowHeight = r + 1 < rows.length ? Math.max(...rows[r + 1].map((e) => e.pres.height)) : 0
    cursorY += rowHeight / 2 + gap + nextRowHeight / 2
  }

  return nextBoards
}
