import assert from 'node:assert/strict'
import test from 'node:test'
import { referenceCircle, toMapPosition, toTacticalPosition } from '../src/mapCoordinates.ts'
import { mapRuler } from '../src/mapRuler.ts'
import { courseDashPaths, projectedDashCount, visibleCourseSegments } from '../src/courseStrokes.ts'
import { MapMotion } from '../src/mapMotion.ts'
import { tacticalHeadingAngle } from '../src/shipMapMarker.ts'
import {
  clampMap2dPanY,
  computeMap2dFrame,
  computeMap2dMinZoom,
  globeCoordinate,
  globePoint,
  globeRayHit,
  projectCoordinate,
  unprojectCoordinate,
  wrapLongitude,
} from '../src/planets/planetProjection.ts'
import {
  automaticContourStep,
  coastlineSegments,
  contourPolylines,
  contourSegments,
  contourStepNearest,
  contourValues,
  extractTerrainVectors,
  minimumContourStep,
  sampleContourSpline,
  tileBounds,
  visibleTerrainPlan,
} from '../src/planets/terrainTiles.ts'
import {
  buildSubsurfaceChartLayout,
  inspectSubsurfaceAtDepth,
} from '../src/planets/subsurfaceChartModel.ts'
import {
  destinationCoordinate,
  formatEntityTag,
  operationalStateLabel,
  sampleGreatCircleArc,
  splitAntimeridianPolyline,
} from '../src/planets/terrestrialMapGeometry.ts'

test('planetary reference map wraps the seam and keeps the poles canonical', () => {
  assert.equal(wrapLongitude(180), -180)
  assert.equal(wrapLongitude(-540), -180)
  const point = { latitudeDegrees: 35, longitudeDegrees: 172 }
  const projected = projectCoordinate(point)
  assert.deepEqual(unprojectCoordinate(projected.x, projected.y), point)
  assert.deepEqual(unprojectCoordinate(projected.x + 1, projected.y), point)
  assert.deepEqual(unprojectCoordinate(0.25, -0.25), { latitudeDegrees: 90, longitudeDegrees: 0 })
  assert.equal(unprojectCoordinate(0, 0.251), null)
})

test('planetary globe resolves ellipsoid rays to geodetic coordinates', () => {
  const ratio = 0.99664719
  const source = { latitudeDegrees: 55, longitudeDegrees: -179.9 }
  const point = globePoint(source, ratio)
  const hit = globeRayHit({ x: point.x * 3, y: point.y * 3, z: point.z * 3 },
    { x: -point.x, y: -point.y, z: -point.z }, ratio)
  assert.ok(hit)
  assert.ok(Math.abs(hit.distance - 2) < 1e-12)
  const coordinates = globeCoordinate(hit.point, ratio)
  assert.ok(Math.abs(coordinates.latitudeDegrees - source.latitudeDegrees) < 1e-12)
  assert.ok(Math.abs(coordinates.longitudeDegrees - source.longitudeDegrees) < 1e-12)
  assert.deepEqual(globeCoordinate({ x: 0, y: 0, z: ratio }, ratio), { latitudeDegrees: 90, longitudeDegrees: 0 })
  assert.equal(globeRayHit({ x: 3, y: 0, z: 0 }, { x: 1, y: 0, z: 0 }, ratio), null)
})

test('terrain requests use bounded same-level tiles across the antimeridian', () => {
  const seam = visibleTerrainPlan({ bounds: { west: 170, east: 190, north: 20, south: 10 }, fullMapPixels: 1600 }, 6)
  assert.deepEqual(seam.tiles, [{ level: 1, x: 0, y: 0 }, { level: 1, x: 3, y: 0 }])
  assert.equal(tileBounds(seam.tiles[0]).west, -180)
  assert.equal(tileBounds(seam.tiles[1]).east, 180)
  const global = visibleTerrainPlan({ bounds: { west: -180, east: 180, north: 90, south: -90 }, fullMapPixels: 16000 }, 6)
  assert.equal(global.tiles.length, 8)
  assert.ok(global.tiles.every((tile) => tile.level === global.level))
})

