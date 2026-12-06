import assert from 'node:assert/strict'
import test from 'node:test'
import { performance } from 'node:perf_hooks'
import { NullEngine } from '@babylonjs/core/Engines/nullEngine.js'
import { Scene } from '@babylonjs/core/scene.js'
import { ArcRotateCamera } from '@babylonjs/core/Cameras/arcRotateCamera.js'
import { Matrix, Vector3 } from '@babylonjs/core/Maths/math.vector.js'
import { MeshBuilder } from '@babylonjs/core/Meshes/meshBuilder.js'
import { VertexBuffer } from '@babylonjs/core/Buffers/buffer.js'
import '@babylonjs/core/Culling/ray.js'
import { Container, Graphics } from 'pixi.js'

import {
  IDENTITY_FRAME_BASIS,
  KM_PER_AU,
  KM_PER_LIGHT_YEAR,
  KM_PER_PARSEC,
  MAX_KM_PER_CSS_PIXEL,
  MIN_KM_PER_CSS_PIXEL,
  SCENE_CAMERA_MAX_Z,
  SCENE_CAMERA_MIN_Z,
  SCENE_RADIUS_MAX,
  SCENE_RADIUS_MIN,
  cameraDistanceKmToKmPerPixel,
  clipPolylineToViewport,
  createSolFrameBasis,
  displacementGalacticKm,
  float64UlpKm,
  galacticPointToSystemKm,
  kmPerPixelToCameraDistanceKm,
  projectRelativeKmTo2dCss,
  selectSceneScaleBand,
  subtractVec3,
  systemPointToGalactic,
  toFloatingOriginSceneFloat32,
} from '../src/map-multiscale/precision.ts'
import {
  SYSTEM_FRAME_ENTER_SPAN_KM,
  SYSTEM_FRAME_EXIT_SPAN_KM,
  clusterScreenMarkers,
  evaluateBodyLod,
  evaluateFrameTransition,
  formatMultiscaleRuler,
  pickMarkersAtPoint,
  resolveScaleBand,
} from '../src/map-multiscale/scaleAndLod.ts'
import { objectRefKey } from '../src/map-multiscale/types.ts'
import {
  applyTrackedAnchor,
  createInitialCamera,
  findMatchingZoomPreset,
  focusObjectCamera,
  formatLocationAndScale,
  getZoomPresets,
  panCamera2d,
  setCameraViewSpan,
  zoomCameraAtPoint,
} from '../src/map-multiscale/cameraActions.ts'
import { buildRouteUrl, parseRouteUrl } from '../src/shell/routing.ts'
import {
  buildPlanetArtSpec,
  computeDisplayPlanetSpinRadians,
  computePlanetSpinRadians,
  computeStarLightScenePosition,
  computeStarScreenAngle2d,
  describePlanetAtmosphere,
  fbm3d,
  formatRotationPeriod,
  planetArtCacheKey,
  starLightTintRgb,
} from '../src/planets/planetArtModel.ts'
import { sampleVisibleBeltRocks } from '../src/map-multiscale/beltField.ts'
import { sampleOrbitAdaptiveKm } from '../src/map-multiscale/mapDataTypes.ts'
import { referenceImageryCellColor } from '../src/planets/terrainTiles.ts'

test('naive fixed mapScale in float32 collapses meter-separated ships while floating-origin + scale-band preserves sub-millimetre accuracy', () => {
  const scenarios = [
    { name: 'Earth orbit (1 AU)', offsetKm: { x: KM_PER_AU, y: 12_500_000, z: -450_000 }, sepMetres: 1.0 },
    { name: 'Kuiper belt (40 AU)', offsetKm: { x: 40 * KM_PER_AU, y: -15 * KM_PER_AU, z: 2 * KM_PER_AU }, sepMetres: 1.0 },
    { name: 'Earth orbit (10 m separation)', offsetKm: { x: KM_PER_AU, y: 0, z: 0 }, sepMetres: 10.0 },
  ]

  const legacyMapScale = 1 / 1_000_000
  const kmPerPx = 1e-4 // 0.1 m/px -> 1 m = 10 px
  const cameraDistKm = kmPerPixelToCameraDistanceKm(kmPerPx, 720, 0.8)
  const band = selectSceneScaleBand(cameraDistKm)

  for (const scenario of scenarios) {
    const shipA = scenario.offsetKm
    const shipB = { x: shipA.x + scenario.sepMetres / 1_000, y: shipA.y, z: shipA.z }

    // Legacy naive path: scale absolute km by 1e-6 then upload to float32 WebGL buffer.
    const naiveAx = Math.fround(shipA.x * legacyMapScale)
    const naiveBx = Math.fround(shipB.x * legacyMapScale)
    assert.equal(naiveAx, naiveBx, `${scenario.name}: legacy float32 collapses meter separation to 0`)

    // Proposed multiscale path: float64 camera-relative subtraction BEFORE power-of-two scale + float32.
    const focus = shipA
    const relA = subtractVec3(shipA, focus)
    const relB = subtractVec3(shipB, focus)
    const f32A = toFloatingOriginSceneFloat32(relA, band.sceneUnitsPerKm)
    const f32B = toFloatingOriginSceneFloat32(relB, band.sceneUnitsPerKm)
    const recoveredMetres = ((f32B.x - f32A.x) / band.sceneUnitsPerKm) * 1_000
    assert.ok(
      Math.abs(recoveredMetres - scenario.sepMetres) < 1e-3,
      `${scenario.name}: expected ${scenario.sepMetres} m, got ${recoveredMetres} m`,
    )
  }
})

test('dual-component GalacticPosition preserves meter separation at 30 pc from Sol and documents float64 limits', () => {
  const systemAnchor = { x: 24.3, y: -13.7, z: 10.9 } // ~30 pc from Sol (~98 ly)
  const localPlanetKm = { x: 5 * KM_PER_AU, y: -2 * KM_PER_AU, z: 0.1 * KM_PER_AU }
  const shipA = { anchorParsecs: systemAnchor, offsetKm: localPlanetKm }
  const shipB = { anchorParsecs: systemAnchor, offsetKm: { ...localPlanetKm, x: localPlanetKm.x + 0.001 } }

  // Same anchor cancels identically to 0 before offset subtraction.
  const delta = displacementGalacticKm(shipB, shipA)
  const sepMetres = Math.hypot(delta.x, delta.y, delta.z) * 1_000
  assert.ok(Math.abs(sepMetres - 1.0) < 1e-4, `30 pc system offset: expected 1.0 m, got ${sepMetres} m`)

  // Verify documented float64 ULP bounds across scales (exact IEEE 754 binary64 exponents):
  // 1 AU (~1.5e8 km)      -> 2^-25 km (~0.030 mm)
  // 40 AU (~6.0e9 km)     -> 2^-20 km (~0.954 mm)
  // 1,000 AU (~1.5e11 km) -> 2^-15 km (~30.5 mm)
  // 35,000 AU (~5.2e12 km)-> 2^-10 km (~0.977 m)
  // 60,000 AU (~9.0e12 km)-> 2^-9 km  (~1.953 m) -> exceeds 1 m above 2^43 km (~58,798 AU / 0.93 ly)
  assert.ok(float64UlpKm(KM_PER_AU) * 1_000 < 0.0001)
  assert.ok(float64UlpKm(40 * KM_PER_AU) * 1_000 < 0.001)
  assert.ok(float64UlpKm(1_000 * KM_PER_AU) * 1_000 < 0.035)
  assert.ok(float64UlpKm(35_000 * KM_PER_AU) * 1_000 < 1.0)
  assert.ok(float64UlpKm(60_000 * KM_PER_AU) * 1_000 > 1.9)
})

