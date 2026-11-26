import type { Product, SaleMode } from './types'
export const saleModes: { value: SaleMode; label: string; field: 'exchangePrice' | 'fullContainerPrice' | 'emptyContainerPrice' }[] = [
  { value: 'exchange', label: 'Carga', field: 'exchangePrice' },
  { value: 'full_container', label: 'Recipiente + Carga', field: 'fullContainerPrice' },
  { value: 'empty_container', label: 'Somente Recipiente', field: 'emptyContainerPrice' },
]
export const orderStatuses = { pending: 'Aguardando', cancelled: 'Cancelado' }
export const orderSources = { phone: 'Ligação', whatsapp: 'WhatsApp', other: 'Outro' }
export const paymentTimings = { on_delivery: 'Na entrega', later: 'Pagamento posterior' }
export const paymentMethods = { cash: 'Dinheiro', card: 'Cartão', pix: 'Pix', unspecified: 'A combinar' }
export const orderNumber = (value: number) => '#' + String(value).padStart(6, '0')
export const orderDate = (value: string) => new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' }).format(new Date(value))
export function salePrice(product: Product | undefined, mode: SaleMode): number | null { return product?.[saleModes.find(m => m.value === mode)!.field] ?? null }
