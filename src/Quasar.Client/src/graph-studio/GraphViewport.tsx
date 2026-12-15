import { useEffect, useImperativeHandle, useRef, useState, forwardRef } from 'react'
import { Engine } from '@babylonjs/core/Engines/engine.js'
import { Scene } from '@babylonjs/core/scene.js'
import { Camera } from '@babylonjs/core/Cameras/camera.js'
import { ArcRotateCamera } from '@babylonjs/core/Cameras/arcRotateCamera.js'
import { Vector3, Color3, Color4, Matrix, Quaternion } from '@babylonjs/core/Maths/math.js'
import { Plane } from '@babylonjs/core/Maths/math.plane.js'
import { MeshBuilder } from '@babylonjs/core/Meshes/meshBuilder.js'
import { StandardMaterial } from '@babylonjs/core/Materials/standardMaterial.js'
import { HemisphericLight } from '@babylonjs/core/Lights/hemisphericLight.js'
import type { Mesh } from '@babylonjs/core/Meshes/mesh.js'
import type { LinesMesh } from '@babylonjs/core/Meshes/linesMesh.js'
import '@babylonjs/core/Culling/ray.js'
import '@babylonjs/core/Meshes/thinInstanceMesh.js'
import { MapGesture } from '../mapGestures.ts'
import { createSpaceCamera, frameCamera, scaleCameraPan, stopCamera } from '../spaceCamera.ts'
import {
  boardLocalToWorld,
  computeOrthoHalfHeightForBounds,
  computeWorldBoundsForBoards,
  detectCoplanarBoardOverlaps,
  getBoardDepth,
  getBoardDescendantIds,
  getBoardWorldRect,
  getDefaultBoardPresentation,
  getDefaultLayerPresentation,
  pointInBoardWorldRect,
  worldToBoardLocal,
} from './graphCoordinates.ts'
import { isBoardEffectivelyLocked, isBoardEffectivelyVisible } from './graphModelUtils.ts'
import type {
  EdgeVisibilityFilter,
  GraphBoard,
  GraphBoardPresentation,
  GraphDefinition,
  GraphEdgeType,
  GraphLayerPresentation,
  GraphNode,
  GraphNodeReference,
  GraphNodeType,
  GraphProjectDocument,
  StudioSelection,
  StudioToolMode,
} from './types.ts'

export type CameraPoseSnapshot = {
  targetX: number
  targetY: number
  targetZ: number
  alpha: number
  beta: number
  radius: number
}

export type GraphViewportHandle = {
  resetView: () => void
  focusSelection: () => void
  focusBoard: (boardId: string) => void
  focusLayer: (layerId: string) => void
  focusPoint: (x: number, y: number, z: number, radius?: number) => void
  zoomBy: (factor: number) => void
  getCameraPose: () => CameraPoseSnapshot
  applyCameraPose: (pose: CameraPoseSnapshot) => void
}

export type GraphViewportProps = {
  document: GraphProjectDocument
  graph: GraphDefinition
  mode: '3d' | '2d'
  isolatedLayerId: string | null
  isolatedBoardId: string | null
  activeLayerId: string | null
  activeBoardId: string | null
  toolMode: StudioToolMode
  selection: StudioSelection
  connectSource: { nodeId: string; referenceId?: string | null } | null
  searchQuery: string
  hiddenEdgeTypeIds: readonly string[]
  edgeVisibility: EdgeVisibilityFilter
  spacingScale: number
  showLabels: boolean
  onSelect: (selection: StudioSelection) => void
  onActivateBoard: (boardId: string, layerId: string) => void
  onMoveNode: (nodeId: string, x: number, y: number, commit: boolean) => void
  onMoveReference: (referenceId: string, x: number, y: number, commit: boolean) => void
  onPlaceNodeAt: (boardId: string, x: number, y: number) => void
  onConnectPick: (nodeId: string, referenceId?: string | null) => void
}

type PickTarget = {
  kind: 'node' | 'reference'
  id: string
  canonicalNodeId: string
  boardId: string
  layerId: string
  x: number
  y: number
  z: number
  radius: number
  label: string
  selected: boolean
  isReference: boolean
}

type BoardTitleBadge = {
  boardId: string
  layerId: string
  x: number
  y: number
  z: number
  text: string
  active: boolean
  locked: boolean
  overlapping: boolean
}

type PlaneDirectionMarker = {
  x: number
  y: number
  z: number
  text: string
}

type VisibleBoardEntry = {
  board: GraphBoard
  boardPres: GraphBoardPresentation
  layerPres: GraphLayerPresentation
  depth: number
}

type EdgePickSegment = {
  edgeId: string
  a: Vector3
  b: Vector3
}

declare global {
  interface Window {
    __graphStudioPerf?: {
      layerCount: number
      boardCount: number
      nodeCount: number
      edgeCount: number
      referenceCount: number
      lastBuildMs: number
      lastFrameMs: number
      avgFrameMs: number
      frameSamples: number
      renderedLabels: number
      renderedBoardTitles: number
      mode: '3d' | '2d'
      isolationScope: '3d' | '2d-layer' | '2d-board'
    }
  }
}

function parseHexColor(hex: string | null | undefined, fallback = '#38bdf8'): Color3 {
  const cleaned = (hex ?? fallback).trim()
  try {
    return Color3.FromHexString(cleaned.startsWith('#') ? cleaned : `#${cleaned}`)
  } catch {
    return Color3.FromHexString(fallback)
  }
}

function pointToSegmentDistSq(p: Vector3, a: Vector3, b: Vector3): number {
  const ab = b.subtract(a)
  const ap = p.subtract(a)
  const lenSq = ab.lengthSquared()
  if (lenSq < 1e-8) return ap.lengthSquared()
  const t = Math.max(0, Math.min(1, Vector3.Dot(ap, ab) / lenSq))
  const closest = a.add(ab.scale(t))
  return Vector3.DistanceSquared(p, closest)
}

function buildPresentationMaps(doc: GraphProjectDocument, graph: GraphDefinition) {
  const layerPresMap = new Map<string, GraphLayerPresentation>()
  graph.layers.forEach((layer, idx) => {
    layerPresMap.set(layer.id, doc.presentation.layers[layer.id] ?? getDefaultLayerPresentation(idx))
  })
  const boardPresMap = new Map<string, GraphBoardPresentation>()
  graph.boards.forEach((board, idx) => {
    const lp = layerPresMap.get(board.layerId)
    boardPresMap.set(board.id, doc.presentation.boards[board.id] ?? getDefaultBoardPresentation(idx, lp?.color))
  })
  return { layerPresMap, boardPresMap }
}

const MAX_RENDERED_LABELS = 72
const MAX_BOARD_TITLES = 48

