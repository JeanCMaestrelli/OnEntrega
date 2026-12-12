import type { ProductKind } from './product'
import type { MapDriver, MapPoint } from './operation-map'
import type { OrderUnassignedItem } from './types'

export interface AssignmentCargo {
  productKind?: ProductKind
  productId: string; productName: string; requiredFull: number; requiredEmpty: number
  availableFull: number; availableEmpty: number
}
export interface AssignmentLocation extends MapPoint { accuracy: number | null; capturedAt: string; isMocked: boolean }
export interface AssignmentOption {
  shiftId: string; driverName: string; vehicleName: string; vehiclePlate: string
  canFulfill: boolean; cargo: AssignmentCargo[]; location?: AssignmentLocation | null
  activeTrips?: number; vehicleType?: string; canReadLocation?: boolean
}
export interface AssignmentCandidate extends AssignmentOption {
  coverage: 'complete' | 'partial' | 'none'; coveredUnits: number; requiredUnits: number
  distance: number | null; location: AssignmentLocation | null
  locationStatus: 'restricted' | 'missing' | 'stale' | 'current'
}
function validPoint(p: MapPoint | null | undefined): p is MapPoint {
  return !!p && Number.isFinite(p.latitude) && Number.isFinite(p.longitude) && Math.abs(p.latitude) <= 90 && Math.abs(p.longitude) <= 180
}
// Spherical distance in metres, without routing requests or assumptions about roads.
export function straightLineDistance(a: MapPoint, b: MapPoint): number {
  const rad = Math.PI / 180
  const h = Math.sin((b.latitude - a.latitude) * rad / 2) ** 2
    + Math.cos(a.latitude * rad) * Math.cos(b.latitude * rad) * Math.sin((b.longitude - a.longitude) * rad / 2) ** 2
  return 6_371_008.8 * 2 * Math.asin(Math.sqrt(Math.min(1, Math.max(0, h))))
}
export function distanceLabel(distance: number | null): string {
  if (distance === null) return 'Distância indisponível'
  return distance < 1000 ? `${Math.round(distance)} m` : `${(distance / 1000).toLocaleString('pt-BR', { maximumFractionDigits: 1 })} km`
}
export function assignmentCandidates(options: AssignmentOption[], lines: OrderUnassignedItem[], quantities: Record<string, number | string>,
  destination: MapPoint | null | undefined, now: number, liveDrivers: MapDriver[] = []): AssignmentCandidate[] {
  const required = new Map<string, { productId: string; productName: string; requiredFull: number; requiredEmpty: number; productKind: ProductKind }>()
  for (const line of lines) {
    const quantity = Number(quantities[line.orderItemId])
    if (!Number.isInteger(quantity) || quantity <= 0 || quantity > line.quantity) continue
    const product = required.get(line.productId) ?? { productId: line.productId, productName: line.productName, requiredFull: 0, requiredEmpty: 0, productKind: line.mode === 'unit' ? 'standard' : 'container' }
    if (line.mode === 'empty_container') product.requiredEmpty += quantity; else product.requiredFull += quantity
    required.set(line.productId, product)
  }
  const candidates = options.map((option): AssignmentCandidate => {
    const cargo = [...required.values()].map(r => ({ ...r, availableFull: option.cargo.find(c => c.productId === r.productId)?.availableFull ?? 0,
      availableEmpty: option.cargo.find(c => c.productId === r.productId)?.availableEmpty ?? 0 }))
    const requiredUnits = cargo.reduce((sum, c) => sum + c.requiredFull + c.requiredEmpty, 0)
    const coveredUnits = cargo.reduce((sum, c) => sum + Math.min(c.requiredFull, c.availableFull) + Math.min(c.requiredEmpty, c.availableEmpty), 0)
    const complete = requiredUnits > 0 && coveredUnits === requiredUnits
    // Live map events may advance GPS while the modal is open. Never widen the permission returned by the API.
    let location = option.canReadLocation ? option.location ?? null : null
    const live = option.canReadLocation ? liveDrivers.find(d => d.shiftId === option.shiftId) : undefined
    if (live?.position && live.capturedAt && (!location || Date.parse(live.capturedAt) > Date.parse(location.capturedAt)))
      location = { ...live.position, capturedAt: live.capturedAt, accuracy: live.accuracy, isMocked: live.isMocked }
    const age = location ? now - Date.parse(location.capturedAt) : NaN
    const current = validPoint(location) && Number.isFinite(age) && age >= -15_000 && age <= 120_000
    return { ...option, cargo, canFulfill: complete, coveredUnits, requiredUnits,
      coverage: complete ? 'complete' : coveredUnits > 0 ? 'partial' : 'none', location,
      locationStatus: !option.canReadLocation ? 'restricted' : !location ? 'missing' : current ? 'current' : 'stale',
      distance: current && validPoint(location) && validPoint(destination) ? straightLineDistance(location, destination) : null }
  })
  const tier = { complete: 0, partial: 1, none: 2 }
  return candidates.sort((a, b) => tier[a.coverage] - tier[b.coverage]
    || (a.distance ?? Infinity) - (b.distance ?? Infinity)
    || (a.activeTrips ?? 0) - (b.activeTrips ?? 0)
    || a.driverName.localeCompare(b.driverName, 'pt-BR') || a.shiftId.localeCompare(b.shiftId))
}
export const coverageLabel = { complete: 'Carga completa', partial: 'Carga parcial', none: 'Sem carga disponível' }

// Share the same full-container pool between Carga and Recipiente Cheio lines.
export function fitAvailableCargo(candidate: AssignmentCandidate, lines: OrderUnassignedItem[], quantities: Record<string, number | string>): Record<string, number> {
  const pools = new Map(candidate.cargo.map(c => [c.productId, { full: c.availableFull, empty: c.availableEmpty }]))
  return Object.fromEntries(lines.map(line => {
    const pool = pools.get(line.productId)
    const kind = line.mode === 'empty_container' ? 'empty' : 'full'
    const requested = Number(quantities[line.orderItemId])
    const count = Math.min(Number.isInteger(requested) && requested > 0 ? Math.min(requested, line.quantity) : 0, pool?.[kind] ?? 0)
    if (pool) pool[kind] -= count
    return [line.orderItemId, count]
  }))
}