test('shared contour edges use identical interpolation and preserve no-data', () => {
  const eastEdge = contourSegments([0, 0, 20, 20], 2, 10).filter((segment) => segment.metres === 10)
    .flatMap((line) => [[line.x1, line.y1], [line.x2, line.y2]]).filter(([x]) => x === 1)
  const westEdge = contourSegments([0, 0, 20, 100], 2, 10).filter((segment) => segment.metres === 10)
    .flatMap((line) => [[line.x1, line.y1], [line.x2, line.y2]]).filter(([x]) => x === 0)
  assert.deepEqual(eastEdge.map(([, y]) => y), [0.5])
  assert.deepEqual(westEdge.map(([, y]) => y), [0.5])
  assert.deepEqual(contourSegments([0, 0, 20, null], 2, 10), [])
  const saddle = contourSegments([20, -10, -10, 20], 2, 10).filter((segment) => segment.metres === 0)
  assert.equal(saddle.length, 2)
  assert.ok(saddle.some((segment) => segment.y1 === 0 && segment.x2 === 1))
})

test('bathymetric lines use water depth and auto spacing respects uncertainty', () => {
  const tile = {
    level: 0, x: 0, y: 0, side: 2, heightsMetres: [100, 2000, 500, 1250],
    bedMetres: [-50, -50, 200, 500], liquidSurfacesMetres: [0, null, 0, 1500],
  }
  assert.deepEqual(contourValues(tile, true), [-50, null, null, -1000])
  assert.equal(automaticContourStep([tile], 130, 100, false), 200)
  assert.equal(automaticContourStep([tile], 130, 200, true), 200)
})

test('2D planetary map fills viewport at default zoom, allows letterbox zoom-out, and wraps horizontally infinitely', () => {
  // Portrait iPhone viewport (360x420): default zoom=1 fills 100% of height (map height = 420, size = 840)
  const portraitDefault = computeMap2dFrame(360, 420, 1, 0, 0)
  assert.equal(portraitDefault.size, 840)
  assert.equal(portraitDefault.size / 2, 420)
  assert.equal(portraitDefault.maxPanY, 0)
  assert.ok(portraitDefault.minZoom < 0.5 && Math.abs(portraitDefault.minZoom - 360 / 840) < 1e-12)

  // Zooming out to minZoom fits full 360° horizontally with top/bottom letterbox bars
  const portraitLetterbox = computeMap2dFrame(360, 420, portraitDefault.minZoom, 0, 0)
  assert.ok(Math.abs(portraitLetterbox.size - 360) < 1e-9)
  assert.equal(portraitLetterbox.size / 2, 180)
  assert.equal(portraitLetterbox.maxPanY, 0)

  // Panning horizontally across ±180° seam wraps smoothly and covers the entire viewport width
  for (const panX of [-0.49, 0, 0.49, 1.25, -2.3]) {
    const frame = computeMap2dFrame(1200, 420, 0.72, panX, 0)
    const leftMost = frame.x + (frame.minCopy - 0.5) * frame.size
    const rightMost = frame.x + (frame.maxCopy + 0.5) * frame.size
    assert.ok(leftMost <= 0, `expected leftMost <= 0 for panX=${panX}, got ${leftMost}`)
    assert.ok(rightMost >= 1200, `expected rightMost >= 1200 for panX=${panX}, got ${rightMost}`)
  }

  // Zoomed in vertically: vertical pan stays bounded so poles never detach into black bars
  const zoomed = computeMap2dFrame(360, 420, 2, 0, 1)
  assert.equal(zoomed.y - zoomed.size / 4, 0)
  assert.equal(clampMap2dPanY(-1, 420, zoomed.size), -zoomed.maxPanY)
  assert.ok(computeMap2dMinZoom(1200, 420) <= 0.72)
})

test('zoom-responsive contour intervals step smoothly into finer detail by default', () => {
  assert.equal(contourStepNearest(14), 10)
  assert.equal(contourStepNearest(15), 20)
  assert.equal(contourStepNearest(31), 20)
  assert.equal(contourStepNearest(32), 50)

  const makeTile = (level, low, high) => ({
    level,
    x: 0,
    y: 0,
    side: 2,
    heightsMetres: [low, (low + high) / 2, (low + high) / 2, high],
  })

  // Simulate progressive zooming in on a terrestrial planet with decreasing visible tile relief
  const stages = [
    [makeTile(0, -4000, 4000), 360],
    [makeTile(0, -3500, 3500), 840],
    [makeTile(1, -2500, 3000), 1680],
    [makeTile(2, -1500, 2500), 3360],
    [makeTile(3, -800, 1800), 6720],
    [makeTile(4, -400, 1200), 13440],
    [makeTile(5, -200, 700), 26880],
  ]
  const intervals = []
  let prev = 0
  for (const [tile, px] of stages) {
    prev = automaticContourStep([tile], null, prev, false, px)
    intervals.push(prev)
  }
  // Should strictly refine as the user zooms in and reach fine intervals (<= 10 m) by deep zoom
  for (let i = 1; i < intervals.length; i++) {
    assert.ok(intervals[i] <= intervals[i - 1], `expected non-increasing contours: ${intervals.join(', ')}`)
  }
  assert.ok(intervals[1] <= 200, `expected default viewport fill contour <= 200 m, got ${intervals[1]}`)
  assert.ok(intervals[intervals.length - 1] <= 10, `expected deep zoom contour <= 10 m, got ${intervals[intervals.length - 1]}`)

  // Minimum contour step unlocks fine manual options when zoomed into moderate local relief
  assert.ok(minimumContourStep([makeTile(4, -400, 1200)], null, false, 13440) <= 5)
  // Uncertainty floor is always respected
  assert.equal(automaticContourStep([makeTile(5, 0, 100)], 50, 0, false, 26880), 50)
})

