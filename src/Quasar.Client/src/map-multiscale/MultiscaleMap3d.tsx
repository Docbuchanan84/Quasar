import { useEffect, useRef, useState } from 'react'
import { Engine } from '@babylonjs/core/Engines/engine'
import { Scene } from '@babylonjs/core/scene'
import { Color3, Color4, Matrix, Quaternion, Vector2, Vector3 } from '@babylonjs/core/Maths/math'
import { PointLight } from '@babylonjs/core/Lights/pointLight'
import { HemisphericLight } from '@babylonjs/core/Lights/hemisphericLight'
import { MeshBuilder } from '@babylonjs/core/Meshes/meshBuilder'
import { Mesh } from '@babylonjs/core/Meshes/mesh'
import { TransformNode } from '@babylonjs/core/Meshes/transformNode'
import { GreasedLineMesh } from '@babylonjs/core/Meshes/GreasedLine/greasedLineMesh'
import { GreasedLineSimpleMaterial } from '@babylonjs/core/Materials/GreasedLine/greasedLineSimpleMaterial'
import { FresnelParameters } from '@babylonjs/core/Materials/fresnelParameters'
import { StandardMaterial } from '@babylonjs/core/Materials/standardMaterial'
import { DynamicTexture } from '@babylonjs/core/Materials/Textures/dynamicTexture'
import { Texture } from '@babylonjs/core/Materials/Textures/texture'
import type { LinesMesh } from '@babylonjs/core/Meshes/linesMesh'
import '@babylonjs/core/Culling/ray'
import '@babylonjs/core/Meshes/thinInstanceMesh'
import { courseColor, type CourseLayer, type LabObject } from '../lab.ts'
import { MapGesture } from '../mapGestures.ts'
import { MapMotion } from '../mapMotion.ts'
import {
  getAtmosphereCloudShellCanvas,
  getBeltBandDiscCanvas,
  getPlanetEquirectTextures,
  getPlanetRingDiscCanvas,
  getStarGlowDiscCanvas,
} from '../planets/planetArtCanvas.ts'
import {
  computeDisplayPlanetSpinRadians,
  computeStarLightScenePosition,
  planetArtCacheKey,
  starLightTintRgb,
  type PlanetArtInput,
  type PlanetArtSpec,
} from '../planets/planetArtModel.ts'
import { sampleVisibleBeltRocks } from './beltField.ts'
import { shipPlumeBlue } from '../shipMapMarker.ts'
import { createSpaceCamera, scaleCameraPan, stopCamera } from '../spaceCamera.ts'
import {
  committedHighlight,
  committedPattern,
  courseStrokeKind,
  previewPattern,
  projectedDashCount,
} from '../courseStrokes.ts'
import { panCamera3dWorldKm, zoomCameraCentered } from './cameraActions.ts'
import {
  mapObjectColor,
  mapObjectPriority,
  sampleOrbitAdaptiveKm,
  sampleOrbitKm,
  spectralColor,
  toBodyLodInput,
  toLabObjectShim,
  type MapRendererProps,
} from './mapDataTypes.ts'
import {
  SCENE_CAMERA_MAX_Z,
  SCENE_CAMERA_MIN_Z,
  SCENE_RADIUS_MAX,
  SCENE_RADIUS_MIN,
  ZERO_VEC3,
  cameraDistanceKmToKmPerPixel,
  displacementGalacticKm,
  kmPerPixelToCameraDistanceKm,
  selectSceneScaleBand,
  subtractVec3,
  toFloatingOriginSceneFloat32,
} from './precision.ts'
import { evaluateBodyLod, pickMarkersAtPoint } from './scaleAndLod.ts'
import { objectRefKey, type ScreenMarker, type Vec3 } from './types.ts'

const SHIP_HULL_HEIGHT = 1.6
const SHIP_HULL_WIDTH = 0.96
const SHIP_PLUME_LENGTH = 1.4