test('Babylon.js NullEngine 3D projection and mesh picking agree with 2D at 1-metre ship separation at 40 AU', () => {
  const width = 1280
  const height = 720
  const kmPerPx = 1e-4 // 0.1 m/px -> 1 m apart = 10 CSS px, 5 m apart = 50 CSS px
  const focusKm = { x: 40 * KM_PER_AU, y: -10 * KM_PER_AU, z: 3 * KM_PER_AU }
  const shipAKm = focusKm
  const shipBKm = { x: focusKm.x + 0.005, y: focusKm.y, z: focusKm.z } // 5.0 m east

  const engine = new NullEngine({ renderWidth: width, renderHeight: height })
  const scene = new Scene(engine)
  scene.useRightHandedSystem = true

  try {
    const camera = new ArcRotateCamera('multiscale-cam', Math.PI / 2, Math.PI / 2, 64, Vector3.Zero(), scene)
    // Top-down Z-up camera matching 2D XY plane for direct pixel equivalence proof.
    camera.upVector = new Vector3(0, 0, 1)
    camera.alpha = -Math.PI / 2
    camera.beta = 0.0001 // essentially top-down along +Z
    camera.minZ = SCENE_CAMERA_MIN_Z
    camera.maxZ = SCENE_CAMERA_MAX_Z

    const cameraDistKm = kmPerPixelToCameraDistanceKm(kmPerPx, height, camera.fov)
    const band = selectSceneScaleBand(cameraDistKm)
    camera.radius = band.cameraRadiusSceneUnits
    assert.ok(camera.radius >= SCENE_RADIUS_MIN && camera.radius <= SCENE_RADIUS_MAX)

    const pA = toFloatingOriginSceneFloat32(subtractVec3(shipAKm, focusKm), band.sceneUnitsPerKm)
    const pB = toFloatingOriginSceneFloat32(subtractVec3(shipBKm, focusKm), band.sceneUnitsPerKm)

    const meshA = MeshBuilder.CreateSphere('ship-a', { diameter: 0.8, segments: 8 }, scene)
    meshA.position.set(pA.x, pA.y, pA.z)
    meshA.metadata = { objectId: 'ship-a' }

    const meshB = MeshBuilder.CreateSphere('ship-b', { diameter: 0.8, segments: 8 }, scene)
    meshB.position.set(pB.x, pB.y, pB.z)
    meshB.metadata = { objectId: 'ship-b' }

    scene.render()

    const viewport = camera.viewport.toGlobal(width, height)
    const transform = scene.getTransformMatrix()
    const proj3dA = Vector3.Project(meshA.position, Matrix.Identity(), transform, viewport)
    const proj3dB = Vector3.Project(meshB.position, Matrix.Identity(), transform, viewport)

    const proj2dA = projectRelativeKmTo2dCss(subtractVec3(shipAKm, focusKm), kmPerPx, width, height)
    const proj2dB = projectRelativeKmTo2dCss(subtractVec3(shipBKm, focusKm), kmPerPx, width, height)

    const sep2dPx = Math.hypot(proj2dB.x - proj2dA.x, proj2dB.y - proj2dA.y)
    const sep3dPx = Math.hypot(proj3dB.x - proj3dA.x, proj3dB.y - proj3dA.y)

    // At 40 AU, float64 ULP is ~0.95 mm -> 0.0095 px at 0.1 m/px. Verify both 2D and 3D agree within 0.05 px.
    assert.ok(Math.abs(sep2dPx - 50) < 0.01, `2D separation should be 50 px (+/- 1 float64 ULP), got ${sep2dPx}`)
    assert.ok(Math.abs(sep3dPx - sep2dPx) < 0.05, `3D separation (${sep3dPx} px) must match 2D (${sep2dPx} px)`)

    // Real Babylon ray picking hits each distinct meter-separated spacecraft cleanly.
    const pickA = scene.pick(proj3dA.x, proj3dA.y)
    const pickB = scene.pick(proj3dB.x, proj3dB.y)
    assert.equal(pickA?.pickedMesh?.metadata?.objectId, 'ship-a')
    assert.equal(pickB?.pickedMesh?.metadata?.objectId, 'ship-b')
  } finally {
    scene.dispose()
    engine.dispose()
  }
})

test('continuous zoom across 18.5 orders of magnitude maintains bounded 3D radius and pixel-identical rebases', () => {
  const height = 720
  const fov = 0.8
  const steps = 240
  const logMin = Math.log10(MIN_KM_PER_CSS_PIXEL)
  const logMax = Math.log10(MAX_KM_PER_CSS_PIXEL)

  let prevExponent
  let rebaseCount = 0
  let maxRebasePixelError = 0

  for (let i = 0; i <= steps; i++) {
    const kmPerPx = 10 ** (logMax - (i / steps) * (logMax - logMin))
    const distKm = kmPerPixelToCameraDistanceKm(kmPerPx, height, fov)
    const recoveredKmPerPx = cameraDistanceKmToKmPerPixel(distKm, height, fov)
    assert.ok(Math.abs(recoveredKmPerPx / kmPerPx - 1) < 1e-12)

    const band = selectSceneScaleBand(distKm, prevExponent)
    assert.ok(band.cameraRadiusSceneUnits >= SCENE_RADIUS_MIN)
    assert.ok(band.cameraRadiusSceneUnits <= SCENE_RADIUS_MAX)

    if (prevExponent !== undefined && band.exponent !== prevExponent) {
      rebaseCount++
      // Compare projected screen offset of a point 25 px from focus before & after power-of-two rebase.
      const sampleOffsetKm = { x: 25 * kmPerPx, y: -15 * kmPerPx, z: 0 }
      const oldScale = 2 ** prevExponent
      const oldRadius = distKm * oldScale
      const oldPxX = (toFloatingOriginSceneFloat32(sampleOffsetKm, oldScale).x / (2 * oldRadius * Math.tan(fov / 2))) * height
      const newPxX = (toFloatingOriginSceneFloat32(sampleOffsetKm, band.sceneUnitsPerKm).x / (2 * band.cameraRadiusSceneUnits * Math.tan(fov / 2))) * height
      maxRebasePixelError = Math.max(maxRebasePixelError, Math.abs(newPxX - oldPxX))
    }
    prevExponent = band.exponent
  }

  assert.ok(rebaseCount >= 14, `Expected >= 14 scale-band rebases across 18.5 decades, saw ${rebaseCount}`)
  assert.ok(maxRebasePixelError < 1e-4, `Expected pixel-identical rebase (< 1e-4 px), got ${maxRebasePixelError}`)
})