test('subsurface geology chart auto-fits active zones, resolves callout collisions, and inspects depth accurately', () => {
  const geology = {
    surfaceUnit: { name: 'Silicate crust', materialId: 'silicate-rock', evidence: 'Synthetic' },
    maximumDepthKm: 5,
    depthReference: 'Local ground',
    strata: [
      { materialId: 'regolith', topDepthKm: 0, bottomDepthKm: 0.08, bulkDensityKgPerCubicMetre: 1650 },
      { materialId: 'silicate-rock', topDepthKm: 0.08, bottomDepthKm: 5, bulkDensityKgPerCubicMetre: 2750 },
    ],
    occurrences: [
      {
        name: 'Refractory highland enrichment',
        materialId: 'rare-earth-elements',
        topDepthKm: 0.04,
        bottomDepthKm: 1.8,
        gradeMassFraction: 0.032,
        inPlaceMassKg: null,
        evidence: 'Synthetic',
      },
    ],
  }

  const fitted = buildSubsurfaceChartLayout(geology, false)
  assert.equal(fitted.displayMaxDepthM, 2000)
  assert.equal(fitted.profileMaxDepthM, 5000)
  assert.equal(fitted.canToggleFullDepth, true)
  assert.equal(fitted.evidenceLabel, 'Simulated data')
  assert.equal(fitted.strataBands.length, 2)
  assert.equal(fitted.enrichmentBands.length, 1)
  assert.equal(fitted.enrichmentBands[0].terminatesInView, true)
  // Callouts must be strictly ordered vertically without overlapping
  for (let i = 1; i < fitted.callouts.length; i++) {
    assert.ok(
      fitted.callouts[i].labelY - fitted.callouts[i - 1].labelY >= 30,
      `callouts overlapped: ${fitted.callouts.map((c) => `${c.title}@${c.labelY}`).join(', ')}`,
    )
  }

  const at650 = inspectSubsurfaceAtDepth(fitted, 650)
  assert.equal(at650.stratum?.materialId, 'silicate-rock')
  assert.equal(at650.enrichments.length, 1)
  assert.equal(at650.enrichments[0].name, 'Refractory highland enrichment')

  const at1900 = inspectSubsurfaceAtDepth(fitted, 1900)
  assert.equal(at1900.stratum?.materialId, 'silicate-rock')
  assert.equal(at1900.enrichments.length, 0)

  const full = buildSubsurfaceChartLayout(geology, true)
  assert.equal(full.displayMaxDepthM, 5000)
  assert.equal(full.canToggleFullDepth, false)

  // Unresolved-depth occurrences stay separate and do not invent fake enrichment bands
  const unresolvedLayout = buildSubsurfaceChartLayout({
    ...geology,
    occurrences: [
      {
        name: 'Shallow ice potential',
        materialId: 'water-ice',
        topDepthKm: null,
        bottomDepthKm: null,
        gradeMassFraction: null,
        inPlaceMassKg: null,
        evidence: 'Modelled',
      },
    ],
  })
  assert.equal(unresolvedLayout.enrichmentBands.length, 0)
  assert.equal(unresolvedLayout.unresolvedOccurrences.length, 1)
})

