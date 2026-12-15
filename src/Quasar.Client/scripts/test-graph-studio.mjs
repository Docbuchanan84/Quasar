import assert from 'node:assert/strict'
import test from 'node:test'
import {
  boardContainsPlanar,
  boardLocalToWorld,
  computeChildBoardLayout,
  computeNonOverlappingBoardOrigin,
  computeOrthoHalfHeightForBounds,
  detectCoplanarBoardOverlaps,
  detectOutOfBoundsChildBoards,
  findSmallestContainingBoard,
  packLayerBoardsWithoutOverlap,
  pointInBoardWorldRect,
  worldToBoardLocal,
} from '../src/graph-studio/graphCoordinates.ts'
import {
  applyAssistedBoardLayout,
  canonicalizeUndirectedEdge,
  classifyEdgeLocation,
  generateScaleFixture,
  validateGraphDocument,
} from '../src/graph-studio/graphModelUtils.ts'

test('generateScaleFixture produces valid acyclic non-overlapping multi-board graphs at 100, 1,000, and 10,000 nodes', () => {
  for (const count of [100, 1000, 10000]) {
    const fixture = generateScaleFixture(count, 3, 3)
    const g = fixture.graphs[0]
    assert.equal(g.layers.length, 3)
    assert.equal(g.boards.length, 9)
    assert.equal(g.nodes.length, count)
    assert.ok(g.edges.length >= count * 0.7)
    assert.ok(fixture.presentation.references.length > 0)
    assert.equal(detectCoplanarBoardOverlaps(g, fixture.presentation).length, 0)
    const report = validateGraphDocument(fixture)
    assert.equal(report.hasErrors, false, `Expected 0 errors for ${count}-node fixture: ${JSON.stringify(report.issues.slice(0, 3))}`)
  }
})

test('graphCoordinates world/local transforms round-trip accurately on displaced boards at non-default spacingScale', () => {
  const layerPres = { stackIndex: 1, stackZ: 8, color: '#0369a1', visible: true, locked: false }
  const boardPres = { originX: -14.5, originY: 18.25, width: 22, height: 14, color: '#047857', opacity: 0.28, visible: true, locked: false }

  for (const scale of [0.6, 1.0, 1.35, 1.8]) {
    const world = boardLocalToWorld(3.75, -2.5, boardPres, layerPres, scale)
    assert.equal(world.z, 8)
    assert.ok(Math.abs(world.x - (-14.5 + 3.75) * scale) < 1e-6)
    assert.ok(Math.abs(world.y - (18.25 - 2.5) * scale) < 1e-6)

    const back = worldToBoardLocal(world.x, world.y, boardPres, scale)
    assert.equal(back.x, 3.75)
    assert.equal(back.y, -2.5)

    // Point inside displaced board rect stays inside at every spacingScale
    assert.equal(pointInBoardWorldRect(world.x, world.y, boardPres, layerPres, scale), true)
    assert.equal(pointInBoardWorldRect(0, 0, boardPres, layerPres, scale), false)
  }

  // Portrait iPhone aspect ratio (390/844 ≈ 0.462) expands orthoHalfHeight to fit wide sibling board rows
  const portraitHalfH = computeOrthoHalfHeightForBounds(70, 14, 390 / 844)
  const desktopHalfH = computeOrthoHalfHeightForBounds(70, 14, 1440 / 900)
  assert.ok(portraitHalfH > desktopHalfH * 2, 'Portrait ortho fit should widen to keep side-by-side boards visible.')
})

test('non-overlapping board placement, overlap detection, and explicit pack resolve overlaps without changing local node coords', () => {
  const fixture = generateScaleFixture(18, 2, 3)
  const g = fixture.graphs[0]
  const l1 = g.layers[0].id
  const b1 = g.boards.find((b) => b.layerId === l1)
  assert.ok(b1)

  for (const dir of ['right', 'left', 'behind', 'front']) {
    const origin = computeNonOverlappingBoardOrigin(l1, g, fixture.presentation, 22, 14, {
      anchorBoardId: b1.id,
      direction: dir,
    })
    const testDoc = {
      ...fixture,
      graphs: [{ ...g, boards: [...g.boards, { id: 'b-new', layerId: l1, name: 'New', description: '', tags: [] }] }],
      presentation: {
        ...fixture.presentation,
        boards: {
          ...fixture.presentation.boards,
          'b-new': { originX: origin.originX, originY: origin.originY, width: 22, height: 14, color: '#fff', opacity: 0.3, visible: true, locked: false },
        },
      },
    }
    assert.equal(detectCoplanarBoardOverlaps(testDoc.graphs[0], testDoc.presentation).length, 0, `Placement ${dir} should not overlap siblings.`)
  }

  // Force an overlap on layer 1, verify warning, then resolve via packLayerBoardsWithoutOverlap
  const bSiblings = g.boards.filter((b) => b.layerId === l1)
  const overlappedPres = {
    ...fixture.presentation,
    boards: {
      ...fixture.presentation.boards,
      [bSiblings[1].id]: { ...fixture.presentation.boards[bSiblings[0].id] },
    },
  }
  const overlapReport = validateGraphDocument({ ...fixture, presentation: overlappedPres })
  assert.equal(overlapReport.hasErrors, false)
  assert.ok(overlapReport.issues.some((i) => i.severity === 'warning' && i.code === 'board-overlap'))

  const packedBoards = packLayerBoardsWithoutOverlap(l1, g, overlappedPres)
  assert.equal(detectCoplanarBoardOverlaps(g, { boards: packedBoards }).length, 0)
})

