import { test } from 'node:test'
import assert from 'node:assert/strict'
import { assignmentCandidates, fitAvailableCargo, straightLineDistance } from '../src/assignment.ts'
import type { AssignmentOption } from '../src/assignment.ts'
import { stockQuantities } from '../src/product.ts'

const now = Date.parse('2026-12-08T12:00:00Z')
const destination = { latitude: -25.4, longitude: -49.2 }
const lines = [{ orderItemId: 'exchange', productId: 'p', productName: 'GÁS', mode: 'exchange' as const, quantity: 3 },
  { orderItemId: 'full', productId: 'p', productName: 'GÁS', mode: 'full_container' as const, quantity: 2 },
  { orderItemId: 'empty', productId: 'p', productName: 'GÁS', mode: 'empty_container' as const, quantity: 1 }]
const quantities = { exchange: 3, full: 2, empty: 1 }
test('unit products participate in mixed cargo coverage with units and no empties', () => {
  const mixed = [...lines, { orderItemId: 'unit', productId: 'ordinary', productName: 'ACENDEDOR', mode: 'unit' as const, quantity: 3 }]
  const driver = option('mixed')
  driver.cargo.push({ productId: 'ordinary', productName: 'ACENDEDOR', requiredFull: 3, requiredEmpty: 0, availableFull: 2, availableEmpty: 0, productKind: 'standard' })
  const candidate = assignmentCandidates([driver], mixed, { ...quantities, unit: 3 }, destination, now)[0]!
  assert.equal(candidate.coverage, 'partial'); assert.equal(candidate.requiredUnits, 9); assert.equal(candidate.coveredUnits, 8)
  assert.equal(candidate.cargo.find(c => c.productId === 'ordinary')!.productKind, 'standard')
  assert.equal(fitAvailableCargo(candidate, mixed, { ...quantities, unit: 3 }).unit, 2)
  assert.equal(stockQuantities(2, 0, 'standard'), '2 unidades')
})
function option(id: string, full = 5, latitude = -25.41): AssignmentOption {
  return { shiftId: id, driverName: id, vehicleName: 'MOTO', vehiclePlate: id, canFulfill: true, canReadLocation: true,
    location: { latitude, longitude: -49.2, capturedAt: new Date(now).toISOString(), accuracy: 10, isMocked: false },
    cargo: [{ productId: 'p', productName: 'GÁS', requiredFull: 5, requiredEmpty: 1, availableFull: full, availableEmpty: 1 }] }
}
test('spherical distance handles coincident points, known one degree and antimeridian', () => {
  assert.equal(straightLineDistance(destination, destination), 0)
  assert.ok(Math.abs(straightLineDistance({ latitude: 0, longitude: 0 }, { latitude: 0, longitude: 1 }) - 111195) < 1)
  assert.ok(straightLineDistance({ latitude: 0, longitude: 179.9 }, { latitude: 0, longitude: -179.9 }) < 23_000)
})
test('complete load outranks a closer partial load, then distance orders each tier', () => {
  const candidates = assignmentCandidates([option('partial', 2, -25.4), option('far', 5, -25.5), option('near', 5, -25.41)], lines, quantities, destination, now)
  assert.deepEqual(candidates.map(c => c.shiftId), ['near', 'far', 'partial'])
  assert.equal(candidates[2]!.coverage, 'partial'); assert.equal(candidates[2]!.coveredUnits, 3)
  assert.equal(candidates[0]!.requiredUnits, 6)
})
test('cargo pools aggregate modes and fit partial quantities without allocating stock twice', () => {
  const candidate = assignmentCandidates([option('partial', 4)], lines, quantities, destination, now)[0]!
  assert.equal(candidate.canFulfill, false)
  assert.deepEqual(fitAvailableCargo(candidate, lines, quantities), { exchange: 3, full: 1, empty: 1 })
  const adjusted = assignmentCandidates([option('partial', 4)], lines, fitAvailableCargo(candidate, lines, quantities), destination, now)[0]!
  assert.equal(adjusted.coverage, 'complete')
})
test('stale or future GPS is excluded from distance ranking; no coordinates means no invented distance', () => {
  const stale = option('stale'); stale.location!.capturedAt = new Date(now - 120001).toISOString()
  const future = option('future'); future.location!.capturedAt = new Date(now + 15001).toISOString()
  const missing = option('missing'); missing.location = null
  const rows = assignmentCandidates([stale, future, missing], lines, quantities, destination, now)
  assert.ok(rows.every(c => c.distance === null))
  assert.equal(rows.find(c => c.shiftId === 'missing')!.locationStatus, 'missing')
  assert.equal(assignmentCandidates([option('x')], lines, quantities, null, now)[0]!.distance, null)
})
test('live coordinates advance the snapshot, but never expose coordinates without permission', () => {
  const o = option('s'); o.location!.capturedAt = new Date(now - 10000).toISOString()
  const live = { shiftId: 's', name: 's', vehicle: 's', status: 'open', position: destination, accuracy: 5, capturedAt: new Date(now).toISOString(), isMocked: true }
  assert.equal(assignmentCandidates([o], lines, quantities, destination, now, [live])[0]!.distance, 0)
  o.canReadLocation = false
  const restricted = assignmentCandidates([o], lines, quantities, destination, now, [live])[0]!
  assert.equal(restricted.location, null); assert.equal(restricted.distance, null); assert.equal(restricted.locationStatus, 'restricted')
})
test('zero or invalid requested quantities cannot produce a complete-load recommendation', () => {
  const zero = assignmentCandidates([option('s')], lines, { exchange: 0, full: 0, empty: 0 }, destination, now)[0]!
  assert.equal(zero.coverage, 'none'); assert.equal(zero.canFulfill, false)
  const invalid = assignmentCandidates([option('s')], lines, { exchange: 10, full: 0.5, empty: -1 }, destination, now)[0]!
  assert.equal(invalid.requiredUnits, 0)
})