test('2D and 3D renderers agree on canonical tile vertex coordinates and provenance', () => {
  const level = 2
  const rows = 1 << level
  const side = 33
  const totalIntervals = (side - 1) * rows
  const address = { level, x: 5, y: 1 }
  const bounds = tileBounds(address)
  const vertex = (row, column) => {
    const globalY = address.y * (side - 1) + row
    const globalX = (address.x * (side - 1) + column) % (2 * totalIntervals)
    return {
      latitudeDegrees: 90 - (180 * globalY) / totalIntervals,
      longitudeDegrees: (180 * globalX) / totalIntervals - 180,
    }
  }
  const nw = vertex(0, 0)
  const se = vertex(side - 1, side - 1)
  assert.ok(Math.abs(nw.latitudeDegrees - bounds.north) < 1e-12)
  assert.ok(Math.abs(nw.longitudeDegrees - bounds.west) < 1e-12)
  assert.ok(Math.abs(se.latitudeDegrees - bounds.south) < 1e-12)
  assert.ok(Math.abs(se.longitudeDegrees - bounds.east) < 1e-12)

  // Verify 2D projection and 3D globe round-trip agree on interior sample vertices.
  const mid = vertex(16, 16)
  const flat = unprojectCoordinate(projectCoordinate(mid).x, projectCoordinate(mid).y)
  const globe = globeCoordinate(globePoint(mid, 0.99664719), 0.99664719)
  assert.ok(flat && Math.abs(flat.latitudeDegrees - mid.latitudeDegrees) < 1e-12)
  assert.ok(flat && Math.abs(flat.longitudeDegrees - mid.longitudeDegrees) < 1e-12)
  assert.ok(Math.abs(globe.latitudeDegrees - mid.latitudeDegrees) < 1e-12)
  assert.ok(Math.abs(globe.longitudeDegrees - mid.longitudeDegrees) < 1e-12)
})

const mapObject = (id, x, y = 0) => ({
  id, name: id, kind: 'planet', parentId: null, velocityKmPerSecond: null,
  position: Object.freeze({ x, y, z: 0 }),
})

test('map motion blends confirmed samples without changing the world and catches up exactly', () => {
  const motion = new MapMotion()
  const start = mapObject('planet', 0)
  const next = mapObject('planet', 20, 40)
  const following = mapObject('planet', 30, 60)
  motion.sync([start], '0', true, 0)
  motion.sync([next], '10000000', true, 250)
  assert.deepEqual(motion.position(next), start.position)
  assert.equal(motion.step(375), true)
  assert.deepEqual(motion.position(next), { x: 10, y: 20, z: 0 })
  assert.deepEqual(next.position, { x: 20, y: 40, z: 0 })
  motion.sync([following], '20000000', true, 400)
  assert.deepEqual(motion.position(following), { x: 12, y: 24, z: 0 })
  assert.equal(motion.step(550), true)
  assert.equal(motion.position(following), following.position)
  assert.equal(motion.step(551), false)
})

test('map motion snaps when paused, disabled, or resuming after suspended updates', () => {
  const motion = new MapMotion()
  const first = [mapObject('planet', 0)]
  const second = [mapObject('planet', 40)]
  const third = [mapObject('planet', 80)]
  motion.sync(first, '0', true, 0)
  motion.sync(second, '10000000', true, 250)
  assert.equal(motion.moving, true)
  motion.sync(second, '10000000', false, 300)
  assert.equal(motion.step(300), true)
  assert.equal(motion.moving, false)
  assert.equal(motion.position(second[0]), second[0].position)
  motion.sync(second, '10000000', true, 350)
  motion.sync(third, '20000000', true, 500)
  assert.equal(motion.moving, false)
  assert.equal(motion.position(third[0]), third[0].position)
  motion.sync(second, '30000000', true, 2000)
  assert.equal(motion.position(second[0]), second[0].position)
  motion.sync(first, '30000000', false, 2250)
  assert.equal(motion.position(first[0]), first[0].position)
})

test('map motion skips the chord when an interval could hide a fast orbit', () => {
  const motion = new MapMotion()
  const primary = mapObject('planet', 0)
  const satellite = {
    ...mapObject('satellite', 100),
    parentId: primary.id,
    velocityKmPerSecond: { x: 0, y: 10, z: 0 },
  }
  const next = { ...satellite, position: { x: 100, y: 1, z: 0 } }
  motion.sync([primary, satellite], '0', true, 0)
  motion.sync([primary, next], '600000000', true, 250)
  assert.equal(motion.position(next), next.position)
  assert.equal(motion.moving, false)
})

