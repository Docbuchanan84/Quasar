import { useEffect, useState } from 'react'
import { getPlanetArtDataUrl, subscribePlanetArtTextures } from '../planets/planetArtCanvas.ts'
import { hashPlanetSeed, type PlanetArtInput } from '../planets/planetArtModel.ts'

export type ObjectPreviewKind =
  | 'system'
  | 'star'
  | 'planet'
  | 'moon'
  | 'small-body'
  | 'belt'
  | 'spacecraft'
  | 'station'

export type ObjectPreviewProps = {
  readonly id: string
  readonly name: string
  readonly kind: ObjectPreviewKind
  readonly environmentClass?: string | null
  readonly spectralClass?: string | null
  readonly planetArt?: PlanetArtInput
  readonly includeAtmosphere?: boolean
  readonly spacecraftDrive?: 'torch' | 'sail' | 'electric' | 'generic'
  readonly thrusting?: boolean
  readonly subtitle?: string | null
}

function starPalette(spectralClass?: string | null): { core: string; mid: string; glow: string } {
  const letter = (spectralClass ?? 'G').trim().charAt(0).toUpperCase()
  switch (letter) {
    case 'O':
    case 'B':
      return { core: '#eef6ff', mid: '#8cc4ff', glow: '#3b84f0' }
    case 'A':
      return { core: '#f6fbff', mid: '#cde4ff', glow: '#78b0f0' }
    case 'F':
      return { core: '#fffdf2', mid: '#f7e9b5', glow: '#d4b464' }
    case 'K':
      return { core: '#fff1d9', mid: '#f2b166', glow: '#c96b2c' }
    case 'M':
      return { core: '#ffe2cc', mid: '#e87a4e', glow: '#a93923' }
    default:
      return { core: '#fffbe6', mid: '#f5d26b', glow: '#d99626' }
  }
}

