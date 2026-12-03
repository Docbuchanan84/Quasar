const kilometresPerAu = 149_597_870.7
const minimumAuDisplayKm = Math.round(0.01 * kilometresPerAu)

function withUnit(number: string, unit: string) {
  return unit === '°' ? number + unit : `${number} ${unit}`
}

export function formatReadout(
  value: number,
  unit: string,
  maximumFractionDigits: number,
  signDisplay?: Intl.NumberFormatOptions['signDisplay'],
) {
  if (!Number.isFinite(value)) return 'Unavailable'

  const magnitude = Math.abs(value)
  const needsSignificantDigits = magnitude !== 0 && magnitude < Math.min(1, 10 ** (1 - maximumFractionDigits))
  const options: Intl.NumberFormatOptions = needsSignificantDigits
    ? { maximumSignificantDigits: 2, notation: magnitude < 0.000001 ? 'scientific' : 'standard', signDisplay }
    : { maximumFractionDigits, signDisplay }
  return withUnit((value === 0 ? 0 : value).toLocaleString(undefined, options), unit)
}

export function formatExactReadout(value: number, unit: string) {
  return Number.isFinite(value) ? withUnit(String(value), unit) : 'Unavailable'
}

export function formatArrivalDistance(distanceKm: number) {
  if (!Number.isFinite(distanceKm) || distanceKm < 0) return 'Unavailable'

  const metres = distanceKm * 1_000
  // Carry into the next unit when rounding would already reach its threshold.
  if (Math.round(metres * 10) < 10_000) return formatReadout(metres, 'm', 1)
  if (Math.round(distanceKm) >= minimumAuDisplayKm) {
    const au = distanceKm / kilometresPerAu
    return formatReadout(au, 'AU', au < 1 ? 4 : 3)
  }
  const precision = distanceKm < 10 ? 3 : distanceKm < 1_000 ? 1 : 0
  return formatReadout(distanceKm, 'km', precision)
}

export function formatMassFraction(fraction: number) {
  const formatPercent = (value: number) => value.toLocaleString(undefined, {
    style: 'percent', maximumFractionDigits: 2,
  })
  if (fraction > 0 && fraction < 0.00005) return `<${formatPercent(0.0001)}`
  if (fraction < 1 && fraction >= 0.99995) return `>${formatPercent(0.9999)}`
  return formatPercent(fraction)
}