test('a snapped local orbit follows its moving parent between samples', () => {
  const motion = new MapMotion()
  const planet = mapObject('planet', 0)
  const newPlanet = mapObject('planet', 5000)
  const station = { ...mapObject('station', 100), parentId: planet.id, kind: 'station' }
  const newStation = { ...station, position: { x: 4900, y: 0, z: 0 } }
  const moon = { ...mapObject('moon', 1000), parentId: planet.id, kind: 'moon' }
  const newMoon = { ...moon, position: { x: 6000, y: 100, z: 0 } }
  // The catalogue need not list parents before children.
  motion.sync([station, moon, planet], '0', true, 0)
  motion.sync([newStation, newMoon, newPlanet], '600000000', true, 250)
  assert.deepEqual(motion.position(newStation), { x: -100, y: 0, z: 0 })
  assert.equal(motion.step(375), true)
  assert.deepEqual(motion.position(newPlanet), { x: 2500, y: 0, z: 0 })
  assert.deepEqual(motion.position(newStation), { x: 2400, y: 0, z: 0 })
  assert.deepEqual(motion.position(newMoon), { x: 3500, y: 50, z: 0 })
  assert.equal(motion.step(500), true)
  assert.equal(motion.position(newStation), newStation.position)
})

test('map motion smoothly interpolates simulation ticks for planetary rotation and snaps cleanly on pause', () => {
  const motion = new MapMotion()
  const planet = mapObject('planet', 0)
  const sameObjects = [planet]
  const hourTicks = 36_000_000_000n

  motion.sync(sameObjects, '0', true, 1000)
  assert.equal(motion.displayedTicks(), '0')
  assert.equal(motion.timeAdvancing, false)

  // New snapshot 250 ms later advances 2 hours: displayedTicks starts at 0 and blends smoothly
  const nextObjects = [mapObject('planet', 0)]
  motion.sync(nextObjects, (2n * hourTicks).toString(), true, 1250)
  assert.equal(motion.timeAdvancing, true)
  assert.equal(motion.displayedTicks(), '0')
  assert.equal(motion.timeBlendState().blending, true)

  // Re-syncing the SAME array identity on an animation frame must NOT clear the active blend!
  motion.sync(nextObjects, (2n * hourTicks).toString(), true, 1300)
  assert.equal(motion.timeAdvancing, true)

  // Midpoint (125 ms into 250 ms duration) -> 1 hour
  assert.equal(motion.step(1375), true)
  assert.equal(motion.displayedTicks(), hourTicks.toString())
  assert.ok(Math.abs(motion.timeBlendState().fraction - 0.5) < 1e-9)

  // End of blend window -> snaps exactly to 2 hours and stops advancing
  assert.equal(motion.step(1500), true)
  assert.equal(motion.displayedTicks(), (2n * hourTicks).toString())
  assert.equal(motion.timeAdvancing, false)
  assert.equal(motion.step(1516), false)

  // Pausing mid-blend snaps immediately to authoritative ticks
  const thirdObjects = [mapObject('planet', 0)]
  motion.sync(thirdObjects, (4n * hourTicks).toString(), true, 1750)
  assert.equal(motion.timeAdvancing, true)
  motion.sync(thirdObjects, (4n * hourTicks).toString(), false, 1800)
  assert.equal(motion.timeAdvancing, false)
  assert.equal(motion.displayedTicks(), (4n * hourTicks).toString())
})

test('3D course dashes keep their spacing when zoom projects a long route across the viewport', () => {
  assert.equal(projectedDashCount(60, 15), 4)
  assert.equal(projectedDashCount(7680, 15), 512)
  assert.equal(projectedDashCount(24_000, 15), 1600)
  assert.equal(projectedDashCount(300_000_000, 15), null)
})

test('course dashes cross unequal sample lengths without resetting at each sample', () => {
  const segments = visibleCourseSegments([{ x: 0, y: 0 }, { x: 4, y: 0 }, { x: 4, y: 18 }], 100, 100)
  assert.deepEqual(courseDashPaths(segments, 9, 6, 0), [
    [{ x: 0, y: 0 }, { x: 4, y: 0 }, { x: 4, y: 5 }],
    [{ x: 4, y: 11 }, { x: 4, y: 18 }],
  ])
  assert.deepEqual(courseDashPaths(segments, 9, 6, 2)[0][0], { x: 2, y: 0 })
})

test('the dash renderer clips magnified paths while preserving their phase', () => {
  const segments = visibleCourseSegments([{ x: -1_000_000, y: 5 }, { x: 1_000_000, y: 5 }], 100, 50)
  assert.equal(segments.length, 1)
  assert.equal(segments[0].distance, 999_994)
  assert.ok(Math.abs(segments[0].length - 112) < 1e-8)
  const dashes = courseDashPaths(segments, 9, 6, 0)
  assert.ok(dashes.length < 10)
  assert.ok(Math.abs(dashes[0][0].x + 6) < 1e-8)
  assert.deepEqual(visibleCourseSegments([{ x: 0, y: -40 }, { x: 50, y: -40 }], 100, 50), [])
})