test('validateGraphDocument catches progression cycles spanning all 3 edge locations, permits informational cycles, and enforces board-identity scopes', () => {
  const fixture = generateScaleFixture(18, 2, 2)
  const g = fixture.graphs[0]
  const b11 = g.boards[0] // layer 1, board 1
  const b12 = g.boards[1] // layer 1, board 2 (same Z!)
  const b21 = g.boards[2] // layer 2, board 1
  const n11 = g.nodes.find((n) => n.homeBoardId === b11.id)
  const n12 = g.nodes.find((n) => n.homeBoardId === b12.id)
  const n21 = g.nodes.find((n) => n.homeBoardId === b21.id)
  assert.ok(n11 && n12 && n21)

  const eSib = { id: 'e-sib-test', sourceNodeId: n11.id, targetNodeId: n12.id, edgeTypeId: 'requires', description: '' }
  const eElev = { id: 'e-elev-test', sourceNodeId: n12.id, targetNodeId: n21.id, edgeTypeId: 'requires', description: '' }
  const eBack = { id: 'e-back-test', sourceNodeId: n21.id, targetNodeId: n11.id, edgeTypeId: 'requires', description: '' }

  assert.equal(classifyEdgeLocation(g, eSib), 'same-layer-cross-board')
  assert.equal(classifyEdgeLocation(g, eElev), 'cross-layer')

  // Progression cycle spanning sibling-board + cross-layer edges MUST fail
  const cyclic = {
    ...fixture,
    graphs: [{ ...g, edges: [...g.edges, eSib, eElev, eBack] }],
  }
  const cycReport = validateGraphDocument(cyclic)
  assert.equal(cycReport.hasErrors, true)
  assert.ok(cycReport.issues.some((i) => i.code === 'progression-cycle'))

  // Informational cycle across sibling boards + elevations is allowed
  const infoCyclic = {
    ...fixture,
    graphs: [
      {
        ...g,
        edges: [
          ...g.edges,
          { id: 'i-1', sourceNodeId: n11.id, targetNodeId: n12.id, edgeTypeId: 'informs', description: '' },
          { id: 'i-2', sourceNodeId: n12.id, targetNodeId: n21.id, edgeTypeId: 'informs', description: '' },
          { id: 'i-3', sourceNodeId: n21.id, targetNodeId: n11.id, edgeTypeId: 'informs', description: '' },
        ],
      },
    ],
  }
  assert.equal(validateGraphDocument(infoCyclic).hasErrors, false)

  // Cross-board-only ('enables') permits same-elevation sibling boards (same Z) and rejects same-board edges
  const sameElevEnables = {
    ...fixture,
    graphs: [{ ...g, edges: [...g.edges, { id: 'e-sib-enables', sourceNodeId: n11.id, targetNodeId: n12.id, edgeTypeId: 'enables', description: '' }] }],
  }
  assert.equal(validateGraphDocument(sameElevEnables).hasErrors, false)

  const n11Second = g.nodes.find((n) => n.homeBoardId === b11.id && n.id !== n11.id)
  assert.ok(n11Second)
  const localEnables = {
    ...fixture,
    graphs: [{ ...g, edges: [...g.edges, { id: 'e-bad-enables', sourceNodeId: n11.id, targetNodeId: n11Second.id, edgeTypeId: 'enables', description: '' }] }],
  }
  assert.ok(validateGraphDocument(localEnables).issues.some((i) => i.code === 'edge-scope-violation'))
})