test('Sol rotated frame round-trips cleanly and Galactic <-> System transitions obey hysteresis and empty-space safety', () => {
  const solBasis = createSolFrameBasis()
  const dot = (a, b) => a.x * b.x + a.y * b.y + a.z * b.z
  const len = (v) => Math.hypot(v.x, v.y, v.z)
  assert.ok(Math.abs(len(solBasis.xAxis) - 1) < 1e-12)
  assert.ok(Math.abs(len(solBasis.yAxis) - 1) < 1e-12)
  assert.ok(Math.abs(len(solBasis.zAxis) - 1) < 1e-12)
  assert.ok(Math.abs(dot(solBasis.xAxis, solBasis.yAxis)) < 1e-12)
  assert.ok(Math.abs(dot(solBasis.xAxis, solBasis.zAxis)) < 1e-12)
  assert.ok(Math.abs(dot(solBasis.yAxis, solBasis.zAxis)) < 1e-12)

  // Round-trip at 40 AU inside Sol frame.
  const localKm = { x: 40 * KM_PER_AU, y: -12 * KM_PER_AU, z: 1.5 * KM_PER_AU }
  const galactic = systemPointToGalactic(localKm, solBasis)
  const roundTripped = galacticPointToSystemKm(galactic, solBasis)
  const errMetres = Math.hypot(roundTripped.x - localKm.x, roundTripped.y - localKm.y, roundTripped.z - localKm.z) * 1_000
  assert.ok(errMetres < 0.01, `Sol frame round-trip error at 40 AU must be < 1 cm, got ${errMetres} m`)

  const genAnchor = { x: 22.5, y: 11.2, z: -8.4 }
  const systems = [
    { systemId: 'authored/sol', sectorHint: { x: 0, y: 0, z: 0 }, frame: solBasis },
    {
      systemId: 'generated/abcdef01',
      sectorHint: { x: 7, y: 3, z: -3 },
      frame: { ...IDENTITY_FRAME_BASIS, anchorParsecs: genAnchor },
    },
  ]

  // 1. Wide galactic view stays galactic.
  let anchor = { kind: 'galactic', position: { anchorParsecs: genAnchor, offsetKm: { x: KM_PER_AU, y: 0, z: 0 } } }
  let step = evaluateFrameTransition(anchor, 10 * KM_PER_PARSEC, systems, false)
  assert.equal(step.transitioned, false)
  assert.equal(step.anchor.kind, 'galactic')

  // 2. Zooming past enter threshold transitions smoothly into the generated system frame.
  step = evaluateFrameTransition(anchor, SYSTEM_FRAME_ENTER_SPAN_KM * 0.9, systems, false)
  assert.equal(step.transitioned, true)
  assert.equal(step.reason, 'entered-system')
  assert.equal(step.anchor.kind, 'system')
  assert.equal(step.anchor.systemId, 'generated/abcdef01')
  assert.ok(Math.abs(step.anchor.offsetKm.x - KM_PER_AU) < 1e-6)
  anchor = step.anchor

  // 3. Hysteresis: zooming slightly back out between enter and exit thresholds stays in system frame (no thrash!).
  const midSpan = (SYSTEM_FRAME_ENTER_SPAN_KM + SYSTEM_FRAME_EXIT_SPAN_KM) / 2
  step = evaluateFrameTransition(anchor, midSpan, systems, false)
  assert.equal(step.transitioned, false)
  assert.equal(step.anchor.kind, 'system')

  // 4. Zooming past exit threshold returns cleanly to galactic frame with exact position preserved.
  step = evaluateFrameTransition(anchor, SYSTEM_FRAME_EXIT_SPAN_KM * 1.1, systems, false)
  assert.equal(step.transitioned, true)
  assert.equal(step.reason, 'exited-system')
  assert.equal(step.anchor.kind, 'galactic')
  assert.ok(Math.abs(step.anchor.position.offsetKm.x - KM_PER_AU) < 1e-6)

  // 5. Empty interstellar space (10 pc away from every star) never snaps into a star frame.
  const voidAnchor = { kind: 'galactic', position: { anchorParsecs: { x: -10, y: 10, z: 10 }, offsetKm: { x: 0, y: 0, z: 0 } } }
  const voidStep = evaluateFrameTransition(voidAnchor, 0.1, systems, false)
  assert.equal(voidStep.transitioned, false)
  assert.equal(voidStep.anchor.kind, 'galactic')

  // 6. Legacy single-system campaigns remain locked in system frame.
  const legacyAnchor = { kind: 'system', systemId: 'authored/sol', offsetKm: { x: 0, y: 0, z: 0 } }
  const legacyStep = evaluateFrameTransition(legacyAnchor, 50 * KM_PER_PARSEC, systems, true)
  assert.equal(legacyStep.reason, 'locked-single-system')
  assert.equal(legacyStep.anchor.kind, 'system')
})

test('adaptive ruler, data-driven generated-system LOD, and PixiJS deep-zoom orbit clipping stay bounded', () => {
  // Adaptive ruler spans pc / ly / AU / km / m cleanly.
  assert.equal(formatMultiscaleRuler(2 * KM_PER_PARSEC / 100, { interstellarUnit: 'pc' })?.unit, 'pc')
  assert.equal(formatMultiscaleRuler(KM_PER_LIGHT_YEAR / 50)?.unit, 'ly')
  assert.equal(formatMultiscaleRuler(KM_PER_AU / 50)?.unit, 'AU')
  assert.equal(formatMultiscaleRuler(25)?.unit, 'km')
  const metreRuler = formatMultiscaleRuler(0.0001) // 0.1 m/px -> max 14 m -> 10 m bar at 100 px
  assert.equal(metreRuler?.label, '10 m')
  assert.ok(Math.abs(metreRuler.widthPx - 100) < 1e-9)

  // Scale bands across all 5 regimes.
  assert.equal(resolveScaleBand(20 * KM_PER_PARSEC), 'galactic')
  assert.equal(resolveScaleBand(5_000 * KM_PER_AU), 'interstellar-approach')
  assert.equal(resolveScaleBand(2 * KM_PER_AU), 'system')
  assert.equal(resolveScaleBand(500_000), 'planetary')
  assert.equal(resolveScaleBand(2), 'local-tactical')

  // Data-driven LOD works for generated star IDs (no hardcoded 'star-sun').
  const genStarId = 'generated/star-primary-01'
  const genPlanet = { id: 'generated/planet-01', kind: 'planet', parentId: genStarId, radiusKm: 6_371, semiMajorAxisKm: KM_PER_AU }
  const genMoon = { id: 'generated/moon-01', kind: 'moon', parentId: genPlanet.id, radiusKm: 1_737, semiMajorAxisKm: 384_400 }

  // At wide system view (500,000 km/px): planet visible as icon, moon hidden (384,400 / 500,000 = 0.77 px < 18 px).
  const widePlanet = evaluateBodyLod(genPlanet, genStarId, 500_000, null, null)
  const wideMoon = evaluateBodyLod(genMoon, genStarId, 500_000, null, null)
  assert.equal(widePlanet.visible, true)
  assert.equal(widePlanet.renderTrueScale, false)
  assert.equal(wideMoon.visible, false)

  // At planetary vicinity (500 km/px): planet switches to true-scale disc/sphere (12.7 px >= 6 px), moon visible (769 px >= 18 px).
  const nearPlanet = evaluateBodyLod(genPlanet, genStarId, 500, null, null)
  const nearMoon = evaluateBodyLod(genMoon, genStarId, 500, null, null)
  assert.equal(nearPlanet.renderTrueScale, true)
  assert.equal(nearMoon.visible, true)

  // Clip a 1 AU orbit viewed at 1 m/px (raw radius = 1.496e11 px!) and render into a real PixiJS Graphics.
  const width = 1280
  const height = 720
  const kmPerPx = 0.001 // 1 m/px
  const focusKm = { x: KM_PER_AU, y: 0, z: 0 }
  const segments = 720
  const rawOrbit2d = []
  for (let i = 0; i <= segments; i++) {
    const theta = (i / segments) * Math.PI * 2
    const worldKm = { x: KM_PER_AU * Math.cos(theta), y: KM_PER_AU * Math.sin(theta), z: 0 }
    rawOrbit2d.push(projectRelativeKmTo2dCss(subtractVec3(worldKm, focusKm), kmPerPx, width, height))
  }
  const clippedStrips = clipPolylineToViewport(rawOrbit2d, width, height, 64)
  assert.ok(clippedStrips.length >= 1, 'Visible arc of 1 AU orbit should pass through the meter-scale viewport')

  const container = new Container()
  const graphics = new Graphics()
  container.addChild(graphics)
  try {
    for (const strip of clippedStrips) {
      assert.ok(strip.length >= 2)
      for (const pt of strip) {
        assert.ok(pt.x >= -64.001 && pt.x <= width + 64.001, `Clipped vertex X out of bounds: ${pt.x}`)
        assert.ok(pt.y >= -64.001 && pt.y <= height + 64.001, `Clipped vertex Y out of bounds: ${pt.y}`)
      }
      graphics.moveTo(strip[0].x, strip[0].y)
      for (let j = 1; j < strip.length; j++) graphics.lineTo(strip[j].x, strip[j].y)
    }
    graphics.stroke({ color: '#345065', width: 1 })
  } finally {
    container.destroy({ children: true })
  }
})