test('XY projection agrees with XYZ map units and never changes server coordinates', () => {
  for (const input of [{ x: 1_200_000, y: 400_000, z: 200_000 },
    { x: -2_000_000, y: 1_300_000, z: -600_000 }, { x: 0, y: 0, z: 7000 }]) {
    const position = Object.freeze(input)
    const xyz = toMapPosition(position)
    const xy = toTacticalPosition(position)
    assert.deepEqual(xy, { x: xyz.x, y: -xyz.y })
    assert.ok(Math.abs(xyz.z - position.z / 1_000_000) < 1e-12)
    assert.notEqual(xyz, position)
  }
  assert.deepEqual(toMapPosition({ x: 1_000_000, y: -2_000_000, z: 3_000_000 }), { x: 1, y: -2, z: 3 })
})

test('the tactical arrow points along the projected heading with world Y up', () => {
  const directions = [
    [{ x: 0, y: 1, z: 0 }, [0, -1]],
    [{ x: 1, y: 0, z: 0 }, [1, 0]],
    [{ x: 0, y: -1, z: 0 }, [0, 1]],
    [{ x: -1, y: 0, z: 0 }, [-1, 0]],
    [{ x: 3, y: -4, z: 5 }, [0.6, 0.8]],
  ]
  for (const [heading, [x, y]] of directions) {
    const angle = tacticalHeadingAngle(heading)
    assert.notEqual(angle, null)
    assert.ok(Math.abs(Math.sin(angle) - x) < 1e-12)
    assert.ok(Math.abs(-Math.cos(angle) - y) < 1e-12)
  }
})

test('the tactical marker avoids inventing a heading for end-on or unavailable directions', () => {
  for (const heading of [undefined, null, { x: 0, y: 0, z: 0 }, { x: 0, y: 0, z: -1 },
    { x: 1e-7, y: -1e-7, z: 1 }, { x: NaN, y: 1, z: 0 }]) {
    assert.equal(tacticalHeadingAngle(heading), null)
  }
})

test('both maps use identical inclined reference geometry, including polar and zero cases', () => {
  for (const position of [{ x: 1_200_000, y: 400_000, z: 200_000 }, { x: 0, y: 0, z: 7000 }]) {
    const points = referenceCircle(Object.freeze(position))
    assert.equal(points.length, 97)
    assert.deepEqual(points[0], position)
    const radius = Math.hypot(position.x, position.y, position.z)
    for (const point of points) {
      assert.ok(Math.abs(Math.hypot(point.x, point.y, point.z) - radius) < 1e-8)
      assert.deepEqual(toTacticalPosition(point), { x: toMapPosition(point).x, y: -toMapPosition(point).y })
    }
  }
  assert.deepEqual(referenceCircle({ x: 0, y: 0, z: 0 }), [])
})

test('scale bars fit in the overlay and show the distance represented by their width', () => {
  const au = 149_597_870.7
  for (const [kilometresPerPixel, distance, unit] of [
    [0.001, 100, 'm'],
    [25, 2_000, 'km'],
    [50, 5_000, 'km'],
    [100, 10_000, 'km'],
    [au / 141, 100_000_000, 'km'],
    [au / 140, 1, 'AU'],
    [au / 20, 5, 'AU'],
    [125_000_000, 100, 'AU'],
  ]) {
    const { label, width } = mapRuler(kilometresPerPixel)
    assert.equal(label, `${distance.toLocaleString()} ${unit}`)
    assert.ok(width >= 56 && width <= 140)
    const unitKilometres = unit === 'AU' ? au : unit === 'm' ? 0.001 : 1
    assert.ok(Math.abs(width * kilometresPerPixel / (distance * unitKilometres) - 1) < 1e-12)
  }
  for (const invalidScale of [0, -1, Infinity, NaN]) {
    assert.equal(mapRuler(invalidScale), null)
  }
})