const GraphViewport = forwardRef<GraphViewportHandle, GraphViewportProps>(function GraphViewport(props, ref) {
  const hostRef = useRef<HTMLDivElement>(null)
  const labelLayerRef = useRef<HTMLDivElement>(null)
  const propsRef = useRef(props)
  const [webglError, setWebglError] = useState('')
  const [perfBadge, setPerfBadge] = useState({ buildMs: 0, frameMs: 0, labels: 0 })

  const runtimeRef = useRef<{
    scene: Scene | null
    camera: ArcRotateCamera | null
    engine: Engine | null
    markDirty: () => void
    rebuild: () => void
    resetView: () => void
    focusBoard: (boardId: string) => void
    focusLayer: (layerId: string) => void
    focusPoint: (x: number, y: number, z: number, radius?: number) => void
    zoomBy: (factor: number) => void
    orthoHalfHeight: number
  }>({
    scene: null,
    camera: null,
    engine: null,
    markDirty: () => {},
    rebuild: () => {},
    resetView: () => {},
    focusBoard: () => {},
    focusLayer: () => {},
    focusPoint: () => {},
    zoomBy: () => {},
    orthoHalfHeight: 14,
  })

  useEffect(() => {
    propsRef.current = props
    runtimeRef.current.rebuild()
    runtimeRef.current.markDirty()
  }, [props])

  useImperativeHandle(ref, () => ({
    resetView: () => runtimeRef.current.resetView(),
    focusBoard: (boardId) => runtimeRef.current.focusBoard(boardId),
    focusLayer: (layerId) => runtimeRef.current.focusLayer(layerId),
    focusSelection: () => {
      const p = propsRef.current
      const sel = p.selection
      const { layerPresMap, boardPresMap } = buildPresentationMaps(p.document, p.graph)
      const boardById = new Map(p.graph.boards.map((b) => [b.id, b]))

      if (sel.kind === 'node') {
        const node = p.graph.nodes.find((n) => n.id === sel.nodeId)
        if (!node) return
        const board = boardById.get(node.homeBoardId)
        const bp = boardPresMap.get(node.homeBoardId) ?? getDefaultBoardPresentation(0)
        const lp = (board ? layerPresMap.get(board.layerId) : undefined) ?? getDefaultLayerPresentation(0)
        const np = p.document.presentation.nodes[node.id] ?? { x: 0, y: 0 }
        const w = boardLocalToWorld(np.x, np.y, bp, lp, p.spacingScale)
        runtimeRef.current.focusPoint(w.x, w.y, w.z, 11)
      } else if (sel.kind === 'reference') {
        const r = p.document.presentation.references.find((x) => x.id === sel.referenceId)
        if (!r) return
        const board = boardById.get(r.hostBoardId)
        const bp = boardPresMap.get(r.hostBoardId) ?? getDefaultBoardPresentation(0)
        const lp = (board ? layerPresMap.get(board.layerId) : undefined) ?? getDefaultLayerPresentation(0)
        const w = boardLocalToWorld(r.x, r.y, bp, lp, p.spacingScale)
        runtimeRef.current.focusPoint(w.x, w.y, w.z, 11)
      } else if (sel.kind === 'board') {
        runtimeRef.current.focusBoard(sel.boardId)
      } else if (sel.kind === 'layer') {
        runtimeRef.current.focusLayer(sel.layerId)
      } else if (sel.kind === 'edge') {
        const e = p.graph.edges.find((x) => x.id === sel.edgeId)
        if (!e) return
        const sNode = p.graph.nodes.find((n) => n.id === e.sourceNodeId)
        const tNode = p.graph.nodes.find((n) => n.id === e.targetNodeId)
        if (!sNode || !tNode) return
        const anchor = p.document.presentation.edgeAnchors[e.id]
        const sRef = anchor?.sourceReferenceId
          ? p.document.presentation.references.find((r) => r.id === anchor.sourceReferenceId)
          : undefined
        const tRef = anchor?.targetReferenceId
          ? p.document.presentation.references.find((r) => r.id === anchor.targetReferenceId)
          : undefined
        const sBoardId = sRef?.hostBoardId ?? sNode.homeBoardId
        const tBoardId = tRef?.hostBoardId ?? tNode.homeBoardId
        const sLocal = sRef ? { x: sRef.x, y: sRef.y } : (p.document.presentation.nodes[sNode.id] ?? { x: 0, y: 0 })
        const tLocal = tRef ? { x: tRef.x, y: tRef.y } : (p.document.presentation.nodes[tNode.id] ?? { x: 0, y: 0 })
        const sBoard = boardById.get(sBoardId)
        const tBoard = boardById.get(tBoardId)
        const wA = boardLocalToWorld(
          sLocal.x,
          sLocal.y,
          boardPresMap.get(sBoardId) ?? getDefaultBoardPresentation(0),
          (sBoard ? layerPresMap.get(sBoard.layerId) : undefined) ?? getDefaultLayerPresentation(0),
          p.spacingScale,
        )
        const wB = boardLocalToWorld(
          tLocal.x,
          tLocal.y,
          boardPresMap.get(tBoardId) ?? getDefaultBoardPresentation(0),
          (tBoard ? layerPresMap.get(tBoard.layerId) : undefined) ?? getDefaultLayerPresentation(0),
          p.spacingScale,
        )
        const dist = Math.hypot(wB.x - wA.x, wB.y - wA.y, wB.z - wA.z)
        runtimeRef.current.focusPoint((wA.x + wB.x) / 2, (wA.y + wB.y) / 2, (wA.z + wB.z) / 2, Math.max(12, dist * 0.9))
      } else if (sel.kind === 'multi-nodes' && sel.nodeIds.length > 0) {
        let sumX = 0
        let sumY = 0
        let sumZ = 0
        let count = 0
        for (const nid of sel.nodeIds) {
          const n = p.graph.nodes.find((x) => x.id === nid)
          if (!n) continue
          const board = boardById.get(n.homeBoardId)
          const np = p.document.presentation.nodes[n.id] ?? { x: 0, y: 0 }
          const w = boardLocalToWorld(
            np.x,
            np.y,
            boardPresMap.get(n.homeBoardId) ?? getDefaultBoardPresentation(0),
            (board ? layerPresMap.get(board.layerId) : undefined) ?? getDefaultLayerPresentation(0),
            p.spacingScale,
          )
          sumX += w.x
          sumY += w.y
          sumZ += w.z
          count++
        }
        if (count > 0) runtimeRef.current.focusPoint(sumX / count, sumY / count, sumZ / count, 18)
      } else {
        runtimeRef.current.resetView()
      }
    },
    focusPoint: (x, y, z, radius) => runtimeRef.current.focusPoint(x, y, z, radius),
    zoomBy: (factor) => runtimeRef.current.zoomBy(factor),
    getCameraPose: () => {
      const cam = runtimeRef.current.camera
      if (!cam) return { targetX: 0, targetY: 0, targetZ: 0, alpha: Math.PI / 2, beta: Math.PI / 3, radius: 28 }
      return {
        targetX: Math.round(cam.target.x * 100) / 100,
        targetY: Math.round(cam.target.y * 100) / 100,
        targetZ: Math.round(cam.target.z * 100) / 100,
        alpha: Math.round(cam.alpha * 1000) / 1000,
        beta: Math.round(cam.beta * 1000) / 1000,
        radius: Math.round(cam.radius * 100) / 100,
      }
    },
    applyCameraPose: (pose) => {
      const cam = runtimeRef.current.camera
      if (!cam) return
      stopCamera(cam)
      cam.setTarget(new Vector3(pose.targetX, pose.targetY, pose.targetZ), false, true, true)
      cam.alpha = pose.alpha
      cam.beta = pose.beta
      cam.radius = Math.max(2, pose.radius)
      runtimeRef.current.orthoHalfHeight = Math.max(3, pose.radius * 0.55)
      runtimeRef.current.markDirty()
    },
  }))

  useEffect(() => {
    const host = hostRef.current
    if (!host) return

    const canvas = document.createElement('canvas')
    canvas.className = 'gs-canvas'
    canvas.setAttribute(
      'aria-label',
      'Graph Studio interactive 3D and 2D multi-board viewport. Tap to select; drag to orbit in 3D or pan in 2D; pinch or scroll to zoom.',
    )
    host.appendChild(canvas)

    let disposed = false
    let cleanup = () => {}

    try {
      const engine = new Engine(canvas, true, { preserveDrawingBuffer: false, stencil: true })
      engine.setHardwareScalingLevel(1)
      const scene = new Scene(engine)
      scene.useRightHandedSystem = true
      scene.clearColor = new Color4(0.035, 0.066, 0.11, 1)

      const light = new HemisphericLight('gs-hemi', new Vector3(0.2, -0.35, 1), scene)
      light.intensity = 1.05
      light.groundColor = new Color3(0.32, 0.38, 0.48)

      const gesture = new MapGesture()
      const camera = createSpaceCamera(scene, gesture)
      camera.lowerRadiusLimit = 2.5
      camera.upperRadiusLimit = 650
      camera.minZ = 0.05
      camera.maxZ = 3000
      camera.alpha = Math.PI / 2
      camera.beta = Math.PI / 3
      camera.radius = 34

      // Reusable base meshes for GPU ThinInstance batching (scales cleanly to 10,000+ nodes across many boards)
      const baseMat = new StandardMaterial('gs-node-mat', scene)
      baseMat.diffuseColor = Color3.White()
      baseMat.emissiveColor = new Color3(0.22, 0.25, 0.3)
      baseMat.specularColor = new Color3(0.25, 0.25, 0.25)

      const shapeTemplates: Record<string, Mesh> = {
        'rounded-box': MeshBuilder.CreateBox('tpl-box', { width: 1.5, height: 0.9, depth: 0.38 }, scene),
        sphere: MeshBuilder.CreateSphere('tpl-sphere', { diameter: 1.15, segments: 12 }, scene),
        octahedron: MeshBuilder.CreatePolyhedron('tpl-oct', { type: 1, size: 0.72 }, scene),
        cylinder: MeshBuilder.CreateCylinder('tpl-cyl', { diameter: 1.1, height: 0.45, tessellation: 14 }, scene),
        reference: MeshBuilder.CreateTorus('tpl-ref', { diameter: 1.35, thickness: 0.26, tessellation: 16 }, scene),
      }
      shapeTemplates.reference.rotation.x = Math.PI / 2
      shapeTemplates.reference.bakeCurrentTransformIntoVertices()
      shapeTemplates.cylinder.rotation.x = Math.PI / 2
      shapeTemplates.cylinder.bakeCurrentTransformIntoVertices()

      for (const m of Object.values(shapeTemplates)) {
        m.material = baseMat
        m.isPickable = false
        m.alwaysSelectAsActiveMesh = true
        m.setEnabled(false)
      }

      let dynamicDisposables: Array<Mesh | LinesMesh | StandardMaterial> = []
      let pickTargets: PickTarget[] = []
      let boardTitleBadges: BoardTitleBadge[] = []
      let planeDirMarkers: PlaneDirectionMarker[] = []
      let visibleBoardEntries: VisibleBoardEntry[] = []
      let edgePickSegments: EdgePickSegment[] = []
      let activeDrag: {
        kind: 'node' | 'reference'
        id: string
        boardId: string
        boardPres: GraphBoardPresentation
        layerZ: number
        pointerId: number
        lastX: number
        lastY: number
      } | null = null
      let pan2dAnchor: { pointerId: number; lastX: number; lastY: number } | null = null
      let pinchStartDist = 0
      let pinchStartOrtho = 14
      let dirtyFrames = 3
      let frameSum = 0
      let frameCount = 0
      let lastBuildMs = 0
      let lastMode: '3d' | '2d' = propsRef.current.mode
      let lastIsolatedKey = `${propsRef.current.isolatedLayerId ?? ''}|${propsRef.current.isolatedBoardId ?? ''}`
      let hoveredId: string | null = null

      const markDirty = (frames = 2) => {
        dirtyFrames = Math.max(dirtyFrames, frames)
      }

      const getCanvasAspect = () => Math.max(0.32, Math.max(1, canvas.clientWidth) / Math.max(1, canvas.clientHeight))

      const updateOrthoBounds = () => {
        const aspect = getCanvasAspect()
        const halfH = runtimeRef.current.orthoHalfHeight
        camera.orthoTop = halfH
        camera.orthoBottom = -halfH
        camera.orthoLeft = -halfH * aspect
        camera.orthoRight = halfH * aspect
      }

      const fitBoards = (boardsToFit: readonly GraphBoard[], force2d = false) => {
        const p = propsRef.current
        const { layerPresMap, boardPresMap } = buildPresentationMaps(p.document, p.graph)
        const bounds = computeWorldBoundsForBoards(boardsToFit, boardPresMap, layerPresMap, p.spacingScale)
        stopCamera(camera)
        if (!bounds) {
          camera.setTarget(new Vector3(0, 0, 0), false, true, true)
          if (p.mode === '2d' || force2d) {
            runtimeRef.current.orthoHalfHeight = 14
            updateOrthoBounds()
          } else {
            camera.radius = 28
          }
          markDirty(4)
          return
        }

        if (p.mode === '2d' || force2d) {
          camera.setTarget(new Vector3(bounds.centerX, bounds.centerY, bounds.centerZ), false, true, true)
          camera.radius = 80
          runtimeRef.current.orthoHalfHeight = computeOrthoHalfHeightForBounds(bounds.width, bounds.height, getCanvasAspect(), 1.2)
          updateOrthoBounds()
        } else {
          frameCamera(camera, new Vector3(bounds.centerX, bounds.centerY, bounds.centerZ), true)
          const span = Math.hypot(bounds.width, bounds.height, bounds.depth)
          camera.radius = Math.max(16, Math.min(camera.upperRadiusLimit ?? 650, span * 0.92))
        }
        markDirty(4)
      }

      const getIsolatedTargetBoards = (p: GraphViewportProps): GraphBoard[] => {
        if (p.isolatedBoardId) {
          const b = p.graph.boards.find((x) => x.id === p.isolatedBoardId)
          if (!b) return []
          const descIds = new Set(getBoardDescendantIds(b.id, p.graph.boards))
          const descendants = p.graph.boards.filter(
            (x) => descIds.has(x.id) && p.document.presentation.boards[x.id]?.visible !== false,
          )
          return [b, ...descendants]
        }
        if (p.isolatedLayerId) {
          const onLayer = p.graph.boards.filter((x) => x.layerId === p.isolatedLayerId)
          const visOnLayer = onLayer.filter((b) => {
            const visited = new Set<string>()
            let cur: string | null | undefined = b.id
            while (cur && !visited.has(cur)) {
              visited.add(cur)
              if (p.document.presentation.boards[cur]?.visible === false) return false
              cur = onLayer.find((x) => x.id === cur)?.parentBoardId
            }
            return true
          })
          return visOnLayer.length > 0 ? visOnLayer : onLayer
        }
        if (p.activeBoardId) {
          const b = p.graph.boards.find((x) => x.id === p.activeBoardId)
          if (b) return [b]
        }
        return p.graph.boards.length > 0 ? [p.graph.boards[0]] : []
      }

      const syncCameraMode = () => {
        const p = propsRef.current
        const isoKey = `${p.isolatedLayerId ?? ''}|${p.isolatedBoardId ?? ''}`
        if (p.mode === '2d') {
          camera.mode = Camera.ORTHOGRAPHIC_CAMERA
          camera.lowerBetaLimit = 0.001
          camera.upperBetaLimit = 0.01
          camera.alpha = Math.PI / 2
          camera.beta = 0.002
          if (lastMode !== '2d' || lastIsolatedKey !== isoKey) {
            fitBoards(getIsolatedTargetBoards(p), true)
          } else {
            updateOrthoBounds()
          }
          camera.detachControl()
        } else {
          camera.mode = Camera.PERSPECTIVE_CAMERA
          camera.lowerBetaLimit = 0.05
          camera.upperBetaLimit = Math.PI - 0.05
          if (lastMode !== '3d') {
            stopCamera(camera)
            camera.beta = Math.PI / 3
            camera.radius = Math.max(14, runtimeRef.current.orthoHalfHeight * 1.9)
            camera.attachControl(canvas, false)
          }
        }
        lastMode = p.mode
        lastIsolatedKey = isoKey
      }

      const resetView = () => {
        const p = propsRef.current
        if (p.mode === '2d') {
          fitBoards(getIsolatedTargetBoards(p), true)
          return
        }
        const { layerPresMap, boardPresMap } = buildPresentationMaps(p.document, p.graph)
        const visible = p.graph.boards.filter((b) => {
          const lp = layerPresMap.get(b.layerId)
          const bp = boardPresMap.get(b.id)
          return (lp?.visible ?? true) && (bp?.visible ?? true)
        })
        fitBoards(visible.length > 0 ? visible : p.graph.boards, false)
      }

      const focusBoard = (boardId: string) => {
        const p = propsRef.current
        const board = p.graph.boards.find((b) => b.id === boardId)
        if (!board) return
        fitBoards([board], p.mode === '2d')
      }

      const focusLayer = (layerId: string) => {
        const p = propsRef.current
        const onLayer = p.graph.boards.filter((b) => b.layerId === layerId)
        if (onLayer.length > 0) {
          fitBoards(onLayer, p.mode === '2d')
          return
        }
        const lp = p.document.presentation.layers[layerId] ?? getDefaultLayerPresentation(0)
        focusPoint(0, 0, lp.stackZ, 22)
      }

      const focusPoint = (x: number, y: number, z: number, radius = 12) => {
        stopCamera(camera)
        camera.setTarget(new Vector3(x, y, z), false, true, true)
        if (propsRef.current.mode === '2d') {
          runtimeRef.current.orthoHalfHeight = Math.max(4, radius * 0.65)
          updateOrthoBounds()
        } else {
          camera.radius = Math.max(4, Math.min(camera.upperRadiusLimit ?? 650, radius))
        }
        markDirty(4)
      }

      const zoomBy = (factor: number) => {
        if (propsRef.current.mode === '2d') {
          runtimeRef.current.orthoHalfHeight = Math.max(2.5, Math.min(360, runtimeRef.current.orthoHalfHeight * factor))
          updateOrthoBounds()
        } else {
          camera.radius = Math.max(camera.lowerRadiusLimit ?? 2.5, Math.min(camera.upperRadiusLimit ?? 650, camera.radius * factor))
        }
        markDirty(3)
      }

      const rebuild = () => {
        if (disposed) return
        const t0 = performance.now()
        syncCameraMode()

        for (const item of dynamicDisposables) item.dispose()
        dynamicDisposables = []
        pickTargets = []
        boardTitleBadges = []
        planeDirMarkers = []
        visibleBoardEntries = []
        edgePickSegments = []

        const p = propsRef.current
        const doc = p.document
        const graph = p.graph
        const scale = p.spacingScale
        const q = p.searchQuery.trim().toLowerCase()
        const hiddenEdges = new Set(p.hiddenEdgeTypeIds)
        const nodeTypeMap = new Map<string, GraphNodeType>(doc.schema.nodeTypes.map((nt) => [nt.id, nt]))
        const edgeTypeMap = new Map<string, GraphEdgeType>(doc.schema.edgeTypes.map((et) => [et.id, et]))
        const layerById = new Map(graph.layers.map((l) => [l.id, l]))
        const boardById = new Map(graph.boards.map((b) => [b.id, b]))
        const { layerPresMap, boardPresMap } = buildPresentationMaps(doc, graph)

        const selectedNodeIds = new Set<string>()
        if (p.selection.kind === 'node') selectedNodeIds.add(p.selection.nodeId)
        else if (p.selection.kind === 'multi-nodes') for (const id of p.selection.nodeIds) selectedNodeIds.add(id)
        const selectedRefId = p.selection.kind === 'reference' ? p.selection.referenceId : null
        const selectedEdgeId = p.selection.kind === 'edge' ? p.selection.edgeId : null
        const selectedLayerId = p.selection.kind === 'layer' ? p.selection.layerId : null
        const selectedBoardId = p.selection.kind === 'board' ? p.selection.boardId : null

        const overlapIds = new Set<string>()
        for (const pair of detectCoplanarBoardOverlaps(graph, doc.presentation)) {
          overlapIds.add(pair.boardAId)
          overlapIds.add(pair.boardBId)
        }

        const visibleBoardSet = new Set<string>()
        if (p.mode === '2d') {
          for (const b of getIsolatedTargetBoards(p)) {
            visibleBoardSet.add(b.id)
          }
        } else {
          for (const b of graph.boards) {
            if (isBoardEffectivelyVisible(doc, graph, b.id)) {
              visibleBoardSet.add(b.id)
            }
          }
        }

        // 1. Coplanar Board planes & frames (sorted outer -> inner depth to prevent z-fighting)
        const frameLines: Vector3[][] = []
        const frameColors: Color4[][] = []
        const showLayerPrefix = p.mode === '3d' && graph.layers.length > 1
        const depthByBoardId = new Map<string, number>()
        for (const b of graph.boards) {
          depthByBoardId.set(b.id, getBoardDepth(b.id, boardById))
        }
        const sortedBoards = [...graph.boards].sort(
          (a, b) => (depthByBoardId.get(a.id) ?? 0) - (depthByBoardId.get(b.id) ?? 0) || a.id.localeCompare(b.id),
        )

        for (const board of sortedBoards) {
          if (!visibleBoardSet.has(board.id)) continue
          const bp = boardPresMap.get(board.id)!
          const lp = layerPresMap.get(board.layerId) ?? getDefaultLayerPresentation(0)
          const depth = depthByBoardId.get(board.id) ?? 0
          const depthZ = depth * 0.04
          const rect = getBoardWorldRect(bp, lp, scale)
          visibleBoardEntries.push({ board, boardPres: bp, layerPres: lp, depth })

          const isBoardActive = board.id === selectedBoardId || board.id === p.activeBoardId
          const isParentLayerSelected = selectedLayerId === board.layerId
          const isOverlapping = overlapIds.has(board.id)
          const isLocked = isBoardEffectivelyLocked(doc, graph, board.id)

          const planeMesh = MeshBuilder.CreatePlane(`board-${board.id}`, { width: rect.width, height: rect.height }, scene)
          planeMesh.position.set(rect.centerX, rect.centerY, rect.z - 0.08 + depthZ)
          const mat = new StandardMaterial(`board-mat-${board.id}`, scene)
          const col = parseHexColor(bp.color, '#1e3a5f')
          mat.diffuseColor = col
          mat.emissiveColor = col.scale(isBoardActive ? 0.44 : isParentLayerSelected ? 0.32 : 0.22 + Math.min(0.16, depth * 0.05))
          mat.alpha = Math.max(0.06, Math.min(0.88, bp.opacity + Math.min(0.24, depth * 0.06)))
          mat.backFaceCulling = false
          mat.needDepthPrePass = false
          planeMesh.material = mat
          planeMesh.isPickable = false
          dynamicDisposables.push(planeMesh, mat)

          const borderCol = isBoardActive
            ? new Color4(0.49, 0.83, 0.99, 0.98)
            : isOverlapping
              ? new Color4(0.98, 0.75, 0.14, 0.95)
              : isParentLayerSelected
                ? new Color4(0.38, 0.74, 0.98, 0.88)
                : depth > 0
                  ? new Color4(Math.min(1, col.r + 0.2), Math.min(1, col.g + 0.2), Math.min(1, col.b + 0.2), 0.9)
                  : new Color4(col.r, col.g, col.b, 0.74)

          const zFrame = rect.z - 0.05 + depthZ
          const c0 = new Vector3(rect.minX, rect.minY, zFrame)
          const c1 = new Vector3(rect.maxX, rect.minY, zFrame)
          const c2 = new Vector3(rect.maxX, rect.maxY, zFrame)
          const c3 = new Vector3(rect.minX, rect.maxY, zFrame)
          frameLines.push([c0, c1, c2, c3, c0])
          frameColors.push([borderCol, borderCol, borderCol, borderCol, borderCol])

          // Distinct inner accent border for active/selected board
          if (isBoardActive) {
            const inset = Math.min(0.45, Math.min(rect.width, rect.height) * 0.06)
            const i0 = new Vector3(rect.minX + inset, rect.minY + inset, zFrame + 0.01)
            const i1 = new Vector3(rect.maxX - inset, rect.minY + inset, zFrame + 0.01)
            const i2 = new Vector3(rect.maxX - inset, rect.maxY - inset, zFrame + 0.01)
            const i3 = new Vector3(rect.minX + inset, rect.maxY - inset, zFrame + 0.01)
            const innerCol = new Color4(0.85, 0.96, 1, 0.7)
            frameLines.push([i0, i1, i2, i3, i0])
            frameColors.push([innerCol, innerCol, innerCol, innerCol, innerCol])
          }

          const layerName = layerById.get(board.layerId)?.name
          const titleBase = showLayerPrefix && depth === 0 && layerName ? `${layerName} · ${board.name}` : board.name
          const titleText = `${titleBase}${isLocked ? ' [Locked]' : ''}${isOverlapping ? ' [!]' : ''}`
          boardTitleBadges.push({
            boardId: board.id,
            layerId: board.layerId,
            x: rect.minX + Math.min(rect.width * 0.12, 1.5),
            y: rect.maxY - Math.min(rect.height * 0.06, 0.45),
            z: rect.z + 0.15 + depthZ,
            text: titleText,
            active: isBoardActive || isParentLayerSelected,
            locked: isLocked,
            overlapping: isOverlapping,
          })
        }

        if (frameLines.length > 0) {
          const borderMesh = MeshBuilder.CreateLineSystem('board-frames', { lines: frameLines, colors: frameColors }, scene)
          borderMesh.isPickable = false
          dynamicDisposables.push(borderMesh)
        }

        // Compute on-plane directional reference indicators (↑ UP, ↓ DOWN, ← LEFT, RIGHT →) for the active board/plane
        const refEntry =
          visibleBoardEntries.find((e) => e.board.id === (selectedBoardId ?? p.activeBoardId)) ??
          visibleBoardEntries[0]
        if (refEntry) {
          const refRect = getBoardWorldRect(refEntry.boardPres, refEntry.layerPres, scale)
          const refZ = refRect.z + refEntry.depth * 0.04 + 0.16
          const pad = Math.min(1.6, Math.max(0.65, Math.min(refRect.width, refRect.height) * 0.08))
          planeDirMarkers.push(
            { x: refRect.centerX, y: refRect.maxY + pad, z: refZ, text: '↑ UP' },
            { x: refRect.centerX, y: refRect.minY - pad, z: refZ, text: '↓ DOWN' },
            { x: refRect.minX - pad, y: refRect.centerY, z: refZ, text: '← LEFT' },
            { x: refRect.maxX + pad, y: refRect.centerY, z: refZ, text: 'RIGHT →' },
          )
        }

        // 2. Canonical nodes & shortcut references -> GPU ThinInstance batches
        const buckets: Record<string, { matrices: number[]; colors: number[] }> = {
          'rounded-box': { matrices: [], colors: [] },
          sphere: { matrices: [], colors: [] },
          octahedron: { matrices: [], colors: [] },
          cylinder: { matrices: [], colors: [] },
          reference: { matrices: [], colors: [] },
        }

        const nodePos3d = new Map<string, Vector3>()
        const nodeMap = new Map<string, GraphNode>()
        const matTmp = Matrix.Identity()

        for (const node of graph.nodes) {
          nodeMap.set(node.id, node)
          const board = boardById.get(node.homeBoardId)
          const bp = boardPresMap.get(node.homeBoardId) ?? getDefaultBoardPresentation(0)
          const lp = (board ? layerPresMap.get(board.layerId) : undefined) ?? getDefaultLayerPresentation(0)
          const np = doc.presentation.nodes[node.id] ?? { x: 0, y: 0 }
          const world = boardLocalToWorld(np.x, np.y, bp, lp, scale, 0.25 + (depthByBoardId.get(node.homeBoardId) ?? 0) * 0.04)
          nodePos3d.set(node.id, new Vector3(world.x, world.y, world.z))

          if (!visibleBoardSet.has(node.homeBoardId)) continue

          const nt = nodeTypeMap.get(node.nodeTypeId)
          const shapeKey = (np.styleOverride?.shape ?? nt?.defaultStyle.shape ?? 'rounded-box') in buckets
            ? (np.styleOverride?.shape ?? nt?.defaultStyle.shape ?? 'rounded-box')
            : 'rounded-box'
          const size = Math.max(0.35, np.styleOverride?.size ?? nt?.defaultStyle.size ?? 1.0)
          const isSelected = selectedNodeIds.has(node.id)
          const isConnectSrc = p.connectSource?.nodeId === node.id && !p.connectSource.referenceId
          const matchesSearch = !q || node.name.toLowerCase().includes(q) || node.id.toLowerCase().includes(q)
          const baseCol = parseHexColor(np.styleOverride?.color ?? nt?.defaultStyle.color, '#38bdf8')
          const finalCol = isSelected || isConnectSrc
            ? new Color3(1, 0.88, 0.35)
            : matchesSearch
              ? baseCol
              : baseCol.scale(0.32)

          const s = isSelected || isConnectSrc ? size * 1.24 : size
          Matrix.ComposeToRef(new Vector3(s, s, s), Quaternion.Identity(), new Vector3(world.x, world.y, world.z), matTmp)
          const bucket = buckets[shapeKey]
          for (let k = 0; k < 16; k++) bucket.matrices.push(matTmp.m[k])
          bucket.colors.push(finalCol.r, finalCol.g, finalCol.b, matchesSearch ? 1 : 0.35)

          pickTargets.push({
            kind: 'node',
            id: node.id,
            canonicalNodeId: node.id,
            boardId: node.homeBoardId,
            layerId: board?.layerId ?? '',
            x: world.x,
            y: world.y,
            z: world.z,
            radius: 0.9 * s,
            label: node.name,
            selected: isSelected || isConnectSrc,
            isReference: false,
          })
        }

        const refById = new Map<string, GraphNodeReference>()
        const refPos3d = new Map<string, Vector3>()
        for (const reference of doc.presentation.references) {
          if (reference.graphId !== graph.id) continue
          refById.set(reference.id, reference)
          const board = boardById.get(reference.hostBoardId)
          const bp = boardPresMap.get(reference.hostBoardId)
          if (!bp) continue
          const lp = (board ? layerPresMap.get(board.layerId) : undefined) ?? getDefaultLayerPresentation(0)
          const world = boardLocalToWorld(reference.x, reference.y, bp, lp, scale, 0.25 + (depthByBoardId.get(reference.hostBoardId) ?? 0) * 0.04)
          refPos3d.set(reference.id, new Vector3(world.x, world.y, world.z))

          if (!visibleBoardSet.has(reference.hostBoardId)) continue
          const canonical = nodeMap.get(reference.canonicalNodeId)
          const nt = canonical ? nodeTypeMap.get(canonical.nodeTypeId) : undefined
          const isSelected = selectedRefId === reference.id || selectedNodeIds.has(reference.canonicalNodeId)
          const isConnectSrc = p.connectSource?.referenceId === reference.id
          const size = Math.max(0.4, reference.styleOverride?.size ?? nt?.defaultStyle.size ?? 1.0)
          const col = isSelected || isConnectSrc
            ? new Color3(1, 0.86, 0.32)
            : parseHexColor(reference.styleOverride?.color ?? '#facc15', '#facc15')
          const s = isSelected || isConnectSrc ? size * 1.22 : size
          Matrix.ComposeToRef(new Vector3(s, s, s), Quaternion.Identity(), new Vector3(world.x, world.y, world.z), matTmp)
          const bucket = buckets.reference
          for (let k = 0; k < 16; k++) bucket.matrices.push(matTmp.m[k])
          bucket.colors.push(col.r, col.g, col.b, 1)

          pickTargets.push({
            kind: 'reference',
            id: reference.id,
            canonicalNodeId: reference.canonicalNodeId,
            boardId: reference.hostBoardId,
            layerId: board?.layerId ?? '',
            x: world.x,
            y: world.y,
            z: world.z,
            radius: 0.95 * s,
            label: `↗ ${canonical?.name ?? reference.canonicalNodeId}`,
            selected: isSelected || isConnectSrc,
            isReference: true,
          })
        }

        for (const [shapeKey, bucket] of Object.entries(buckets)) {
          const tpl = shapeTemplates[shapeKey]
          if (bucket.matrices.length === 0) {
            tpl.setEnabled(false)
            continue
          }
          tpl.setEnabled(true)
          tpl.thinInstanceSetBuffer('matrix', new Float32Array(bucket.matrices), 16, false)
          tpl.thinInstanceSetBuffer('color', new Float32Array(bucket.colors), 4, false)
        }

        // 3. Batched intra-board, same-layer cross-board, and cross-layer edges
        const edgeLines: Vector3[][] = []
        const edgeColors: Color4[][] = []
        const enableEdgePicking = graph.edges.length <= 2500

        for (const edge of graph.edges) {
          if (hiddenEdges.has(edge.edgeTypeId)) continue
          const srcNode = nodeMap.get(edge.sourceNodeId)
          const dstNode = nodeMap.get(edge.targetNodeId)
          if (!srcNode || !dstNode) continue

          const edgeLoc =
            srcNode.homeBoardId === dstNode.homeBoardId
              ? 'intra-board'
              : boardById.get(srcNode.homeBoardId)?.layerId === boardById.get(dstNode.homeBoardId)?.layerId
                ? 'same-layer-cross-board'
                : 'cross-layer'
          if (p.edgeVisibility === 'intra-board' && edgeLoc !== 'intra-board') continue
          if (p.edgeVisibility === 'same-layer-cross-board' && edgeLoc !== 'same-layer-cross-board') continue
          if (p.edgeVisibility === 'cross-layer' && edgeLoc !== 'cross-layer') continue
          if (p.edgeVisibility === 'cross-board' && edgeLoc === 'intra-board') continue
          if (
            p.edgeVisibility === 'selected' &&
            edge.id !== selectedEdgeId &&
            !selectedNodeIds.has(edge.sourceNodeId) &&
            !selectedNodeIds.has(edge.targetNodeId)
          ) {
            continue
          }

          const anchor = doc.presentation.edgeAnchors[edge.id]
          const srcRef = anchor?.sourceReferenceId ? refById.get(anchor.sourceReferenceId) : undefined
          const dstRef = anchor?.targetReferenceId ? refById.get(anchor.targetReferenceId) : undefined

          const srcBoardId = srcRef?.hostBoardId ?? srcNode.homeBoardId
          const dstBoardId = dstRef?.hostBoardId ?? dstNode.homeBoardId
          const srcVis = visibleBoardSet.has(srcBoardId)
          const dstVis = visibleBoardSet.has(dstBoardId)
          if (!srcVis && !dstVis) continue

          const pA = srcRef ? refPos3d.get(srcRef.id) : nodePos3d.get(edge.sourceNodeId)
          const pB = dstRef ? refPos3d.get(dstRef.id) : nodePos3d.get(edge.targetNodeId)
          if (!pA || !pB) continue

          // Draw directional ghosted portal stubs whenever one endpoint lives on a hidden/non-isolated board
          let start = pA
          let end = pB
          const isPortalStub = srcVis !== dstVis
          if (isPortalStub) {
            if (srcVis) {
              const dir = pB.subtract(pA)
              if (p.mode === '2d') dir.z = 0
              const len = dir.length()
              end = len > 0.01 ? pA.add(dir.scale(Math.min(2.4, len) / len)) : pA.add(new Vector3(1.6, 0, 0))
            } else {
              const dir = pA.subtract(pB)
              if (p.mode === '2d') dir.z = 0
              const len = dir.length()
              start = len > 0.01 ? pB.add(dir.scale(Math.min(2.4, len) / len)) : pB.add(new Vector3(-1.6, 0, 0))
            }
          }

          const et = edgeTypeMap.get(edge.edgeTypeId)
          const isSel = edge.id === selectedEdgeId
          const isIncident = selectedNodeIds.has(edge.sourceNodeId) || selectedNodeIds.has(edge.targetNodeId)
          const baseColor = parseHexColor(anchor?.styleOverride?.color ?? et?.defaultStyle.color, '#7dd3fc')
          const col4 = isSel
            ? new Color4(1, 0.88, 0.32, 1)
            : isIncident
              ? new Color4(Math.min(1, baseColor.r + 0.25), Math.min(1, baseColor.g + 0.25), Math.min(1, baseColor.b + 0.25), 0.98)
              : new Color4(baseColor.r, baseColor.g, baseColor.b, isPortalStub ? 0.5 : 0.76)

          const isVisualVertical = !isPortalStub && Math.abs(start.z - end.z) > 0.1
          const isVisualSiblingBridge = !isPortalStub && !isVisualVertical && srcBoardId !== dstBoardId
          const lineStyle = anchor?.styleOverride?.lineStyle ?? et?.defaultStyle.lineStyle ?? 'solid'

          let arrowDir = end.subtract(start)

          if (isVisualVertical || isVisualSiblingBridge) {
            const mid = start.add(end).scale(0.5)
            const dx = end.x - start.x
            const dy = end.y - start.y
            const horiz = Math.hypot(dx, dy)
            let ctrl: Vector3
            if (isVisualVertical) {
              const lift = Math.min(1.8, Math.max(0.4, horiz * 0.08))
              const perp = horiz > 0.01 ? new Vector3(-dy / horiz, dx / horiz, 0).scale(lift) : new Vector3(0.6, 0, 0)
              ctrl = mid.add(perp)
            } else {
              // Gentle lateral/Z lift so sibling-board bridges visually clear coplanar borders
              const bow = Math.min(1.2, Math.max(0.3, horiz * 0.05))
              const perp = horiz > 0.01 ? new Vector3(-dy / horiz, dx / horiz, 0).scale(bow) : new Vector3(0, 0.4, 0)
              ctrl = mid.add(perp).add(new Vector3(0, 0, p.mode === '3d' ? 0.35 : 0))
            }
            const pts: Vector3[] = []
            const cols: Color4[] = []
            const steps = 8
            for (let s = 0; s <= steps; s++) {
              const t = s / steps
              const inv = 1 - t
              pts.push(start.scale(inv * inv).add(ctrl.scale(2 * inv * t)).add(end.scale(t * t)))
              cols.push(col4)
            }
            edgeLines.push(pts)
            edgeColors.push(cols)
            arrowDir = end.subtract(ctrl)
          } else if (lineStyle === 'dashed' || lineStyle === 'dotted') {
            const segs = lineStyle === 'dotted' ? 12 : 7
            for (let s = 0; s < segs; s += 2) {
              const t0s = s / segs
              const t1s = Math.min(1, (s + 1) / segs)
              edgeLines.push([Vector3.Lerp(start, end, t0s), Vector3.Lerp(start, end, t1s)])
              edgeColors.push([col4, col4])
            }
          } else {
            edgeLines.push([start, end])
            edgeColors.push([col4, col4])
          }

          // Directional arrowhead chevron aligned with endpoint tangent
          const arrowHead = anchor?.styleOverride?.arrowHead ?? et?.defaultStyle.arrowHead ?? 'arrow'
          if (arrowHead !== 'none' && et?.directionality !== 'undirected') {
            const chordLen = Vector3.Distance(start, end)
            const tangentLen = arrowDir.length()
            if (chordLen > 1.0 && tangentLen > 0.01) {
              const unit = arrowDir.scale(1 / tangentLen)
              const tipOffset = isPortalStub ? 0.15 : 0.85
              const tip = end.subtract(unit.scale(Math.min(tipOffset, chordLen * 0.45)))
              const side = Math.abs(unit.z) < 0.95 ? Vector3.Cross(unit, new Vector3(0, 0, 1)).normalize() : new Vector3(1, 0, 0)
              const wingA = tip.subtract(unit.scale(0.55)).add(side.scale(0.28))
              const wingB = tip.subtract(unit.scale(0.55)).subtract(side.scale(0.28))
              edgeLines.push([wingA, tip, wingB])
              edgeColors.push([col4, col4, col4])
            }
          }

          if (enableEdgePicking) edgePickSegments.push({ edgeId: edge.id, a: start, b: end })
        }

        if (edgeLines.length > 0) {
          const edgesMesh = MeshBuilder.CreateLineSystem('gs-edges', { lines: edgeLines, colors: edgeColors }, scene)
          edgesMesh.isPickable = false
          dynamicDisposables.push(edgesMesh)
        }

        lastBuildMs = Math.round((performance.now() - t0) * 100) / 100
        markDirty(3)
      }

      const projectRayToWorldPlane = (clientX: number, clientY: number, zPlane: number): { x: number; y: number; dist: number } | null => {
        const rect = canvas.getBoundingClientRect()
        const ray = scene.createPickingRay(clientX - rect.left, clientY - rect.top, Matrix.Identity(), camera)
        const plane = Plane.FromPositionAndNormal(new Vector3(0, 0, zPlane), new Vector3(0, 0, 1))
        const dist = ray.intersectsPlane(plane)
        if (dist === null || !Number.isFinite(dist)) return null
        const hit = ray.origin.add(ray.direction.scale(dist))
        return { x: hit.x, y: hit.y, dist }
      }

      const pickBoardAtClient = (clientX: number, clientY: number): { entry: VisibleBoardEntry; worldX: number; worldY: number } | null => {
        const p = propsRef.current
        let best: { entry: VisibleBoardEntry; worldX: number; worldY: number; dist: number; area: number; activeRank: number } | null = null
        for (const entry of visibleBoardEntries) {
          const hit = projectRayToWorldPlane(clientX, clientY, entry.layerPres.stackZ + entry.depth * 0.04)
          if (!hit) continue
          if (!pointInBoardWorldRect(hit.x, hit.y, entry.boardPres, entry.layerPres, p.spacingScale)) continue
          const area = entry.boardPres.width * entry.boardPres.height
          const activeRank = entry.board.id === p.activeBoardId ? 0 : 1
          let isBetter = false
          if (!best) {
            isBetter = true
          } else if (Math.abs(hit.dist - best.dist) < 0.25) {
            // Same elevation plane: prefer innermost (deepest) nested board, then smaller area, then active board
            if (entry.depth !== best.entry.depth) {
              isBetter = entry.depth > best.entry.depth
            } else if (Math.abs(area - best.area) > 0.05) {
              isBetter = area < best.area
            } else {
              isBetter = activeRank < best.activeRank
            }
          } else {
            isBetter = hit.dist < best.dist
          }
          if (isBetter) {
            best = { entry, worldX: hit.x, worldY: hit.y, dist: hit.dist, area, activeRank }
          }
        }
        return best ? { entry: best.entry, worldX: best.worldX, worldY: best.worldY } : null
      }

      const pickAtClient = (clientX: number, clientY: number): PickTarget | { kind: 'edge'; edgeId: string } | null => {
        const rect = canvas.getBoundingClientRect()
        const ray = scene.createPickingRay(clientX - rect.left, clientY - rect.top, Matrix.Identity(), camera)
        let bestTarget: PickTarget | null = null
        let bestDist = Infinity

        for (const t of pickTargets) {
          const center = new Vector3(t.x, t.y, t.z)
          const toCenter = center.subtract(ray.origin)
          const proj = Vector3.Dot(toCenter, ray.direction)
          if (proj < 0) continue
          const closest = ray.origin.add(ray.direction.scale(proj))
          const radialSq = Vector3.DistanceSquared(closest, center)
          const hitRadius = t.radius * (propsRef.current.mode === '2d' ? 1.15 : 1.05)
          if (radialSq <= hitRadius * hitRadius && proj < bestDist) {
            bestDist = proj
            bestTarget = t
          }
        }
        if (bestTarget) return bestTarget

        let bestEdge: string | null = null
        let bestEdgeErr = 0.55 * 0.55
        for (const seg of edgePickSegments) {
          const mid = seg.a.add(seg.b).scale(0.5)
          const proj = Vector3.Dot(mid.subtract(ray.origin), ray.direction)
          if (proj < 0) continue
          const pt = ray.origin.add(ray.direction.scale(proj))
          const dSq = pointToSegmentDistSq(pt, seg.a, seg.b)
          if (dSq < bestEdgeErr) {
            bestEdgeErr = dSq
            bestEdge = seg.edgeId
          }
        }
        return bestEdge ? { kind: 'edge', edgeId: bestEdge } : null
      }

      const onPointerDown = (e: PointerEvent) => {
        if (e.button > 2) return
        gesture.down(e.pointerId, e.clientX, e.clientY)
        const p = propsRef.current
        stopCamera(camera)
        markDirty(3)

        if (gesture.pointers.size === 2 && p.mode === '2d') {
          const pts = [...gesture.pointers.values()]
          pinchStartDist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y)
          pinchStartOrtho = runtimeRef.current.orthoHalfHeight
          pan2dAnchor = null
          return
        }

        if (e.button === 0 && p.toolMode === 'move' && !gesture.multiTouch) {
          const hit = pickAtClient(e.clientX, e.clientY)
          if (hit && hit.kind !== 'edge') {
            if (!isBoardEffectivelyLocked(p.document, p.graph, hit.boardId)) {
              const bp = p.document.presentation.boards[hit.boardId] ?? getDefaultBoardPresentation(0)
              const local = worldToBoardLocal(hit.x, hit.y, bp, p.spacingScale)
              activeDrag = {
                kind: hit.kind,
                id: hit.id,
                boardId: hit.boardId,
                boardPres: bp,
                layerZ: hit.z - 0.25,
                pointerId: e.pointerId,
                lastX: local.x,
                lastY: local.y,
              }
              camera.detachControl()
              canvas.setPointerCapture(e.pointerId)
              return
            }
          }
        }

        if (p.mode === '2d' && !gesture.multiTouch) {
          pan2dAnchor = { pointerId: e.pointerId, lastX: e.clientX, lastY: e.clientY }
        }
      }

      const onPointerMove = (e: PointerEvent) => {
        gesture.move(e.pointerId, e.clientX, e.clientY)
        const p = propsRef.current

        if (activeDrag && activeDrag.pointerId === e.pointerId) {
          const hit = projectRayToWorldPlane(e.clientX, e.clientY, activeDrag.layerZ)
          if (hit) {
            const local = worldToBoardLocal(hit.x, hit.y, activeDrag.boardPres, p.spacingScale)
            activeDrag.lastX = local.x
            activeDrag.lastY = local.y
            if (activeDrag.kind === 'node') p.onMoveNode(activeDrag.id, local.x, local.y, false)
            else p.onMoveReference(activeDrag.id, local.x, local.y, false)
            markDirty(2)
          }
          return
        }

        if (p.mode === '2d') {
          if (gesture.pointers.size === 2 && pinchStartDist > 4) {
            const pts = [...gesture.pointers.values()]
            const dist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y)
            if (dist > 4) {
              runtimeRef.current.orthoHalfHeight = Math.max(2.5, Math.min(360, pinchStartOrtho * (pinchStartDist / dist)))
              updateOrthoBounds()
              markDirty(2)
            }
            return
          }
          if (pan2dAnchor && pan2dAnchor.pointerId === e.pointerId && gesture.dragging) {
            const dxPx = e.clientX - pan2dAnchor.lastX
            const dyPx = e.clientY - pan2dAnchor.lastY
            pan2dAnchor.lastX = e.clientX
            pan2dAnchor.lastY = e.clientY
            const h = Math.max(1, canvas.clientHeight)
            const unitsPerPx = (runtimeRef.current.orthoHalfHeight * 2) / h
            camera.target.x -= dxPx * unitsPerPx
            camera.target.y += dyPx * unitsPerPx
            markDirty(2)
            return
          }
        } else {
          scaleCameraPan(camera, host.clientHeight)
          if (gesture.pointers.size > 0) markDirty(2)
        }

        if (gesture.pointers.size === 0 && pickTargets.length <= 2500) {
          const hit = pickAtClient(e.clientX, e.clientY)
          const nextHover = hit && hit.kind !== 'edge' ? hit.id : null
          if (nextHover !== hoveredId) {
            hoveredId = nextHover
            canvas.style.cursor = nextHover ? 'pointer' : p.toolMode === 'add-node' ? 'crosshair' : 'grab'
            markDirty(1)
          }
        }
      }

      const onPointerUp = (e: PointerEvent) => {
        const p = propsRef.current
        if (activeDrag && activeDrag.pointerId === e.pointerId) {
          const drag = activeDrag
          activeDrag = null
          if (p.mode === '3d') camera.attachControl(canvas, false)
          if (drag.kind === 'node') p.onMoveNode(drag.id, drag.lastX, drag.lastY, true)
          else p.onMoveReference(drag.id, drag.lastX, drag.lastY, true)
          gesture.up(e.pointerId, e.clientX, e.clientY)
          markDirty(2)
          return
        }

        if (pan2dAnchor?.pointerId === e.pointerId) pan2dAnchor = null

        const isTap = gesture.up(e.pointerId, e.clientX, e.clientY) && e.button === 0
        if (gesture.multiTouch) stopCamera(camera)

        if (!isTap) return

        if (p.toolMode === 'add-node') {
          const boardHit = p.isolatedBoardId ? null : pickBoardAtClient(e.clientX, e.clientY)
          const targetBoardId =
            p.isolatedBoardId ??
            boardHit?.entry.board.id ??
            p.activeBoardId ??
            visibleBoardEntries[0]?.board.id ??
            p.graph.boards[0]?.id

          if (targetBoardId) {
            const targetBoard = p.graph.boards.find((b) => b.id === targetBoardId)
            if (targetBoard && !isBoardEffectivelyLocked(p.document, p.graph, targetBoardId)) {
              const bp = p.document.presentation.boards[targetBoardId] ?? getDefaultBoardPresentation(0)
              const lp = p.document.presentation.layers[targetBoard.layerId] ?? getDefaultLayerPresentation(0)
              const worldHit =
                boardHit && boardHit.entry.board.id === targetBoardId
                  ? { x: boardHit.worldX, y: boardHit.worldY }
                  : projectRayToWorldPlane(e.clientX, e.clientY, lp.stackZ)
              if (worldHit) {
                const local = worldToBoardLocal(worldHit.x, worldHit.y, bp, p.spacingScale)
                p.onActivateBoard(targetBoardId, targetBoard.layerId)
                p.onPlaceNodeAt(targetBoardId, local.x, local.y)
                return
              }
            }
          }
        }

        const hit = pickAtClient(e.clientX, e.clientY)
        if (!hit) {
          if (p.toolMode === 'select') {
            const boardHit = pickBoardAtClient(e.clientX, e.clientY)
            if (boardHit) {
              p.onActivateBoard(boardHit.entry.board.id, boardHit.entry.board.layerId)
              p.onSelect({ kind: 'board', graphId: p.graph.id, boardId: boardHit.entry.board.id })
            } else {
              p.onSelect({ kind: 'graph', graphId: p.graph.id })
            }
          }
          return
        }

        if (p.toolMode === 'connect-edge' && hit.kind !== 'edge') {
          p.onConnectPick(hit.canonicalNodeId, hit.kind === 'reference' ? hit.id : null)
          return
        }

        if (hit.kind === 'edge') {
          p.onSelect({ kind: 'edge', graphId: p.graph.id, edgeId: hit.edgeId })
        } else if (hit.kind === 'reference') {
          p.onActivateBoard(hit.boardId, hit.layerId)
          p.onSelect({ kind: 'reference', graphId: p.graph.id, referenceId: hit.id })
        } else if (e.shiftKey || e.ctrlKey || e.metaKey) {
          const currentIds =
            p.selection.kind === 'multi-nodes'
              ? p.selection.nodeIds
              : p.selection.kind === 'node'
                ? [p.selection.nodeId]
                : []
          const nextIds = currentIds.includes(hit.id)
            ? currentIds.filter((x) => x !== hit.id)
            : [...currentIds, hit.id]
          p.onSelect(
            nextIds.length > 1
              ? { kind: 'multi-nodes', graphId: p.graph.id, nodeIds: nextIds }
              : nextIds.length === 1
                ? { kind: 'node', graphId: p.graph.id, nodeId: nextIds[0] }
                : { kind: 'graph', graphId: p.graph.id },
          )
        } else {
          p.onActivateBoard(hit.boardId, hit.layerId)
          p.onSelect({ kind: 'node', graphId: p.graph.id, nodeId: hit.id })
        }
      }

      const onWheel = (e: WheelEvent) => {
        if (propsRef.current.mode === '2d') {
          e.preventDefault()
          const factor = e.deltaY > 0 ? 1.12 : 0.89
          zoomBy(factor)
        } else {
          markDirty(4)
        }
      }

      const onCancel = () => {
        activeDrag = null
        pan2dAnchor = null
        gesture.cancel()
        stopCamera(camera)
      }

      const onContextMenu = (e: Event) => e.preventDefault()

      canvas.addEventListener('pointerdown', onPointerDown, true)
      canvas.addEventListener('pointermove', onPointerMove, true)
      canvas.addEventListener('pointerup', onPointerUp, true)
      canvas.addEventListener('pointercancel', onCancel, true)
      canvas.addEventListener('wheel', onWheel, { passive: false })
      canvas.addEventListener('contextmenu', onContextMenu)
      window.addEventListener('blur', onCancel)

      if (propsRef.current.mode === '3d') camera.attachControl(canvas, false)

      const cameraObserver = camera.onViewMatrixChangedObservable.add(() => {
        markDirty(2)
      })

      const projectLabels = (): { nodeLabels: number; boardTitles: number } => {
        const container = labelLayerRef.current
        if (!container) return { nodeLabels: 0, boardTitles: 0 }
        const p = propsRef.current
        const w = canvas.clientWidth
        const h = canvas.clientHeight
        const viewport = camera.viewport.toGlobal(w, h)
        const transform = scene.getTransformMatrix()
        const camPos = camera.position
        const frag = document.createDocumentFragment()

        // 1. Project board titles (separate budget from the 72-label node cap)
        let renderedBoardTitles = 0
        for (const badge of boardTitleBadges) {
          if (renderedBoardTitles >= MAX_BOARD_TITLES) break
          const screen = Vector3.Project(new Vector3(badge.x, badge.y, badge.z), Matrix.Identity(), transform, viewport)
          if (screen.z < 0 || screen.z > 1 || screen.x < -80 || screen.x > w + 80 || screen.y < 4 || screen.y > h - 4) {
            continue
          }
          const el = document.createElement('span')
          el.className = `gs-board-title${badge.active ? ' active' : ''}${badge.overlapping ? ' overlap' : ''}`
          el.textContent = badge.text
          el.style.transform = `translate3d(${Math.round(screen.x)}px, ${Math.round(screen.y)}px, 0)`
          frag.appendChild(el)
          renderedBoardTitles++
        }

        // 1b. Project on-plane directional indicators (↑ UP, ↓ DOWN, ← LEFT, RIGHT →)
        for (const marker of planeDirMarkers) {
          const screen = Vector3.Project(new Vector3(marker.x, marker.y, marker.z), Matrix.Identity(), transform, viewport)
          if (screen.z < 0 || screen.z > 1 || screen.x < 18 || screen.x > w - 18 || screen.y < 14 || screen.y > h - 14) {
            continue
          }
          const el = document.createElement('span')
          el.className = 'gs-plane-dir-marker'
          el.textContent = marker.text
          el.style.transform = `translate3d(${Math.round(screen.x)}px, ${Math.round(screen.y)}px, 0) translate(-50%, -50%)`
          frag.appendChild(el)
        }

        // 2. Project canonical node & reference labels (capped at MAX_RENDERED_LABELS = 72)
        let rendered = 0
        if (p.showLabels && pickTargets.length > 0) {
          const scored = pickTargets
            .map((t) => {
              const priority = t.selected ? 0 : t.id === hoveredId ? 1 : 2
              const dx = t.x - camPos.x
              const dy = t.y - camPos.y
              const dz = t.z - camPos.z
              return { t, priority, distSq: dx * dx + dy * dy + dz * dz }
            })
            .sort((a, b) => a.priority - b.priority || a.distSq - b.distSq)

          const placed: Array<{ x: number; y: number }> = []
          for (const item of scored) {
            if (rendered >= MAX_RENDERED_LABELS) break
            const t = item.t
            const screen = Vector3.Project(new Vector3(t.x, t.y, t.z + 0.55), Matrix.Identity(), transform, viewport)
            if (screen.z < 0 || screen.z > 1 || screen.x < 10 || screen.x > w - 10 || screen.y < 10 || screen.y > h - 10) {
              continue
            }
            if (item.priority > 1 && placed.some((pt) => Math.abs(pt.x - screen.x) < 76 && Math.abs(pt.y - screen.y) < 20)) {
              continue
            }
            placed.push({ x: screen.x, y: screen.y })
            const el = document.createElement('span')
            el.className = `gs-label${t.selected ? ' selected' : ''}${t.isReference ? ' ref' : ''}`
            el.textContent = t.label
            el.style.transform = `translate3d(${Math.round(screen.x)}px, ${Math.round(screen.y)}px, 0) translate(-50%, -100%)`
            frag.appendChild(el)
            rendered++
          }
        }

        container.replaceChildren(frag)
        return { nodeLabels: rendered, boardTitles: renderedBoardTitles }
      }

      const resizeObserver = new ResizeObserver(() => {
        if (disposed) return
        engine.resize()
        if (propsRef.current.mode === '2d') updateOrthoBounds()
        markDirty(2)
      })
      resizeObserver.observe(host)

      const onVisibilityChange = () => {
        if (!document.hidden) markDirty(2)
      }
      document.addEventListener('visibilitychange', onVisibilityChange)

      const onContextLost = (e: Event) => {
        e.preventDefault()
        setWebglError('WebGL context lost. Tap Reload Display or switch layers to recover.')
      }
      canvas.addEventListener('webglcontextlost', onContextLost)

      runtimeRef.current = {
        scene,
        camera,
        engine,
        markDirty,
        rebuild,
        resetView,
        focusBoard,
        focusLayer,
        focusPoint,
        zoomBy,
        orthoHalfHeight: 14,
      }

      rebuild()
      resetView()

      engine.runRenderLoop(() => {
        if (disposed || document.hidden) return
        const inertialMoving =
          Math.abs(camera.inertialAlphaOffset) > 1e-4 ||
          Math.abs(camera.inertialBetaOffset) > 1e-4 ||
          Math.abs(camera.inertialRadiusOffset) > 1e-4 ||
          Math.abs(camera.inertialPanningX) > 1e-4 ||
          Math.abs(camera.inertialPanningY) > 1e-4

        if (dirtyFrames <= 0 && !inertialMoving) return
        if (dirtyFrames > 0) dirtyFrames--

        const f0 = performance.now()
        scene.render()
        const { nodeLabels, boardTitles } = projectLabels()
        const frameMs = Math.round((performance.now() - f0) * 100) / 100
        frameSum += frameMs
        frameCount += 1

        const p = propsRef.current
        const isolationScope: '3d' | '2d-layer' | '2d-board' =
          p.mode === '3d' ? '3d' : p.isolatedBoardId ? '2d-board' : '2d-layer'

        window.__graphStudioPerf = {
          layerCount: p.graph.layers.length,
          boardCount: p.graph.boards.length,
          nodeCount: p.graph.nodes.length,
          edgeCount: p.graph.edges.length,
          referenceCount: p.document.presentation.references.filter((r) => r.graphId === p.graph.id).length,
          lastBuildMs,
          lastFrameMs: frameMs,
          avgFrameMs: Math.round((frameSum / frameCount) * 100) / 100,
          frameSamples: frameCount,
          renderedLabels: nodeLabels,
          renderedBoardTitles: boardTitles,
          mode: p.mode,
          isolationScope,
        }
        if (frameCount === 1 || frameCount % 12 === 0) {
          setPerfBadge({ buildMs: lastBuildMs, frameMs, labels: nodeLabels })
        }
      })

      cleanup = () => {
        disposed = true
        resizeObserver.disconnect()
        document.removeEventListener('visibilitychange', onVisibilityChange)
        canvas.removeEventListener('webglcontextlost', onContextLost)
        canvas.removeEventListener('pointerdown', onPointerDown, true)
        canvas.removeEventListener('pointermove', onPointerMove, true)
        canvas.removeEventListener('pointerup', onPointerUp, true)
        canvas.removeEventListener('pointercancel', onCancel, true)
        canvas.removeEventListener('wheel', onWheel)
        canvas.removeEventListener('contextmenu', onContextMenu)
        window.removeEventListener('blur', onCancel)
        camera.onViewMatrixChangedObservable.remove(cameraObserver)
        engine.stopRenderLoop()
        scene.dispose()
        engine.dispose()
        canvas.remove()
      }
    } catch (err) {
      setWebglError(err instanceof Error ? err.message : 'Unable to initialize 3D WebGL viewport.')
      canvas.remove()
    }

    return () => cleanup()
  }, [])

  const modeLabel =
    props.mode === '3d' ? '3D' : props.isolatedBoardId ? '2D BOARD' : '2D LAYER'

  return (
    <div className="gs-viewport-wrap" ref={hostRef}>
      <div className="gs-label-layer" ref={labelLayerRef} aria-hidden="true" />
      {webglError && (
        <div className="gs-webgl-fallback" role="alert">
          <strong>Display unavailable:</strong> {webglError}
          <button type="button" className="gs-btn" onClick={() => window.location.reload()}>
            Reload Display
          </button>
        </div>
      )}
      <div className="gs-viewport-hud" aria-label="Viewport navigation controls">
        <button type="button" className="gs-hud-btn" onClick={() => runtimeRef.current.zoomBy(0.8)} title="Zoom in">
          +
        </button>
        <button type="button" className="gs-hud-btn" onClick={() => runtimeRef.current.zoomBy(1.25)} title="Zoom out">
          −
        </button>
        <button type="button" className="gs-hud-btn" onClick={() => runtimeRef.current.resetView()} title="Reset view">
          Reset
        </button>
      </div>
      <div className="gs-perf-pill" aria-label="Viewport stats">
        {modeLabel} · {props.graph.layers.length}L · {props.graph.boards.length}B · {props.graph.nodes.length}n · {props.graph.edges.length}e · {perfBadge.frameMs.toFixed(1)} ms
      </div>
    </div>
  )
})

export default GraphViewport