test('overlapping markers trigger deterministic stack disambiguation at wide zoom and separate at meter zoom', () => {
  const refA = { kind: 'spacecraft', systemId: 'authored/sol', spacecraftId: 'ship-alpha' }
  const refB = { kind: 'spacecraft', systemId: 'authored/sol', spacecraftId: 'ship-beta' }
  const refStation = { kind: 'installation', systemId: 'authored/sol', bodyId: 'planet-earth', installationId: 'station-highport' }
  assert.notEqual(objectRefKey(refA), objectRefKey(refB))

  // Wide zoom: all three fall within 2 px of each other.
  const wideMarkers = [
    { ref: refStation, label: 'Highport', screenX: 640, screenY: 360, depth: 0.5, priority: 2 },
    { ref: refB, label: 'Beta', screenX: 640.5, screenY: 360, depth: 0.5, priority: 3 },
    { ref: refA, label: 'Alpha', screenX: 640.1, screenY: 360, depth: 0.5, priority: 3 },
  ]
  const widePick = pickMarkersAtPoint(wideMarkers, 640, 360)
  assert.equal(widePick.kind, 'ambiguous')
  assert.equal(widePick.candidates.length, 3)
  // Deterministic priority: spacecraft before installation, then canonical key (alpha before beta).
  assert.equal(objectRefKey(widePick.candidates[0].ref), objectRefKey(refA))
  assert.equal(objectRefKey(widePick.candidates[1].ref), objectRefKey(refB))
  assert.equal(objectRefKey(widePick.candidates[2].ref), objectRefKey(refStation))

  const clusters = clusterScreenMarkers(wideMarkers)
  assert.equal(clusters.length, 1)
  assert.equal(clusters[0].members.length, 3)

  // Meter zoom: 5 m separation at 0.1 m/px -> 50 px apart -> distinct single picks and 3 clusters.
  const closeMarkers = [
    { ref: refA, label: 'Alpha', screenX: 640, screenY: 360, depth: 0.5, priority: 3 },
    { ref: refB, label: 'Beta', screenX: 690, screenY: 360, depth: 0.5, priority: 3 },
    { ref: refStation, label: 'Highport', screenX: 540, screenY: 360, depth: 0.5, priority: 2 },
  ]
  const closePickA = pickMarkersAtPoint(closeMarkers, 642, 360)
  const closePickB = pickMarkersAtPoint(closeMarkers, 688, 360)
  assert.equal(closePickA.kind, 'single')
  assert.equal(objectRefKey(closePickA.target.ref), objectRefKey(refA))
  assert.equal(closePickB.kind, 'single')
  assert.equal(objectRefKey(closePickB.target.ref), objectRefKey(refB))
  assert.equal(clusterScreenMarkers(closeMarkers).length, 3)
})

test('measured workstation micro-benchmark: 2,500-system galactic frame + 100-body local frame stay within frame budget', () => {
  // Deterministic synthetic 2,500-system 100-ly region (exceeds local-100ly ~2,000 systems).
  const systems = []
  let seed = 0x12345678
  const nextRand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0
    return seed / 0x100000000
  }
  for (let i = 0; i < 2_500; i++) {
    systems.push({
      ref: { kind: 'system', systemId: `generated/sys-${String(i).padStart(4, '0')}` },
      label: `QS-${i}`,
      anchorParsecs: {
        x: (nextRand() - 0.5) * 62,
        y: (nextRand() - 0.5) * 62,
        z: (nextRand() - 0.5) * 62,
      },
    })
  }

  const cameraOrigin = { anchorParsecs: { x: 0, y: 0, z: 0 }, offsetKm: { x: 0, y: 0, z: 0 } }
  const kmPerPx = (65 * KM_PER_PARSEC) / 1280
  const iterations = 20

  const t0 = performance.now()
  let lastVisibleCount = 0
  let lastClusterCount = 0
  for (let iter = 0; iter < iterations; iter++) {
    const visible = []
    for (const sys of systems) {
      const rel = displacementGalacticKm({ anchorParsecs: sys.anchorParsecs, offsetKm: { x: 0, y: 0, z: 0 } }, cameraOrigin)
      const pt = projectRelativeKmTo2dCss(rel, kmPerPx, 1280, 720)
      if (pt.x >= -24 && pt.x <= 1304 && pt.y >= -24 && pt.y <= 744) {
        visible.push({ ref: sys.ref, label: sys.label, screenX: pt.x, screenY: pt.y, depth: 0, priority: 1 })
      }
    }
    const clusters = clusterScreenMarkers(visible, 10)
    lastVisibleCount = visible.length
    lastClusterCount = clusters.length
  }
  const galacticAvgMs = (performance.now() - t0) / iterations

  // 100-body system projection + float32 floating-origin conversion + LOD pass.
  const bodies = Array.from({ length: 100 }, (_, i) => ({
    id: i === 0 ? 'star-0' : `body-${i}`,
    kind: i === 0 ? 'star' : i <= 12 ? 'planet' : 'moon',
    parentId: i === 0 ? null : i <= 12 ? 'star-0' : `body-${(i % 12) + 1}`,
    radiusKm: i === 0 ? 696_000 : i <= 12 ? 6_000 : 1_200,
    semiMajorAxisKm: i === 0 ? null : i <= 12 ? i * 0.4 * KM_PER_AU : 120_000 * (i % 8 + 1),
    positionKm: { x: i * 1e7, y: -i * 5e6, z: i * 1e5 },
  }))
  const focusKm = bodies[3].positionKm
  const band = selectSceneScaleBand(kmPerPixelToCameraDistanceKm(100, 720, 0.8))

  const t1 = performance.now()
  let lastShownBodies = 0
  for (let iter = 0; iter < 100; iter++) {
    let shown = 0
    for (const b of bodies) {
      const lod = evaluateBodyLod(b, 'star-0', 100, null, 'body-3')
      if (!lod.visible) continue
      toFloatingOriginSceneFloat32(subtractVec3(b.positionKm, focusKm), band.sceneUnitsPerKm)
      shown++
    }
    lastShownBodies = shown
  }
  const systemAvgMs = (performance.now() - t1) / 100

  assert.ok(lastVisibleCount > 0 && lastClusterCount > 0)
  assert.ok(lastShownBodies > 0)
  assert.ok(galacticAvgMs < 50, `2,500-system projection+cluster took ${galacticAvgMs.toFixed(2)} ms`)
  assert.ok(systemAvgMs < 5, `100-body floating-origin LOD pass took ${systemAvgMs.toFixed(3)} ms`)

  console.log(
    `[A2 benchmark] 2,500-system galactic project+cluster: ${galacticAvgMs.toFixed(2)} ms/frame ` +
      `(${lastVisibleCount} in viewport -> ${lastClusterCount} clusters); ` +
      `100-body system LOD+float32 rebase: ${systemAvgMs.toFixed(4)} ms/frame (${lastShownBodies} visible).`,
  )
})

