export const CURRENT_GRAPH_FORMAT_VERSION = 2

export type GraphEntityTargetKind = 'project' | 'graph' | 'layer' | 'board' | 'node' | 'edge' | 'reference'

export type GraphPropertyValueType =
  | 'text'
  | 'integer'
  | 'decimal'
  | 'boolean'
  | 'enum'
  | 'reference'
  | 'range'
  | 'list'

export type GraphEdgeDirectionality = 'directed' | 'undirected' | 'reciprocal'
export type GraphEdgeScope = 'same-board-only' | 'cross-board-only' | 'both'
export type GraphEdgeLocationKind = 'intra-board' | 'same-layer-cross-board' | 'cross-layer'
export type GraphBehaviorBindingKind = 'informational' | 'supported-csharp' | 'future-unimplemented'
export type GraphValidationSeverity = 'error' | 'warning'

export type JsonValue =
  | string
  | number
  | boolean
  | null
  | JsonValue[]
  | { [key: string]: JsonValue }

export type GraphPackDependency = {
  namespace: string
  minVersion: string
}

export type GraphPackHeader = {
  formatVersion: number
  projectId: string
  name: string
  description: string
  namespace: string
  packVersion: string
  contentRevision: number
  dependencies?: GraphPackDependency[]
  tombstonedIds?: string[]
  metadata?: Record<string, JsonValue> | null
}

export type GraphBehaviorBinding = {
  kind: GraphBehaviorBindingKind
  bindingKey?: string | null
  notes?: string | null
}

export type GraphNodeStyle = {
  color: string
  shape: string
  size: number
}

export type GraphNodeStyleOverride = {
  color?: string | null
  shape?: string | null
  size?: number | null
}

export type GraphEdgeStyle = {
  color: string
  lineStyle: string
  thickness: number
  arrowHead: string
}

export type GraphEdgeStyleOverride = {
  color?: string | null
  lineStyle?: string | null
  thickness?: number | null
  arrowHead?: string | null
}

export type GraphPropertyConstraints = {
  min?: number | null
  max?: number | null
  minLength?: number | null
  maxLength?: number | null
  pattern?: string | null
  allowedValues?: string[]
  listItemType?: GraphPropertyValueType | null
  targetNodeTypeIds?: string[]
}

export type GraphPropertyDefinition = {
  id: string
  name: string
  description: string
  targetKind: GraphEntityTargetKind
  valueType: GraphPropertyValueType
  unit?: string | null
  required: boolean
  defaultValue?: JsonValue
  constraints?: GraphPropertyConstraints | null
}

export type GraphNodeType = {
  id: string
  name: string
  description: string
  defaultStyle: GraphNodeStyle
  propertyIds: string[]
  behaviorBinding?: GraphBehaviorBinding | null
}

export type GraphEdgeType = {
  id: string
  name: string
  description: string
  directionality: GraphEdgeDirectionality
  scope: GraphEdgeScope
  participatesInProgression: boolean
  allowCycles: boolean
  behaviorBinding: GraphBehaviorBinding
  defaultStyle: GraphEdgeStyle
  allowedSourceNodeTypeIds: string[]
  allowedTargetNodeTypeIds: string[]
  propertyIds: string[]
}

export type GraphSchema = {
  nodeTypes: GraphNodeType[]
  edgeTypes: GraphEdgeType[]
  propertyDefinitions: GraphPropertyDefinition[]
}

export type GraphLayer = {
  id: string
  name: string
  description: string
  tags: string[]
  metadata?: Record<string, JsonValue> | null
}

export type GraphBoard = {
  id: string
  layerId: string
  parentBoardId?: string | null
  name: string
  description: string
  tags: string[]
  metadata?: Record<string, JsonValue> | null
}

export type GraphNode = {
  id: string
  homeBoardId: string
  nodeTypeId: string
  name: string
  summary: string
  description: string
  tags: string[]
  sources: string[]
  notes: string
  metadata?: Record<string, JsonValue> | null
}

export type GraphEdge = {
  id: string
  sourceNodeId: string
  targetNodeId: string
  edgeTypeId: string
  label?: string | null
  description: string
  metadata?: Record<string, JsonValue> | null
}

export type GraphDefinition = {
  id: string
  name: string
  description: string
  tags: string[]
  metadata?: Record<string, JsonValue> | null
  layers: GraphLayer[]
  boards: GraphBoard[]
  nodes: GraphNode[]
  edges: GraphEdge[]
}

export type GraphLayerPresentation = {
  stackIndex: number
  stackZ: number
  color: string
  visible: boolean
  locked: boolean
}

export type GraphBoardPresentation = {
  originX: number
  originY: number
  width: number
  height: number
  color: string
  opacity: number
  visible: boolean
  locked: boolean
}

export type GraphNodePresentation = {
  x: number
  y: number
  styleOverride?: GraphNodeStyleOverride | null
}

export type GraphNodeReference = {
  id: string
  graphId: string
  canonicalNodeId: string
  hostBoardId: string
  x: number
  y: number
  styleOverride?: GraphNodeStyleOverride | null
  metadata?: Record<string, JsonValue> | null
}

