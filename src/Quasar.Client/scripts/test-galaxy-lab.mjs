import assert from 'node:assert/strict'
import test from 'node:test'
import {
  buildScopedGeographyEndpoint,
  filterVisibleSystems,
  formatSystemGlance,
  mapScopedSystemToLabObjects,
  observerHeaders,
} from '../src/galaxy-lab/universeApi.ts'

test('observerHeaders attaches developer header only for omniscient mode', () => {
  assert.deepEqual(observerHeaders('civilization'), {})
  assert.deepEqual(observerHeaders('omniscient'), { 'X-Quasar-Developer-View': '1' })
})

test('buildScopedGeographyEndpoint isolates cache scope by observer authority and system', () => {
  const sys = { systemId: 'generated/abcd1234', sectorX: 1, sectorY: -2, sectorZ: 0 }
  const civ = buildScopedGeographyEndpoint(sys, 'planet-1', 'civilization', 'civ-sol')
  const omni = buildScopedGeographyEndpoint(sys, 'planet-1', 'omniscient', 'civ-sol')

  assert.equal(civ.baseUrl, '/api/universe/system/geography')
  assert.equal(civ.queryParams?.systemId, 'generated/abcd1234')
  assert.equal(civ.queryParams?.bodyId, 'planet-1')
  assert.equal(civ.queryParams?.sectorY, '-2')
  assert.deepEqual(civ.headers, {})
  assert.deepEqual(omni.headers, { 'X-Quasar-Developer-View': '1' })
  assert.notEqual(civ.cacheScope, omni.cacheScope)
})

test('mapScopedSystemToLabObjects converts generated bodies and active spacecraft for 2D/3D renderers', () => {
  const definition = {
    instanceId: 'inst-1',
    systemId: 'generated/abcd1234',
    displayName: 'QS-ABCD1234',
    mode: 'omniscient',
    observerId: 'developer-omniscient',
    knowledgeLevel: 'omniscient',
    isAuthored: false,
    isActive: true,
    sectorX: 0,
    sectorY: 0,
    sectorZ: 0,
    xParsecs: 1.2,
    yParsecs: -0.4,
    zParsecs: 0.7,
    spectralClass: 'G2V',
    stellarMassSolar: 1.0,
    stellarLuminositySolar: 1.0,
    stellarTemperatureK: 5778,
    stellarAgeGyr: 4.5,
    primaryBodyId: 'star-a',
    bodies: [
      {
        localId: 'star-a',
        scopedId: 'generated/abcd1234/star-a',
        name: 'QS-ABCD1234 A',
        kind: 'Star',
        parentId: null,
        radiusKm: 695700,
        gravitationalParameterKm3PerSecond2: 1.327e11,
        semiMajorAxisKm: null,
        eccentricity: null,
        inclinationDegrees: null,
        longitudeOfAscendingNodeDegrees: null,
        argumentOfPeriapsisDegrees: null,
        environmentClass: null,
        massEarth: null,
        equilibriumTemperatureK: null,
        estimatedSurfaceTemperatureK: null,
        surfacePressurePa: null,
        hasSolidSurface: false,
        isSurveyed: true,
      },
      {
        localId: 'planet-1',
        scopedId: 'generated/abcd1234/planet-1',
        name: 'QS-ABCD1234 A I',
        kind: 'Planet',
        parentId: 'star-a',
        radiusKm: 6371,
        gravitationalParameterKm3PerSecond2: 398600,
        semiMajorAxisKm: 1.496e8,
        eccentricity: 0.02,
        inclinationDegrees: 2.5,
        longitudeOfAscendingNodeDegrees: 45,
        argumentOfPeriapsisDegrees: 120,
        environmentClass: 'WetTerrestrial',
        massEarth: 1.0,
        equilibriumTemperatureK: 260,
        estimatedSurfaceTemperatureK: 288,
        surfacePressurePa: 101325,
        hasSolidSurface: true,
        isSurveyed: true,
      },
    ],
    belts: [],
  }
  const snapshot = {
    instanceId: 'inst-1',
    revision: 2,
    systemId: 'generated/abcd1234',
    mode: 'omniscient',
    observerId: 'developer-omniscient',
    knowledgeLevel: 'omniscient',
    isActive: true,
    atTicks: '36000000000',
    bodies: [
      {
        localId: 'star-a',
        name: 'QS-ABCD1234 A',
        kind: 'Star',
        parentId: null,
        radiusKm: 695700,
        xKm: 0,
        yKm: 0,
        zKm: 0,
        vxKmPerSecond: 0,
        vyKmPerSecond: 0,
        vzKmPerSecond: 0,
      },
      {
        localId: 'planet-1',
        name: 'QS-ABCD1234 A I',
        kind: 'Planet',
        parentId: 'star-a',
        radiusKm: 6371,
        xKm: 1.496e8,
        yKm: 0,
        zKm: 0,
        vxKmPerSecond: 0,
        vyKmPerSecond: 29.78,
        vzKmPerSecond: 0,
      },
    ],
    spacecraft: [
      {
        id: 'scout-1',
        xKm: 1.4961e8,
        yKm: 0,
        zKm: 0,
        vxKmPerSecond: 0,
        vyKmPerSecond: 36.1,
        vzKmPerSecond: 0,
      },
    ],
  }

  const objects = mapScopedSystemToLabObjects(definition, snapshot)
  assert.equal(objects.length, 3)
  assert.equal(objects[1].kind, 'planet')
  assert.equal(objects[1].orbit?.semiMajorAxisKm, 1.496e8)
  assert.ok(Math.abs((objects[1].orbit?.longitudeOfAscendingNodeRadians ?? 0) - Math.PI / 4) < 1e-12)
  assert.ok(Math.abs((objects[1].orbit?.argumentOfPeriapsisRadians ?? 0) - (2 * Math.PI) / 3) < 1e-12)
  assert.equal(objects[2].kind, 'spacecraft')
  assert.equal(objects[2].id, 'scout-1')
})