export default function MultiscaleMap3d(props: MapRendererProps) {
  const hostRef = useRef<HTMLDivElement>(null)
  const propsRef = useRef(props)
  const [error, setError] = useState('')

  useEffect(() => {
    propsRef.current = props
  }, [props])

  useEffect(() => {
    const element = hostRef.current!
    const canvas = document.createElement('canvas')
    element.appendChild(canvas)
    canvas.setAttribute(
      'aria-label',
      'Multiscale 3D map. Drag to orbit; right/middle/Ctrl-drag or two fingers to pan; wheel or pinch to zoom.',
    )

    let cleanup = () => {}
    try {
      const engine = new Engine(canvas, true, {
        preserveDrawingBuffer: false,
        stencil: true,
      })
      engine.setHardwareScalingLevel(1)
      const scene = new Scene(engine)
      scene.useRightHandedSystem = true
      scene.clearColor = new Color4(0.035, 0.075, 0.11, 1)

      const gesture = new MapGesture()
      const camera = createSpaceCamera(scene, gesture)
      camera.lowerRadiusLimit = SCENE_RADIUS_MIN * 0.5
      camera.upperRadiusLimit = SCENE_RADIUS_MAX * 2
      camera.minZ = SCENE_CAMERA_MIN_Z
      camera.maxZ = SCENE_CAMERA_MAX_Z
      camera.alpha = propsRef.current.camera.orientation3d.alpha
      camera.beta = propsRef.current.camera.orientation3d.beta

      const motion = new MapMotion()
      let cachedObjectsRef: NonNullable<MapRendererProps['activeSystem']>['objects'] | null = null
      let cachedShims: LabObject[] = []
      let bandExponent: number | undefined
      let lastMarkers: ScreenMarker[] = []
      let visibleOnPage = true
      const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)')

      const starMeshes = new Map<string, { mesh: Mesh; stem: LinesMesh }>()
      const objectMeshes = new Map<string, Mesh>()
      const celestialVisuals = new Map<
        string,
        {
          artKey: string
          spec: PlanetArtSpec
          ringMesh: Mesh | null
          glowMesh: Mesh | null
          atmoMesh: Mesh | null
          textures: Texture[]
        }
      >()
      const beltMeshes = new Map<string, { mesh: Mesh; key: string }>()
      const MAX_3D_BELT_ROCKS = 220
      const rockMatrixBuffer = new Float32Array(MAX_3D_BELT_ROCKS * 16)
      const rockTemplate = MeshBuilder.CreateIcoSphere(
        'ms-belt-rock-template',
        { radius: 0.5, subdivisions: 1, flat: true },
        scene,
      )
      const rockMat = new StandardMaterial('ms-belt-rock-mat', scene)
      rockMat.diffuseColor = new Color3(0.68, 0.66, 0.63)
      rockMat.specularColor = new Color3(0.06, 0.06, 0.06)
      rockMat.emissiveColor = new Color3(0.06, 0.07, 0.08)
      rockTemplate.material = rockMat
      rockTemplate.isPickable = false
      rockTemplate.setEnabled(false)
      const rockScaleVec = new Vector3()
      const rockPosVec = new Vector3()
      const rockQuat = Quaternion.Identity()
      const rockMatTmp = Matrix.Identity()
      const shipExtras = new Map<string, { plume: Mesh; dot: Mesh }>()
      const orbitNormalColor = Color3.FromHexString('#345065')
      const orbitSelectedColor = Color3.FromHexString('#5e88a8')
      const orbitMeshes = new Map<
        string,
        {
          line: LinesMesh
          key: string
          mode: 'full' | 'arc'
          anchorOriginKm: Vec3
          anchorParentKm: Vec3
          viewRadiusKm: number
        }
      >()
      const labels = new Map<string, HTMLSpanElement>()
      const routeRoot = new TransformNode('multiscale-routes', scene)
      const routeMaterials = new Map<string, GreasedLineSimpleMaterial>()
      let routeMeshes: Mesh[] = []
      let routePatterns: { mesh: Mesh; material: GreasedLineSimpleMaterial; length: number; preview: boolean }[] = []
      let routeResolution = new Vector2()
      let lastCoursesRef: readonly CourseLayer[] | null = null
      let lastRouteBand: number | undefined
      let lastRouteOriginKm: Vec3 = ZERO_VEC3

      // Ultra-performant star lighting: 1 floating-origin PointLight (no shadow map) + subtle galactic ambient fill
      const starLight = new PointLight('ms-star-light', Vector3.Zero(), scene)
      starLight.intensity = 1.4
      const ambientLight = new HemisphericLight('ms-space-ambient', new Vector3(0, 0, 1), scene)
      ambientLight.intensity = 0.085
      ambientLight.diffuse = new Color3(0.55, 0.72, 1.0)
      ambientLight.groundColor = new Color3(0.32, 0.42, 0.6)

      const Z_AXIS = new Vector3(0, 0, 1)
      const X_AXIS = new Vector3(1, 0, 0)
      const qTiltTmp = Quaternion.Identity()
      const qSpinTmp = Quaternion.Identity()

      const plumeMaterial = new StandardMaterial('ms-ship-plume', scene)
      plumeMaterial.emissiveColor = Color3.FromHexString(shipPlumeBlue)
      plumeMaterial.disableLighting = true
      const headingVec = Vector3.Zero()

      function disposeCelestialVisual(key: string) {
        const visual = celestialVisuals.get(key)
        if (!visual) return
        if (visual.ringMesh) {
          visual.ringMesh.material?.dispose()
          visual.ringMesh.dispose()
        }
        if (visual.glowMesh) {
          visual.glowMesh.material?.dispose()
          visual.glowMesh.dispose()
        }
        if (visual.atmoMesh) {
          visual.atmoMesh.material?.dispose()
          visual.atmoMesh.dispose()
        }
        for (const tex of visual.textures) tex.dispose()
        celestialVisuals.delete(key)
      }

      function applyCelestialMaterialAndExtras(
        key: string,
        mesh: Mesh,
        mat: StandardMaterial,
        art: PlanetArtInput,
        includeAtmosphere: boolean,
      ) {
        const artKey = `${planetArtCacheKey(art)}|${includeAtmosphere ? 1 : 0}`
        const existing = celestialVisuals.get(key)
        if (existing && existing.artKey === artKey) return existing

        disposeCelestialVisual(key)
        const bundle = getPlanetEquirectTextures(art, includeAtmosphere)
        if (!bundle) return null
        const { spec, diffuseCanvas, emissiveCanvas, photoUrl } = bundle
        const textures: Texture[] = []

        let diffuseTex: Texture | null = null
        if (photoUrl) {
          // Babylon CreateSphere assigns v=0 to +Z North Pole and v=1 to -Z South Pole, so invertY must be false.
          diffuseTex = new Texture(photoUrl, scene, { invertY: false })
          diffuseTex.wrapV = Texture.CLAMP_ADDRESSMODE
          textures.push(diffuseTex)
        } else if (diffuseCanvas) {
          const dyn = new DynamicTexture(`${key}-diff`, diffuseCanvas, scene, true, Texture.BILINEAR_SAMPLINGMODE)
          dyn.wrapV = Texture.CLAMP_ADDRESSMODE
          dyn.update(false)
          diffuseTex = dyn
          textures.push(dyn)
        }

        let emissiveTex: Texture | null = null
        if (emissiveCanvas) {
          const dynE = new DynamicTexture(`${key}-emis`, emissiveCanvas, scene, true, Texture.BILINEAR_SAMPLINGMODE)
          dynE.wrapV = Texture.CLAMP_ADDRESSMODE
          dynE.update(false)
          emissiveTex = dynE
          textures.push(dynE)
        }

        let ringMesh: Mesh | null = null
        let glowMesh: Mesh | null = null
        let atmoMesh: Mesh | null = null

        if (spec.archetype === 'star') {
          mat.disableLighting = true
          mat.diffuseColor = Color3.Black()
          mat.specularColor = Color3.Black()
          mat.emissiveColor = Color3.White()
          mat.emissiveTexture = diffuseTex
          mat.diffuseTexture = null
          if (mat.emissiveFresnelParameters) mat.emissiveFresnelParameters.isEnabled = false

          const glowCanvas = getStarGlowDiscCanvas(spec)
          if (glowCanvas) {
            const glowTex = new DynamicTexture(`${key}-glow`, glowCanvas, scene, false, Texture.BILINEAR_SAMPLINGMODE)
            glowTex.hasAlpha = true
            glowTex.update(true)
            textures.push(glowTex)
            const glowMat = new StandardMaterial(`${key}-glow-mat`, scene)
            glowMat.disableLighting = true
            glowMat.diffuseColor = Color3.Black()
            glowMat.specularColor = Color3.Black()
            glowMat.emissiveTexture = glowTex
            glowMat.opacityTexture = glowTex
            glowMat.alphaMode = Engine.ALPHA_ADD
            glowMat.backFaceCulling = false
            glowMat.disableDepthWrite = true
            glowMesh = MeshBuilder.CreatePlane(`${key}-glow-plane`, { size: 5.2 }, scene)
            glowMesh.parent = mesh
            glowMesh.billboardMode = Mesh.BILLBOARDMODE_ALL
            glowMesh.material = glowMat
            glowMesh.isPickable = false
          }
        } else {
          mat.disableLighting = false
          mat.diffuseColor = Color3.White()
          mat.diffuseTexture = diffuseTex
          mat.emissiveTexture = emissiveTex

          if (spec.archetype === 'wet-terrestrial') {
            mat.specularColor = new Color3(0.28, 0.35, 0.44)
            mat.specularPower = 38
          } else if (spec.archetype === 'frozen-world') {
            mat.specularColor = new Color3(0.15, 0.2, 0.24)
            mat.specularPower = 26
          } else {
            mat.specularColor = new Color3(0.03, 0.03, 0.03)
            mat.specularPower = 12
          }

          if (emissiveTex) {
            mat.emissiveColor = Color3.White()
            if (mat.emissiveFresnelParameters) mat.emissiveFresnelParameters.isEnabled = false
          } else if (includeAtmosphere && spec.atmosphereStrength > 0.08) {
            const ac = spec.atmosphereColor
            mat.emissiveColor = Color3.FromInts(ac[0], ac[1], ac[2]).scale(spec.atmosphereStrength * 0.46)
            const fresnel = new FresnelParameters()
            fresnel.isEnabled = true
            fresnel.bias = 0.05
            fresnel.power = 3.4
            fresnel.leftColor = Color3.White()
            fresnel.rightColor = Color3.Black()
            mat.emissiveFresnelParameters = fresnel
          } else {
            mat.emissiveColor = Color3.Black()
            if (mat.emissiveFresnelParameters) mat.emissiveFresnelParameters.isEnabled = false
          }

          // Low-cost translucent procedural atmosphere & cloud shell (toggled by Overlays -> Atmospheres)
          const isGasEnvelope =
            spec.archetype === 'gas-giant' || spec.archetype === 'ice-giant' || spec.archetype === 'sub-neptune'
          if (includeAtmosphere && !isGasEnvelope && spec.atmosphereStrength > 0.14) {
            const shellCanvas = getAtmosphereCloudShellCanvas(spec)
            if (shellCanvas) {
              const shellTex = new DynamicTexture(`${key}-atmo`, shellCanvas, scene, true, Texture.BILINEAR_SAMPLINGMODE)
              shellTex.hasAlpha = true
              shellTex.wrapV = Texture.CLAMP_ADDRESSMODE
              shellTex.update(false)
              textures.push(shellTex)
              const shellMat = new StandardMaterial(`${key}-atmo-mat`, scene)
              shellMat.diffuseTexture = shellTex
              shellMat.useAlphaFromDiffuseTexture = true
              shellMat.specularColor = Color3.Black()
              const ac = spec.atmosphereColor
              shellMat.emissiveColor = Color3.FromInts(ac[0], ac[1], ac[2]).scale(spec.atmosphereStrength * 0.16)
              shellMat.disableDepthWrite = true
              atmoMesh = MeshBuilder.CreateSphere(`${key}-atmo-shell`, { diameter: 1.245, segments: 24 }, scene)
              atmoMesh.bakeTransformIntoVertices(Matrix.RotationX(Math.PI / 2).multiply(Matrix.RotationZ(Math.PI)))
              atmoMesh.parent = mesh
              atmoMesh.material = shellMat
              atmoMesh.isPickable = false
            }
          }

          if (spec.ring) {
            const ringCanvas = getPlanetRingDiscCanvas(spec.ring)
            if (ringCanvas) {
              const ringTex = new DynamicTexture(`${key}-ring`, ringCanvas, scene, true, Texture.BILINEAR_SAMPLINGMODE)
              ringTex.hasAlpha = true
              ringTex.update(true)
              textures.push(ringTex)
              const ringMat = new StandardMaterial(`${key}-ring-mat`, scene)
              ringMat.diffuseTexture = ringTex
              ringMat.useAlphaFromDiffuseTexture = true
              ringMat.specularColor = Color3.Black()
              ringMat.emissiveColor = new Color3(0.08, 0.08, 0.08)
              ringMat.backFaceCulling = false
              ringMesh = MeshBuilder.CreatePlane(
                `${key}-ring-plane`,
                { size: 1.2 * spec.ring.outerRatio, sideOrientation: Mesh.DOUBLESIDE },
                scene,
              )
              ringMesh.parent = mesh
              ringMesh.material = ringMat
              ringMesh.isPickable = false
            }
          }
        }

        const created = { artKey, spec, ringMesh, glowMesh, atmoMesh, textures }
        celestialVisuals.set(key, created)
        return created
      }

      function getOrCreateLabel(
        key: string,
        text: string,
        color: string,
        shipCount = 0,
        terrestrialCount = 0,
      ): HTMLSpanElement {
        let el = labels.get(key)
        if (!el) {
          el = document.createElement('span')
          el.className = 'space-label'
          el.setAttribute('aria-hidden', 'true')
          element.appendChild(el)
          labels.set(key, el)
        }
        const sig = `${text}|${shipCount}|${terrestrialCount}|${color}`
        if (el.dataset.sig === sig) return el
        el.dataset.sig = sig
        el.style.color = color
        if (shipCount > 0 || terrestrialCount > 0) {
          el.textContent = ''
          if (text) {
            const nameSpan = document.createElement('span')
            nameSpan.textContent = text
            el.appendChild(nameSpan)
          }
          if (shipCount > 0) {
            const shipBadge = document.createElement('span')
            shipBadge.className = 'ms-asset-pill ship'
            shipBadge.textContent = `▲${shipCount}`
            el.appendChild(shipBadge)
          }
          if (terrestrialCount > 0) {
            const terrBadge = document.createElement('span')
            terrBadge.className = 'ms-asset-pill surface'
            terrBadge.textContent = `◆${terrestrialCount}`
            el.appendChild(terrBadge)
          }
        } else {
          el.textContent = text
        }
        return el
      }

      const down = (e: PointerEvent) => {
        if (e.button > 2) return
        gesture.down(e.pointerId, e.clientX, e.clientY)
        stopCamera(camera)
      }

      const move = (e: PointerEvent) => {
        gesture.move(e.pointerId, e.clientX, e.clientY)
        scaleCameraPan(camera, element.clientHeight)
      }

      const up = (e: PointerEvent) => {
        if (gesture.up(e.pointerId, e.clientX, e.clientY) && e.button === 0) {
          const rect = canvas.getBoundingClientRect()
          const x = e.clientX - rect.left
          const y = e.clientY - rect.top
          const pick = pickMarkersAtPoint(lastMarkers, x, y)
          if (pick.kind === 'single') {
            propsRef.current.onSelect(pick.target.ref)
          } else if (pick.kind === 'ambiguous') {
            propsRef.current.onAmbiguousPick(
              pick.candidates.map((c) => ({ ref: c.ref, label: c.label })),
              pick.screenX,
              pick.screenY,
            )
          }
        }
        if (gesture.multiTouch) stopCamera(camera)
      }

      const cancel = (e: Event) => {
        if (e.type === 'lostpointercapture' && !gesture.pointers.has((e as PointerEvent).pointerId)) return
        gesture.cancel()
        stopCamera(camera)
      }

      const contextMenu = (e: Event) => e.preventDefault()

      canvas.addEventListener('pointerdown', down, true)
      canvas.addEventListener('pointermove', move, true)
      canvas.addEventListener('pointerup', up, true)
      canvas.addEventListener('pointercancel', cancel, true)
      canvas.addEventListener('lostpointercapture', cancel)
      canvas.addEventListener('contextmenu', contextMenu)
      window.addEventListener('blur', cancel)
      camera.attachControl(canvas, false)

      let lastSyncedKmPerPx = propsRef.current.camera.kmPerCssPixel
      let lastSyncedAlpha = camera.alpha
      let lastSyncedBeta = camera.beta

      const render = () => {
        if (document.hidden || !visibleOnPage) return
        const { camera: camState, systems, activeSystem, selectedRef, onCameraChange } = propsRef.current
        const width = Math.max(1, element.clientWidth)
        const height = Math.max(1, element.clientHeight)
        const now = performance.now()

        // 1. Reconcile user-driven Babylon camera zoom/pan/orbit back into canonical MultiscaleCameraState.
        const expectedDistKm = kmPerPixelToCameraDistanceKm(camState.kmPerCssPixel, height, camera.fov)
        let band = selectSceneScaleBand(expectedDistKm, bandExponent)

        // If external props changed zoom significantly (e.g. Focus / Reset / +/-), snap Babylon radius to canonical state.
        if (Math.abs(camState.kmPerCssPixel - lastSyncedKmPerPx) > lastSyncedKmPerPx * 1e-4) {
          bandExponent = band.exponent
          camera.radius = band.cameraRadiusSceneUnits
          camera.target.setAll(0)
          lastSyncedKmPerPx = camState.kmPerCssPixel
        } else {
          // User zoomed or panned inside Babylon: fold target drift into float64 anchor and normalize radius band.
          let nextState = camState
          let dirtyState = false

          const currentDistKm = camera.radius / band.sceneUnitsPerKm
          const liveKmPerPx = cameraDistanceKmToKmPerPixel(currentDistKm, height, camera.fov)
          if (Math.abs(liveKmPerPx - camState.kmPerCssPixel) > camState.kmPerCssPixel * 0.002) {
            const factor = liveKmPerPx / camState.kmPerCssPixel
            nextState = zoomCameraCentered(nextState, factor, width, height, systems, activeSystem)
            const clampedDistKm = kmPerPixelToCameraDistanceKm(nextState.kmPerCssPixel, height, camera.fov)
            band = selectSceneScaleBand(clampedDistKm, band.exponent)
            bandExponent = band.exponent
            camera.radius = band.cameraRadiusSceneUnits
            lastSyncedKmPerPx = nextState.kmPerCssPixel
            dirtyState = true
          }

          if (camera.target.lengthSquared() > 1e-8) {
            const deltaWorldKm: Vec3 = {
              x: camera.target.x / band.sceneUnitsPerKm,
              y: camera.target.y / band.sceneUnitsPerKm,
              z: camera.target.z / band.sceneUnitsPerKm,
            }
            camera.target.setAll(0)
            nextState = panCamera3dWorldKm(nextState, deltaWorldKm)
            dirtyState = true
          }

          if (
            Math.abs(camera.alpha - lastSyncedAlpha) > 0.02 ||
            Math.abs(camera.beta - lastSyncedBeta) > 0.02
          ) {
            lastSyncedAlpha = camera.alpha
            lastSyncedBeta = camera.beta
            nextState = {
              ...nextState,
              orientation3d: { alpha: camera.alpha, beta: camera.beta },
            }
            dirtyState = true
          }

          if (dirtyState) onCameraChange(nextState)
        }

        bandExponent = band.exponent
        const unitsPerKm = band.sceneUnitsPerKm
        scaleCameraPan(camera, height)

        // Hide all labels initially; re-show only visible items in current frame.
        for (const el of labels.values()) el.hidden = true

        const selectedKey = selectedRef ? objectRefKey(selectedRef) : null
        const inGalactic = camState.anchor.kind === 'galactic'

        // Toggle visibility of galactic vs system meshes cleanly.
        for (const entry of starMeshes.values()) {
          entry.mesh.setEnabled(false)
          entry.stem.setEnabled(false)
        }
        for (const mesh of objectMeshes.values()) mesh.setEnabled(false)
        for (const entry of orbitMeshes.values()) entry.line.setEnabled(false)
        for (const entry of beltMeshes.values()) entry.mesh.setEnabled(false)
        rockTemplate.setEnabled(false)
        routeRoot.setEnabled(!inGalactic && camState.overlays.courses)

        const projectedCandidates: {
          ref: ScreenMarker['ref']
          label: string
          pos: Vector3
          color: string
          priority: number
          showLabel: boolean
          shipCount?: number
          terrestrialCount?: number
        }[] = []

        if (inGalactic && camState.anchor.kind === 'galactic') {
          starLight.intensity = 0
          ambientLight.intensity = 0.05
          const camPos = camState.anchor.position
          const activeIds = new Set<string>()
          const showAllLabels = camState.overlays.labels && systems.length <= 36

          for (const sys of systems) {
            const relKm = displacementGalacticKm(
              { anchorParsecs: sys.anchorParsecs, offsetKm: ZERO_VEC3 },
              camPos,
            )
            const f32 = toFloatingOriginSceneFloat32(relKm, unitsPerKm)
            if (Math.hypot(f32.x, f32.y, f32.z) > SCENE_CAMERA_MAX_Z * 0.9) continue

            activeIds.add(sys.systemId)
            let entry = starMeshes.get(sys.systemId)
            const colorHex = spectralColor(sys.spectralClass, sys.isAuthored)
            if (!entry) {
              const mesh = MeshBuilder.CreateSphere(
                `star-${sys.systemId}`,
                { diameter: sys.isAuthored ? 1.5 : 1.0, segments: 8 },
                scene,
              )
              const mat = new StandardMaterial(`star-mat-${sys.systemId}`, scene)
              mat.emissiveColor = Color3.FromHexString(colorHex)
              mat.disableLighting = true
              mesh.material = mat
              mesh.isPickable = false

              // Vertical stem down to Z=0 galactic plane makes 3D elevation immediately readable.
              const stem = MeshBuilder.CreateLines(
                `stem-${sys.systemId}`,
                { points: [Vector3.Zero(), new Vector3(0, 0, -1)] },
                scene,
              )
              stem.color = new Color3(0.24, 0.37, 0.48)
              stem.isPickable = false
              entry = { mesh, stem }
              starMeshes.set(sys.systemId, entry)
            }

            entry.mesh.setEnabled(true)
            entry.mesh.position.set(f32.x, f32.y, f32.z)
            const dist = Math.max(0.1, Vector3.Distance(camera.position, entry.mesh.position))
            const scale = Math.max(0.05, (dist / 80) * (600 / height))
            entry.mesh.scaling.setAll(scale)

            const ref = { kind: 'system' as const, systemId: sys.systemId, sectorHint: sys.sectorHint }
            const key = objectRefKey(ref)
            const isSelected = key === selectedKey
            entry.mesh.showBoundingBox = isSelected

            if (camState.overlays.grid && Math.abs(f32.z) > 0.2) {
              entry.stem.setEnabled(true)
              entry.stem.position.set(f32.x, f32.y, f32.z)
              entry.stem.scaling.set(1, 1, f32.z)
            }

            const shipCount = sys.spacecraftCount ?? 0
            const terrestrialCount = sys.terrestrialCount ?? 0
            const hasAssets = shipCount > 0 || terrestrialCount > 0
            projectedCandidates.push({
              ref,
              label: sys.displayName,
              pos: entry.mesh.position,
              color: isSelected ? '#ffffff' : hasAssets ? '#e8f7ff' : colorHex,
              priority: (isSelected ? 5 : 0) + (sys.isAuthored ? 4 : 0) + (hasAssets ? 3 : 0) + (sys.isActive ? 2 : 1),
              showLabel: camState.overlays.labels && (showAllLabels || isSelected || sys.isAuthored || sys.isActive || hasAssets),
              shipCount,
              terrestrialCount,
            })
          }

          for (const [id, entry] of starMeshes) {
            if (!activeIds.has(id)) {
              entry.mesh.material?.dispose()
              entry.mesh.dispose()
              entry.stem.dispose()
              starMeshes.delete(id)
            }
          }
        } else if (camState.anchor.kind === 'system' && activeSystem && activeSystem.systemId === camState.anchor.systemId) {
          const originKm = camState.anchor.offsetKm
          if (activeSystem.objects !== cachedObjectsRef) {
            cachedObjectsRef = activeSystem.objects
            cachedShims = activeSystem.objects.map(toLabObjectShim)
          }
          motion.sync(cachedShims, activeSystem.elapsedTicks, activeSystem.advancing && !reducedMotion.matches, now)
          motion.step(now)
          const displayedTicks = motion.displayedTicks()
          const timeBlend = motion.timeBlendState()

          const posByLocalId = new Map<string, Vec3>()
          const activeObjKeys = new Set<string>()
          let primaryStarSpectral: string | null = null
          for (let i = 0; i < activeSystem.objects.length; i++) {
            const obj = activeSystem.objects[i]
            posByLocalId.set(obj.localId, motion.position(cachedShims[i]))
            activeObjKeys.add(objectRefKey(obj.ref))
            if (obj.localId === activeSystem.primaryBodyId || obj.kind === 'star') {
              primaryStarSpectral = obj.art?.spectralClass ?? primaryStarSpectral
            }
          }

          // Position real star PointLight in floating-origin scene space (clamped safely for deep-zoom float32 precision)
          const starPosKm = activeSystem.primaryBodyId
            ? (posByLocalId.get(activeSystem.primaryBodyId) ?? ZERO_VEC3)
            : ZERO_VEC3
          const lightScene = computeStarLightScenePosition(starPosKm, originKm, unitsPerKm, 10_000)
          const tint = starLightTintRgb(primaryStarSpectral)
          starLight.position.set(lightScene.x, lightScene.y, lightScene.z)
          starLight.diffuse.set(tint[0] / 255, tint[1] / 255, tint[2] / 255)
          starLight.specular.set(tint[0] / 255, tint[1] / 255, tint[2] / 255)
          starLight.intensity = 1.42
          ambientLight.intensity = 0.085

          const selectedLocalId =
            selectedRef && 'systemId' in selectedRef && selectedRef.systemId === activeSystem.systemId
              ? selectedRef.kind === 'body'
                ? selectedRef.bodyId
                : selectedRef.kind === 'spacecraft'
                  ? selectedRef.spacecraftId
                  : selectedRef.kind === 'installation'
                    ? selectedRef.installationId
                    : null
              : null
          const trackedLocalId =
            camState.trackedRef && 'systemId' in camState.trackedRef && camState.trackedRef.systemId === activeSystem.systemId
              ? camState.trackedRef.kind === 'body'
                ? camState.trackedRef.bodyId
                : camState.trackedRef.kind === 'spacecraft'
                  ? camState.trackedRef.spacecraftId
                  : camState.trackedRef.kind === 'installation'
                    ? camState.trackedRef.installationId
                    : null
              : null

          for (const obj of activeSystem.objects) {
            const key = objectRefKey(obj.ref)
            const lod = evaluateBodyLod(toBodyLodInput(obj), activeSystem.primaryBodyId, camState.kmPerCssPixel, selectedLocalId, trackedLocalId)
            const posKm = posByLocalId.get(obj.localId) ?? obj.positionKm
            const relKm = subtractVec3(posKm, originKm)
            const f32 = toFloatingOriginSceneFloat32(relKm, unitsPerKm)
            const farOut = Math.hypot(f32.x, f32.y, f32.z) > SCENE_CAMERA_MAX_Z * 0.92
            if (!lod.visible || farOut) continue

            let mesh = objectMeshes.get(key)
            const colorHex = mapObjectColor(obj)
            const isCelestial =
              obj.kind === 'star' || obj.kind === 'planet' || obj.kind === 'moon' || obj.kind === 'small-body'
            if (!mesh) {
              if (obj.kind === 'spacecraft') {
                mesh = MeshBuilder.CreateCylinder(
                  key,
                  { diameterTop: 0, diameterBottom: SHIP_HULL_WIDTH, height: SHIP_HULL_HEIGHT, tessellation: 6 },
                  scene,
                )
              } else if (obj.kind === 'station') {
                mesh = MeshBuilder.CreateBox(key, { size: 1.0 }, scene)
              } else {
                mesh = MeshBuilder.CreateSphere(
                  key,
                  { diameter: obj.kind === 'star' ? 1.8 : 1.2, segments: 32 },
                  scene,
                )
                // Align Babylon's Y-up sphere to Quasar's Z-up north pole (v=0) and ±180° seam (matching PlanetMap3d)
                mesh.bakeTransformIntoVertices(Matrix.RotationX(Math.PI / 2).multiply(Matrix.RotationZ(Math.PI)))
                mesh.rotationQuaternion = Quaternion.Identity()
              }

              const mat = new StandardMaterial(`${key}-mat`, scene)
              const baseCol = Color3.FromHexString(colorHex)
              if (obj.kind === 'spacecraft' || obj.kind === 'station') {
                mat.disableLighting = false
                mat.diffuseColor = baseCol.scale(0.85)
                mat.emissiveColor = baseCol.scale(0.52)
                mat.specularColor = new Color3(0.28, 0.34, 0.42)
              } else {
                mat.emissiveColor = baseCol
                mat.disableLighting = true
              }
              mesh.material = mat
              mesh.isPickable = false
              objectMeshes.set(key, mesh)

              if (obj.kind === 'spacecraft') {
                mesh.rotationQuaternion = Quaternion.Identity()
                const plume = MeshBuilder.CreateCylinder(
                  `${key}-plume`,
                  { diameterTop: 0, diameterBottom: SHIP_HULL_WIDTH * 1.2, height: SHIP_PLUME_LENGTH, tessellation: 6 },
                  scene,
                )
                plume.parent = mesh
                plume.rotation.x = Math.PI
                plume.position.y = -(SHIP_HULL_HEIGHT + SHIP_PLUME_LENGTH) / 2
                plume.material = plumeMaterial
                plume.isPickable = false

                const dot = MeshBuilder.CreateSphere(`${key}-dot`, { diameter: SHIP_HULL_WIDTH, segments: 8 }, scene)
                dot.parent = mesh
                dot.material = mat
                dot.isPickable = false
                shipExtras.set(key, { plume, dot })
              }
            }

            let visual = celestialVisuals.get(key) ?? null
            if (isCelestial && mesh.material instanceof StandardMaterial) {
              const artInput: PlanetArtInput = obj.art ?? {
                id: obj.localId,
                name: obj.name,
                kind: obj.kind,
                systemId: activeSystem.systemId,
                radiusKm: obj.radiusKm,
              }
              visual = applyCelestialMaterialAndExtras(key, mesh, mesh.material, artInput, camState.overlays.atmospheres)
            }

            mesh.setEnabled(true)
            mesh.position.set(f32.x, f32.y, f32.z)

            if (isCelestial && visual && obj.kind !== 'star' && mesh.rotationQuaternion) {
              let spinRad: number
              if (visual.spec.tidallyLocked) {
                const lockTarget = obj.parentId ? (posByLocalId.get(obj.parentId) ?? starPosKm) : starPosKm
                spinRad = Math.atan2(lockTarget.y - posKm.y, lockTarget.x - posKm.x)
              } else {
                spinRad = computeDisplayPlanetSpinRadians(
                  displayedTicks,
                  visual.spec.rotationPeriodHours,
                  visual.spec.seed,
                  timeBlend,
                )
              }
              Quaternion.RotationAxisToRef(X_AXIS, visual.spec.obliquityRad, qTiltTmp)
              Quaternion.RotationAxisToRef(Z_AXIS, spinRad, qSpinTmp)
              qTiltTmp.multiplyToRef(qSpinTmp, mesh.rotationQuaternion)
              if (visual.ringMesh) {
                // Keep planetary rings steady in the tilted equatorial plane while the planet spins inside them.
                visual.ringMesh.rotation.z = -spinRad
              }
              if (visual.atmoMesh) {
                visual.atmoMesh.rotation.z = spinRad * 0.14
              }
            }

            if (obj.kind === 'spacecraft') {
              const extra = shipExtras.get(key)
              const dir = obj.mapHeading
              const len = dir ? Math.hypot(dir.x, dir.y, dir.z) : 0
              const facing = !!dir && Number.isFinite(len) && len > 0
              mesh.isVisible = facing
              if (extra) {
                extra.dot.isVisible = !facing
                extra.plume.setEnabled(facing && obj.mapThrusting === true)
              }
              if (facing && dir) {
                headingVec.set(dir.x, dir.y, dir.z).normalizeFromLength(len)
                Quaternion.FromUnitVectorsToRef(Vector3.UpReadOnly, headingVec, mesh.rotationQuaternion!)
              }
            }

            // True-scale sphere when zoomed into planetary vicinity; readable constant-pixel symbol otherwise.
            const dist = Math.max(0.1, Vector3.Distance(camera.position, mesh.position))
            const iconScale = Math.max(0.05, (dist / 80) * (600 / height))
            let uniformScale = iconScale
            if (lod.renderTrueScale && obj.kind !== 'spacecraft' && obj.kind !== 'station' && obj.radiusKm > 0) {
              const baseDiameter = obj.kind === 'star' ? 1.8 : 1.2
              const trueDiameterScene = Math.min(SCENE_CAMERA_MAX_Z * 0.4, obj.radiusKm * 2 * unitsPerKm)
              uniformScale = Math.max(iconScale, trueDiameterScene / baseDiameter)
            }
            if (visual && visual.spec.archetype === 'irregular-body') {
              const [l1, l2] = visual.spec.irregularLobes
              mesh.scaling.set(
                uniformScale * (1 + l1 * 1.1),
                uniformScale * (1 - l2 * 0.9),
                uniformScale * (1 - l1 * 0.7),
              )
            } else {
              mesh.scaling.setAll(uniformScale)
            }

            const isSelected = key === selectedKey
            mesh.showBoundingBox = isSelected && mesh.isVisible
            const shipDot = shipExtras.get(key)?.dot
            if (shipDot) shipDot.showBoundingBox = isSelected && shipDot.isVisible

            projectedCandidates.push({
              ref: obj.ref,
              label: obj.name,
              pos: mesh.position,
              color: isSelected ? '#ffffff' : colorHex,
              priority: mapObjectPriority(obj.kind) + (isSelected ? 10 : 0) + ((obj.terrestrialCount ?? 0) > 0 ? 1 : 0),
              showLabel: camState.overlays.labels,
              terrestrialCount: obj.terrestrialCount ?? 0,
            })

            // 3D Orbit guide: adaptive full ellipse when moderate size, or floating-origin local arc at deep zoom
            // so 1 AU+ orbits pass dead-center through planets with sub-pixel accuracy and zero float32 drift.
            if (camState.overlays.orbits && obj.orbit && lod.orbitVisible) {
              const orbitRadiusScene = obj.orbit.semiMajorAxisKm * unitsPerKm
              if (orbitRadiusScene >= 0.4) {
                const parentPos = obj.parentId ? posByLocalId.get(obj.parentId) ?? ZERO_VEC3 : ZERO_VEC3
                const radiusPx = obj.orbit.semiMajorAxisKm / Math.max(1e-9, camState.kmPerCssPixel)
                const useArc = radiusPx > 600 || orbitRadiusScene > SCENE_CAMERA_MAX_Z * 0.35
                const baseSig = `${band.exponent}:${obj.orbit.semiMajorAxisKm}:${obj.orbit.eccentricity}:${obj.orbit.inclinationRadians}:${obj.orbit.longitudeOfAscendingNodeRadians}:${obj.orbit.argumentOfPeriapsisRadians}`
                let orb = orbitMeshes.get(key)

                if (!useArc) {
                  const rawN = Math.ceil(Math.PI * Math.sqrt(Math.max(1, radiusPx) / 0.5))
                  const segs = Math.max(96, Math.min(360, Math.ceil(rawN / 32) * 32))
                  const orbitSig = `full:${baseSig}:${segs}`
                  if (!orb || orb.key !== orbitSig) {
                    orb?.line.dispose()
                    const pts = sampleOrbitKm(obj.orbit, segs).map((pt) => {
                      const p = toFloatingOriginSceneFloat32(pt, unitsPerKm)
                      return new Vector3(p.x, p.y, p.z)
                    })
                    const line = MeshBuilder.CreateLines(`orbit-${key}`, { points: pts }, scene)
                    line.isPickable = false
                    orb = {
                      line,
                      key: orbitSig,
                      mode: 'full',
                      anchorOriginKm: ZERO_VEC3,
                      anchorParentKm: ZERO_VEC3,
                      viewRadiusKm: 0,
                    }
                    orbitMeshes.set(key, orb)
                  }
                  const parentScene = toFloatingOriginSceneFloat32(subtractVec3(parentPos, originKm), unitsPerKm)
                  orb.line.color = isSelected ? orbitSelectedColor : orbitNormalColor
                  orb.line.position.set(parentScene.x, parentScene.y, parentScene.z)
                  orb.line.setEnabled(true)
                } else {
                  const viewRadiusKm = Math.max(
                    camera.radius / unitsPerKm,
                    Math.max(width, height) * 0.75 * camState.kmPerCssPixel,
                  )
                  const orbitSig = `arc:${baseSig}`
                  const driftKm = orb
                    ? Math.hypot(
                        originKm.x - parentPos.x - (orb.anchorOriginKm.x - orb.anchorParentKm.x),
                        originKm.y - parentPos.y - (orb.anchorOriginKm.y - orb.anchorParentKm.y),
                        originKm.z - parentPos.z - (orb.anchorOriginKm.z - orb.anchorParentKm.z),
                      )
                    : Infinity
                  const zoomRatio =
                    orb && orb.viewRadiusKm > 0
                      ? Math.max(viewRadiusKm / orb.viewRadiusKm, orb.viewRadiusKm / viewRadiusKm)
                      : Infinity
                  const needsRebuild = !orb || orb.key !== orbitSig || driftKm > viewRadiusKm * 0.22 || zoomRatio > 1.5
                  if (needsRebuild) {
                    const sampled = sampleOrbitAdaptiveKm(
                      obj.orbit,
                      parentPos,
                      originKm,
                      viewRadiusKm,
                      camState.kmPerCssPixel,
                      true,
                    )
                    if (!sampled.visible || sampled.points.length < 2) {
                      if (orb) {
                        orb.line.dispose()
                        orbitMeshes.delete(key)
                        orb = undefined
                      }
                    } else {
                      orb?.line.dispose()
                      const pts = sampled.points.map((pt) => {
                        const p = toFloatingOriginSceneFloat32(
                          {
                            x: parentPos.x + pt.x - originKm.x,
                            y: parentPos.y + pt.y - originKm.y,
                            z: parentPos.z + pt.z - originKm.z,
                          },
                          unitsPerKm,
                        )
                        return new Vector3(p.x, p.y, p.z)
                      })
                      const line = MeshBuilder.CreateLines(`orbit-${key}`, { points: pts }, scene)
                      line.isPickable = false
                      orb = {
                        line,
                        key: orbitSig,
                        mode: 'arc',
                        anchorOriginKm: { ...originKm },
                        anchorParentKm: { ...parentPos },
                        viewRadiusKm,
                      }
                      orbitMeshes.set(key, orb)
                    }
                  }
                  if (orb) {
                    const shift = toFloatingOriginSceneFloat32(
                      {
                        x: parentPos.x - orb.anchorParentKm.x - (originKm.x - orb.anchorOriginKm.x),
                        y: parentPos.y - orb.anchorParentKm.y - (originKm.y - orb.anchorOriginKm.y),
                        z: parentPos.z - orb.anchorParentKm.z - (originKm.z - orb.anchorOriginKm.z),
                      },
                      unitsPerKm,
                    )
                    orb.line.color = isSelected ? orbitSelectedColor : orbitNormalColor
                    orb.line.position.set(shift.x, shift.y, shift.z)
                    orb.line.setEnabled(true)
                  }
                }
              }
            }
          }

          // 3D Abstract Asteroid / Kuiper Belt bands + zoomed-in ThinInstance floaty rocks (1 GPU draw call!)
          const activeBeltIds = new Set<string>()
          if (camState.overlays.belts && activeSystem.belts.length > 0) {
            const starScene = toFloatingOriginSceneFloat32(subtractVec3(starPosKm, originKm), unitsPerKm)
            const windowHalfKm = (camera.radius / unitsPerKm) * 0.85
            let rockInstanceCount = 0
            let icyMix = false

            for (const belt of activeSystem.belts) {
              const beltKey = `${activeSystem.systemId}:${belt.id}`
              activeBeltIds.add(beltKey)
              const outerScene = belt.outerRadiusKm * unitsPerKm
              const icy = belt.kind.toLowerCase().includes('kuiper') || belt.kind.toLowerCase().includes('icy')

              if (outerScene >= 1.5 && outerScene <= SCENE_CAMERA_MAX_Z * 0.85) {
                const ratio = belt.innerRadiusKm / Math.max(1, belt.outerRadiusKm)
                const sig = `${ratio.toFixed(2)}:${icy ? 1 : 0}`
                let entry = beltMeshes.get(beltKey)
                if (!entry || entry.key !== sig) {
                  if (entry) {
                    entry.mesh.material?.dispose()
                    entry.mesh.dispose()
                  }
                  const bandCanvas = getBeltBandDiscCanvas(ratio, icy)
                  const plane = MeshBuilder.CreatePlane(
                    `belt-band-${beltKey}`,
                    { size: 2, sideOrientation: Mesh.DOUBLESIDE },
                    scene,
                  )
                  const bMat = new StandardMaterial(`belt-mat-${beltKey}`, scene)
                  bMat.disableLighting = true
                  bMat.diffuseColor = Color3.Black()
                  bMat.specularColor = Color3.Black()
                  bMat.backFaceCulling = false
                  bMat.disableDepthWrite = true
                  if (bandCanvas) {
                    const bTex = new DynamicTexture(`belt-tex-${beltKey}`, bandCanvas, scene, true, Texture.BILINEAR_SAMPLINGMODE)
                    bTex.hasAlpha = true
                    bTex.update(true)
                    bMat.emissiveTexture = bTex
                    bMat.opacityTexture = bTex
                  } else {
                    bMat.emissiveColor = icy ? new Color3(0.42, 0.62, 0.78) : new Color3(0.5, 0.54, 0.58)
                    bMat.alpha = 0.16
                  }
                  plane.material = bMat
                  plane.isPickable = false
                  entry = { mesh: plane, key: sig }
                  beltMeshes.set(beltKey, entry)
                }
                entry.mesh.position.set(starScene.x, starScene.y, starScene.z)
                entry.mesh.scaling.set(outerScene, outerScene, 1)
                entry.mesh.setEnabled(true)
              }

              // Procedural floaty rocks appear cleanly when camera zooms within ~2.2x belt width
              const beltWidthKm = belt.outerRadiusKm - belt.innerRadiusKm
              if (windowHalfKm < beltWidthKm * 1.35 && rockInstanceCount < MAX_3D_BELT_ROCKS) {
                const rocks = sampleVisibleBeltRocks(
                  belt,
                  starPosKm,
                  originKm,
                  windowHalfKm * 1.35,
                  MAX_3D_BELT_ROCKS - rockInstanceCount,
                )
                const baseRockScene = Math.max(0.06, Math.min(2.6, (camera.radius / 115) * (600 / height)))
                const tumble = reducedMotion.matches ? 0 : now * 0.00022
                for (const rock of rocks) {
                  if (rockInstanceCount >= MAX_3D_BELT_ROCKS) break
                  const rF32 = toFloatingOriginSceneFloat32(
                    { x: rock.xKm - originKm.x, y: rock.yKm - originKm.y, z: rock.zKm - originKm.z },
                    unitsPerKm,
                  )
                  if (Math.hypot(rF32.x, rF32.y, rF32.z) > SCENE_CAMERA_MAX_Z * 0.7) continue
                  const sz = baseRockScene * rock.sizeFactor
                  rockScaleVec.set(sz * rock.aspectX, sz * rock.aspectY, sz * rock.aspectZ)
                  rockPosVec.set(rF32.x, rF32.y, rF32.z)
                  Quaternion.RotationYawPitchRollToRef(
                    rock.spinRad + tumble * (0.4 + (rock.id & 7) * 0.12),
                    rock.spinRad * 0.6,
                    rock.spinRad * 0.3,
                    rockQuat,
                  )
                  Matrix.ComposeToRef(rockScaleVec, rockQuat, rockPosVec, rockMatTmp)
                  rockMatTmp.copyToArray(rockMatrixBuffer, rockInstanceCount * 16)
                  rockInstanceCount++
                  if (rock.icy) icyMix = true
                }
              }
            }

            if (rockInstanceCount > 0) {
              rockMat.diffuseColor = icyMix ? new Color3(0.72, 0.82, 0.9) : new Color3(0.68, 0.65, 0.62)
              rockTemplate.thinInstanceSetBuffer('matrix', rockMatrixBuffer, 16, false)
              rockTemplate.thinInstanceCount = rockInstanceCount
              rockTemplate.setEnabled(true)
            }
          }

          for (const [beltKey, entry] of beltMeshes) {
            if (!activeBeltIds.has(beltKey)) {
              entry.mesh.material?.dispose()
              entry.mesh.dispose()
              beltMeshes.delete(beltKey)
            }
          }

          for (const [key, mesh] of objectMeshes) {
            if (!activeObjKeys.has(key)) {
              disposeCelestialVisual(key)
              mesh.material?.dispose()
              mesh.dispose()
              objectMeshes.delete(key)
              shipExtras.delete(key)
              orbitMeshes.get(key)?.line.dispose()
              orbitMeshes.delete(key)
            }
          }

          // Rebase 3D courses when courses change, band changes, or origin shifts > 32 scene units.
          const originShiftScene = Math.hypot(
            (originKm.x - lastRouteOriginKm.x) * unitsPerKm,
            (originKm.y - lastRouteOriginKm.y) * unitsPerKm,
            (originKm.z - lastRouteOriginKm.z) * unitsPerKm,
          )
          if (
            camState.overlays.courses &&
            (activeSystem.courses !== lastCoursesRef ||
              lastRouteBand !== band.exponent ||
              originShiftScene > 32)
          ) {
            lastCoursesRef = activeSystem.courses
            lastRouteBand = band.exponent
            lastRouteOriginKm = originKm
            for (const m of routeMeshes) {
              if (!(m.material instanceof GreasedLineSimpleMaterial)) m.material?.dispose()
              m.dispose()
            }
            routeMeshes = []
            routePatterns = []

            for (const [courseIndex, course] of activeSystem.courses.entries()) {
              const pts = course.trajectory.points.map(({ positionKm }) => {
                const p = toFloatingOriginSceneFloat32(subtractVec3(positionKm, originKm), unitsPerKm)
                return new Vector3(p.x, p.y, p.z)
              })
              if (pts.length < 2) continue
              const kind = courseStrokeKind(course)
              const color = Color3.FromHexString(courseColor(kind))
              if (kind === 'preview' || kind === 'committed') {
                const preview = kind === 'preview'
                const distinct = pts.filter((p, i) => !i || !p.equals(pts[i - 1]))
                const length = distinct.slice(1).reduce((s, p, i) => s + Vector3.Distance(distinct[i], p), 0)
                if (length > 0) {
                  const pattern = preview ? previewPattern : committedPattern
                  const widths = new Array<number>(distinct.length * 2).fill(1)
                  const addStroke = (hex: string, strokeW: number, zOffset: number, dashed: boolean) => {
                    const matKey = `${kind}-${courseIndex}-${zOffset}`
                    let material = routeMaterials.get(matKey)
                    if (!material) {
                      material = new GreasedLineSimpleMaterial(matKey, scene, {
                        cameraFacing: true,
                        sizeAttenuation: true,
                        width: strokeW * 2,
                        color: Color3.FromHexString(hex),
                        useDash: dashed,
                        dashRatio: pattern.gap / (pattern.length + pattern.gap),
                      })
                      material.zOffset = zOffset
                      routeMaterials.set(matKey, material)
                    }
                    const lineMesh = new GreasedLineMesh(`ms-${kind}-path`, scene, { points: distinct, widths })
                    lineMesh.material = material
                    lineMesh.isPickable = false
                    lineMesh.parent = routeRoot
                    routeMeshes.push(lineMesh)
                    if (dashed) routePatterns.push({ mesh: lineMesh, material, length, preview })
                  }
                  addStroke(preview ? '#594322' : '#245b4c', preview ? 4 : 4.5, 0, preview)
                  addStroke(courseColor(kind), preview ? 2.2 : 2.5, -1, preview)
                  if (!preview) addStroke(committedHighlight, 1.6, -2, true)
                }
              } else {
                const line = MeshBuilder.CreateLines(`ms-${kind}-path`, { points: pts }, scene)
                line.color = color
                line.isPickable = false
                line.parent = routeRoot
                routeMeshes.push(line)
              }
            }
          }

          if (camState.overlays.courses) {
            const offsetScene = toFloatingOriginSceneFloat32(subtractVec3(lastRouteOriginKm, originKm), unitsPerKm)
            routeRoot.position.set(offsetScene.x, offsetScene.y, offsetScene.z)
            const rw = engine.getRenderWidth()
            const rh = engine.getRenderHeight()
            if (routeResolution.x !== rw || routeResolution.y !== rh) {
              routeResolution = new Vector2(rw, rh)
              for (const mat of routeMaterials.values()) mat.resolution = routeResolution
            }
            const pxPerUnit = rh / (2 * camera.radius * Math.tan(camera.fov / 2))
            const animatePaths = !reducedMotion.matches && visibleOnPage
            const seconds = now / 1000
            for (const { mesh: m, material, length, preview } of routePatterns) {
              const pattern = preview ? previewPattern : committedPattern
              const period = pattern.length + pattern.gap
              const count = projectedDashCount(length * pxPerUnit, period)
              if (!preview) m.setEnabled(animatePaths && count !== null)
              if (material.useDash !== (count !== null)) material.useDash = count !== null
              if (count === null) continue
              if (material.dashCount !== count) material.dashCount = count
              material.dashOffset = animatePaths ? -((seconds * pattern.speed) % period) / (period * count) : 0
            }
          }
        }

        scene.render()

        // Project visible 3D objects into screen space for consistent 2D/3D hit-testing and crisp DOM labels.
        const rw = Math.max(1, engine.getRenderWidth())
        const rh = Math.max(1, engine.getRenderHeight())
        const viewport = camera.viewport.toGlobal(rw, rh)
        const transform = scene.getTransformMatrix()
        const identity = Matrix.Identity()
        const nextMarkers: ScreenMarker[] = []

        for (const item of projectedCandidates) {
          const proj = Vector3.Project(item.pos, identity, transform, viewport)
          if (proj.z < 0 || proj.z > 1) continue
          const sx = (proj.x * width) / rw
          const sy = (proj.y * height) / rh
          if (sx < -24 || sx > width + 24 || sy < -24 || sy > height + 24) continue

          nextMarkers.push({
            ref: item.ref,
            label: item.label,
            screenX: sx,
            screenY: sy,
            depth: proj.z,
            priority: item.priority,
          })

          const hasAssetPill = (item.shipCount ?? 0) > 0 || (item.terrestrialCount ?? 0) > 0
          if (item.showLabel || hasAssetPill) {
            const labelEl = getOrCreateLabel(
              objectRefKey(item.ref),
              item.showLabel ? item.label : '',
              item.color,
              item.shipCount ?? 0,
              item.terrestrialCount ?? 0,
            )
            labelEl.hidden = false
            labelEl.style.left = `${Math.max(4, Math.min(width - 135, sx + 12))}px`
            labelEl.style.top = `${Math.max(4, Math.min(height - 32, sy - 10))}px`
          }
        }
        lastMarkers = nextMarkers
      }

      const visibility = () => {
        if (document.hidden) {
          cancel(new Event('visibilitychange'))
          engine.stopRenderLoop(render)
        } else {
          engine.runRenderLoop(render)
        }
      }
      const intersection = new IntersectionObserver(([entry]) => {
        visibleOnPage = entry.isIntersecting
      })
      intersection.observe(element)
      const resize = new ResizeObserver(() => {
        engine.resize()
        propsRef.current.onViewportResize?.(element.clientWidth, element.clientHeight)
      })
      resize.observe(element)
      const lost = (e: Event) => {
        e.preventDefault()
        setError('3D map graphics context lost. Switch to 2D or reload to recover.')
      }

      canvas.addEventListener('webglcontextlost', lost)
      document.addEventListener('visibilitychange', visibility)
      propsRef.current.onViewportResize?.(element.clientWidth, element.clientHeight)
      engine.runRenderLoop(render)

      cleanup = () => {
        intersection.disconnect()
        canvas.removeEventListener('pointerdown', down, true)
        canvas.removeEventListener('pointermove', move, true)
        canvas.removeEventListener('pointerup', up, true)
        canvas.removeEventListener('pointercancel', cancel, true)
        canvas.removeEventListener('lostpointercapture', cancel)
        canvas.removeEventListener('contextmenu', contextMenu)
        window.removeEventListener('blur', cancel)
        resize.disconnect()
        document.removeEventListener('visibilitychange', visibility)
        canvas.removeEventListener('webglcontextlost', lost)
        engine.stopRenderLoop()
        scene.dispose()
        engine.dispose()
        for (const el of labels.values()) el.remove()
      }
    } catch {
      queueMicrotask(() => setError('3D graphics unavailable. Switch to 2D or use the object navigator.'))
    }

    return () => {
      cleanup()
      canvas.remove()
    }
  }, [])

  return (
    <div className="multiscale-canvas-host" ref={hostRef}>
      {error && (
        <p className="map-error" role="alert">
          {error}
        </p>
      )}
    </div>
  )
}
