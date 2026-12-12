import type { ProductKind } from './product'
export interface MapPoint { latitude: number; longitude: number }
export interface MapTrip { shiftId: string; number: number; driverName: string; status: string }
export interface MapOrder { id: string; number: number; customerName: string; address: string; status: string; version: number; destinationVersion: number; destination: MapPoint | null; trips: MapTrip[]; unassignedQuantity: number }
export interface MapCargo { productKind?: ProductKind; productId: string; productName: string; fullQuantity: number; emptyQuantity: number; reservedFull: number; reservedEmpty: number }
export interface MapCargoPending { productKind?: ProductKind; productId: string; productName: string; missingFull: number; missingEmpty: number }
export interface MapDriver { shiftId: string; name: string; vehicle: string; status: string; position: MapPoint | null; accuracy: number | null; capturedAt: string | null; isMocked: boolean; vehicleType?: string; cargo?: MapCargo[]; pendingCargo?: MapCargoPending[]; vehicleName?: string; vehiclePlate?: string }
export interface MapPositionUpdate { tenantId: string; unitId: string; shiftId: string; position: MapPoint; accuracy: number; capturedAt: string; isMocked: boolean }
export interface OperationMap { generatedAt: string; unitId: string | null; units: { id: string; name: string; location?: MapPoint | null }[]; orders: MapOrder[]; drivers: MapDriver[]; canReadDrivers: boolean; geocodingAvailable: boolean; routingAvailable?: boolean; totalOrders: number; totalDrivers: number }
export interface ItineraryStop { position: number; dispatchId: string; orderId: string; orderNumber: number; tripNumber: number; customerName: string; address: string; status: string; destination: MapPoint | null; destinationVersion: number; pendingCargo: { productKind?: ProductKind; productName: string; missingFull: number; missingEmpty: number }[] }
export interface Itinerary { shiftId: string; driverName: string; version: string; canEdit: boolean; stops: ItineraryStop[] }
export interface MapRoute { orderId: string; shiftId: string; origin: MapPoint; destination: MapPoint; originCapturedAt: string; calculatedAt: string; mode: string; coordinates: [number, number][][]; distanceMeters: number; durationSeconds: number; stops?: ItineraryStop[] | null; itineraryVersion?: string | null }
export interface MapMarker { id: string; label: string; point: MapPoint; kind: 'driver' | 'destination' | 'branch'; stale?: boolean; vehicleType?: string; caption?: string; captionDetail?: string }
export const mapStatus: Record<string, string> = { pending: 'Aguardando', assigned: 'Atribuído', in_delivery: 'Em Entrega', open: 'Turno Aberto', closing: 'Em Fechamento' }
export function locationAge(capturedAt: string | null, now: number): string {
  if (!capturedAt) return 'Aguardando GPS'
  const seconds = Math.max(0, Math.floor((now - Date.parse(capturedAt)) / 1000))
  return seconds < 60 ? `há ${seconds}s` : seconds < 3600 ? `há ${Math.floor(seconds / 60)} min` : `há ${Math.floor(seconds / 3600)}h`
}
export function locationStale(capturedAt: string | null, now: number): boolean { return !capturedAt || now - Date.parse(capturedAt) > 120_000 }
