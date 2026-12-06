import { memo, useCallback, useId, useMemo, useRef, useState, type PointerEvent } from 'react'
import { formatNumber } from './planetary'
import {
  buildSubsurfaceChartLayout,
  depthToY,
  formatMetres,
  inspectSubsurfaceAtDepth,
  yToDepth,
  type GeologyData,
  type SubsurfaceChartLayout,
} from './subsurfaceChartModel'

function wrapCalloutTitle(title: string, maxChars = 22): string[] {
  if (title.length <= maxChars) return [title]
  const words = title.split(/\s+/)
  const lines: string[] = []
  let current = ''
  for (const word of words) {
    const candidate = current ? `${current} ${word}` : word
    if (candidate.length <= maxChars || !current) {
      current = candidate
    } else {
      lines.push(current)
      current = word
      if (lines.length === 1) break
    }
  }
  if (current) lines.push(current)
  return lines.slice(0, 2)
}

const SubsurfaceStaticLayers = memo(function SubsurfaceStaticLayers({
  layout,
  idPrefix,
}: {
  layout: SubsurfaceChartLayout
  idPrefix: string
}) {
  const {
    plotTop,
    plotHeight,
    geologyLeft,
    geologyWidth,
    enrichmentLeft,
    enrichmentWidth,
    calloutLeft,
    ticks,
    strataBands,
    enrichmentBands,
    callouts,
  } = layout
  const pat = (name: string) => `${idPrefix}-${name}`
  const geologyCenterX = geologyLeft + geologyWidth / 2
  const enrichmentCenterX = enrichmentLeft + enrichmentWidth / 2

  return (
    <>
      <defs>
        <pattern id={pat('regolith')} width="14" height="14" patternUnits="userSpaceOnUse">
          <rect width="14" height="14" fill="#997852" />
          <circle cx="3" cy="4" r="1.1" fill="#c7a980" opacity="0.7" />
          <circle cx="10" cy="3" r="0.9" fill="#6b5136" opacity="0.75" />
          <circle cx="7" cy="9" r="1.2" fill="#d3b78e" opacity="0.65" />
          <circle cx="12" cy="11" r="0.8" fill="#5e452d" opacity="0.7" />
          <circle cx="2" cy="12" r="0.8" fill="#bfa17a" opacity="0.6" />
        </pattern>

        <pattern id={pat('sediment')} width="24" height="14" patternUnits="userSpaceOnUse">
          <rect width="24" height="14" fill="#7c6c52" />
          <path d="M0 4 H24 M0 10 H24" stroke="#9e8b6a" strokeWidth="0.9" opacity="0.45" />
          <circle cx="6" cy="7" r="0.9" fill="#baa580" opacity="0.55" />
          <circle cx="18" cy="12" r="0.8" fill="#564937" opacity="0.6" />
        </pattern>

        <pattern id={pat('silicate')} width="34" height="34" patternUnits="userSpaceOnUse">
          <rect width="34" height="34" fill="#4b5a67" />
          <path
            d="M0 11 L13 5 L27 13 L34 9 M13 5 L17 21 L6 31 M27 13 L23 29 L34 26 M0 27 L6 31 L19 34"
            fill="none"
            stroke="#738798"
            strokeWidth="0.9"
            opacity="0.46"
          />
          <path d="M17 0 V34" stroke="#394652" strokeWidth="1" opacity="0.38" />
        </pattern>

        <pattern id={pat('basalt')} width="28" height="28" patternUnits="userSpaceOnUse">
          <rect width="28" height="28" fill="#3a434e" />
          <path
            d="M7 0 V28 M21 0 V28 M0 9 L7 12 L21 8 L28 11 M0 22 L7 19 L21 24 L28 21"
            fill="none"
            stroke="#5d6b7a"
            strokeWidth="0.9"
            opacity="0.42"
          />
        </pattern>

        <pattern id={pat('ice')} width="24" height="24" patternUnits="userSpaceOnUse">
          <rect width="24" height="24" fill="#6ca3bc" />
          <path
            d="M0 18 L18 0 M6 24 L24 6 M0 6 L6 0"
            fill="none"
            stroke="#bce3f5"
            strokeWidth="1"
            opacity="0.45"
          />
        </pattern>

        <pattern id={pat('generic')} width="18" height="18" patternUnits="userSpaceOnUse">
          <rect width="18" height="18" fill="#505f6c" />
          <path d="M0 18 L18 0" stroke="#758999" strokeWidth="0.8" opacity="0.4" />
        </pattern>

        <pattern id={pat('ore-specks')} width="18" height="20" patternUnits="userSpaceOnUse">
          <circle cx="4" cy="5" r="1.4" fill="#f6d186" opacity="0.85" />
          <circle cx="13" cy="4" r="1" fill="#f7e3b2" opacity="0.7" />
          <circle cx="9" cy="12" r="1.5" fill="#eab55b" opacity="0.85" />
          <circle cx="3" cy="17" r="1" fill="#d9a14e" opacity="0.75" />
          <circle cx="15" cy="16" r="1.2" fill="#f8dfa4" opacity="0.75" />
        </pattern>
      </defs>

      {/* Column headings */}
      <text x={geologyLeft - 8} y="14" textAnchor="end" className="subsurface-col-head">DEPTH</text>
      <text x={geologyCenterX} y="14" textAnchor="middle" className="subsurface-col-head">GEOLOGY</text>
      <text x={enrichmentCenterX} y="14" textAnchor="middle" className="subsurface-col-head">ENRICH.</text>
      <text x={calloutLeft} y="14" textAnchor="start" className="subsurface-col-head">SURVEY INTERPRETATION</text>

      {/* Depth gridlines and axis labels */}
      {ticks.map((tick) => (
        <g key={tick.depthM}>
          <text
            x={geologyLeft - 8}
            y={tick.y + 3.5}
            textAnchor="end"
            className="subsurface-depth-tick"
          >
            {tick.label}
          </text>
          <line
            x1={geologyLeft - 3}
            y1={tick.y}
            x2={enrichmentLeft + enrichmentWidth + 4}
            y2={tick.y}
            className="subsurface-gridline"
          />
        </g>
      ))}

      {/* Geology column background & strata bands */}
      <rect
        x={geologyLeft}
        y={plotTop}
        width={geologyWidth}
        height={plotHeight}
        fill="#151f28"
        rx="2"
      />
      {strataBands.map((band) => (
        <g key={band.id}>
          <rect
            x={geologyLeft}
            y={band.yTop}
            width={geologyWidth}
            height={Math.max(1, band.yBottom - band.yTop)}
            fill={`url(#${pat(band.pattern)})`}
          />
          {band.yTop > plotTop && (
            <line
              x1={geologyLeft}
              y1={band.yTop}
              x2={geologyLeft + geologyWidth}
              y2={band.yTop}
              stroke="#1b2630"
              strokeWidth="1"
            />
          )}
        </g>
      ))}
      <rect
        x={geologyLeft}
        y={plotTop}
        width={geologyWidth}
        height={plotHeight}
        fill="none"
        stroke="#2c4152"
        strokeWidth="1"
        rx="2"
      />

      {/* Enrichment column track & occurrence bands */}
      <rect
        x={enrichmentLeft}
        y={plotTop}
        width={enrichmentWidth}
        height={plotHeight}
        fill="#131c24"
        rx="2"
      />
      {enrichmentBands.map((occ) => {
        const laneW = enrichmentWidth / occ.laneCount
        const x = enrichmentLeft + occ.lane * laneW
        const h = Math.max(2, occ.yBottom - occ.yTop)
        return (
          <g key={occ.id}>
            <rect x={x} y={occ.yTop} width={laneW} height={h} fill={occ.baseColor} />
            <rect x={x} y={occ.yTop} width={laneW} height={h} fill={`url(#${pat('ore-specks')})`} />
            <line x1={x} y1={occ.yTop} x2={x + laneW} y2={occ.yTop} stroke={occ.accentColor} strokeWidth="1.2" />
            {occ.terminatesInView && (
              <line x1={x} y1={occ.yBottom} x2={x + laneW} y2={occ.yBottom} stroke="#6b7f90" strokeWidth="1" />
            )}
          </g>
        )
      })}
      <rect
        x={enrichmentLeft}
        y={plotTop}
        width={enrichmentWidth}
        height={plotHeight}
        fill="none"
        stroke="#273a4a"
        strokeWidth="1"
        rx="2"
      />

      {/* Survey interpretation callouts and elbow leader lines */}
      {callouts.map((callout) => {
        const bendX = enrichmentLeft + enrichmentWidth + 10
        const targetX = calloutLeft - 5
        const titleLines = wrapCalloutTitle(callout.title)
        const strokeClass =
          callout.accent === 'enrichment'
            ? 'subsurface-leader enrichment'
            : 'subsurface-leader'
        const titleClass =
          callout.accent === 'enrichment'
            ? 'subsurface-callout-title enrichment'
            : 'subsurface-callout-title'
        const subtitleY = callout.labelY + (titleLines.length > 1 ? 22 : 12)
        const detailY = subtitleY + 11.5
        return (
          <g key={callout.id}>
            <polyline
              points={`${callout.anchorX},${callout.anchorY} ${bendX},${callout.anchorY} ${targetX},${callout.labelY}`}
              fill="none"
              className={strokeClass}
            />
            <circle cx={callout.anchorX} cy={callout.anchorY} r="1.8" className={callout.accent === 'enrichment' ? 'subsurface-dot enrichment' : 'subsurface-dot'} />
            <text x={calloutLeft} y={callout.labelY} className={titleClass}>
              {titleLines.map((line, idx) => (
                <tspan key={idx} x={calloutLeft} dy={idx === 0 ? 0 : 11.5}>
                  {line}
                </tspan>
              ))}
            </text>
            <text x={calloutLeft} y={subtitleY} className="subsurface-callout-sub">
              {callout.subtitle}
            </text>
            {callout.detail && (
              <text x={calloutLeft} y={detailY} className="subsurface-callout-detail">
                {callout.detail}
              </text>
            )}
          </g>
        )
      })}
    </>
  )
})

