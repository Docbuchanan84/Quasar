import earthTexture from '../planets/textures/earth.webp'
import marsTexture from '../planets/textures/mars.webp'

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
  readonly spacecraftDrive?: 'torch' | 'sail' | 'electric' | 'generic'
  readonly thrusting?: boolean
  readonly subtitle?: string | null
}

function hashSeed(text: string): number {
  let h = 2166136261
  for (let i = 0; i < text.length; i++) {
    h ^= text.charCodeAt(i)
    h = Math.imul(h, 16777619)
  }
  return h >>> 0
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

function bodyPalette(id: string, kind: ObjectPreviewKind, environmentClass?: string | null) {
  const env = (environmentClass ?? '').toLowerCase()
  const lowerId = id.toLowerCase()
  if (env.includes('wet') || lowerId === 'planet-earth') {
    return {
      variant: 'wet' as const,
      base: '#1c5385',
      accent: '#3d8a5c',
      accent2: '#7a9e68',
      rim: '#7ad3f8',
    }
  }
  if (env.includes('frozen') || lowerId === 'moon-europa' || lowerId === 'moon-enceladus') {
    return {
      variant: 'frozen' as const,
      base: '#9ec4d9',
      accent: '#d6ebf5',
      accent2: '#6b94ad',
      rim: '#c7f0ff',
    }
  }
  if (env.includes('icegiant') || lowerId === 'planet-uranus' || lowerId === 'planet-neptune') {
    return {
      variant: 'banded' as const,
      base: '#4b98b8',
      accent: '#7bc7df',
      accent2: '#2e6c8c',
      rim: '#9be7ff',
      ringed: false,
    }
  }
  if (
    env.includes('gasgiant') ||
    env.includes('subneptune') ||
    lowerId === 'planet-jupiter' ||
    lowerId === 'planet-saturn'
  ) {
    return {
      variant: 'banded' as const,
      base: '#b88f65',
      accent: '#e2c79d',
      accent2: '#8a5d3b',
      rim: '#f0d8b0',
      ringed: lowerId === 'planet-saturn' || hashSeed(id) % 3 === 0,
    }
  }
  if (env.includes('dry') || lowerId === 'planet-mars' || lowerId === 'planet-venus') {
    return {
      variant: 'dry' as const,
      base: lowerId === 'planet-venus' ? '#c9a468' : '#b86342',
      accent: lowerId === 'planet-venus' ? '#e8d09e' : '#d88c63',
      accent2: lowerId === 'planet-venus' ? '#8f6c3d' : '#7b3c25',
      rim: '#f2b891',
    }
  }
  return {
    variant: kind === 'moon' || kind === 'small-body' ? ('cratered' as const) : ('dry' as const),
    base: '#6f7985',
    accent: '#97a1ad',
    accent2: '#4a525c',
    rim: '#a6b6c4',
  }
}

export default function ObjectPreviewCard({
  id,
  name,
  kind,
  environmentClass,
  spectralClass,
  spacecraftDrive = 'generic',
  thrusting = false,
  subtitle,
}: ObjectPreviewProps) {
  const seed = hashSeed(`${id}:${name}`)
  const gradId = `prev-${seed.toString(36)}`

  const lowerId = id.toLowerCase()
  const authoredTexture =
    lowerId === 'planet-earth' ? earthTexture : lowerId === 'planet-mars' ? marsTexture : null

  return (
    <div className="inspector-preview-card" aria-label={`Visual preview of ${name}`}>
      <div className="inspector-preview-visual" aria-hidden="true">
        {authoredTexture && kind === 'planet' ? (
          <div className="inspector-preview-photo">
            <img src={authoredTexture} alt="" />
            <div className="inspector-preview-photo-shade" />
          </div>
        ) : kind === 'star' || kind === 'system' ? (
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
        ) : kind === 'station' ? (
          <svg viewBox="0 0 80 80" width="64" height="64">
            <circle cx="40" cy="40" r="22" fill="none" stroke="#9ac2dc" strokeWidth="4" />
            <line x1="18" y1="40" x2="62" y2="40" stroke="#6b94ad" strokeWidth="2.5" />
            <line x1="40" y1="18" x2="40" y2="62" stroke="#6b94ad" strokeWidth="2.5" />
            <circle cx="40" cy="40" r="6" fill="#e99dcd" />
          </svg>
        ) : (
          (() => {
            const pal = bodyPalette(id, kind, environmentClass)
            const shiftX = ((seed % 11) - 5) * 2
            const shiftY = (((seed >> 4) % 9) - 4) * 2
            return (
              <svg viewBox="0 0 80 80" width="64" height="64">
                <defs>
                  <clipPath id={`${gradId}-clip`}>
                    <circle cx="40" cy="40" r="26" />
                  </clipPath>
                  <radialGradient id={`${gradId}-shade`} cx="32%" cy="30%" r="72%">
                    <stop offset="0%" stopColor="#ffffff" stopOpacity="0.22" />
                    <stop offset="52%" stopColor="#000000" stopOpacity="0" />
                    <stop offset="100%" stopColor="#02080e" stopOpacity="0.72" />
                  </radialGradient>
                </defs>
                {'ringed' in pal && pal.ringed && (
                  <ellipse
                    cx="40"
                    cy="40"
                    rx="37"
                    ry="11"
                    fill="none"
                    stroke="#d8c39a"
                    strokeWidth="4.5"
                    opacity="0.58"
                    transform="rotate(-22 40 40)"
                  />
                )}
                <circle cx="40" cy="40" r="27.2" fill="none" stroke={pal.rim} strokeWidth="1.2" opacity="0.45" />
                <g clipPath={`url(#${gradId}-clip)`}>
                  <circle cx="40" cy="40" r="26" fill={pal.base} />
                  {pal.variant === 'wet' && (
                    <>
                      <ellipse cx={30 + shiftX} cy={31 + shiftY} rx="14" ry="9" fill={pal.accent} opacity="0.88" />
                      <ellipse cx={50 - shiftX * 0.6} cy={47 - shiftY * 0.5} rx="12" ry="8" fill={pal.accent2} opacity="0.82" />
                      <ellipse cx={36 - shiftX * 0.5} cy={22} rx="11" ry="4" fill="#d9f0ff" opacity="0.32" />
                      <ellipse cx={46 + shiftX * 0.4} cy={56} rx="13" ry="3.5" fill="#d9f0ff" opacity="0.28" />
                    </>
                  )}
                  {pal.variant === 'banded' && (
                    <>
                      <rect x="10" y="20" width="60" height="7" fill={pal.accent} opacity="0.58" />
                      <rect x="10" y="33" width="60" height="6" fill={pal.accent2} opacity="0.55" />
                      <rect x="10" y="45" width="60" height="8" fill={pal.accent} opacity="0.52" />
                      <ellipse cx={46 + shiftX * 0.5} cy="48" rx="6" ry="3.2" fill={pal.accent2} opacity="0.7" />
                    </>
                  )}
                  {pal.variant === 'frozen' && (
                    <>
                      <path
                        d={`M 16 ${34 + shiftY} Q 40 ${24 + shiftY} 66 ${38 + shiftY}`}
                        fill="none"
                        stroke={pal.accent2}
                        strokeWidth="1.6"
                        opacity="0.6"
                      />
                      <path
                        d={`M 18 ${50 - shiftY} Q 42 ${44 - shiftY} 64 ${53 - shiftY}`}
                        fill="none"
                        stroke={pal.accent}
                        strokeWidth="1.8"
                        opacity="0.7"
                      />
                    </>
                  )}
                  {(pal.variant === 'dry' || pal.variant === 'cratered') && (
                    <>
                      <circle cx={32 + shiftX} cy={32 + shiftY} r="7" fill={pal.accent2} opacity="0.45" />
                      <circle cx={49 - shiftX * 0.6} cy={45 - shiftY * 0.4} r="5.5" fill={pal.accent} opacity="0.4" />
                      <circle cx={38 - shiftX * 0.3} cy={52 + shiftY * 0.3} r="4" fill={pal.accent2} opacity="0.4" />
                    </>
                  )}
                  <circle cx="40" cy="40" r="26" fill={`url(#${gradId}-shade)`} />
                </g>
              </svg>
            )
          })()
        )}
      </div>
      <div className="inspector-preview-meta">
        <span className="inspector-preview-title">{name}</span>
        {subtitle && <span className="inspector-preview-sub">{subtitle}</span>}
      </div>
    </div>
  )
}