test('B2 camera actions separate Focus vs Track, release Track on pan, and zoom smoothly from galaxy to system', () => {
  const solSystem = {
    systemId: 'authored/sol',
    displayName: 'Sol',
    sectorHint: { x: 0, y: 0, z: 0 },
    anchorParsecs: { x: 0, y: 0, z: 0 },
    isAuthored: true,
    isActive: true,
    knowledgeLevel: 'surveyed',
  }
  const earthRef = { kind: 'body', systemId: 'authored/sol', bodyId: 'planet-earth', bodyKind: 'planet' }
  const activeSystem = {
    systemId: 'authored/sol',
    displayName: 'Sol',
    primaryBodyId: 'star-sun',
    frame: createSolFrameBasis(),
    objects: [
      {
        ref: { kind: 'body', systemId: 'authored/sol', bodyId: 'star-sun', bodyKind: 'star' },
        localId: 'star-sun',
        name: 'Sun',
        kind: 'star',
        parentId: null,
        positionKm: { x: 0, y: 0, z: 0 },
        velocityKmPerSecond: null,
        radiusKm: 696_340,
        orbit: null,
      },
      {
        ref: earthRef,
        localId: 'planet-earth',
        name: 'Earth',
        kind: 'planet',
        parentId: 'star-sun',
        positionKm: { x: KM_PER_AU, y: 0, z: 0 },
        velocityKmPerSecond: { x: 0, y: 29.78, z: 0 },
        radiusKm: 6_371,
        orbit: null,
      },
    ],
    belts: [],
    courses: [],
    elapsedTicks: '0',
    advancing: false,
    knowledgeLevel: 'surveyed',
    isActive: true,
  }

  let cam = createInitialCamera({ lockToSingleSystem: false, viewportMinPx: 720 })
  assert.equal(cam.anchor.kind, 'galactic')
  assert.equal(formatLocationAndScale(cam, null, [solSystem], 720, 'ly').bandLabel, 'Galactic')

  // Zoom continuously into Sol -> enters system frame automatically
  cam = zoomCameraAtPoint(cam, 5e8, 640, 360, 1280, 720, [solSystem], activeSystem)
  assert.equal(cam.anchor.kind, 'system')
  assert.equal(cam.anchor.systemId, 'authored/sol')

  // Focus is one-shot (trackedRef remains null)
  cam = focusObjectCamera(cam, earthRef, [solSystem], activeSystem, 1280, 720, false)
  assert.equal(cam.trackedRef, null)
  assert.equal(cam.anchor.kind, 'system')
  assert.equal(cam.anchor.offsetKm.x, KM_PER_AU)

  // Track sets trackedRef and follows Earth when Earth moves
  cam = focusObjectCamera(cam, earthRef, [solSystem], activeSystem, 1280, 720, true)
  assert.deepEqual(cam.trackedRef, earthRef)
  const movedSystem = {
    ...activeSystem,
    objects: [
      activeSystem.objects[0],
      { ...activeSystem.objects[1], positionKm: { x: KM_PER_AU + 1_000, y: 500, z: 0 } },
    ],
  }
  cam = applyTrackedAnchor(cam, movedSystem)
  assert.equal(cam.anchor.offsetKm.x, KM_PER_AU + 1_000)

  // Panning releases Track cleanly
  cam = panCamera2d(cam, 20, -10)
  assert.equal(cam.trackedRef, null)
})

test('unified shell router preserves legacy deep links and round-trips slash-namespaced GlobalObjectRefs', () => {
  assert.deepEqual(parseRouteUrl('/', ''), { view: 'menu' })
  assert.deepEqual(parseRouteUrl('/', '?body=planet-geography-test'), {
    view: 'legacy-body',
    bodyId: 'planet-geography-test',
  })
  assert.deepEqual(parseRouteUrl('/', '?select=ship-pathfinder'), {
    view: 'campaign-map',
    family: 'legacy',
    campaignId: 'active',
    legacySelectId: 'ship-pathfinder',
  })

  const detailsRoute = {
    view: 'campaign-details',
    family: 'seeded',
    campaignId: '11111111-2222-3333-4444-555555555555',
    target: {
      kind: 'body',
      systemId: 'generated/abcdef0123456789',
      bodyId: 'generated/planet-01',
      bodyKind: 'planet',
      sectorHint: { x: 2, y: -1, z: 3 },
    },
  }
  const url = buildRouteUrl(detailsRoute)
  const parsedUrl = new URL(url, 'http://127.0.0.1')
  assert.deepEqual(parseRouteUrl(parsedUrl.pathname, parsedUrl.search), detailsRoute)

  const engUrl = buildRouteUrl({
    view: 'campaign-engineering',
    family: 'legacy',
    campaignId: 'abc',
    tab: 'ships',
  })
  const parsedEng = new URL(engUrl, 'http://127.0.0.1')
  assert.deepEqual(parseRouteUrl(parsedEng.pathname, parsedEng.search), {
    view: 'campaign-engineering',
    family: 'legacy',
    campaignId: 'abc',
    tab: 'ships',
  })
})