test('filterVisibleSystems filters by wet worlds, planets, and active status', () => {
  const base = {
    xParsecs: 1,
    yParsecs: 0,
    zParsecs: 0,
    sectorX: 0,
    sectorY: 0,
    sectorZ: 0,
    isAuthored: false,
    knowledgeLevel: 'omniscient',
  }
  const systems = [
    { ...base, systemId: 'authored/sol', displayName: 'Sol', isAuthored: true, isActive: true, planetCount: 8, wetWorldCount: 1 },
    { ...base, systemId: 'generated/rocky', displayName: 'QS-ROCKY', isActive: false, planetCount: 3, wetWorldCount: 0 },
    { ...base, systemId: 'generated/empty', displayName: 'QS-EMPTY', isActive: false, planetCount: 0, wetWorldCount: 0 },
    { ...base, systemId: 'generated/detected', displayName: 'QS-DET', isActive: false, knowledgeLevel: 'detected', planetCount: null, wetWorldCount: null },
  ]

  assert.equal(filterVisibleSystems(systems, 'all').length, 4)
  assert.deepEqual(
    filterVisibleSystems(systems, 'wet').map((s) => s.systemId),
    ['authored/sol'],
  )
  assert.deepEqual(
    filterVisibleSystems(systems, 'planets').map((s) => s.systemId),
    ['authored/sol', 'generated/rocky'],
  )
  assert.deepEqual(
    filterVisibleSystems(systems, 'active').map((s) => s.systemId),
    ['authored/sol'],
  )
})

test('formatSystemGlance formats counts, empty systems, and detected redaction', () => {
  const base = {
    systemId: 'generated/1',
    displayName: 'QS-1',
    xParsecs: 1,
    yParsecs: 0,
    zParsecs: 0,
    sectorX: 0,
    sectorY: 0,
    sectorZ: 0,
    isAuthored: false,
    isActive: false,
    knowledgeLevel: 'omniscient',
  }

  assert.equal(formatSystemGlance({ ...base, planetCount: 4, moonCount: 2, beltCount: 1 }), '4 planets · 2 moons · 1 belt')
  assert.equal(formatSystemGlance({ ...base, planetCount: 1, moonCount: 1, beltCount: 2 }), '1 planet · 1 moon · 2 belts')
  assert.equal(formatSystemGlance({ ...base, planetCount: 0, moonCount: 0, beltCount: 1 }), 'No planets · 1 belt')
  assert.equal(formatSystemGlance({ ...base, planetCount: 0, moonCount: 0, beltCount: 0 }), 'No planets')
  assert.equal(
    formatSystemGlance({ ...base, knowledgeLevel: 'detected', planetCount: null }),
    'Star detected · unsurveyed',
  )
  assert.equal(formatSystemGlance(base), 'Summary unavailable')
})