test('vector terrain extraction produces sub-cell coastlines, multi-order rivers, and contour label anchors', () => {
  const tile = {
    level: 1,
    x: 0,
    y: 0,
    side: 3,
    heightsMetres: [
      -200, 100, 600,
      -100, 200, 800,
      50, 400, 1100,
    ],
    hydrologyClasses: [
      'ocean', 'dry', 'dry',
      'ocean', 'dry', 'dry',
      'dry', 'dry', 'dry',
    ],
    liquidSurfacesMetres: [
      0, null, null,
      0, null, null,
      null, null, null,
    ],
    riverLines: [
      [[0.85, 0.85], [0.55, 0.55], [0.22, 0.35]],
      [[0.75, 0.15], [0.55, 0.55]],
    ],
    riverOrders: [4, 1],
    riverWidthsKm: [2.4, 0.45],
  }

  // Open water cells must not produce underwater contours unless Liquid depth (bathymetry) is enabled.
  const openOceanTile = {
    level: 1,
    x: 0,
    y: 0,
    side: 3,
    heightsMetres: [-2000, -1500, -1000, -1800, -1200, -800, -1600, -900, -400],
    bedMetres: [-2000, -1500, -1000, -1800, -1200, -800, -1600, -900, -400],
    hydrologyClasses: Array(9).fill('ocean'),
    liquidSurfacesMetres: Array(9).fill(0),
  }
  assert.deepEqual(contourValues(openOceanTile, false), Array(9).fill(null))
  assert.equal(contourSegments(contourValues(openOceanTile, false), 3, 200).length, 0)
  assert.ok(contourSegments(contourValues(openOceanTile, true), 3, 200).length > 0)

  // A sub-zero averaged oceanic atoll cell surrounded by ocean must not emit a floating 0 m contour ring in open water.
  const subZeroAtollTile = {
    level: 0,
    x: 1,
    y: 0,
    side: 3,
    heightsMetres: [-4000, -3500, -4000, -3500, -150, -3500, -4000, -3500, -4000],
    hydrologyClasses: ['ocean', 'ocean', 'ocean', 'ocean', 'dry', 'ocean', 'ocean', 'ocean', 'ocean'],
    liquidSurfacesMetres: [0, 0, 0, 0, null, 0, 0, 0, 0],
  }
  assert.equal(contourSegments(contourValues(subZeroAtollTile, false), 3, 200).length, 0)

  const coast = coastlineSegments(tile)
  assert.ok(coast.length >= 4 && coast.length % 4 === 0, 'Expected packed coastline segments [x1,y1,x2,y2,...]')
  for (const coord of coast) {
    assert.ok(coord >= 0 && coord <= 1, `Expected normalized coastline coord in [0,1], got ${coord}`)
  }

  const vectors = extractTerrainVectors(
    tile,
    { layer: 'imagery', contours: true, bathymetry: false, intervalMetres: 100 },
    { environmentClass: 'WetTerrestrial', hasStaticPhoto: false },
  )
  assert.equal(vectors.showCoastlines, true)
  assert.equal(vectors.showRivers, true)
  assert.equal(vectors.showContours, true)
  assert.equal(vectors.rivers.length, 2)
  assert.equal(vectors.rivers[0].order, 4)
  assert.equal(vectors.rivers[0].widthKm, 2.4)
  assert.equal(vectors.rivers[1].order, 1)
  assert.equal(vectors.rivers[1].widthKm, 0.45)
  assert.equal(vectors.rivers[0].points.length, 6)
  assert.ok(vectors.majorContours.length > 0, 'Expected major 500 m / 1000 m contour polylines')
  assert.ok(vectors.minorContours.length > 0, 'Expected minor 100 m contour polylines')
  assert.ok(vectors.majorContours.every((p) => p.points.length >= 4 && p.major === true))
  assert.ok(vectors.minorContours.every((p) => p.points.length >= 4 && p.major === false))
  assert.ok(vectors.labels.length >= 1, 'Expected at least one screen-space contour label anchor')
})