test('procedural planet art derives deterministic Sol presets and data-driven geophysical worlds outside Sol', () => {
  // Sol presets keep Earth/Mars photo textures and Saturn rings
  const earth = buildPlanetArtSpec({
    id: 'planet-earth',
    name: 'Earth',
    kind: 'planet',
    systemId: 'authored/sol',
  })
  assert.equal(earth.photoTextureKey, 'earth')
  assert.equal(earth.archetype, 'wet-terrestrial')

  const saturn = buildPlanetArtSpec({
    id: 'planet-saturn',
    name: 'Saturn',
    kind: 'planet',
    systemId: 'authored/sol',
  })
  assert.equal(saturn.archetype, 'gas-giant')
  assert.ok(saturn.ring !== null && saturn.ring.outerRatio > 1.8)

  // Generated wet terrestrial responds to volatileFraction, surfacePressurePa, and temperature
  const dryWet = buildPlanetArtSpec({
    id: 'body-wet-1',
    name: 'QS-1 A II',
    kind: 'planet',
    systemId: 'generated/001',
    environmentClass: 'WetTerrestrial',
    surfaceTemperatureK: 288,
    surfacePressurePa: 101_325,
    volatileFraction: 0.02,
    coreMassFraction: 0.32,
    hasSolidSurface: true,
  })
  const oceanWorld = buildPlanetArtSpec({
    id: 'body-wet-1',
    name: 'QS-1 A II',
    kind: 'planet',
    systemId: 'generated/001',
    environmentClass: 'WetTerrestrial',
    surfaceTemperatureK: 288,
    surfacePressurePa: 220_000,
    volatileFraction: 0.25,
    coreMassFraction: 0.32,
    hasSolidSurface: true,
  })
  assert.equal(dryWet.archetype, 'wet-terrestrial')
  assert.ok(oceanWorld.oceanLevel > dryWet.oceanLevel, 'Higher volatile fraction raises ocean level')
  assert.ok(oceanWorld.cloudCoverage > dryWet.cloudCoverage, 'Higher surface pressure thickens clouds')
  assert.notEqual(
    planetArtCacheKey({
      id: 'body-wet-1',
      name: 'QS-1 A II',
      kind: 'planet',
      systemId: 'generated/001',
      volatileFraction: 0.02,
    }),
    planetArtCacheKey({
      id: 'body-wet-1',
      name: 'QS-1 A II',
      kind: 'planet',
      systemId: 'generated/001',
      volatileFraction: 0.25,
    }),
  )

  // Scorched world renders emissive volcanic rifts; frozen moon renders ice lineae + craters; small body is irregular
  const lava = buildPlanetArtSpec({
    id: 'body-hot',
    name: 'QS-1 A I',
    kind: 'planet',
    systemId: 'generated/001',
    environmentClass: 'DryTerrestrial',
    surfaceTemperatureK: 1120,
    hasSolidSurface: true,
  })
  assert.equal(lava.archetype, 'volcanic-world')
  assert.equal(lava.fissureEmissive, true)

  const frozenMoon = buildPlanetArtSpec({
    id: 'moon-ice',
    name: 'QS-CAFE8DAB A III Moon 2',
    kind: 'moon',
    systemId: 'generated/cafe8dab',
    environmentClass: 'FrozenWorld',
    surfaceTemperatureK: 118,
    volatileFraction: 0.42,
    radiusKm: 1650,
    hasSolidSurface: true,
  })
  assert.equal(frozenMoon.archetype, 'frozen-world')
  assert.ok(frozenMoon.fissureStrength > 0)
  assert.ok(frozenMoon.craters.length > 0)

  const asteroid = buildPlanetArtSpec({
    id: 'minor-1',
    name: 'QS-1 Rock',
    kind: 'small-body',
    systemId: 'generated/001',
    radiusKm: 25,
  })
  assert.equal(asteroid.archetype, 'irregular-body')

  // Deterministic 3D spherical noise stays bounded in [0, 1]
  const n1 = fbm3d(0.4, -0.5, 0.7, frozenMoon.seed, 4)
  const n2 = fbm3d(0.4, -0.5, 0.7, frozenMoon.seed, 4)
  assert.equal(n1, n2)
  assert.ok(n1 >= 0 && n1 <= 1)

  // 2D star-relative day/night terminator angles point accurately toward the primary star
  const starAtOrigin = { x: 0, y: 0, z: 0 }
  assert.ok(Math.abs(computeStarScreenAngle2d({ x: -100, y: 0 }, starAtOrigin) - 0) < 1e-9)
  assert.ok(Math.abs(computeStarScreenAngle2d({ x: 0, y: 100 }, starAtOrigin) - Math.PI / 2) < 1e-9)
  assert.ok(Math.abs(computeStarScreenAngle2d({ x: 0, y: -100 }, starAtOrigin) + Math.PI / 2) < 1e-9)
  assert.equal(computeStarScreenAngle2d({ x: 0, y: 0 }, starAtOrigin), null)

  // 3D floating-origin star light position stays exact nearby and safely clamped at extreme deep zoom
  const nearLight = computeStarLightScenePosition(starAtOrigin, { x: 150, y: 0, z: 0 }, 1, 10_000)
  assert.equal(nearLight.x, -150)
  const farLight = computeStarLightScenePosition(starAtOrigin, { x: 1e9, y: 0, z: 0 }, 1, 10_000)
  assert.ok(Math.abs(farLight.x + 10_000) < 1e-3 && farLight.y === 0 && farLight.z === 0)

  // Planetary spin advances cleanly over 6 hours (quarter rotation for 24h day) and preserves precision over 100 years
  const s0 = computePlanetSpinRadians('0', 24, 0)
  const s6h = computePlanetSpinRadians(String(6n * 36_000_000_000n), 24, 0)
  assert.ok(Math.abs(s6h - s0 - Math.PI / 2) < 1e-9)
  const s100y = computePlanetSpinRadians(String(36500n * 24n * 36_000_000_000n), 24, 0)
  assert.ok(Math.abs(s100y - s0) < 1e-9)

  // Display spin matches authoritative spin for normal intervals, avoids strobe aliasing on multi-day warp,
  // and lands seamlessly on exact authoritative longitude at fraction=1 (for both prograde and retrograde bodies).
  const ticks5d = String(5n * 24n * 36_000_000_000n)
  const ticks6h = String(6n * 36_000_000_000n)
  const normalDisp = computeDisplayPlanetSpinRadians(ticks6h, 24, 17, {
    blending: true,
    fromTicks: '0',
    toTicks: ticks6h,
    deltaTicks: 6 * 36_000_000_000,
    fraction: 1,
  })
  assert.ok(Math.abs(normalDisp - computePlanetSpinRadians(ticks6h, 24, 17)) < 1e-9)

  // Extreme warp: 5 days on a 24h prograde planet (5 full turns) sweeps 1 full turn cleanly and lands on exact target
  const twoPi = Math.PI * 2
  const warpStart = computeDisplayPlanetSpinRadians('0', 24, 17, {
    blending: true,
    fromTicks: '0',
    toTicks: ticks5d,
    deltaTicks: 5 * 24 * 36_000_000_000,
    fraction: 0,
  })
  const warpMid = computeDisplayPlanetSpinRadians(String(60n * 36_000_000_000n), 24, 17, {
    blending: true,
    fromTicks: '0',
    toTicks: ticks5d,
    deltaTicks: 5 * 24 * 36_000_000_000,
    fraction: 0.5,
  })
  const warpEnd = computeDisplayPlanetSpinRadians(ticks5d, 24, 17, {
    blending: true,
    fromTicks: '0',
    toTicks: ticks5d,
    deltaTicks: 5 * 24 * 36_000_000_000,
    fraction: 1,
  })
  const exact5d = computePlanetSpinRadians(ticks5d, 24, 17)
  assert.ok(warpMid > warpStart, 'Prograde warp display spin should advance positively')
  assert.ok(Math.abs(((warpEnd - exact5d) % twoPi + twoPi) % twoPi) < 1e-9 || Math.abs((((warpEnd - exact5d) % twoPi + twoPi) % twoPi) - twoPi) < 1e-9)

  // Retrograde warp (e.g. Uranus -17.24h over 5 days) sweeps negatively and lands on exact authoritative angle
  const retroEnd = computeDisplayPlanetSpinRadians(ticks5d, -17.24, 99, {
    blending: true,
    fromTicks: '0',
    toTicks: ticks5d,
    deltaTicks: 5 * 24 * 36_000_000_000,
    fraction: 1,
  })
  const retroStart = computePlanetSpinRadians('0', -17.24, 99)
  const retroExact = computePlanetSpinRadians(ticks5d, -17.24, 99)
  assert.ok(retroEnd < retroStart, 'Retrograde warp display spin should advance negatively')
  const retroDiff = (((retroEnd - retroExact) % twoPi) + twoPi) % twoPi
  assert.ok(retroDiff < 1e-9 || Math.abs(retroDiff - twoPi) < 1e-9)

  // Inspector rotation period formatting
  assert.equal(formatRotationPeriod(23.9345, false), '23.9 h')
  assert.equal(formatRotationPeriod(-5832.5, false), '243.0 d (retrograde)')
  assert.equal(formatRotationPeriod(655.7, true), 'Tidally locked')

  // Star spectral lighting tints shift warm for M-class and cool for O-class
  const mTint = starLightTintRgb('M4V')
  const oTint = starLightTintRgb('O5V')
  assert.ok(mTint[0] > mTint[2], 'M-dwarf light should be warmer (R > B)')
  assert.ok(oTint[2] >= oTint[0], 'O-type star light should be cooler (B >= R)')

  // Atmosphere summaries classify Earth, Venus, Mercury, and Pluto accurately
  const earthAtmo = describePlanetAtmosphere({ id: 'planet-earth', name: 'Earth', kind: 'planet', systemId: 'authored/sol' })
  assert.equal(earthAtmo.hasAtmosphere, true)
  assert.ok(earthAtmo.composition?.includes('N2'))
  const venusAtmo = describePlanetAtmosphere({ id: 'planet-venus', name: 'Venus', kind: 'planet', systemId: 'authored/sol' })
  assert.equal(venusAtmo.label, 'Super-dense')
  const mercAtmo = describePlanetAtmosphere({ id: 'planet-mercury', name: 'Mercury', kind: 'planet', systemId: 'authored/sol' })
  assert.equal(mercAtmo.hasAtmosphere, false)
  const pluto = buildPlanetArtSpec({ id: 'dwarfplanet-pluto', name: 'Pluto', kind: 'small-body', systemId: 'authored/sol' })
  assert.equal(pluto.archetype, 'frozen-world')

  // Procedural belt rocks stay deterministically inside [inner, outer] and cull when far away
  const mainBelt = {
    id: 'belt-main',
    kind: 'RockyBelt',
    innerRadiusKm: 2.1 * KM_PER_AU,
    outerRadiusKm: 3.3 * KM_PER_AU,
  }
  const focusInBelt = { x: 2.7 * KM_PER_AU, y: 0, z: 0 }
  const rocksA = sampleVisibleBeltRocks(mainBelt, starAtOrigin, focusInBelt, 0.35 * KM_PER_AU, 120)
  const rocksB = sampleVisibleBeltRocks(mainBelt, starAtOrigin, focusInBelt, 0.35 * KM_PER_AU, 120)
  assert.ok(rocksA.length > 10 && rocksA.length <= 120)
  assert.deepEqual(rocksA, rocksB)
  for (const r of rocksA) {
    const rad = Math.hypot(r.xKm, r.yKm)
    assert.ok(rad >= mainBelt.innerRadiusKm && rad <= mainBelt.outerRadiusKm)
  }
  assert.equal(sampleVisibleBeltRocks(mainBelt, starAtOrigin, { x: 10 * KM_PER_AU, y: 0, z: 0 }, 0.35 * KM_PER_AU, 120).length, 0)

  // Terrain-aligned Reference map biome colors distinguish ocean, wet land, polar ice, and dry desert
  const oceanRgb = referenceImageryCellColor(-2500, 10, 0.6, 'ocean', 0, -2500, { environmentClass: 'WetTerrestrial', surfaceTemperatureK: 288 })
  const landRgb = referenceImageryCellColor(400, 42, 0.6, 'dry', null, null, { environmentClass: 'WetTerrestrial', surfaceTemperatureK: 288 })
  const iceRgb = referenceImageryCellColor(200, 84, 0.6, 'dry', null, null, { environmentClass: 'WetTerrestrial', surfaceTemperatureK: 288 })
  assert.ok(oceanRgb[2] > oceanRgb[0], 'Ocean cell should be blue-dominant')
  assert.ok(landRgb[1] > landRgb[2], 'Temperate land cell should be green-dominant')
  assert.ok(iceRgb[0] > 180 && iceRgb[2] > 190, 'Polar cap cell should be bright icy white')
})

