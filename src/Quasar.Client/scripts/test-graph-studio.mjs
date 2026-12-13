import assert from 'node:assert/strict'
import test from 'node:test'
import {
  applyAssistedLayerLayout,
  canonicalizeUndirectedEdge,
  generateScaleFixture,
  validateGraphDocument,
} from '../src/graph-studio/graphModelUtils.ts'

test('generateScaleFixture produces valid acyclic multilayer graphs at 100, 1,000, and 10,000 nodes', () => {
  for (const count of [100, 1000, 10000]) {
    const fixture = generateScaleFixture(count, 5)
    assert.equal(fixture.graphs[0].nodes.length, count)
    assert.ok(fixture.graphs[0].edges.length >= count * 0.75)
    assert.ok(fixture.presentation.references.length > 0)
    const report = validateGraphDocument(fixture)
    assert.equal(report.hasErrors, false, `Expected 0 errors for ${count}-node fixture: ${JSON.stringify(report.issues.slice(0, 3))}`)
  }
})

test('validateGraphDocument catches cross-layer progression cycles and permits informational cycles', () => {
  const fixture = generateScaleFixture(12, 2)
  const g = fixture.graphs[0]
  const l1Node = g.nodes.find((n) => n.homeLayerId === 'layer-1')
  const l2Node = g.nodes.find((n) => n.homeLayerId === 'layer-2')
  assert.ok(l1Node && l2Node)

  // Add a progression cycle across layers: l1 -> l2 -> l1
  const cyclic = {
    ...fixture,
    graphs: [
      {
        ...g,
        edges: [
          ...g.edges,
          { id: 'e-fwd', sourceNodeId: l1Node.id, targetNodeId: l2Node.id, edgeTypeId: 'requires', description: '' },
          { id: 'e-back', sourceNodeId: l2Node.id, targetNodeId: l1Node.id, edgeTypeId: 'requires', description: '' },
        ],
      },
    ],
  }
  const cycReport = validateGraphDocument(cyclic)
  assert.equal(cycReport.hasErrors, true)
  assert.ok(cycReport.issues.some((i) => i.code === 'progression-cycle'))

  // Informational cycle ('informs' has allowCycles: true, participatesInProgression: false) is allowed
  const infoCyclic = {
    ...fixture,
    graphs: [
      {
        ...g,
        edges: [
          ...g.edges,
          { id: 'i-1', sourceNodeId: l1Node.id, targetNodeId: l2Node.id, edgeTypeId: 'informs', description: '' },
          { id: 'i-2', sourceNodeId: l2Node.id, targetNodeId: l1Node.id, edgeTypeId: 'informs', description: '' },
        ],
      },
    ],
  }
  const infoReport = validateGraphDocument(infoCyclic)
  assert.equal(infoReport.hasErrors, false)
})

test('canonicalizeUndirectedEdge orders endpoints lexicographically and assisted layout eliminates overlaps', () => {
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

  // Collapse all layer-1 nodes to (0,0), then run assisted layout
  const fixture = generateScaleFixture(15, 3)
  const collapsedNodes = { ...fixture.presentation.nodes }
  for (const n of fixture.graphs[0].nodes.filter((x) => x.homeLayerId === 'layer-1')) {
    collapsedNodes[n.id] = { x: 0, y: 0 }
  }
  const laidOut = applyAssistedLayerLayout(
    { ...fixture, presentation: { ...fixture.presentation, nodes: collapsedNodes } },
    fixture.graphs[0].id,
    'layer-1',
  )
  const positions = fixture.graphs[0].nodes
    .filter((x) => x.homeLayerId === 'layer-1')
    .map((n) => `${laidOut.presentation.nodes[n.id].x},${laidOut.presentation.nodes[n.id].y}`)
  assert.equal(new Set(positions).size, positions.length, 'Assisted layout should place every node at a distinct planar coordinate.')
})
