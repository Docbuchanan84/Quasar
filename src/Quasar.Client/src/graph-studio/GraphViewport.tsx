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
import { getDefaultLayerPresentation } from './graphModelUtils.ts'
import type {
  GraphDefinition,
  GraphEdgeType,
  GraphNode,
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
  activeLayerId: string | null
  toolMode: StudioToolMode
  selection: StudioSelection
  connectSource: { nodeId: string; referenceId?: string | null } | null
  searchQuery: string
  hiddenEdgeTypeIds: readonly string[]
  edgeVisibility: 'all' | 'local' | 'cross-layer' | 'selected'
  spacingScale: number
  showLabels: boolean
  onSelect: (selection: StudioSelection) => void
  onMoveNode: (nodeId: string, x: number, y: number, commit: boolean) => void
  onMoveReference: (referenceId: string, x: number, y: number, commit: boolean) => void
  onPlaceNodeAt: (layerId: string, x: number, y: number) => void
  onConnectPick: (nodeId: string, referenceId?: string | null) => void
}

type PickTarget = {
  kind: 'node' | 'reference'
  id: string
  canonicalNodeId: string
  layerId: string
  x: number
  y: number
  z: number
  radius: number
  label: string
  selected: boolean
  isReference: boolean
}

type EdgePickSegment = {
  edgeId: string
  a: Vector3
  b: Vector3
}

