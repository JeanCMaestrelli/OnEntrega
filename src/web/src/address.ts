import type { AddressDetails } from './types'

export function emptyAddress(): AddressDetails {
  return { postalCode: '', street: '', number: '', neighborhood: '', city: '', state: '' }
}

export function formatAddress(address: AddressDetails): string {
  return `${address.street.trim()}, ${address.number.trim()} — ${address.neighborhood.trim()}, ${address.city.trim()}/${address.state} · CEP ${address.postalCode.slice(0, 5)}-${address.postalCode.slice(5)}`
}