test('contour polylines chain smoothly into curves without jagged corners while pinning tile seams', () => {
  // Smooth Gaussian peak centered in a 17x17 tile should produce closed loops whose splines have gentle turning angles.
  const side = 17
  const peakValues = new Array(side * side)
  for (let r = 0; r < side; r++) {
    for (let c = 0; c < side; c++) {
      const dx = (c - 8) / 4.2
      const dy = (r - 8) / 4.2
      peakValues[r * side + c] = 1200 * Math.exp(-(dx * dx + dy * dy))
    }
  }
  const polylines = contourPolylines(peakValues, side, 200)
  const closedLoops = polylines.filter((p) => p.closed)
  assert.ok(closedLoops.length >= 4, `Expected closed contour loops around peak, got ${closedLoops.length}`)
  for (const loop of closedLoops) {
    const curve = sampleContourSpline(loop.points, true, 0.0008)
    const count = curve.length >> 1
    assert.ok(count >= (loop.points.length >> 1) * 2, 'Expected spline sampling to subdivide curved contour loops')
    let maxTurnDegrees = 0
    for (let i = 1; i < count - 1; i++) {
      const vx1 = curve[i * 2] - curve[(i - 1) * 2]
      const vy1 = curve[i * 2 + 1] - curve[(i - 1) * 2 + 1]
      const vx2 = curve[(i + 1) * 2] - curve[i * 2]
      const vy2 = curve[(i + 1) * 2 + 1] - curve[i * 2 + 1]
      const len1 = Math.hypot(vx1, vy1)
      const len2 = Math.hypot(vx2, vy2)
      if (len1 < 1e-6 || len2 < 1e-6) continue
      const cos = Math.max(-1, Math.min(1, (vx1 * vx2 + vy1 * vy2) / (len1 * len2)))
      const deg = (Math.acos(cos) * 180) / Math.PI
      if (deg > maxTurnDegrees) maxTurnDegrees = deg
    }
    assert.ok(maxTurnDegrees < 25, `Expected smooth curved loop without jagged angles, max turn was ${maxTurnDegrees.toFixed(1)}°`)
  }

  // Adjacent tiles sharing a vertical boundary must preserve identical pinned boundary endpoints.
  const leftTile = new Array(9)
  const rightTile = new Array(9)
  for (let r = 0; r < 3; r++) {
    for (let c = 0; c < 3; c++) {
      leftTile[r * 3 + c] = c * 100 + r * 150
      rightTile[r * 3 + c] = (c + 2) * 100 + r * 150
    }
  }
  const leftLines = contourPolylines(leftTile, 3, 250).filter((p) => p.metres === 250)
  const rightLines = contourPolylines(rightTile, 3, 250).filter((p) => p.metres === 250)
  assert.equal(leftLines.length, 1)
  assert.equal(rightLines.length, 1)
  const boundaryY = (poly, targetX) => {
    const pts = poly.points
    if (Math.abs(pts[0] - targetX) < 1e-5) return pts[1]
    if (Math.abs(pts[pts.length - 2] - targetX) < 1e-5) return pts[pts.length - 1]
    return null
  }
  const yLeft = boundaryY(leftLines[0], 1)
  const yRight = boundaryY(rightLines[0], 0)
  assert.ok(yLeft !== null && yRight !== null, 'Expected contour to meet shared tile edge')
  assert.ok(Math.abs(yLeft - yRight) < 1e-6, `Tile seam mismatch: ${yLeft} vs ${yRight}`)
})

test('terrestrial route geometry handles antimeridian crossings, geodesics, and CMO unit tags', () => {
  const arc = sampleGreatCircleArc(
    { latitudeDegrees: 20, longitudeDegrees: 176 },
    { latitudeDegrees: 20, longitudeDegrees: -176 },
    2,
  )
  assert.ok(arc.length >= 4)
  const chunks = splitAntimeridianPolyline(arc)
  assert.equal(chunks.length, 2, 'Expected antimeridian crossing to split into 2 continuous map chunks')
  for (const chunk of chunks) {
    for (let i = 1; i < chunk.length; i++) {
      assert.ok(Math.abs(chunk[i].longitudeDegrees - chunk[i - 1].longitudeDegrees) <= 180)
    }
  }

  const dest = destinationCoordinate({ latitudeDegrees: 0, longitudeDegrees: 0 }, 90, 637.1, 6371)
  assert.ok(Math.abs(dest.latitudeDegrees) < 1e-6)
  assert.ok(Math.abs(dest.longitudeDegrees - (0.1 * 180) / Math.PI) < 0.01)

  const airTag = formatEntityTag({
    id: 'air-1',
    kind: 'atmosphericCraft',
    label: 'Viper-1',
    latitudeDegrees: 0,
    longitudeDegrees: 0,
    heightKm: 6.5,
    headingDegrees: 90,
    dimensions: { lengthMetres: 18, widthMetres: 14, heightMetres: 5 },
    speedKmPerSecond: 0.21,
    bodyFixedState: { positionKm: { x: 6371, y: 0, z: 0 }, velocityKmPerSecond: { x: 0, y: 0, z: 0 } },
    currentSpeedMps: 210,
    operationalState: 'Loitering',
    movement: null,
  })
  assert.ok(airTag.includes('Viper-1'))
  assert.ok(airTag.includes('6.5km'))
  assert.ok(airTag.includes('LOITER'))
  assert.equal(operationalStateLabel('FollowingRoute'), 'On Route')
  assert.equal(operationalStateLabel('EnvironmentalLimit'), 'Env. Limit')
})