export default function SubsurfaceGeologyChart({
  geology,
  coordinatesLabel,
}: {
  geology: GeologyData
  coordinatesLabel?: string
}) {
  const idPrefix = useId().replace(/:/g, '')
  const [showFullDepth, setShowFullDepth] = useState(false)
  const layout = useMemo(
    () => buildSubsurfaceChartLayout(geology, showFullDepth),
    [geology, showFullDepth],
  )

  // Track depth as a fraction of the displayed window so switching points or zoom scale stays smooth.
  const defaultFraction = useMemo(() => {
    const occ = layout.enrichmentBands[0]
    if (occ && layout.displayMaxDepthM > 0) {
      return Math.min(0.85, Math.max(0.15, (occ.topM + (occ.bottomM - occ.topM) * 0.35) / layout.displayMaxDepthM))
    }
    return 0.3
  }, [layout])

  const [depthFraction, setDepthFraction] = useState<number | null>(null)
  const activeFraction = depthFraction ?? defaultFraction
  const inspectDepthM = Math.round(activeFraction * layout.displayMaxDepthM)
  const cursorY = depthToY(inspectDepthM, layout.displayMaxDepthM)
  const inspection = useMemo(
    () => inspectSubsurfaceAtDepth(layout, inspectDepthM),
    [layout, inspectDepthM],
  )

  const svgRef = useRef<SVGSVGElement>(null)
  const draggingRef = useRef(false)

  const updateDepthFromClientY = useCallback(
    (clientY: number) => {
      const svg = svgRef.current
      if (!svg || layout.displayMaxDepthM <= 0) return
      const rect = svg.getBoundingClientRect()
      if (rect.height <= 0) return
      const svgY = ((clientY - rect.top) / rect.height) * layout.height
      const nextDepth = yToDepth(svgY, layout.displayMaxDepthM)
      setDepthFraction(nextDepth / layout.displayMaxDepthM)
    },
    [layout.displayMaxDepthM, layout.height],
  )

  const handlePointerDown = (event: PointerEvent<SVGRectElement>) => {
    draggingRef.current = true
    event.currentTarget.setPointerCapture(event.pointerId)
    updateDepthFromClientY(event.clientY)
  }

  const handlePointerMove = (event: PointerEvent<SVGRectElement>) => {
    if (!draggingRef.current) return
    updateDepthFromClientY(event.clientY)
  }

  const handlePointerUp = () => {
    draggingRef.current = false
  }

  const sliderStep = layout.displayMaxDepthM <= 1000 ? 5 : layout.displayMaxDepthM <= 5000 ? 10 : 25
  const subtitleParts = [
    geology.surfaceUnit?.name,
    geology.depthReference ? `Below ${geology.depthReference.toLowerCase()}` : null,
    coordinatesLabel,
  ].filter(Boolean)

  const hasChartableData = layout.strataBands.length > 0 || layout.enrichmentBands.length > 0

  return (
    <div className="subsurface-card" data-testid="subsurface-geology-chart">
      <div className="subsurface-header">
        <div className="subsurface-title-group">
          <h4 className="subsurface-title">Planetary subsurface inspector</h4>
          {subtitleParts.length > 0 && (
            <p className="subsurface-subtitle">{subtitleParts.join(' · ')}</p>
          )}
        </div>
        <div className="subsurface-badges">
          {layout.evidenceLabel && (
            <span className="subsurface-pill">{layout.evidenceLabel}</span>
          )}
          {layout.canToggleFullDepth && (
            <button
              type="button"
              className="subsurface-depth-toggle"
              onClick={() => setShowFullDepth((prev) => !prev)}
            >
              {showFullDepth ? 'Fit zones' : `Full ${formatMetres(layout.profileMaxDepthM)}`}
            </button>
          )}
        </div>
      </div>

      {hasChartableData ? (
        <>
          <svg
            ref={svgRef}
            className="subsurface-svg"
            viewBox={`0 0 ${layout.width} ${layout.height}`}
            role="img"
            aria-label={`Subsurface geological profile from 0 to ${formatMetres(layout.displayMaxDepthM)}`}
          >
            <SubsurfaceStaticLayers layout={layout} idPrefix={idPrefix} />

            {/* Live inspection depth cursor (lightweight GPU-friendly transform) */}
            <g
              transform={`translate(0, ${cursorY})`}
              className="subsurface-cursor"
              pointerEvents="none"
            >
              <line
                x1={layout.geologyLeft - 4}
                y1="0"
                x2={layout.enrichmentLeft + layout.enrichmentWidth + 6}
                y2="0"
                stroke="#58c7f3"
                strokeWidth="2"
              />
              <circle
                cx={layout.geologyLeft + layout.geologyWidth / 2}
                cy="0"
                r="5"
                fill="#58c7f3"
                stroke="#f2fbff"
                strokeWidth="1.75"
              />
            </g>

            {/* Interactive scrub overlay directly on the chart columns */}
            <rect
              x={layout.geologyLeft - 6}
              y={layout.plotTop}
              width={layout.enrichmentLeft + layout.enrichmentWidth - layout.geologyLeft + 12}
              height={layout.plotHeight}
              fill="transparent"
              className="subsurface-scrub-zone"
              onPointerDown={handlePointerDown}
              onPointerMove={handlePointerMove}
              onPointerUp={handlePointerUp}
              onPointerCancel={handlePointerUp}
            />
          </svg>

          {layout.legend.length > 0 && (
            <div className="subsurface-legend" aria-label="Geological legend">
              {layout.legend.map((item) => (
                <span key={item.id} className="subsurface-legend-item">
                  <span
                    className={`subsurface-swatch ${item.pattern === 'enrichment' ? 'enrichment' : ''}`}
                    style={{ background: item.swatchColor }}
                  />
                  {item.label}
                </span>
              ))}
            </div>
          )}

          <div className="subsurface-inspector-controls">
            <div className="subsurface-depth-row">
              <label htmlFor={`${idPrefix}-depth-slider`} className="subsurface-depth-label">
                Inspection depth
              </label>
              <output htmlFor={`${idPrefix}-depth-slider`} className="subsurface-depth-value">
                {formatMetres(inspectDepthM)}
              </output>
            </div>
            <input
              id={`${idPrefix}-depth-slider`}
              type="range"
              className="subsurface-slider"
              min={0}
              max={layout.displayMaxDepthM}
              step={sliderStep}
              value={inspectDepthM}
              aria-label="Inspection depth in metres"
              onChange={(event) => {
                const next = Number(event.target.value)
                if (Number.isFinite(next) && layout.displayMaxDepthM > 0) {
                  setDepthFraction(next / layout.displayMaxDepthM)
                }
              }}
            />
            <div className="subsurface-live-readout" aria-live="polite">
              {inspection.stratum && (
                <span className="subsurface-readout-chip">
                  <strong>{inspection.stratum.label}</strong>
                  {' · '}
                  {formatNumber(inspection.stratum.densityKgM3, 0)} kg/m³
                </span>
              )}
              {inspection.enrichments.length > 0 ? (
                inspection.enrichments.map((occ) => (
                  <span key={occ.id} className="subsurface-readout-chip enrichment">
                    <strong>{occ.name}</strong>
                    {occ.gradePercent != null && ` · ${occ.gradePercent.toFixed(1)}%`}
                  </span>
                ))
              ) : (
                <span className="subsurface-readout-chip muted">No mineral enrichment at this depth</span>
              )}
            </div>
          </div>
        </>
      ) : (
        <p className="muted" style={{ margin: '0.25rem 0 0', fontSize: '0.82rem' }}>
          No vertical strata profile available at this location.
        </p>
      )}

      {layout.unresolvedOccurrences.length > 0 && (
        <div className="subsurface-notes">
          {layout.unresolvedOccurrences.map((occ, idx) => (
            <div key={idx} className="subsurface-note-item">
              <strong>{occ.name}</strong>
              <span className="muted">
                {' · Depth unresolved'}
                {occ.gradeMassFraction != null && ` · ${formatNumber(occ.gradeMassFraction * 100, 1)}% grade`}
              </span>
              {occ.qualification && <p className="muted">{occ.qualification}</p>}
            </div>
          ))}
        </div>
      )}

      {geology.surfaceUnit?.qualification && (
        <p className="subsurface-footnote muted">
          {geology.surfaceUnit.source ? `${geology.surfaceUnit.source} · ` : ''}
          {geology.surfaceUnit.qualification}
        </p>
      )}
    </div>
  )
}