export default function ObjectPreviewCard({
  id,
  name,
  kind,
  environmentClass,
  spectralClass,
  planetArt,
  includeAtmosphere = true,
  spacecraftDrive = 'generic',
  thrusting = false,
  subtitle,
}: ObjectPreviewProps) {
  const [textureRevision, setTextureRevision] = useState(0)

  useEffect(() => {
    return subscribePlanetArtTextures(() => {
      setTextureRevision((rev) => rev + 1)
    })
  }, [])

  const seed = hashPlanetSeed(`${id}:${name}`)
  const gradId = `prev-${seed.toString(36)}`

  const isCelestialArt = kind === 'planet' || kind === 'moon' || kind === 'small-body' || kind === 'star'
  const effectiveArt: PlanetArtInput | null = isCelestialArt
    ? (planetArt ?? {
        id,
        name,
        kind,
        environmentClass,
        spectralClass,
      })
    : null
  // Reference textureRevision so React re-reads the cached PNG once async Earth/Mars webp decodes
  const artDataUrl = effectiveArt && textureRevision >= 0 ? getPlanetArtDataUrl(effectiveArt, includeAtmosphere) : null

  return (
    <div className="inspector-preview-card" aria-label={`Visual preview of ${name}`}>
      <div className="inspector-preview-visual" aria-hidden="true">
        {artDataUrl ? (
          <img
            src={artDataUrl}
            alt=""
            className="inspector-preview-art"
            width={64}
            height={64}
          />
        ) : kind === 'system' || kind === 'star' ? (
          (() => {
            const pal = starPalette(spectralClass)
            return (
              <svg viewBox="0 0 80 80" width="64" height="64">
                <defs>
                  <radialGradient id={`${gradId}-glow`} cx="50%" cy="50%" r="50%">
                    <stop offset="0%" stopColor={pal.core} stopOpacity="1" />
                    <stop offset="42%" stopColor={pal.mid} stopOpacity="0.92" />
                    <stop offset="72%" stopColor={pal.glow} stopOpacity="0.32" />
                    <stop offset="100%" stopColor={pal.glow} stopOpacity="0" />
                  </radialGradient>
                </defs>
                {kind === 'system' && (
                  <g fill="none" stroke="#39607c" strokeWidth="0.9" opacity="0.7">
                    <ellipse cx="40" cy="40" rx="34" ry="15" transform="rotate(-18 40 40)" />
                    <ellipse cx="40" cy="40" rx="23" ry="10" transform="rotate(-18 40 40)" />
                  </g>
                )}
                <circle cx="40" cy="40" r="34" fill={`url(#${gradId}-glow)`} />
                <circle cx="40" cy="40" r={kind === 'system' ? 11 : 17} fill={pal.core} />
              </svg>
            )
          })()
        ) : kind === 'belt' ? (
          <svg viewBox="0 0 80 80" width="64" height="64">
            <g transform="rotate(-20 40 40)">
              <ellipse cx="40" cy="40" rx="34" ry="16" fill="none" stroke="#3f627a" strokeWidth="5" strokeDasharray="2 3" opacity="0.55" />
              <ellipse cx="40" cy="40" rx="28" ry="12" fill="none" stroke="#6f93ad" strokeWidth="1.2" strokeDasharray="3 4" />
              {[0, 1, 2, 3, 4, 5, 6, 7].map((i) => {
                const a = (i / 8) * Math.PI * 2 + (seed % 7) * 0.2
                const rx = 28 + ((seed + i * 17) % 7)
                const ry = rx * 0.44
                return (
                  <circle
                    key={i}
                    cx={40 + Math.cos(a) * rx}
                    cy={40 + Math.sin(a) * ry}
                    r={1.3 + (i % 2) * 0.7}
                    fill="#b8d0e0"
                  />
                )
              })}
            </g>
          </svg>
        ) : kind === 'spacecraft' ? (
          <svg viewBox="0 0 80 80" width="64" height="64">
            <defs>
              <linearGradient id={`${gradId}-hull`} x1="0%" y1="0%" x2="100%" y2="100%">
                <stop offset="0%" stopColor="#d7edf9" />
                <stop offset="100%" stopColor="#658aa3" />
              </linearGradient>
              <linearGradient id={`${gradId}-plume`} x1="100%" y1="50%" x2="0%" y2="50%">
                <stop offset="0%" stopColor={spacecraftDrive === 'electric' ? '#70e8ff' : '#ffd880'} stopOpacity="0.95" />
                <stop offset="100%" stopColor="#69e2f4" stopOpacity="0" />
              </linearGradient>
            </defs>
            {spacecraftDrive === 'sail' ? (
              <g>
                <polygon points="40,9 69,40 40,71 11,40" fill="rgba(242, 206, 152, 0.28)" stroke="#f2c480" strokeWidth="1.5" />
                <line x1="40" y1="9" x2="40" y2="71" stroke="#c8dceb" strokeWidth="1" />
                <line x1="11" y1="40" x2="69" y2="40" stroke="#c8dceb" strokeWidth="1" />
                <circle cx="40" cy="40" r="5" fill={`url(#${gradId}-hull)`} stroke="#87e4bd" strokeWidth="1.2" />
              </g>
            ) : spacecraftDrive === 'electric' ? (
              <g>
                {thrusting && <polygon points="18,40 4,34 4,46" fill={`url(#${gradId}-plume)`} />}
                <rect x="24" y="21" width="18" height="7" rx="1" fill="#2a5775" stroke="#68b6d9" strokeWidth="1" />
                <rect x="24" y="52" width="18" height="7" rx="1" fill="#2a5775" stroke="#68b6d9" strokeWidth="1" />
                <line x1="33" y1="28" x2="33" y2="52" stroke="#8eb4cc" strokeWidth="1.5" />
                <rect x="19" y="36" width="38" height="8" rx="2" fill={`url(#${gradId}-hull)`} />
                <polygon points="57,36 69,40 57,44" fill="#87e4bd" />
                <rect x="16" y="35" width="4" height="10" rx="1" fill="#5ce1ff" />
              </g>
            ) : (
              <g>
                {thrusting && <polygon points="20,40 3,32 3,48" fill={`url(#${gradId}-plume)`} />}
                <polygon points="22,35 16,32 16,48 22,45" fill="#d9a85c" />
                <rect x="22" y="35" width="34" height="10" rx="2" fill={`url(#${gradId}-hull)`} />
                <polygon points="34,35 44,21 50,21 43,35" fill="#244c68" stroke="#67a8cc" strokeWidth="1" />
                <polygon points="34,45 44,59 50,59 43,45" fill="#244c68" stroke="#67a8cc" strokeWidth="1" />
                <polygon points="56,35 71,40 56,45" fill="#87e4bd" />
                <circle cx="48" cy="40" r="2.2" fill="#0b1d2b" />
              </g>
            )}
          </svg>
        ) : (
          <svg viewBox="0 0 80 80" width="64" height="64">
            <circle cx="40" cy="40" r="22" fill="none" stroke="#9ac2dc" strokeWidth="4" />
            <line x1="18" y1="40" x2="62" y2="40" stroke="#6b94ad" strokeWidth="2.5" />
            <line x1="40" y1="18" x2="40" y2="62" stroke="#6b94ad" strokeWidth="2.5" />
            <circle cx="40" cy="40" r="6" fill="#e99dcd" />
          </svg>
        )}
      </div>
      <div className="inspector-preview-meta">
        <span className="inspector-preview-title">{name}</span>
        {subtitle && <span className="inspector-preview-sub">{subtitle}</span>}
      </div>
    </div>
  )
}