test('3D globe UV orientation puts North Pole at +Z (v=0 for invertY=false) and adaptive orbit arc passes dead-center through Earth', () => {
  const engine = new NullEngine()
  const scene = new Scene(engine)
  scene.useRightHandedSystem = true
  const sphere = MeshBuilder.CreateSphere('globe-check', { diameter: 2, segments: 8 }, scene)
  sphere.bakeTransformIntoVertices(Matrix.RotationX(Math.PI / 2).multiply(Matrix.RotationZ(Math.PI)))
  const pos = sphere.getVerticesData(VertexBuffer.PositionKind)
  const uv = sphere.getVerticesData(VertexBuffer.UVKind)
  let checkedNorth = false
  let checkedSouth = false
  let checkedPrime = false
  let checkedEast = false
  for (let i = 0; i < pos.length / 3; i++) {
    const x = pos[i * 3], y = pos[i * 3 + 1], z = pos[i * 3 + 2]
    const u = uv[i * 2], v = uv[i * 2 + 1]
    if (z > 0.99) {
      assert.ok(Math.abs(v - 0) < 1e-6, `North pole (+Z) must have v=0 for invertY=false, got ${v}`)
      checkedNorth = true
    } else if (z < -0.99) {
      assert.ok(Math.abs(v - 1) < 1e-6, `South pole (-Z) must have v=1 for invertY=false, got ${v}`)
      checkedSouth = true
    } else if (Math.abs(z) < 0.01 && x > 0.99) {
      assert.ok(Math.abs(u - 0.5) < 0.02, `0° Prime Meridian (+X) must map to u=0.5, got ${u}`)
      checkedPrime = true
    } else if (Math.abs(z) < 0.01 && y > 0.99) {
      // +Y is +90°E -> u = 0.75 (unmirrored East longitude)
      assert.ok(Math.abs(u - 0.75) < 0.02, `+90°E (+Y) must map to u=0.75, got ${u}`)
      checkedEast = true
    }
  }
  assert.ok(checkedNorth && checkedSouth && checkedPrime && checkedEast)
  scene.dispose()
  engine.dispose()

  // Earth's real Horizons orbit sampled at Earth-Moon zoom (500 km/px) must pass within < 1 km of Earth
  const earthOrbit = {
    semiMajorAxisKm: 1.497282733911069e8,
    eccentricity: 0.01712334069341918,
    inclinationRadians: (3.158383402171255e-3 * Math.PI) / 180,
    longitudeOfAscendingNodeRadians: (169.6901395169623 * Math.PI) / 180,
    argumentOfPeriapsisRadians: (291.0006461241026 * Math.PI) / 180,
  }
  // Exact point on Earth's orbit at E = 1.2345 rad
  const E = 1.2345
  const bScale = Math.sqrt(1 - earthOrbit.eccentricity ** 2)
  const ox = earthOrbit.semiMajorAxisKm * (Math.cos(E) - earthOrbit.eccentricity)
  const oy = earthOrbit.semiMajorAxisKm * bScale * Math.sin(E)
  const cN = Math.cos(earthOrbit.longitudeOfAscendingNodeRadians), sN = Math.sin(earthOrbit.longitudeOfAscendingNodeRadians)
  const cP = Math.cos(earthOrbit.argumentOfPeriapsisRadians), sP = Math.sin(earthOrbit.argumentOfPeriapsisRadians)
  const cI = Math.cos(earthOrbit.inclinationRadians), sI = Math.sin(earthOrbit.inclinationRadians)
  const u = ox * cP - oy * sP
  const v = ox * sP + oy * cP
  const earthPos = { x: u * cN - v * cI * sN, y: u * sN + v * cI * cN, z: v * sI }

  const arc = sampleOrbitAdaptiveKm(earthOrbit, { x: 0, y: 0, z: 0 }, earthPos, 600_000, 500, true)
  assert.equal(arc.mode, 'arc')
  assert.equal(arc.visible, true)
  assert.ok(arc.points.length >= 160)
  // Minimum point-to-segment distance from earthPos to sampled polyline must be < 1 km (old 128-seg sagitta was 45,060 km!)
  let minDistKm = Infinity
  for (let i = 0; i < arc.points.length - 1; i++) {
    const a = arc.points[i], b = arc.points[i + 1]
    const abx = b.x - a.x, aby = b.y - a.y, abz = b.z - a.z
    const lenSq = abx * abx + aby * aby + abz * abz
    const t = lenSq > 0 ? Math.max(0, Math.min(1, ((earthPos.x - a.x) * abx + (earthPos.y - a.y) * aby + (earthPos.z - a.z) * abz) / lenSq)) : 0
    const dist = Math.hypot(earthPos.x - (a.x + abx * t), earthPos.y - (a.y + aby * t), earthPos.z - (a.z + abz * t))
    if (dist < minDistKm) minDistKm = dist
  }
  assert.ok(minDistKm < 1.0, `Expected < 1 km orbit-line error at Earth-Moon zoom, got ${minDistKm.toFixed(2)} km`)

  // Far-away focus cleanly culls the arc
  const culled = sampleOrbitAdaptiveKm(earthOrbit, { x: 0, y: 0, z: 0 }, { x: 5 * KM_PER_AU, y: 0, z: 0 }, 600_000, 500, true)
  assert.equal(culled.visible, false)
})

