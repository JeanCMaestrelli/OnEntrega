import { CarFront, createLucideIcon, Motorbike } from '@lucide/vue'

// Pickup body, using the same outline style and 24 × 24 grid as the shared icon set.
const PickupTruck = createLucideIcon('pickup-truck', [
  ['path', { d: 'M4 17H2v-6h10V7h5l5 5v5h-2', key: 'body' }],
  ['path', { d: 'M8 17h8M12 11v6M15 7v5h7', key: 'cab' }],
  ['circle', { cx: '6', cy: '17', r: '2', key: 'rear-wheel' }],
  ['circle', { cx: '18', cy: '17', r: '2', key: 'front-wheel' }],
])

export function vehicleIcon(type?: string) {
  return type === 'motorcycle' ? Motorbike : type === 'pickup' ? PickupTruck : CarFront
}
export function vehicleTypeLabel(type?: string): string {
  return type === 'motorcycle' ? 'Moto' : type === 'pickup' ? 'Caminhonete' : 'Outro'
}