export type GraphEdgeAnchor = {
  sourceReferenceId?: string | null
  targetReferenceId?: string | null
  styleOverride?: GraphEdgeStyleOverride | null
}

export type GraphSavedView = {
  id: string
  name: string
  graphId: string
  mode: '3d' | '2d'
  isolatedLayerId?: string | null
  isolatedBoardId?: string | null
  cameraTargetX: number
  cameraTargetY: number
  cameraTargetZ: number
  cameraAlpha: number
  cameraBeta: number
  cameraRadius: number
  hiddenLayerIds: string[]
  hiddenBoardIds: string[]
  hiddenEdgeTypeIds: string[]
}

export type GraphPresentation = {
  layers: Record<string, GraphLayerPresentation>
  boards: Record<string, GraphBoardPresentation>
  nodes: Record<string, GraphNodePresentation>
  references: GraphNodeReference[]
  edgeAnchors: Record<string, GraphEdgeAnchor>
  savedViews: GraphSavedView[]
}

export type GraphProjectDocument = {
  pack: GraphPackHeader
  schema: GraphSchema
  graphs: GraphDefinition[]
  presentation: GraphPresentation
  extensions?: Record<string, JsonValue> | null
}

export type GraphValidationIssue = {
  severity: GraphValidationSeverity
  code: string
  message: string
  graphId?: string | null
  entityId?: string | null
  propertyId?: string | null
}

export type GraphValidationReport = {
  issues: GraphValidationIssue[]
  hasErrors: boolean
  hasWarnings: boolean
  isValidForDraft: boolean
  requiresDeveloperReview: boolean
}

export type GraphDeletionImpact = {
  targetKind: string
  targetId: string
  affectedBoardIds: string[]
  affectedNodeIds: string[]
  affectedEdgeIds: string[]
  affectedReferenceIds: string[]
  affectedMetadataOwners: string[]
  affectedSavedViewIds: string[]
  hasImpact: boolean
}

export type GraphSchemaChangeImpact = {
  schemaElementKind: string
  schemaElementId: string
  affectedEntityIds: string[]
  summary: string
  hasImpact: boolean
}

export type GraphProjectSummary = {
  projectId: string
  name: string
  namespace: string
  contentRevision: number
  revisionToken: string
  updatedUtc: string
  layerCount: number
  boardCount: number
  nodeCount: number
  edgeCount: number
  referenceCount: number
  errorCount: number
  warningCount: number
}

export type GraphProjectDetail = {
  document: GraphProjectDocument
  revisionToken: string
  sha256: string
  updatedUtc: string
  validation: GraphValidationReport
  technologyParityAvailable: boolean
  compiledTechnologyCount: number
}

export type GraphRevisionSummary = {
  revisionId: string
  projectId: string
  sequence: number
  label: string
  note: string
  createdUtc: string
  sha256: string
}

export type GraphSemanticDiff = {
  addedLayers: string[]
  removedLayers: string[]
  modifiedLayers: string[]
  addedBoards: string[]
  removedBoards: string[]
  modifiedBoards: string[]
  reparentedBoards: string[]
  movedNodes: string[]
  addedNodes: string[]
  removedNodes: string[]
  modifiedNodes: string[]
  addedEdges: string[]
  removedEdges: string[]
  modifiedEdges: string[]
  addedReferences: string[]
  removedReferences: string[]
  schemaChanges: string[]
  layoutChanges: string[]
  isLayoutOnly: boolean
}

export type GraphRevisionDiffResult = {
  fromRef: string
  toRef: string
  fromSha256: string
  toSha256: string
  fromFormatVersion: number
  toFormatVersion: number
  identical: boolean
  semantic: GraphSemanticDiff
  unifiedJsonDiff: string
}

export type GraphPublishPreviewResponse = {
  projectId: string
  targetPath: string
  proposedBranchName: string
  baseSha: string
  contentSha256: string
  credentialsConfigured: boolean
  repositorySlug: string
  canSubmit: boolean
  developerReviewRequired: boolean
  blockerMessage?: string | null
  validation: GraphValidationReport
  diff: GraphRevisionDiffResult
}

export type GraphPublishJobRecord = {
  jobId: string
  projectId: string
  idempotencyKey: string
  targetPath: string
  branchName: string
  baseSha: string
  contentSha256: string
  prNumber?: number | null
  prUrl?: string | null
  status: string
  ciStatus?: string | null
  developerReviewRequired: boolean
  errorMessage?: string | null
  createdUtc: string
  updatedUtc: string
}

export type StudioSelection =
  | { kind: 'project' }
  | { kind: 'graph'; graphId: string }
  | { kind: 'layer'; graphId: string; layerId: string }
  | { kind: 'board'; graphId: string; boardId: string }
  | { kind: 'node'; graphId: string; nodeId: string }
  | { kind: 'reference'; graphId: string; referenceId: string }
  | { kind: 'edge'; graphId: string; edgeId: string }
  | { kind: 'multi-nodes'; graphId: string; nodeIds: string[] }

export type StudioToolMode = 'select' | 'move' | 'add-node' | 'connect-edge'

export type EdgeVisibilityFilter =
  | 'all'
  | 'intra-board'
  | 'same-layer-cross-board'
  | 'cross-layer'
  | 'cross-board'
  | 'selected'