test('zoom presets span local-to-galactic scales, respect single-system lock, and transition frames cleanly', () => {
  const fullLy = getZoomPresets({ includeGalactic: true, interstellarUnit: 'ly' })
  const fullPc = getZoomPresets({ includeGalactic: true, interstellarUnit: 'pc' })
  const systemOnly = getZoomPresets({ includeGalactic: false, interstellarUnit: 'ly' })

  assert.ok(fullLy.length > systemOnly.length)
  assert.equal(systemOnly.some((p) => p.group === 'Galactic'), false)
  assert.equal(fullLy.some((p) => p.id === '50ly'), true)
  assert.equal(fullPc.some((p) => p.id === '15pc'), true)
  for (let i = 1; i < fullLy.length; i++) {
    assert.ok(fullLy[i].spanKm > fullLy[i - 1].spanKm, 'Zoom presets must increase strictly in spanKm')
  }

  const planetPreset = fullLy.find((p) => p.id === '50000km')
  assert.ok(planetPreset)
  assert.equal(findMatchingZoomPreset(50_000, fullLy)?.id, '50000km')
  assert.equal(findMatchingZoomPreset(60_000, fullLy), null)
  assert.equal(findMatchingZoomPreset(0, fullLy), null)

  // Jumping to a planet preset preserves system anchor and hits exact viewport span
  const solFrame = createSolFrameBasis()
  const solSystem = {
    systemId: 'authored/sol',
    displayName: 'Sol',
    sectorHint: { x: 0, y: 0, z: 0 },
    anchorParsecs: solFrame.anchorParsecs,
    frame: solFrame,
    primaryBodyId: 'star-sun',
    objects: [],
    belts: [],
  }
  const trackedRef = { kind: 'body', systemId: 'authored/sol', bodyId: 'planet-earth' }
  const inSystem = {
    ...createInitialCamera({ lockToSingleSystem: false, systemId: 'authored/sol', viewportMinPx: 500 }),
    anchor: { kind: 'system', systemId: 'authored/sol', offsetKm: { x: KM_PER_AU, y: 0, z: 0 } },
    trackedRef,
  }
  const snapped = setCameraViewSpan(inSystem, planetPreset.spanKm, 800, 500, [solSystem], solSystem)
  assert.equal(snapped.anchor.kind, 'system')
  assert.ok(Math.abs(snapped.kmPerCssPixel * 500 - 50_000) < 1e-6)
  assert.deepEqual(snapped.trackedRef, trackedRef)

  // Jumping from inside a tracked system out to 50 ly exits to galactic frame and clears trackedRef
  const sectorPreset = fullLy.find((p) => p.id === '50ly')
  assert.ok(sectorPreset)
  const jumpedOut = setCameraViewSpan(snapped, sectorPreset.spanKm, 800, 500, [solSystem], solSystem)
  assert.equal(jumpedOut.anchor.kind, 'galactic')
  assert.equal(jumpedOut.trackedRef, null)
  assert.equal(findMatchingZoomPreset(jumpedOut.kmPerCssPixel * 500, fullLy)?.id, '50ly')

  // Single-system locked campaigns stay inside their system even on wide presets
  const locked = createInitialCamera({ lockToSingleSystem: true, systemId: 'authored/sol', viewportMinPx: 500 })
  const rimPreset = systemOnly.find((p) => p.id === '250au')
  assert.ok(rimPreset)
  const lockedWide = setCameraViewSpan(locked, rimPreset.spanKm, 800, 500, [solSystem], solSystem)
  assert.equal(lockedWide.anchor.kind, 'system')
})