declare global {
  interface Window {
    __graphStudioPerf?: {
      nodeCount: number
      edgeCount: number
      referenceCount: number
      lastBuildMs: number
      lastFrameMs: number
      avgFrameMs: number
      frameSamples: number
      renderedLabels: number
      mode: '3d' | '2d'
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

const MAX_RENDERED_LABELS = 72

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
    focusSelection: () => {
      const p = propsRef.current
      const sel = p.selection
      if (sel.kind === 'node') {
        const node = p.graph.nodes.find((n) => n.id === sel.nodeId)
        if (!node) return
        const np = p.document.presentation.nodes[node.id] ?? { x: 0, y: 0 }
        const lp = p.document.presentation.layers[node.homeLayerId] ?? getDefaultLayerPresentation(0)
        runtimeRef.current.focusPoint(np.x * p.spacingScale, np.y * p.spacingScale, lp.stackZ, 11)
      } else if (sel.kind === 'reference') {
        const r = p.document.presentation.references.find((x) => x.id === sel.referenceId)
        if (!r) return
        const lp = p.document.presentation.layers[r.hostLayerId] ?? getDefaultLayerPresentation(0)
        runtimeRef.current.focusPoint(r.x * p.spacingScale, r.y * p.spacingScale, lp.stackZ, 11)
      } else if (sel.kind === 'layer') {
        const lp = p.document.presentation.layers[sel.layerId] ?? getDefaultLayerPresentation(0)
        runtimeRef.current.focusPoint(0, 0, lp.stackZ, Math.max(16, lp.width * 0.9))
      } else if (sel.kind === 'edge') {
        const e = p.graph.edges.find((x) => x.id === sel.edgeId)
        if (!e) return
        const sNode = p.graph.nodes.find((n) => n.id === e.sourceNodeId)
        const tNode = p.graph.nodes.find((n) => n.id === e.targetNodeId)
        if (!sNode || !tNode) return
        const sp = p.document.presentation.nodes[sNode.id] ?? { x: 0, y: 0 }
        const tp = p.document.presentation.nodes[tNode.id] ?? { x: 0, y: 0 }
        const sl = p.document.presentation.layers[sNode.homeLayerId] ?? getDefaultLayerPresentation(0)
        const tl = p.document.presentation.layers[tNode.homeLayerId] ?? getDefaultLayerPresentation(0)
        runtimeRef.current.focusPoint(
          ((sp.x + tp.x) / 2) * p.spacingScale,
          ((sp.y + tp.y) / 2) * p.spacingScale,
          (sl.stackZ + tl.stackZ) / 2,
          14,
        )
      } else {
        runtimeRef.current.resetView()
      }
    },
    focusPoint: (x, y, z, radius) => runtimeRef.current.focusPoint(x, y, z, radius),
    zoomBy: (factor) => runtimeRef.current.zoomBy(factor),
    getCameraPose: () => {
      const cam = runtimeRef.current.camera
      if (!cam) return { targetX: 0, targetY: 0, targetZ: 0, alpha: Math.PI / 2, beta: Math.PI / 3, radius: 26 }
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
      'Graph Studio interactive 3D and 2D viewport. Tap to select; drag to orbit in 3D or pan in 2D; pinch or scroll to zoom.',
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
      camera.upperRadiusLimit = 450
      camera.minZ = 0.05
      camera.maxZ = 2000
      camera.alpha = Math.PI / 2
      camera.beta = Math.PI / 3
      camera.radius = 28

      // Reusable base meshes for GPU ThinInstance batching (scales cleanly to 10,000 nodes)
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
      // Orient torus flat in XY plane (Z-up)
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
      let edgePickSegments: EdgePickSegment[] = []
      let activeDrag: {
        kind: 'node' | 'reference'
        id: string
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
      let lastIsolatedLayer: string | null = propsRef.current.isolatedLayerId
      let hoveredId: string | null = null

      const markDirty = (frames = 2) => {
        dirtyFrames = Math.max(dirtyFrames, frames)
      }

      const updateOrthoBounds = () => {
        const w = Math.max(1, canvas.clientWidth)
        const h = Math.max(1, canvas.clientHeight)
        const aspect = w / h
        const halfH = runtimeRef.current.orthoHalfHeight
        camera.orthoTop = halfH
        camera.orthoBottom = -halfH
        camera.orthoLeft = -halfH * aspect
        camera.orthoRight = halfH * aspect
      }

      const syncCameraMode = () => {
        const p = propsRef.current
        if (p.mode === '2d') {
          camera.mode = Camera.ORTHOGRAPHIC_CAMERA
          camera.lowerBetaLimit = 0.001
          camera.upperBetaLimit = 0.01
          camera.alpha = Math.PI / 2
          camera.beta = 0.002
          const targetLayerId = p.isolatedLayerId ?? p.activeLayerId ?? p.graph.layers[0]?.id
          const lp = targetLayerId ? p.document.presentation.layers[targetLayerId] : undefined
          const z = lp?.stackZ ?? 0
          if (lastMode !== '2d' || lastIsolatedLayer !== p.isolatedLayerId) {
            stopCamera(camera)
            camera.setTarget(new Vector3(0, 0, z), false, true, true)
            camera.radius = 60
            runtimeRef.current.orthoHalfHeight = Math.max(8, (lp?.height ?? 16) * 0.68)
          }
          updateOrthoBounds()
          camera.detachControl()
        } else {
          camera.mode = Camera.PERSPECTIVE_CAMERA
          camera.lowerBetaLimit = 0.05
          camera.upperBetaLimit = Math.PI - 0.05
          if (lastMode !== '3d') {
            stopCamera(camera)
            camera.beta = Math.PI / 3
            camera.radius = Math.max(12, runtimeRef.current.orthoHalfHeight * 1.9)
            camera.attachControl(canvas, false)
          }
        }
        lastMode = p.mode
        lastIsolatedLayer = p.isolatedLayerId
      }

      const resetView = () => {
        const p = propsRef.current
        const layers = p.graph.layers
        let avgZ = 0
        let maxDim = 24
        if (layers.length > 0) {
          let sumZ = 0
          for (let i = 0; i < layers.length; i++) {
            const lp = p.document.presentation.layers[layers[i].id] ?? getDefaultLayerPresentation(i)
            sumZ += lp.stackZ
            maxDim = Math.max(maxDim, lp.width, lp.height)
          }
          avgZ = sumZ / layers.length
        }
        if (p.mode === '2d') {
          const targetLayerId = p.isolatedLayerId ?? p.activeLayerId ?? layers[0]?.id
          const lp = targetLayerId ? p.document.presentation.layers[targetLayerId] : undefined
          stopCamera(camera)
          camera.setTarget(new Vector3(0, 0, lp?.stackZ ?? 0), false, true, true)
          runtimeRef.current.orthoHalfHeight = Math.max(8, (lp?.height ?? 16) * 0.68)
          updateOrthoBounds()
        } else {
          frameCamera(camera, new Vector3(0, 0, avgZ), true)
          camera.radius = Math.max(18, maxDim * 1.15)
        }
        markDirty(4)
      }

      const focusPoint = (x: number, y: number, z: number, radius = 12) => {
        stopCamera(camera)
        camera.setTarget(new Vector3(x, y, z), false, true, true)
        if (propsRef.current.mode === '2d') {
          runtimeRef.current.orthoHalfHeight = Math.max(4, radius * 0.65)
          updateOrthoBounds()
        } else {
          camera.radius = Math.max(4, radius)
        }
        markDirty(4)
      }

      const zoomBy = (factor: number) => {
        if (propsRef.current.mode === '2d') {
          runtimeRef.current.orthoHalfHeight = Math.max(2.5, Math.min(260, runtimeRef.current.orthoHalfHeight * factor))
          updateOrthoBounds()
        } else {
          camera.radius = Math.max(camera.lowerRadiusLimit ?? 2.5, Math.min(camera.upperRadiusLimit ?? 450, camera.radius * factor))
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
        edgePickSegments = []

        const p = propsRef.current
        const doc = p.document
        const graph = p.graph
        const scale = p.spacingScale
        const q = p.searchQuery.trim().toLowerCase()
        const hiddenEdges = new Set(p.hiddenEdgeTypeIds)
        const nodeTypeMap = new Map<string, GraphNodeType>(doc.schema.nodeTypes.map((nt) => [nt.id, nt]))
        const edgeTypeMap = new Map<string, GraphEdgeType>(doc.schema.edgeTypes.map((et) => [et.id, et]))

        const selectedNodeIds = new Set<string>()
        if (p.selection.kind === 'node') selectedNodeIds.add(p.selection.nodeId)
        else if (p.selection.kind === 'multi-nodes') for (const id of p.selection.nodeIds) selectedNodeIds.add(id)
        const selectedRefId = p.selection.kind === 'reference' ? p.selection.referenceId : null
        const selectedEdgeId = p.selection.kind === 'edge' ? p.selection.edgeId : null
        const selectedLayerId = p.selection.kind === 'layer' ? p.selection.layerId : null

        const visibleLayerSet = new Set<string>()
        const layerPresMap = new Map<string, ReturnType<typeof getDefaultLayerPresentation>>()
        graph.layers.forEach((layer, idx) => {
          const lp = doc.presentation.layers[layer.id] ?? getDefaultLayerPresentation(idx)
          layerPresMap.set(layer.id, lp)
          const showInMode = p.mode === '2d' ? layer.id === (p.isolatedLayerId ?? p.activeLayerId ?? graph.layers[0]?.id) : lp.visible
          if (showInMode) visibleLayerSet.add(layer.id)
        })

        // 1. Layer planes & subtle frames
        const frameLines: Vector3[][] = []
        const frameColors: Color4[][] = []
        for (const layer of graph.layers) {
          if (!visibleLayerSet.has(layer.id)) continue
          const lp = layerPresMap.get(layer.id)!
          const halfW = (lp.width * scale) / 2
          const halfH = (lp.height * scale) / 2
          const z = lp.stackZ
          const planeMesh = MeshBuilder.CreatePlane(`layer-${layer.id}`, { width: lp.width * scale, height: lp.height * scale }, scene)
          planeMesh.position.set(0, 0, z - 0.08)
          const mat = new StandardMaterial(`layer-mat-${layer.id}`, scene)
          const col = parseHexColor(lp.color, '#1e3a5f')
          mat.diffuseColor = col
          mat.emissiveColor = col.scale(layer.id === selectedLayerId || layer.id === p.activeLayerId ? 0.42 : 0.22)
          mat.alpha = Math.max(0.06, Math.min(0.85, lp.opacity))
          mat.backFaceCulling = false
          mat.needDepthPrePass = false
          planeMesh.material = mat
          planeMesh.isPickable = false
          dynamicDisposables.push(planeMesh, mat)

          const borderCol =
            layer.id === selectedLayerId || layer.id === p.activeLayerId
              ? new Color4(0.49, 0.83, 0.99, 0.95)
              : new Color4(col.r, col.g, col.b, 0.72)
          const c0 = new Vector3(-halfW, -halfH, z - 0.05)
          const c1 = new Vector3(halfW, -halfH, z - 0.05)
          const c2 = new Vector3(halfW, halfH, z - 0.05)
          const c3 = new Vector3(-halfW, halfH, z - 0.05)
          frameLines.push([c0, c1, c2, c3, c0])
          frameColors.push([borderCol, borderCol, borderCol, borderCol, borderCol])
        }

        if (frameLines.length > 0) {
          const borderMesh = MeshBuilder.CreateLineSystem('layer-frames', { lines: frameLines, colors: frameColors }, scene)
          borderMesh.isPickable = false
          dynamicDisposables.push(borderMesh)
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
          const lp = layerPresMap.get(node.homeLayerId) ?? getDefaultLayerPresentation(0)
          const np = doc.presentation.nodes[node.id] ?? { x: 0, y: 0 }
          const x = np.x * scale
          const y = np.y * scale
          const z = lp.stackZ + 0.25
          nodePos3d.set(node.id, new Vector3(x, y, z))

          if (!visibleLayerSet.has(node.homeLayerId)) continue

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
          Matrix.ComposeToRef(new Vector3(s, s, s), Quaternion.Identity(), new Vector3(x, y, z), matTmp)
          const bucket = buckets[shapeKey]
          for (let k = 0; k < 16; k++) bucket.matrices.push(matTmp.m[k])
          bucket.colors.push(finalCol.r, finalCol.g, finalCol.b, matchesSearch ? 1 : 0.35)

          pickTargets.push({
            kind: 'node',
            id: node.id,
            canonicalNodeId: node.id,
            layerId: node.homeLayerId,
            x,
            y,
            z,
            radius: 0.9 * s,
            label: node.name,
            selected: isSelected || isConnectSrc,
            isReference: false,
          })
        }

        const refPos3d = new Map<string, Vector3>()
        for (const reference of doc.presentation.references) {
          if (reference.graphId !== graph.id) continue
          const lp = layerPresMap.get(reference.hostLayerId)
          if (!lp) continue
          const x = reference.x * scale
          const y = reference.y * scale
          const z = lp.stackZ + 0.25
          refPos3d.set(reference.id, new Vector3(x, y, z))

          if (!visibleLayerSet.has(reference.hostLayerId)) continue
          const canonical = nodeMap.get(reference.canonicalNodeId)
          const nt = canonical ? nodeTypeMap.get(canonical.nodeTypeId) : undefined
          const isSelected = selectedRefId === reference.id || selectedNodeIds.has(reference.canonicalNodeId)
          const isConnectSrc = p.connectSource?.referenceId === reference.id
          const size = Math.max(0.4, reference.styleOverride?.size ?? nt?.defaultStyle.size ?? 1.0)
          const col = isSelected || isConnectSrc
            ? new Color3(1, 0.86, 0.32)
            : parseHexColor(reference.styleOverride?.color ?? '#facc15', '#facc15')
          const s = isSelected || isConnectSrc ? size * 1.22 : size
          Matrix.ComposeToRef(new Vector3(s, s, s), Quaternion.Identity(), new Vector3(x, y, z), matTmp)
          const bucket = buckets.reference
          for (let k = 0; k < 16; k++) bucket.matrices.push(matTmp.m[k])
          bucket.colors.push(col.r, col.g, col.b, 1)

          pickTargets.push({
            kind: 'reference',
            id: reference.id,
            canonicalNodeId: reference.canonicalNodeId,
            layerId: reference.hostLayerId,
            x,
            y,
            z,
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

        // 3. Batched local & cross-layer edges
        const edgeLines: Vector3[][] = []
        const edgeColors: Color4[][] = []
        const enableEdgePicking = graph.edges.length <= 2500

        for (const edge of graph.edges) {
          if (hiddenEdges.has(edge.edgeTypeId)) continue
          const srcNode = nodeMap.get(edge.sourceNodeId)
          const dstNode = nodeMap.get(edge.targetNodeId)
          if (!srcNode || !dstNode) continue

          const anchor = doc.presentation.edgeAnchors[edge.id]
          const srcRef = anchor?.sourceReferenceId
            ? doc.presentation.references.find((r) => r.id === anchor.sourceReferenceId)
            : undefined
          const dstRef = anchor?.targetReferenceId
            ? doc.presentation.references.find((r) => r.id === anchor.targetReferenceId)
            : undefined

          const srcLayerId = srcRef?.hostLayerId ?? srcNode.homeLayerId
          const dstLayerId = dstRef?.hostLayerId ?? dstNode.homeLayerId
          const isSemanticCross = srcNode.homeLayerId !== dstNode.homeLayerId

          if (p.edgeVisibility === 'local' && isSemanticCross) continue
          if (p.edgeVisibility === 'cross-layer' && !isSemanticCross) continue
          if (
            p.edgeVisibility === 'selected' &&
            edge.id !== selectedEdgeId &&
            !selectedNodeIds.has(edge.sourceNodeId) &&
            !selectedNodeIds.has(edge.targetNodeId)
          ) {
            continue
          }

          const srcVis = visibleLayerSet.has(srcLayerId)
          const dstVis = visibleLayerSet.has(dstLayerId)
          if (!srcVis && !dstVis) continue

          const pA = srcRef ? refPos3d.get(srcRef.id) : nodePos3d.get(edge.sourceNodeId)
          const pB = dstRef ? refPos3d.get(dstRef.id) : nodePos3d.get(edge.targetNodeId)
          if (!pA || !pB) continue

          // In isolated 2D mode, draw short ghosted portal stubs for cross-layer links leaving the plane
          let start = pA
          let end = pB
          if (p.mode === '2d' && (!srcVis || !dstVis)) {
            if (srcVis) {
              const dir = pB.subtract(pA)
              dir.z = 0
              const len = dir.length()
              end = len > 0.01 ? pA.add(dir.scale(Math.min(2.2, len) / len)) : pA.add(new Vector3(1.5, 0, 0))
            } else {
              const dir = pA.subtract(pB)
              dir.z = 0
              const len = dir.length()
              start = len > 0.01 ? pB.add(dir.scale(Math.min(2.2, len) / len)) : pB.add(new Vector3(-1.5, 0, 0))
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
              : new Color4(baseColor.r, baseColor.g, baseColor.b, srcVis && dstVis ? 0.72 : 0.42)

          const isVisualCross = Math.abs(start.z - end.z) > 0.1
          const lineStyle = anchor?.styleOverride?.lineStyle ?? et?.defaultStyle.lineStyle ?? 'solid'

          if (isVisualCross) {
            // Smooth 3D vertical arch for cross-layer clarity
            const mid = start.add(end).scale(0.5)
            const dx = end.x - start.x
            const dy = end.y - start.y
            const horiz = Math.hypot(dx, dy)
            const lift = Math.min(1.6, Math.max(0.4, horiz * 0.08))
            const perp = horiz > 0.01 ? new Vector3(-dy / horiz, dx / horiz, 0).scale(lift) : new Vector3(0.6, 0, 0)
            const ctrl = mid.add(perp)
            const pts: Vector3[] = []
            const cols: Color4[] = []
            const steps = 8
            for (let s = 0; s <= steps; s++) {
              const t = s / steps
              const inv = 1 - t
              pts.push(
                start.scale(inv * inv).add(ctrl.scale(2 * inv * t)).add(end.scale(t * t)),
              )
              cols.push(col4)
            }
            edgeLines.push(pts)
            edgeColors.push(cols)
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

          // Directional arrowhead chevron
          const arrowHead = anchor?.styleOverride?.arrowHead ?? et?.defaultStyle.arrowHead ?? 'arrow'
          if (arrowHead !== 'none' && et?.directionality !== 'undirected') {
            const dir = end.subtract(start)
            const len = dir.length()
            if (len > 1.2) {
              const unit = dir.scale(1 / len)
              const tip = end.subtract(unit.scale(0.85))
              const side = Math.abs(unit.z) < 0.95 ? Vector3.Cross(unit, Vector3.Up()).normalize() : new Vector3(1, 0, 0)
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

      const projectRayToPlane = (clientX: number, clientY: number, zPlane: number): { x: number; y: number } | null => {
        const rect = canvas.getBoundingClientRect()
        const ray = scene.createPickingRay(clientX - rect.left, clientY - rect.top, Matrix.Identity(), camera)
        const plane = Plane.FromPositionAndNormal(new Vector3(0, 0, zPlane), new Vector3(0, 0, 1))
        const dist = ray.intersectsPlane(plane)
        if (dist === null || !Number.isFinite(dist)) return null
        const hit = ray.origin.add(ray.direction.scale(dist))
        const scale = Math.max(0.1, propsRef.current.spacingScale)
        return {
          x: Math.round((hit.x / scale) * 100) / 100,
          y: Math.round((hit.y / scale) * 100) / 100,
        }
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

        // Secondary edge hit-test when no node/reference was hit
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
            const lp = p.document.presentation.layers[hit.layerId]
            if (!lp?.locked) {
              activeDrag = {
                kind: hit.kind,
                id: hit.id,
                layerZ: hit.z - 0.25,
                pointerId: e.pointerId,
                lastX: hit.x / p.spacingScale,
                lastY: hit.y / p.spacingScale,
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
          const pt = projectRayToPlane(e.clientX, e.clientY, activeDrag.layerZ)
          if (pt) {
            activeDrag.lastX = pt.x
            activeDrag.lastY = pt.y
            if (activeDrag.kind === 'node') p.onMoveNode(activeDrag.id, pt.x, pt.y, false)
            else p.onMoveReference(activeDrag.id, pt.x, pt.y, false)
            markDirty(2)
          }
          return
        }

        if (p.mode === '2d') {
          if (gesture.pointers.size === 2 && pinchStartDist > 4) {
            const pts = [...gesture.pointers.values()]
            const dist = Math.hypot(pts[0].x - pts[1].x, pts[0].y - pts[1].y)
            if (dist > 4) {
              runtimeRef.current.orthoHalfHeight = Math.max(2.5, Math.min(260, pinchStartOrtho * (pinchStartDist / dist)))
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
          const targetLayerId = p.isolatedLayerId ?? p.activeLayerId ?? p.graph.layers[0]?.id
          if (targetLayerId) {
            const lp = p.document.presentation.layers[targetLayerId] ?? getDefaultLayerPresentation(0)
            if (!lp.locked) {
              const pt = projectRayToPlane(e.clientX, e.clientY, lp.stackZ)
              if (pt) {
                p.onPlaceNodeAt(targetLayerId, pt.x, pt.y)
                return
              }
            }
          }
        }

        const hit = pickAtClient(e.clientX, e.clientY)
        if (!hit) {
          if (p.toolMode === 'select') p.onSelect({ kind: 'graph', graphId: p.graph.id })
          return
        }

        if (p.toolMode === 'connect-edge' && hit.kind !== 'edge') {
          p.onConnectPick(hit.canonicalNodeId, hit.kind === 'reference' ? hit.id : null)
          return
        }

        if (hit.kind === 'edge') {
          p.onSelect({ kind: 'edge', graphId: p.graph.id, edgeId: hit.edgeId })
        } else if (hit.kind === 'reference') {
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

      const projectLabels = (): number => {
        const container = labelLayerRef.current
        if (!container) return 0
        const p = propsRef.current
        if (!p.showLabels || pickTargets.length === 0) {
          container.textContent = ''
          return 0
        }

        const w = canvas.clientWidth
        const h = canvas.clientHeight
        const viewport = camera.viewport.toGlobal(w, h)
        const transform = scene.getTransformMatrix()
        const camPos = camera.position

        // Prioritize selected, hovered, then closest to camera; cap DOM work cleanly for 10,000-node graphs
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
        const frag = document.createDocumentFragment()
        let rendered = 0

        for (const item of scored) {
          if (rendered >= MAX_RENDERED_LABELS) break
          const t = item.t
          const screen = Vector3.Project(new Vector3(t.x, t.y, t.z + 0.55), Matrix.Identity(), transform, viewport)
          if (screen.z < 0 || screen.z > 1 || screen.x < 10 || screen.x > w - 10 || screen.y < 10 || screen.y > h - 10) {
            continue
          }
          // Avoid overlapping clutter unless selected/hovered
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
        container.replaceChildren(frag)
        return rendered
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
        const labelsCount = projectLabels()
        const frameMs = Math.round((performance.now() - f0) * 100) / 100
        frameSum += frameMs
        frameCount += 1

        const p = propsRef.current
        window.__graphStudioPerf = {
          nodeCount: p.graph.nodes.length,
          edgeCount: p.graph.edges.length,
          referenceCount: p.document.presentation.references.filter((r) => r.graphId === p.graph.id).length,
          lastBuildMs,
          lastFrameMs: frameMs,
          avgFrameMs: Math.round((frameSum / frameCount) * 100) / 100,
          frameSamples: frameCount,
          renderedLabels: labelsCount,
          mode: p.mode,
        }
        if (frameCount === 1 || frameCount % 12 === 0) {
          setPerfBadge({ buildMs: lastBuildMs, frameMs, labels: labelsCount })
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
        {props.mode.toUpperCase()} · {props.graph.nodes.length} nodes · {props.graph.edges.length} edges · {perfBadge.frameMs.toFixed(1)} ms
      </div>
    </div>
  )
})

export default GraphViewport
