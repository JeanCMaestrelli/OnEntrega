import type { AddressDetails } from './types'

export function emptyAddress(): AddressDetails {
  return { postalCode: '', street: '', number: '', neighborhood: '', city: '', state: '' }
}

export function formatAddress(address: AddressDetails): string {
  return `${address.street.trim()}, ${address.number.trim()} — ${address.neighborhood.trim()}, ${address.city.trim()}/${address.state} · CEP ${address.postalCode.slice(0, 5)}-${address.postalCode.slice(5)}`
}

export function addressSignature(address: AddressDetails): string {
  return JSON.stringify([address.postalCode, address.street, address.number, address.neighborhood, address.city, address.state].map(value => value.trim().toUpperCase()))
}

export function completeAddress(address: AddressDetails): boolean {
  return /^[0-9]{8}$/.test(address.postalCode) && address.street.trim().length >= 2 && !!address.number.trim()
    && address.neighborhood.trim().length >= 2 && address.city.trim().length >= 2 && /^[A-Z]{2}$/.test(address.state)
}