test('canonicalizeUndirectedEdge orders endpoints lexicographically and assisted board layout eliminates overlaps without moving sibling boards', () => {
  const edge = canonicalizeUndirectedEdge(
    { id: 'e1', sourceNodeId: 'z-node', targetNodeId: 'a-node', edgeTypeId: 'sub', description: '' },
    {
      id: 'sub',
      name: 'Substitutes',
      description: '',
      directionality: 'undirected',
      scope: 'both',
      participatesInProgression: false,
      allowCycles: true,
      behaviorBinding: { kind: 'informational' },
      defaultStyle: { color: '#fff', lineStyle: 'dashed', thickness: 1, arrowHead: 'none' },
      allowedSourceNodeTypeIds: [],
      allowedTargetNodeTypeIds: [],
      propertyIds: [],
    },
  )
  assert.equal(edge.sourceNodeId, 'a-node')
  assert.equal(edge.targetNodeId, 'z-node')

  const fixture = generateScaleFixture(18, 2, 3)
  const targetBoardId = fixture.graphs[0].boards[0].id
  const siblingBoardId = fixture.graphs[0].boards[1].id
  const siblingBefore = { ...fixture.presentation.boards[siblingBoardId] }

  const collapsedNodes = { ...fixture.presentation.nodes }
  for (const n of fixture.graphs[0].nodes.filter((x) => x.homeBoardId === targetBoardId)) {
    collapsedNodes[n.id] = { x: 0, y: 0 }
  }
  const laidOut = applyAssistedBoardLayout(
    { ...fixture, presentation: { ...fixture.presentation, nodes: collapsedNodes } },
    fixture.graphs[0].id,
    targetBoardId,
  )
  const positions = fixture.graphs[0].nodes
    .filter((x) => x.homeBoardId === targetBoardId)
    .map((n) => `${laidOut.presentation.nodes[n.id].x},${laidOut.presentation.nodes[n.id].y}`)
  assert.equal(new Set(positions).size, positions.length, 'Assisted board layout should place every node at a distinct board-local coordinate.')
  assert.deepEqual(laidOut.presentation.boards[siblingBoardId], siblingBefore, 'Resizing/layouting one board must not move sibling boards.')
})

test('recursive nested boards exempt ancestor overlap, detect smallest container, warn out-of-bounds, and keep subtrees together when packing', () => {
  const doc = generateScaleFixture(6, 1, 2)
  const g = doc.graphs[0]
  const layerId = g.layers[0].id
  const rootA = g.boards[0]
  const rootB = g.boards[1]
  const pA = doc.presentation.boards[rootA.id]

  const childLayout = computeChildBoardLayout(rootA.id, g, doc.presentation)
  const child = { id: 'b-sub', layerId, parentBoardId: rootA.id, name: 'Sub', description: '', tags: [] }
  const grand = { id: 'b-grand', layerId, parentBoardId: 'b-sub', name: 'Grand', description: '', tags: [] }
  const grandPres = {
    originX: childLayout.originX,
    originY: childLayout.originY,
    width: childLayout.width * 0.5,
    height: childLayout.height * 0.5,
    color: '#7c3aed',
    opacity: 0.35,
    visible: true,
    locked: false,
  }
  const nestedDoc = {
    ...doc,
    graphs: [{ ...g, boards: [...g.boards, child, grand] }],
    presentation: {
      ...doc.presentation,
      boards: {
        ...doc.presentation.boards,
        'b-sub': { ...childLayout, color: '#0284c7', opacity: 0.34, visible: true, locked: false },
        'b-grand': grandPres,
      },
    },
  }

  assert.equal(boardContainsPlanar(pA, nestedDoc.presentation.boards['b-sub']), true)
  assert.equal(boardContainsPlanar(pA, pA), false, 'Equal rectangles must not qualify as containment.')
  assert.equal(detectCoplanarBoardOverlaps(nestedDoc.graphs[0], nestedDoc.presentation).length, 0)
  assert.equal(detectOutOfBoundsChildBoards(nestedDoc.graphs[0], nestedDoc.presentation).length, 0)
  assert.equal(findSmallestContainingBoard('b-grand', nestedDoc.graphs[0], nestedDoc.presentation)?.id, 'b-sub')
  assert.equal(validateGraphDocument(nestedDoc).hasErrors, false)

  // Force rootB to overlap rootA, pack layer, and confirm grandchild stays contained inside child & rootA
  const overlapping = {
    ...nestedDoc,
    presentation: {
      ...nestedDoc.presentation,
      boards: { ...nestedDoc.presentation.boards, [rootB.id]: { ...doc.presentation.boards[rootB.id], originX: pA.originX, originY: pA.originY } },
    },
  }
  const packedBoards = packLayerBoardsWithoutOverlap(layerId, overlapping.graphs[0], overlapping.presentation)
  assert.equal(detectCoplanarBoardOverlaps(overlapping.graphs[0], { boards: packedBoards }).length, 0)
  assert.equal(detectOutOfBoundsChildBoards(overlapping.graphs[0], { boards: packedBoards }).length, 0)
})
