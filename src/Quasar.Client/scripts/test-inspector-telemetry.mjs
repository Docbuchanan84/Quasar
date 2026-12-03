import assert from 'node:assert/strict'
import test from 'node:test'
import { formatArrivalDistance, formatExactReadout, formatMassFraction, formatReadout } from '../src/inspectorTelemetry.ts'

const localized = (value) => value.toLocaleString()
const localizedPercent = (value) => value.toLocaleString(undefined, { style: 'percent', maximumFractionDigits: 2 })

test('arrival distance uses metre, kilometre and AU bands with rounding carry', () => {
  assert.equal(formatArrivalDistance(0), '0 m')
  assert.equal(formatArrivalDistance(0.45), '450 m')
  assert.equal(formatArrivalDistance(0.99994), `${localized(999.9)} m`)
  assert.equal(formatArrivalDistance(0.99995), '1 km')
  assert.equal(formatArrivalDistance(5.4321), `${localized(5.432)} km`)
  assert.equal(formatArrivalDistance(126.83939), `${localized(126.8)} km`)
  assert.equal(formatArrivalDistance(1_495_978.49), `${localized(1_495_978)} km`)
  assert.equal(formatArrivalDistance(1_495_978.5), `${localized(0.01)} AU`)
  assert.equal(formatArrivalDistance(1_125_195_149), `${localized(7.521)} AU`)
  assert.equal(formatArrivalDistance(-1), 'Unavailable')
  assert.equal(formatArrivalDistance(Infinity), 'Unavailable')
})

test('ordinary readouts use compact rounding without losing tiny values or signed changes', () => {
  assert.equal(formatReadout(48.57219842, 'km/s', 3), `${localized(48.572)} km/s`)
  assert.equal(formatReadout(10_609.840004, 'kg', 2), `${localized(10_609.84)} kg`)
  assert.equal(formatReadout(0.015, 'm/s²', 3), `${localized(0.015)} m/s²`)
  assert.equal(formatReadout(0.0075, 'm/s²', 3), `${(0.0075).toLocaleString(undefined, { maximumSignificantDigits: 2 })} m/s²`)
  assert.equal(formatReadout(0, 'm/s²', 3), '0 m/s²')
  assert.equal(formatReadout(-0, 'm/s²', 3), '0 m/s²')
  assert.equal(formatReadout(35, '°', 2), '35°')
  const scientific = new Intl.NumberFormat(undefined, { maximumSignificantDigits: 2, notation: 'scientific' })
  assert.equal(formatReadout(2.1234e-10, 'mm/s²', 3), `${scientific.format(2.1234e-10)} mm/s²`)
  const signed = new Intl.NumberFormat(undefined, { maximumFractionDigits: 3, signDisplay: 'always' })
  assert.equal(formatReadout(0.021234, 'km/s', 3, 'always'), `${signed.format(0.021234)} km/s`)
})

test('exact readouts preserve source values, and mass labels distinguish tiny reserves from zero', () => {
  const distanceKm = 149_597_870.72123456
  assert.equal(formatExactReadout(distanceKm, 'km'), `${distanceKm} km`)
  assert.equal(formatExactReadout(NaN, 'km'), 'Unavailable')
  assert.equal(formatMassFraction(0.7), localizedPercent(0.7))
  assert.equal(formatMassFraction(0.3), localizedPercent(0.3))
  assert.equal(formatMassFraction(0), localizedPercent(0))
  assert.equal(formatMassFraction(1), localizedPercent(1))
  assert.equal(formatMassFraction(0.000001), `<${localizedPercent(0.0001)}`)
  assert.equal(formatMassFraction(0.99995), `>${localizedPercent(0.9999)}`)
})
